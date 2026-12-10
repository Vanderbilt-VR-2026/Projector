using System.Linq;
using System.Collections.Generic;
using Projector.Audio;
using Projector.Networking;
using global::ProjectorGame.Items;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace Projector.Gameplay
{
    public enum GamePhase
    {
        Building,
        Racing,
        Results
    }

    // The projector room's game loop, all in one room:
    //   Building - players hang props in the beam; the wall shows a live 2D projection of them.
    //   Racing   - everyone confirming at the table locks the shapes in as platforms and everyone
    //              races on the wall.
    //   Results  - the scoreboard is projected; the host pulls the rope to play again (back to Building), and
    //              everyone else pulls it to leave.
    // Once the countdown finishes, the host can pull to end the race after the second-pull window. In any phase,
    // pulling twice in quick succession within the same phase leaves: the curtains close and the player
    // is taken back to the lobby. A phase change starts a fresh pull sequence.
    // What a pull does right now is written in the square of light beside the rope.
    public class ProjectorGame : NetworkBehaviour
    {
        struct ItemInteraction : INetworkSerializable, System.IEquatable<ItemInteraction>
        {
            public ulong PlayerId;
            public ulong ItemId;

            public bool Equals(ItemInteraction other) => PlayerId == other.PlayerId && ItemId == other.ItemId;

            public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
            {
                serializer.SerializeValue(ref PlayerId);
                serializer.SerializeValue(ref ItemId);
            }
        }

        const float PreviewInterval = 0.1f;

        [SerializeField] ProjectionCapture capture;
        [SerializeField] ProjectedPlatforms platforms;
        [SerializeField] RaceManager race;
        [SerializeField] Scoreboard scoreboard;
        [Tooltip("The instructions in the square of light beside the rope.")]
        [SerializeField] Text hudText;
        [Tooltip("The rounded sprite the menu buttons use (Unity's built-in UISprite), so the HUD button matches them.")]
        [SerializeField] Sprite buttonSprite;
        [SerializeField] PullRope rope;
        [Tooltip("Where each player slot stands to watch the wall during the race.")]
        [SerializeField] Transform[] viewingSpots;

        const float TableTop = 0.865f;
        [Tooltip("Item mock prefabs available to be placed on the table.")]
        // GameObject[], not Object[]: a prefab stored in an Object slot serializes as the prefab asset container,
        // which loads as a nameless non-GameObject, so nothing could be instantiated from it.
        [SerializeField] GameObject[] itemPrefabs;
        [Tooltip("Opening rounds that give two Starter items per player. Later rounds give one Starter or Advanced item.")]
        [SerializeField, Range(1, 2)] int starterRounds = 2;

        // Table positions (x from the player's spot, z on the table) for a player's items, in order.
        static readonly Vector2[] ItemOffsets = { new Vector2(-0.2f, 0.15f), new Vector2(0.2f, 0.15f), new Vector2(0f, 0.45f) };
        readonly List<GameObject> generatedItems = new List<GameObject>();
        // Spawn history, not the number still alive: discarding an item doesn't erase its history.
        readonly Dictionary<GameObject, int> gameSpawnCounts = new Dictionary<GameObject, int>();
        int itemSeed;
        int roundNumber;
        bool IsStarterRound => roundNumber <= Mathf.Clamp(starterRounds, 1, 2);
        int ItemsPerPlayer => IsStarterRound ? 2 : 1;

        public static ProjectorGame Current { get; private set; }

        public readonly NetworkVariable<GamePhase> Phase = new NetworkVariable<GamePhase>();
        readonly NetworkVariable<bool> buildAvailable = new NetworkVariable<bool>();
        readonly NetworkVariable<int> builderCount = new NetworkVariable<int>();
        NetworkList<ulong> readyPlayers;
        NetworkList<ItemInteraction> itemInteractions;
        readonly NetworkVariable<int> interactionLimit = new NetworkVariable<int>();
        readonly HashSet<ulong> pendingInteractions = new HashSet<ulong>();
        Canvas buildHud;
        Text buildHudText;
        Text confirmLabel;
        Button confirmButton;
        bool confirmationPending;

        void Awake()
        {
            readyPlayers = new NetworkList<ulong>();
            itemInteractions = new NetworkList<ItemInteraction>();
        }

        int InteractionCount(ulong playerId, bool includePending = false)
        {
            var count = 0;
            foreach (var interaction in itemInteractions)
                if (interaction.PlayerId == playerId)
                    count++;
            if (includePending)
                foreach (var itemId in pendingInteractions)
                    if (!itemInteractions.Contains(new ItemInteraction { PlayerId = playerId, ItemId = itemId }))
                        count++;
            return count;
        }

        public bool CanInteractLocally(NetworkProp prop)
        {
            if (!IsSpawned || !buildAvailable.Value || isLocallyPaused || Phase.Value != GamePhase.Building)
                return false;
            var playerId = NetworkManager.LocalClientId;
            return itemInteractions.Contains(new ItemInteraction { PlayerId = playerId, ItemId = prop.NetworkObjectId })
                || pendingInteractions.Contains(prop.NetworkObjectId)
                || InteractionCount(playerId, true) < interactionLimit.Value;
        }

        public void BeginLocalInteraction(NetworkProp prop) => pendingInteractions.Add(prop.NetworkObjectId);
        public void EndLocalInteractionRequest(NetworkProp prop) => pendingInteractions.Remove(prop.NetworkObjectId);

        // Only the server records successful grabs. Releasing, resetting or losing ownership never refunds one.
        public bool TryRecordInteraction(ulong playerId, NetworkProp prop)
        {
            if (!IsServer || !buildAvailable.Value || Phase.Value != GamePhase.Building
                || prop.Committed.Value || !generatedItems.Contains(prop.gameObject)
                || !NetworkManager.ConnectedClientsIds.Contains(playerId))
                return false;
            var interaction = new ItemInteraction { PlayerId = playerId, ItemId = prop.NetworkObjectId };
            if (itemInteractions.Contains(interaction))
                return true;
            if (InteractionCount(playerId) >= interactionLimit.Value)
                return false;
            itemInteractions.Add(interaction);
            return true;
        }
        const float SecondPullSeconds = 2.5f;
        const string LeaveHint = "Pull twice to leave";

        float nextPreview;
        // Host, in results: after one pull, play again when this time passes unless a second pull leaves first.
        float playAgainAt = -1f;
        float endRaceAt = -1f;
        float lastPullAt = float.NegativeInfinity;
        bool isLocallyPaused;
        Canvas pauseOverlay;
        Text pauseOverlayText;
        GameObject raceInstructions;

        public bool IsLocallyPaused => isLocallyPaused;

        public override void OnNetworkSpawn()
        {
            roundNumber = 0;
            gameSpawnCounts.Clear();
            buildStarted = false;
            Current = this;
            Phase.OnValueChanged += OnPhaseChanged;
            if (rope != null)
                rope.Pulled += OnRopePulled;
            HideStaticProps();
            if (IsServer)
            {
                // Items spawned while a player is still loading this scene never reach that player, so with
                // others joining, start building only once everyone has loaded (or after a timeout).
                if (NetworkManager.ConnectedClientsIds.Count > 1)
                {
                    NetworkManager.SceneManager.OnLoadEventCompleted += OnEveryoneLoaded;
                    StartCoroutine(StartBuildingAfterTimeout());
                }
                else
                    StartBuilding();
            }
            CreatePauseOverlay();
            CreateBuildHud();
            CreateRaceInstructions();
            var tutorial = new GameObject("Controls Tutorial").AddComponent<ControlsTutorial>();
            tutorial.transform.SetParent(transform, false);
            tutorial.font = InstructionFont;
            Apply(Phase.Value);
        }

        const float LoadTimeoutSeconds = 20f;
        bool buildStarted;

        void OnEveryoneLoaded(string sceneName, UnityEngine.SceneManagement.LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
        {
            if (sceneName == gameObject.scene.name)
                StartFirstBuild();
        }

        System.Collections.IEnumerator StartBuildingAfterTimeout()
        {
            yield return new WaitForSeconds(LoadTimeoutSeconds);
            StartFirstBuild();
        }

        void StartFirstBuild()
        {
            if (buildStarted)
                return;
            NetworkManager.SceneManager.OnLoadEventCompleted -= OnEveryoneLoaded;
            StartBuilding();
        }

        public override void OnNetworkDespawn()
        {
            Phase.OnValueChanged -= OnPhaseChanged;
            if (IsServer && NetworkManager.SceneManager != null)
                NetworkManager.SceneManager.OnLoadEventCompleted -= OnEveryoneLoaded;
            ClearGeneratedItems();
            if (pauseOverlay != null)
                Destroy(pauseOverlay.gameObject);
            if (buildHud != null)
                Destroy(buildHud.gameObject);
            if (rope != null)
                rope.Pulled -= OnRopePulled;
            if (Current == this)
                Current = null;
        }

        void OnPhaseChanged(GamePhase previous, GamePhase current)
        {
            Apply(current);
            if (current == GamePhase.Results)
                GameAudio.Applause();
        }

        public void SetLocalHeadsetAvailable(bool available)
        {
            var paused = !available;
            Debug.Log($"Headset availability: available={available}, localPaused={isLocallyPaused}, requestedPaused={paused}", this);
            if (paused == isLocallyPaused)
            {
                Debug.Log($"Local game status unchanged: {(isLocallyPaused ? "PAUSE" : "PLAY")}", this);
                return;
            }

            isLocallyPaused = paused;
            Debug.Log($"Local game status: {(paused ? "PAUSE" : "PLAY")}", this);
            ApplyLocalPause();
        }

        void ApplyLocalPause()
        {
            if (hudText != null && isLocallyPaused)
                hudText.text = "PAUSED\nPut your headset on";
            UpdatePauseOverlay(isLocallyPaused);
            UpdateBuildHud();

            var building = Phase.Value == GamePhase.Building;
            foreach (var prop in FindObjectsByType<NetworkProp>(FindObjectsSortMode.None))
                prop.SetGrabAllowed(building && !isLocallyPaused);
            foreach (var provider in FindObjectsByType<LocomotionProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                provider.enabled = !isLocallyPaused && Phase.Value != GamePhase.Racing;
        }

        void CreatePauseOverlay()
        {
            var overlayObject = new GameObject("Pause Overlay");
            overlayObject.transform.SetParent(transform, false);
            pauseOverlay = overlayObject.AddComponent<Canvas>();
            pauseOverlay.renderMode = RenderMode.ScreenSpaceOverlay;
            pauseOverlay.sortingOrder = 100;
            overlayObject.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            overlayObject.AddComponent<GraphicRaycaster>();

            var panelObject = new GameObject("Panel");
            panelObject.transform.SetParent(overlayObject.transform, false);
            var panel = panelObject.AddComponent<Image>();
            panel.color = new Color(0f, 0f, 0f, 0.82f);
            SetFullScreen(panel.rectTransform);

            var textObject = new GameObject("Waiting For Players");
            textObject.transform.SetParent(panelObject.transform, false);
            pauseOverlayText = textObject.AddComponent<Text>();
            pauseOverlayText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            pauseOverlayText.fontSize = 44;
            pauseOverlayText.color = Color.white;
            pauseOverlayText.alignment = TextAnchor.MiddleCenter;
            pauseOverlayText.horizontalOverflow = HorizontalWrapMode.Wrap;
            pauseOverlayText.verticalOverflow = VerticalWrapMode.Overflow;
            SetFullScreen(pauseOverlayText.rectTransform, new Vector2(0.15f, 0.15f), new Vector2(0.85f, 0.85f));
            overlayObject.SetActive(false);
        }

        // The font of the rope's instructions (Josefin Sans), so all how-to text reads the same.
        Font InstructionFont => hudText != null && hudText.font != null ? hudText.font
            : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        // How to play, in the upper-left corner of the projected 2D game, drawn in the same ink as the countdown.
        void CreateRaceInstructions()
        {
            raceInstructions = new GameObject("Race Instructions");
            raceInstructions.transform.SetParent(platforms.transform, false);
            var canvas = raceInstructions.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = raceInstructions.GetComponent<RectTransform>();
            rect.pivot = new Vector2(0f, 1f);
            rect.sizeDelta = new Vector2(1000f, 200f);
            raceInstructions.transform.localPosition = new Vector3(capture.LevelMin.x + 0.6f, capture.LevelMax.y - 0.5f, -0.1f);
            raceInstructions.transform.localScale = Vector3.one * 0.01f;

            var label = new GameObject("Text").AddComponent<Text>();
            label.transform.SetParent(raceInstructions.transform, false);
            label.font = InstructionFont;
            label.fontSize = 90;
            label.fontStyle = FontStyle.Bold;
            label.lineSpacing = 1.1f;
            label.color = new Color(0.12f, 0.11f, 0.1f);
            label.alignment = TextAnchor.UpperLeft;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = "A to jump\nToggle (L) to move";
            SetFullScreen(label.rectTransform);
            raceInstructions.SetActive(false);
        }

        // A local XR canvas anchored above the table, independent of headset movement.
        void CreateBuildHud()
        {
            var hudObject = new GameObject("Build Confirmation HUD");
            buildHud = hudObject.AddComponent<Canvas>();
            buildHud.renderMode = RenderMode.WorldSpace;
            buildHud.sortingOrder = 10;
            hudObject.AddComponent<TrackedDeviceGraphicRaycaster>();
            hudObject.GetComponent<RectTransform>().sizeDelta = new Vector2(440f, 240f);
            hudObject.transform.localScale = Vector3.one * 0.0012f;
            hudObject.transform.SetPositionAndRotation(new Vector3(0f, 1.7f, 0.8f), Quaternion.identity);

            // Ready count above the button, outlined so it reads over any background without a panel.
            buildHudText = CreateHudLabel("Ready Status", hudObject.transform);
            buildHudText.font = InstructionFont;
            buildHudText.fontSize = 26;
            buildHudText.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            SetFullScreen(buildHudText.rectTransform, new Vector2(0f, 0.46f), Vector2.one);

            // Same look as the menu buttons: deep red rounded button, white all-caps Josefin Sans label.
            var buttonImage = new GameObject("Confirm Building").AddComponent<Image>();
            buttonImage.transform.SetParent(hudObject.transform, false);
            buttonImage.sprite = buttonSprite;
            buttonImage.type = Image.Type.Sliced;
            buttonImage.color = new Color(0.42f, 0.11f, 0.08f);
            SetFullScreen(buttonImage.rectTransform, Vector2.zero, new Vector2(1f, 0.38f));
            confirmButton = buttonImage.gameObject.AddComponent<Button>();
            confirmButton.targetGraphic = buttonImage;
            confirmButton.onClick.AddListener(ConfirmBuilding);
            confirmLabel = CreateHudLabel("Label", buttonImage.transform);
            confirmLabel.font = InstructionFont;
            confirmLabel.fontSize = 36;
            SetFullScreen(confirmLabel.rectTransform);
            UpdateBuildHud();
        }

        static Text CreateHudLabel(string name, Transform parent)
        {
            var label = new GameObject(name).AddComponent<Text>();
            label.transform.SetParent(parent, false);
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 28;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.raycastTarget = false;
            return label;
        }

        void UpdateBuildHud()
        {
            if (buildHud == null)
                return;
            if (buildHud.worldCamera == null)
            {
                var origin = FindFirstObjectByType<XROrigin>();
                var camera = origin != null ? origin.Camera : Camera.main;
                if (camera != null)
                    buildHud.worldCamera = camera;
            }
            buildHud.gameObject.SetActive(Phase.Value == GamePhase.Building && !isLocallyPaused
                && buildHud.worldCamera != null);
            var ready = readyPlayers.Contains(NetworkManager.LocalClientId);
            if (ready)
                confirmationPending = false;
            buildHudText.text = BuildStatusText();
            if (buildAvailable.Value)
                buildHudText.text += $"\nItems used: {InteractionCount(NetworkManager.LocalClientId, true)}/{interactionLimit.Value}";
            confirmLabel.text = ready ? "READY" : confirmationPending ? "CONFIRMING..." : "DONE BUILDING";
            confirmButton.interactable = buildAvailable.Value && !ready && !confirmationPending && !isLocallyPaused;
        }

        string BuildStatusText()
        {
            var ready = readyPlayers.Contains(NetworkManager.LocalClientId);
            if (ready && builderCount.Value > 0 && readyPlayers.Count >= builderCount.Value)
                return "Everyone is ready!\nStarting race...";
            if (ready)
                return $"Waiting for other players\n{readyPlayers.Count}/{builderCount.Value} players ready\nRace starts when everyone is ready";
            if (confirmationPending)
                return "Confirming you're ready...";
            return !buildAvailable.Value ? "Waiting for players..."
                : $"{readyPlayers.Count}/{builderCount.Value} players ready";
        }

        void UpdatePauseOverlay(bool paused)
        {
            if (pauseOverlay == null)
                return;

            pauseOverlay.gameObject.SetActive(paused);
            if (pauseOverlayText != null)
                pauseOverlayText.text = $"Waiting for {LocalPlayerName()} to reconnect";
        }

        static void SetFullScreen(RectTransform rect, Vector2? minimum = null, Vector2? maximum = null)
        {
            rect.anchorMin = minimum ?? Vector2.zero;
            rect.anchorMax = maximum ?? Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        string LocalPlayerName()
        {
            var identity = FindObjectsByType<PlayerIdentity>(FindObjectsSortMode.None)
                .FirstOrDefault(player => player.IsOwner && player.GetComponent<NetworkAvatar>() != null);
            return identity != null ? identity.Name : "you";
        }

        void HideStaticProps()
        {
            var props = transform.parent != null ? transform.parent.Find("Props") : null;
            if (props == null)
                return;

            props.gameObject.SetActive(false);
        }

        void OnRopePulled()
        {
            if (!RopeInputAllowed)
                return;

            // Only pulls within the same phase contribute to the leave gesture.
            if (Time.time - lastPullAt < SecondPullSeconds)
            {
                playAgainAt = -1f;
                endRaceAt = -1f;
                Leave();
                return;
            }
            lastPullAt = Time.time;

            switch (Phase.Value)
            {
                case GamePhase.Building:
                    break;
                case GamePhase.Racing:
                    if (IsServer)
                        endRaceAt = Time.time + SecondPullSeconds;
                    break;
                case GamePhase.Results:
                    if (!IsServer)
                        Leave();
                    else
                        playAgainAt = Time.time + SecondPullSeconds;
                    break;
            }
        }

        public void ConfirmBuilding()
        {
            if (!IsSpawned || isLocallyPaused || Phase.Value != GamePhase.Building
                || !buildAvailable.Value || confirmationPending || readyPlayers.Contains(NetworkManager.LocalClientId))
                return;
            GameAudio.Click();
            confirmationPending = true;
            UpdateBuildHud();
            RequestConfirmBuildingRpc();
        }

        public void PlayAgain()
        {
            if (IsSpawned)
                RequestPlayAgainRpc();
        }

        public void EndRace()
        {
            if (IsSpawned)
                RequestEndRaceRpc();
        }

        public void Leave() => GameScenes.ReturnToLanding();

        bool RopeInputAllowed => IsSpawned && !isLocallyPaused
            && (Phase.Value != GamePhase.Racing || (race != null && race.IsSpawned && race.IsRunning));

        void UpdateRopeInteraction()
        {
            if (rope != null)
                rope.SetInteractionAllowed(RopeInputAllowed);
        }

        void Update()
        {
            UpdateRopeInteraction();
            if (!IsSpawned)
                return;

            UpdateBuildHud();
            switch (Phase.Value)
            {
                case GamePhase.Building:
                    hudText.text = isLocallyPaused ? "PAUSED\nPut your headset on"
                        : readyPlayers.Contains(NetworkManager.LocalClientId) || confirmationPending || !buildAvailable.Value
                            ? BuildStatusText() + "\n" + LeaveHint
                            : $"Press Done building above the table\n{BuildStatusText()}\n{LeaveHint}";
                    if (buildAvailable.Value)
                        GameAudio.PlaySong(GameAudio.Song.BuildPhase);
                    if (Time.time >= nextPreview)
                    {
                        nextPreview = Time.time + PreviewInterval;
                        platforms.ShowPreview(capture.Capture());
                    }
                    if (IsServer)
                        CheckBuildConfirmations();
                    break;
                case GamePhase.Racing:
                    hudText.text = isLocallyPaused ? "PAUSED\nPut your headset on"
                        : !RopeInputAllowed ? "Get ready...\nRope disabled until race starts"
                        : endRaceAt >= 0f ? "Ending race...\nPull again to leave\n" + race.ClockText()
                        : (IsServer ? "Pull to end race\n" : "") + LeaveHint + "\n" + race.ClockText();
                    if (IsServer && RopeInputAllowed && endRaceAt >= 0f && Time.time >= endRaceAt)
                    {
                        endRaceAt = -1f;
                        EndRace();
                    }
                    break;
                case GamePhase.Results:
                    if (isLocallyPaused)
                        hudText.text = "PAUSED\nPut your headset on";
                    else if (!IsServer)
                        hudText.text = "Pull to leave";
                    else if (playAgainAt < 0f)
                        hudText.text = "Pull to play again\nPull twice to leave";
                    else if (Time.time < playAgainAt)
                        hudText.text = "Playing again...\nPull again to leave";
                    else
                    {
                        playAgainAt = -1f;
                        PlayAgain();
                    }
                    break;
            }
        }

        [Rpc(SendTo.Server)]
        void RequestConfirmBuildingRpc(RpcParams rpcParams = default)
        {
            var sender = rpcParams.Receive.SenderClientId;
            if (Phase.Value != GamePhase.Building || !buildAvailable.Value
                || !NetworkManager.ConnectedClientsIds.Contains(sender) || readyPlayers.Contains(sender))
                return;
            readyPlayers.Add(sender);
        }

        // Evaluate once per server frame, including after joins/disconnects. A departed player must not
        // block the remaining builders; a new player must confirm independently.
        void CheckBuildConfirmations()
        {
            if (!buildAvailable.Value || Phase.Value != GamePhase.Building)
                return;
            var connected = NetworkManager.ConnectedClientsIds;
            builderCount.Value = connected.Count;
            for (var i = readyPlayers.Count - 1; i >= 0; i--)
                if (!connected.Contains(readyPlayers[i]))
                    readyPlayers.RemoveAt(i);
            if (connected.Count > 0 && connected.All(id => readyPlayers.Contains(id)))
                Project();
        }

        [Rpc(SendTo.Server)]
        void RequestPlayAgainRpc(RpcParams rpcParams = default)
        {
            if (Phase.Value != GamePhase.Results || rpcParams.Receive.SenderClientId != NetworkManager.ServerClientId)
                return;
            race.ResetRace();
            StartBuilding();
        }

        [Rpc(SendTo.Server)]
        void RequestEndRaceRpc(RpcParams rpcParams = default)
        {
            if (Phase.Value == GamePhase.Racing && rpcParams.Receive.SenderClientId == NetworkManager.ServerClientId)
                race.EndNow();
        }

        void StartBuilding()
        {
            roundNumber++;
            itemSeed = UnityEngine.Random.Range(int.MinValue, int.MaxValue);
            var playerCount = NetworkManager.ConnectedClientsIds.Count;
            buildAvailable.Value = false;
            itemInteractions.Clear();
            // Use the same per-player allowance as spawning, including games with fewer than four players.
            interactionLimit.Value = ItemsPerPlayer;
            readyPlayers.Clear();
            builderCount.Value = playerCount;
            Debug.Log($"Starting round {roundNumber} with {playerCount} connected player(s) and {itemPrefabs?.Length ?? 0} item prefab reference(s).", this);
            buildStarted = true;
            Phase.Value = GamePhase.Building;
            // Here rather than in Apply: Apply also runs the moment the room spawns, before joiners have loaded.
            GeneratePlayerItems();
            buildAvailable.Value = true;
        }

        void GeneratePlayerItems()
        {
            if (!IsServer)
                return;

            if (itemPrefabs == null || itemPrefabs.Length == 0)
            {
                Debug.LogError("No item mock prefabs are assigned to ProjectorGame.itemPrefabs.", this);
                return;
            }

            var clientIds = NetworkManager.ConnectedClientsIds.OrderBy(id => id).ToArray();
            var playerCount = clientIds.Length;
            var isStarterRound = IsStarterRound;
            var itemsPerPlayer = ItemsPerPlayer;
            var order = new List<int>(itemPrefabs.Length);
            var seenPrefabs = new HashSet<GameObject>();
            for (var i = 0; i < itemPrefabs.Length; i++)
            {
                var prefab = itemPrefabs[i];
                if (prefab == null || !seenPrefabs.Add(prefab))
                    continue;
                if (!prefab.TryGetComponent<ItemMock>(out var item) || !prefab.TryGetComponent<NetworkObject>(out _))
                {
                    Debug.LogWarning($"Skipping item prefab '{prefab.name}': ItemMock and NetworkObject are required.", this);
                    continue;
                }
                if (item.progression == ItemProgression.Starter ||
                    (!isStarterRound && item.progression == ItemProgression.Advanced))
                    order.Add(i);
            }

            if (order.Count == 0)
            {
                Debug.LogError($"No eligible item prefabs for round {roundNumber}. Assign at least one Starter item with a NetworkObject.", this);
                return;
            }

            var random = new System.Random(itemSeed);
            var roundSpawnCounts = new Dictionary<GameObject, int>();
            var weights = new double[order.Count];

            // Reweight after every successful spawn, across all players. Duplicates remain possible.
            var spawnedThisRound = 0;
            for (var i = 0; i < playerCount; i++)
            {
                var spotX = (PlayerRoster.SlotFor(clientIds[i]) - 1.5f) * 0.8f;
                for (var k = 0; k < itemsPerPlayer; k++)
                {
                    var offset = itemsPerPlayer == 1 ? new Vector2(0f, 0.15f) : ItemOffsets[k];
                    var totalWeight = 0d;
                    for (var candidate = 0; candidate < order.Count; candidate++)
                    {
                        var candidatePrefab = itemPrefabs[order[candidate]];
                        roundSpawnCounts.TryGetValue(candidatePrefab, out var roundCount);
                        gameSpawnCounts.TryGetValue(candidatePrefab, out var gameCount);
                        weights[candidate] = SpawnWeight(roundCount, gameCount);
                        totalWeight += weights[candidate];
                    }
                    var roll = random.NextDouble() * totalWeight;
                    var selected = order.Count - 1;
                    for (var candidate = 0; candidate < order.Count; candidate++)
                    {
                        roll -= weights[candidate];
                        if (roll < 0d)
                        {
                            selected = candidate;
                            break;
                        }
                    }
                    var prefabIndex = order[selected];
                    var prefab = itemPrefabs[prefabIndex];
                    var item = prefab != null
                        ? Instantiate(prefab, new Vector3(spotX + offset.x, TableTop, offset.y), Quaternion.identity)
                        : null;
                    if (item == null)
                    {
                        Debug.LogError("An item prefab did not instantiate as a GameObject.", this);
                        continue;
                    }
                    item.name = $"{prefab.name} (Player {i + 1})";
                    var networkObject = item.GetComponent<NetworkObject>();
                    if (networkObject == null)
                    {
                        Debug.LogError($"Item prefab '{prefab.name}' is missing NetworkObject.", item);
                        Destroy(item);
                        continue;
                    }
                    generatedItems.Add(item);
                    networkObject.DontDestroyWithOwner = true;
                    networkObject.SpawnWithOwnership(clientIds[i], true);
                    roundSpawnCounts.TryGetValue(prefab, out var roundSpawns);
                    gameSpawnCounts.TryGetValue(prefab, out var gameSpawns);
                    roundSpawnCounts[prefab] = roundSpawns + 1;
                    gameSpawnCounts[prefab] = gameSpawns + 1;
                    spawnedThisRound++;
                }
            }
            Debug.Log($"Generated {spawnedThisRound} item(s) for {playerCount} player(s).", this);
        }

        // One previous spawn this round reduces weight 101-fold; one in the game reduces it fourfold.
        // Rational decay stays positive even in long games, unlike exponential weights that can underflow.
        static double SpawnWeight(int roundCount, int gameCount)
            => 1d / ((1d + 100d * roundCount * roundCount) * (1d + 3d * gameCount));

        void ClearGeneratedItems(bool preserveCommitted = false)
        {
            if (!IsServer)
            {
                generatedItems.Clear();
                return;
            }

            for (var i = generatedItems.Count - 1; i >= 0; i--)
            {
                if (generatedItems[i] == null)
                {
                    generatedItems.RemoveAt(i);
                    continue;
                }
                if (preserveCommitted && generatedItems[i].TryGetComponent<NetworkProp>(out var prop) && prop.Committed.Value)
                    continue;
                var networkObject = generatedItems[i].GetComponent<NetworkObject>();
                if (networkObject != null && networkObject.IsSpawned)
                    networkObject.Despawn(true);
                else
                    Destroy(generatedItems[i]);
                generatedItems.RemoveAt(i);
            }
        }

        // Host: once all connected players confirm, freeze the projection and start the race.
        // Everyone draws the level from the same prop poses, the host's, so all players race on the same shapes.
        void Project()
        {
            if (!IsServer || Phase.Value != GamePhase.Building)
                return;

            var props = new List<Transform>();
            foreach (var prop in capture.PropsInBeam())
            {
                if (!prop.TryGetComponent<NetworkProp>(out var networkProp) || !networkProp.IsSpawned)
                    continue;
                if (networkProp.Committed.Value)
                {
                    props.Add(prop);
                    continue;
                }
                // Partially visible items are discarded, even if clipping could produce a collider.
                if (!capture.IsFullyInBeam(prop))
                    continue;
                var projected = capture.Capture(new[] { prop }, null, true);
                if (projected.Count == 0 || networkProp.OverlapsAnotherProp())
                    continue;
                var item = projected[0];
                var usable = item.Kind == ShapeKind.Coin
                    ? item.Center.x >= capture.LevelMin.x && item.Center.x <= capture.LevelMax.x &&
                      item.Center.y >= capture.LevelMin.y && item.Center.y <= capture.LevelMax.y
                    : item.Parts.Count > 0;
                if (usable)
                    props.Add(prop);
            }
            // All players have confirmed, so proceed even if every new item was discarded.
            // Refusing an empty projection here would leave everyone ready with no way to continue.
            foreach (var prop in props)
                prop.GetComponent<NetworkProp>().CommitPlacement();
            ClearGeneratedItems(preserveCommitted: true);

            var ids = new ulong[props.Count];
            var positions = new Vector3[props.Count];
            var rotations = new Quaternion[props.Count];
            for (var i = 0; i < props.Count; i++)
            {
                ids[i] = props[i].GetComponent<NetworkObject>().NetworkObjectId;
                props[i].GetPositionAndRotation(out positions[i], out rotations[i]);
            }
            BuildLevelRpc(ids, positions, rotations);
            buildAvailable.Value = false;
            Phase.Value = GamePhase.Racing;
            race.BeginRace();
        }

        [Rpc(SendTo.Everyone)]
        void BuildLevelRpc(ulong[] ids, Vector3[] positions, Quaternion[] rotations)
        {
            var props = new List<Transform>();
            var poses = new List<Pose>();
            for (var i = 0; i < ids.Length; i++)
                if (NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(ids[i], out var networkObject))
                {
                    props.Add(networkObject.transform);
                    poses.Add(new Pose(positions[i], rotations[i]));
                }
            platforms.BuildLevel(capture.Capture(props, poses, true));
        }

        // Host: called by the race when it ends.
        public void ShowResults(RaceManager.Result[] results)
        {
            ShowResultsRpc(results);
            Phase.Value = GamePhase.Results;
        }

        [Rpc(SendTo.Everyone)]
        void ShowResultsRpc(RaceManager.Result[] results)
        {
            scoreboard.Show(results.Select(result => new Scoreboard.Entry
            {
                playerName = result.Name.ToString(),
                points = result.Points,
                finishSeconds = result.Seconds
            }));
        }

        // Local presentation for each phase.
        void Apply(GamePhase phase)
        {
            pendingInteractions.Clear();
            confirmationPending = false;
            UpdateBuildHud();
            var building = phase == GamePhase.Building;
            var racing = phase == GamePhase.Racing;
            var results = phase == GamePhase.Results;

            playAgainAt = -1f;
            endRaceAt = -1f;
            lastPullAt = float.NegativeInfinity;
            UpdateRopeInteraction();
            if (building)
                platforms.ClearLevel();
            platforms.SetPreviewVisible(building);
            scoreboard.gameObject.SetActive(results);
            if (raceInstructions != null)
                raceInstructions.SetActive(racing);

            // Items are movable only during building, and the thumbstick drives the runner during the race.
            foreach (var prop in FindObjectsByType<NetworkProp>(FindObjectsSortMode.None))
                prop.SetGrabAllowed(building && !isLocallyPaused);
            foreach (var provider in FindObjectsByType<LocomotionProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                provider.enabled = !racing && !isLocallyPaused;

            if (racing)
                MoveToViewingSpot();
            if (!building)
                GameAudio.PlaySong(racing ? GameAudio.Song.Race : GameAudio.Song.None);
        }

        void MoveToViewingSpot()
        {
            var origin = FindFirstObjectByType<XROrigin>();
            var mine = FindObjectsByType<PlayerIdentity>(FindObjectsSortMode.None).FirstOrDefault(identity => identity.IsOwner && identity.GetComponent<NetworkAvatar>() != null);
            if (origin == null || viewingSpots.Length == 0)
                return;
            var spot = viewingSpots[(mine != null ? mine.Slot.Value : 0) % viewingSpots.Length];
            // Move only: snapping the player's heading to face the screen in one frame is jarring in a headset.
            origin.transform.position = spot.position;
        }
    }
}
