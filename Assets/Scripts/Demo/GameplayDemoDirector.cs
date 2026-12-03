#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Projector.Gameplay;
using Projector.Networking;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Item = global::ProjectorGame.Items.ItemMock;
using Game = Projector.Gameplay.ProjectorGame;

namespace Projector.Demo
{
    // Plays one scripted round of the game with four bot players and films it, for a gameplay demo video:
    //   Build   - each bot walks to the table, carries props into the projector beam and holds them there while the
    //             wall shows their drawings, until the course runs from START to FINISH.
    //   Race    - everyone confirms, the drawings lock in as platforms, and four bot runners race them.
    //   Results - the scoreboard is projected.
    // Editor only (it never ships): started by Projector > Record Gameplay Demo (Assets/Editor/GameplayDemo).
    // Runs on the editor's local host (OfflineHost). Time runs at a fixed 30 fps so the video plays at true speed
    // however slowly frames render; each frame is saved as a JPEG for ffmpeg.
    public class GameplayDemoDirector : MonoBehaviour
    {
        const int Fps = 30;
        const int Width = 1920;
        const int Height = 1080;
        static readonly string[] Names = { "Ava", "Ben", "Cleo", "Dev" };

        public string OutputFolder;
        public event Action Finished;

        // A prop to hang in the beam: its drawing should span level x from Left to Right with its top at Top
        // (or, for a coin, be centered on (Left, Top)).
        struct Placement
        {
            public string Prefab;
            public int Slot;
            public float Left, Right, Top;
            // Line up the drawing's bottom with Top instead of its top (a hazard sitting on a platform).
            public bool OnTop;
        }

        // START ends at x = -12.75 and FINISH begins at 12.75, both topped at y = 2; runners jump ~2.5 up.
        // A jump carries a runner about 5 units, a trampoline about 7, so landings are wide.
        static readonly Placement[] Course =
        {
            new Placement { Prefab = "Plank", Slot = 0, Left = -12.6f, Right = -6.8f, Top = 2.0f },
            new Placement { Prefab = "Trampoline", Slot = 1, Left = -4.6f, Right = -1.0f, Top = 2.3f },
            new Placement { Prefab = "Plank", Slot = 2, Left = 1.4f, Right = 8.4f, Top = 4.0f },
            new Placement { Prefab = "Stairs", Slot = 3, Left = 9.4f, Right = 12.6f, Top = 3.2f },
            new Placement { Prefab = "Spike Strip", Slot = 0, Left = -11.0f, Right = -10.4f, Top = 2.0f, OnTop = true },
            new Placement { Prefab = "Coin", Slot = 1, Left = 0.8f, Right = 0.8f, Top = 7.2f },
            new Placement { Prefab = "Block", Slot = 2, Left = -9.0f, Right = -8.0f, Top = 8.6f },
            new Placement { Prefab = "Coin", Slot = 3, Left = 5.2f, Right = 5.2f, Top = 4.6f },
        };

        ProjectionCapture capture;
        RaceManager race;
        Camera shotCamera;
        RenderTexture frame;
        Texture2D readback;
        int frameIndex;
        bool rolling;
        readonly List<Puppet> puppets = new List<Puppet>();
        readonly List<Camera> stageCameras = new List<Camera>();

        // Shot: where the camera is and what it looks at, eased from the previous one.
        Vector3 shotFrom, shotTo, shotLookFrom, shotLookTo;
        float shotFov = 55f, shotFovFrom = 55f, shotStart, shotSeconds = 1f;

        void Start()
        {
            Time.captureFramerate = Fps;
            Application.runInBackground = true;
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            while (Game.Current == null || !Game.Current.IsSpawned || RaceManager.Current == null
                   || Game.Current.Phase.Value != GamePhase.Building)
                yield return null;
            for (var i = 0; i < 10; i++)
                yield return null;

            var game = Game.Current;
            race = RaceManager.Current;
            capture = FindFirstObjectByType<ProjectionCapture>();
            KeepPlaying();
            HideTutorials();
            SetupCamera();

            // The round's random items make way for the course's props, laid out on the table as usual.
            foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
                if (item.TryGetComponent<NetworkObject>(out var spawned) && spawned.IsSpawned)
                    spawned.Despawn(true);
            yield return null;

            for (var slot = 0; slot < Names.Length; slot++)
                puppets.Add(new Puppet(slot, Names[slot], StandingSpot(slot)));

            var props = new List<(Placement placement, NetworkProp prop, Pose target)>();
            var perSlot = new int[Names.Length];
            foreach (var placement in Course)
            {
                var k = perSlot[placement.Slot]++;
                var onTable = new Vector3((placement.Slot - 1.5f) * 0.8f + (k == 0 ? -0.18f : 0.18f), 0.865f, 0.15f);
                var prop = SpawnProp(placement.Prefab, onTable);
                props.Add((placement, prop, Solve(prop.transform, placement)));
            }
            yield return null;

            // Build: a wide look at the room, then closer on the beam and the wall as the course fills in.
            var screenCenter = ScreenCenter();
            var lens = capture.transform.position;
            Cut(new Vector3(lens.x + 3.2f, 2.6f, -3.4f), Vector3.Lerp(lens, screenCenter, 0.35f) + Vector3.down * 0.6f, 62f);
            var order = new[] { 0, 1, 2, 3, 4, 5, 6, 7 };
            var carries = new List<Coroutine>();
            for (var i = 0; i < order.Length; i++)
            {
                var (placement, prop, target) = props[order[i]];
                var puppet = puppets[placement.Slot];
                while (puppet.Busy)
                    yield return null;
                carries.Add(StartCoroutine(Carry(puppet, prop, target)));
                yield return Seconds(0.9f);
                if (i == 3)
                    Move(new Vector3(lens.x + 1.6f, 2.2f, -1.6f), Vector3.Lerp(lens, screenCenter, 0.55f), 48f, 5f);
            }
            while (puppets.Any(p => p.Busy))
                yield return null;

            Move(new Vector3(lens.x + 2.4f, 2.4f, screenCenter.z - 1.2f), screenCenter + Vector3.down * 0.3f, 66f, 2.5f);
            yield return Seconds(2.2f);

            // Everyone presses Done building.
            foreach (var puppet in puppets)
            {
                puppet.Raise(true);
                yield return Seconds(0.25f);
            }
            race.TimeLimitSeconds = 30f;
            game.ConfirmBuilding();
            while (game.Phase.Value != GamePhase.Racing)
                yield return null;
            foreach (var puppet in puppets)
                puppet.Raise(false);

            // Race: bots join the host's runner; everyone watches from beside the projector.
            SpawnBotRunners();
            for (var slot = 0; slot < puppets.Count; slot++)
                puppets[slot].StandAt(ViewingSpot(slot), screenCenter);
            Cut(new Vector3(lens.x + 4.6f, 2.5f, screenCenter.z - 0.2f), screenCenter + Vector3.down * 0.1f, 58f);
            yield return Seconds(3.5f);

            // Then in close, following the leader across the wall.
            var follow = 0f;
            var settled = Time.time + 1.6f;
            while (game.Phase.Value == GamePhase.Racing)
            {
                var leader = FindObjectsByType<RunnerController>(FindObjectsSortMode.None)
                    .Select(r => race.ToLevel(r.transform.position)).Where(p => p.y > race.PitHeight)
                    .DefaultIfEmpty(new Vector2(race.StartX, 2f)).OrderByDescending(p => p.x).First();
                var wanted = Mathf.Clamp(leader.x + 3f, -6f, 6f);
                var first = follow == 0f;
                follow = first ? wanted : Mathf.Lerp(follow, wanted, 1f - Mathf.Exp(-1.5f * Time.deltaTime));
                var onWall = WallPoint(new Vector2(follow, 4.2f));
                if (first)
                    Move(onWall + new Vector3(6.2f, -0.9f, -1.2f), onWall, 52f, 1.5f);
                else if (Time.time >= settled)
                    Cut(onWall + new Vector3(6.2f, -0.9f, -1.2f), onWall, 52f);
                yield return null;
            }

            // Results on the wall.
            Move(new Vector3(lens.x + 3.6f, 2.4f, screenCenter.z), screenCenter, 52f, 2f);
            yield return Seconds(7f);
            Finished?.Invoke();
        }

        IEnumerator Seconds(float seconds)
        {
            var end = Time.time + seconds;
            while (Time.time < end)
                yield return null;
        }

        // ---------------------------------------------------------------- props

        NetworkProp SpawnProp(string prefabName, Vector3 position)
        {
            var prefab = Resources.Load<GameObject>("NetworkPrefabs/ItemMocks/" + prefabName);
            var instance = Instantiate(prefab, position, Quaternion.identity);
            instance.name = prefabName + " (Demo)";
            instance.GetComponent<NetworkObject>().Spawn(true);
            return instance.GetComponent<NetworkProp>();
        }

        // Finds the pose that draws the prop where the course wants it, by drawing it and correcting: its distance
        // from the lens sets its size on the wall, and sliding it across the beam moves its drawing.
        Pose Solve(Transform prop, Placement placement)
        {
            var home = new Pose(prop.position, prop.rotation);
            var coin = placement.Left == placement.Right;
            var best = Pose.identity;
            var bestError = float.MaxValue;
            foreach (var yaw in coin ? new[] { 0f } : new[] { 0f, 90f })
            {
                var rotation = Quaternion.Euler(0f, yaw, 0f);
                var level = new Vector2((placement.Left + placement.Right) / 2f, placement.Top);
                var fraction = coin ? 0.3f : 0.25f;
                var error = float.MaxValue;
                Vector3 position = default;
                for (var iteration = 0; iteration < 12; iteration++)
                {
                    position = Vector3.Lerp(capture.transform.position, WallPoint(level), fraction);
                    prop.SetPositionAndRotation(position, rotation);
                    var drawn = capture.Capture(new[] { prop }, null, false);
                    if (drawn.Count == 0)
                        break;
                    var item = drawn[0];
                    var width = item.Max.x - item.Min.x;
                    if (coin)
                    {
                        var miss = new Vector2(placement.Left, placement.Top) - item.Center;
                        level += miss;
                        error = miss.magnitude;
                        continue;
                    }
                    var wantWidth = placement.Right - placement.Left;
                    var target = new Vector2((placement.Left + placement.Right) / 2f, placement.Top);
                    var off = target - new Vector2(item.Center.x, placement.OnTop ? item.Min.y : item.Max.y);
                    level += off;
                    fraction = Mathf.Clamp(fraction * width / wantWidth, 0.06f, 0.9f);
                    error = off.magnitude + Mathf.Abs(width - wantWidth);
                }
                if (error < bestError)
                {
                    bestError = error;
                    best = new Pose(position, rotation);
                }
            }
            prop.SetPositionAndRotation(home.position, home.rotation);
            return best;
        }

        // Where a point of the level lands on the wall, in world space.
        Vector3 WallPoint(Vector2 level)
        {
            var u = (level.x - capture.LevelMin.x) / (capture.LevelMax.x - capture.LevelMin.x);
            var v = (level.y - capture.LevelMin.y) / (capture.LevelMax.y - capture.LevelMin.y);
            return new Vector3(capture.WallX, capture.Screen.yMin + v * capture.Screen.height, capture.Screen.xMin + u * capture.Screen.width);
        }

        Vector3 ScreenCenter() => new Vector3(capture.WallX, capture.Screen.center.y, capture.Screen.center.x);

        // A bot walks to the table, picks the prop up, carries it to its spot in the beam, holds it steady until it
        // locks (the prop warms to yellow on the way), and lets go.
        IEnumerator Carry(Puppet puppet, NetworkProp prop, Pose target)
        {
            puppet.Busy = true;
            var start = new Pose(prop.transform.position, prop.transform.rotation);
            yield return puppet.WalkTo(StandingSpot(puppet.Slot), start.position, this);
            yield return puppet.Reach(start.position, 0.5f);
            prop.HasBeenInteractedWith.Value = true;

            var reachFrom = target.position + (Flat(StandingSpot(puppet.Slot) - target.position).normalized * 0.55f);
            var walk = StartCoroutine(puppet.WalkTo(reachFrom, target.position, this, 1.1f));
            var seconds = 0f;
            var duration = 1.6f;
            while (seconds < duration)
            {
                seconds += Time.deltaTime;
                var t = Mathf.SmoothStep(0f, 1f, seconds / duration);
                var position = Vector3.Lerp(start.position, target.position, t) + Vector3.up * Mathf.Sin(t * Mathf.PI) * 0.25f;
                prop.transform.SetPositionAndRotation(position, Quaternion.Slerp(start.rotation, target.rotation, t));
                puppet.HoldAt(prop.transform.position);
                yield return null;
            }
            yield return walk;
            prop.transform.SetPositionAndRotation(target.position, target.rotation);
            puppet.HoldAt(target.position);
            yield return Seconds(1.2f);
            prop.Locked.Value = true;
            yield return puppet.Reach(puppet.RestHand, 0.4f);
            puppet.Busy = false;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        Vector3 StandingSpot(int slot)
        {
            var point = PlayerSpawner.Current != null ? PlayerSpawner.Current.SpawnPoint(slot).position : new Vector3((slot - 1.5f) * 0.8f, 0f, -0.4f);
            return new Vector3(point.x, 0f, point.z);
        }

        Vector3 ViewingSpot(int slot)
        {
            var lens = capture.transform.position;
            return new Vector3(lens.x + 1.4f + (slot % 2) * 0.5f, 0f, ScreenCenter().z - 1.5f + slot * 0.8f);
        }

        // ---------------------------------------------------------------- race

        void SpawnBotRunners()
        {
            var prefab = Resources.Load<NetworkObject>("NetworkPrefabs/Runner");
            var hostRunner = FindObjectsByType<RunnerController>(FindObjectsSortMode.None).FirstOrDefault();
            if (hostRunner != null)
                MakeBot(hostRunner, 0);
            for (var slot = 1; slot < Names.Length; slot++)
            {
                var runner = Instantiate(prefab, race.StartPoint(slot), Quaternion.identity);
                runner.GetComponent<PlayerIdentity>().Slot.Value = slot;
                runner.Spawn(true);
                MakeBot(runner.GetComponent<RunnerController>(), slot);
            }
        }

        void MakeBot(RunnerController runner, int slot)
        {
            runner.GetComponent<PlayerIdentity>().DisplayName.Value = Names[slot];
            var brain = new RunnerBot(slot, race);
            runner.BotInput = brain.Think;
        }

        // ---------------------------------------------------------------- staying unpaused

        void KeepPlaying()
        {
            // The editor has no headset to put on; never let the game pause for one.
            Game.Current.SetLocalHeadsetAvailable(true);
        }

        void HideTutorials()
        {
            foreach (var tutorial in FindObjectsByType<ControlsTutorial>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                tutorial.gameObject.SetActive(false);
        }

        void Update()
        {
            if (Game.Current != null && Game.Current.IsSpawned && Game.Current.IsLocallyPaused)
                KeepPlaying();
            foreach (var puppet in puppets)
                puppet.Update(Time.deltaTime);
        }

        // ---------------------------------------------------------------- camera

        void SetupCamera()
        {
            var main = Camera.main;
            shotCamera = new GameObject("Demo Camera").AddComponent<Camera>();
            if (main != null)
            {
                shotCamera.cullingMask = main.cullingMask;
                shotCamera.clearFlags = main.clearFlags;
                shotCamera.backgroundColor = main.backgroundColor;
            }
            shotCamera.nearClipPlane = 0.05f;
            shotCamera.farClipPlane = 100f;
            var data = shotCamera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

            frame = new RenderTexture(new RenderTextureDescriptor(Width, Height, RenderTextureFormat.ARGB32, 24) { sRGB = true, msaaSamples = 4 });
            frame.Create();
            shotCamera.targetTexture = frame;
            shotCamera.enabled = false;
            readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (camera != shotCamera && camera.targetTexture != null)
                    stageCameras.Add(camera);
        }

        void Cut(Vector3 position, Vector3 lookAt, float fov)
        {
            rolling = true;
            shotFrom = shotTo = position;
            shotLookFrom = shotLookTo = lookAt;
            shotFovFrom = shotFov = fov;
            shotStart = Time.time;
            shotSeconds = 0.01f;
        }

        void Move(Vector3 position, Vector3 lookAt, float fov, float seconds)
        {
            var t = ShotT();
            shotFrom = Vector3.Lerp(shotFrom, shotTo, t);
            shotLookFrom = Vector3.Lerp(shotLookFrom, shotLookTo, t);
            shotFovFrom = Mathf.Lerp(shotFovFrom, shotFov, t);
            shotTo = position;
            shotLookTo = lookAt;
            shotFov = fov;
            shotStart = Time.time;
            shotSeconds = seconds;
        }

        float ShotT() => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((Time.time - shotStart) / shotSeconds));

        void LateUpdate()
        {
            if (shotCamera == null || !rolling)
                return;

            var t = ShotT();
            var position = Vector3.Lerp(shotFrom, shotTo, t);
            // A slight handheld drift so the shot feels alive.
            position += new Vector3(Mathf.Sin(Time.time * 0.7f), Mathf.Sin(Time.time * 0.53f), Mathf.Cos(Time.time * 0.61f)) * 0.03f;
            shotCamera.transform.position = position;
            shotCamera.transform.rotation = Quaternion.LookRotation(Vector3.Lerp(shotLookFrom, shotLookTo, t) - position);
            shotCamera.fieldOfView = Mathf.Lerp(shotFovFrom, shotFov, t);

            foreach (var camera in stageCameras)
                if (camera != null && camera.isActiveAndEnabled)
                    camera.Render();
            shotCamera.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = frame;
            readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            readback.Apply(false);
            RenderTexture.active = previous;
            File.WriteAllBytes(Path.Combine(OutputFolder, $"frame_{frameIndex++:00000}.jpg"), readback.EncodeToJPG(92));
        }

        void OnDestroy()
        {
            Time.captureFramerate = 0;
            if (frame != null)
                frame.Release();
        }

        // ---------------------------------------------------------------- bot avatars

        // A player's avatar without a headset behind it: the same model, posed by the demo.
        class Puppet
        {
            static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

            public readonly int Slot;
            public bool Busy;
            readonly Transform head, body, leftHand, rightHand, label;
            Vector3 standing;
            Vector3 lookAt;
            Vector3 handTarget;
            Vector3 hand;
            bool raised;
            float bob;

            public Vector3 RestHand => standing + Vector3.up * 0.95f + Forward * 0.25f + Right * 0.2f;
            Vector3 Forward => Flat(lookAt - standing).sqrMagnitude > 0.001f ? Flat(lookAt - standing).normalized : Vector3.forward;
            Vector3 Right => Vector3.Cross(Vector3.up, Forward);

            public Puppet(int slot, string name, Vector3 spot)
            {
                Slot = slot;
                var prefab = Resources.Load<GameObject>("NetworkPrefabs/Player Avatar");
                var root = Instantiate(prefab);
                root.SetActive(false);
                root.name = "Demo Player " + name;

                var identity = root.GetComponent<PlayerIdentity>();
                var tinted = (Renderer[])typeof(PlayerIdentity).GetField("tinted", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(identity);
                var nameText = (Text)typeof(PlayerIdentity).GetField("nameLabel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(identity);
                foreach (var behaviour in root.GetComponentsInChildren<NetworkBehaviour>(true))
                    DestroyImmediate(behaviour);
                foreach (var networkObject in root.GetComponentsInChildren<NetworkObject>(true))
                    DestroyImmediate(networkObject);

                var block = new MaterialPropertyBlock();
                block.SetColor(BaseColorId, PlayerColors.Get(slot));
                foreach (var target in tinted)
                    if (target != null)
                        target.SetPropertyBlock(block);
                if (nameText != null)
                {
                    nameText.text = name;
                    nameText.color = PlayerColors.Get(slot);
                }

                head = Find(root.transform, "Head");
                body = Find(root.transform, "Body");
                leftHand = Find(root.transform, "Left Hand");
                rightHand = Find(root.transform, "Right Hand");
                label = Find(root.transform, "Name Label");
                root.SetActive(true);

                standing = spot;
                lookAt = new Vector3(spot.x, 1.2f, spot.z + 1f);
                hand = handTarget = RestHand;
                bob = slot * 1.7f;
            }

            static Transform Find(Transform root, string name)
                => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

            public void StandAt(Vector3 spot, Vector3 look)
            {
                standing = spot;
                lookAt = look;
                hand = handTarget = RestHand;
            }

            public void Raise(bool up) => raised = up;

            public void HoldAt(Vector3 point)
            {
                handTarget = point + Flat(standing - point).normalized * 0.06f;
                hand = handTarget;
                lookAt = point;
            }

            public IEnumerator Reach(Vector3 point, float seconds)
            {
                var from = hand;
                lookAt = point;
                for (var t = 0f; t < seconds; t += Time.deltaTime)
                {
                    hand = handTarget = Vector3.Lerp(from, point, Mathf.SmoothStep(0f, 1f, t / seconds));
                    yield return null;
                }
                hand = handTarget = point;
            }

            public IEnumerator WalkTo(Vector3 spot, Vector3 look, MonoBehaviour host, float speed = 1.3f)
            {
                spot.y = 0f;
                lookAt = look;
                while (Vector3.Distance(standing, spot) > 0.02f)
                {
                    standing = Vector3.MoveTowards(standing, spot, speed * Time.deltaTime);
                    yield return null;
                }
            }

            public void Update(float deltaTime)
            {
                if (head == null)
                    return;
                bob += deltaTime;
                var eyes = standing + Vector3.up * (1.62f + Mathf.Sin(bob * 1.3f) * 0.01f);
                var look = lookAt - eyes;
                head.SetPositionAndRotation(eyes, Quaternion.LookRotation(look.sqrMagnitude > 0.001f ? look : Forward));

                var yaw = Quaternion.LookRotation(Forward);
                if (body != null)
                    body.SetPositionAndRotation(eyes + Vector3.down * 0.2f + yaw * Vector3.back * 0.07f, yaw);

                var restLeft = standing + Vector3.up * 0.95f + Forward * 0.25f - Right * 0.2f;
                var leftTarget = raised ? eyes + Forward * 0.45f - Right * 0.15f + Vector3.down * 0.15f : restLeft;
                if (leftHand != null)
                    leftHand.SetPositionAndRotation(Vector3.Lerp(leftHand.position, leftTarget, 1f - Mathf.Exp(-12f * deltaTime)), yaw);
                if (rightHand != null)
                {
                    var target = raised ? eyes + Forward * 0.5f + Right * 0.15f : (Busy ? hand : RestHand);
                    rightHand.SetPositionAndRotation(Busy ? target : Vector3.Lerp(rightHand.position, target, 1f - Mathf.Exp(-12f * deltaTime)), yaw);
                }
                if (label != null)
                {
                    label.position = eyes + Vector3.up * 0.28f;
                    var viewer = FindViewer();
                    if (viewer != null)
                        label.rotation = Quaternion.LookRotation(label.position - viewer.position);
                }
            }

            static Transform viewer;
            static Transform FindViewer()
            {
                if (viewer == null)
                {
                    var camera = GameObject.Find("Demo Camera");
                    viewer = camera != null ? camera.transform : null;
                }
                return viewer;
            }
        }

        // ---------------------------------------------------------------- bot runners

        // Runs right and jumps at gaps, walls and hazards, with its own pace and reaction time so the race spreads out.
        class RunnerBot
        {
            readonly RaceManager race;
            readonly float pace;
            readonly float reaction;
            readonly float lookAhead;
            float lastX;
            float stuckSeconds;
            float backOffUntil;
            Collider takeoff;

            public RunnerBot(int slot, RaceManager race)
            {
                this.race = race;
                pace = new[] { 0.97f, 0.9f, 1f, 0.84f }[slot % 4];
                reaction = new[] { 0.35f, 0.15f, 0.6f, 0.25f }[slot % 4];
                lookAhead = new[] { 0.3f, 0.2f, 0.4f, 0.25f }[slot % 4];
            }

            public (float run, bool jump) Think(RunnerController runner)
            {
                if (!race.IsRunning || runner.IsFinished)
                    return (0f, false);

                var elapsed = race.TimeLimitSeconds - race.SecondsLeft;
                if (elapsed < reaction)
                    return (0f, false);

                var capsule = runner.GetComponent<CapsuleCollider>();
                var height = capsule.height * runner.transform.lossyScale.y;
                var radius = capsule.radius * runner.transform.lossyScale.x;
                var feet = runner.transform.position + Vector3.down * (height / 2f - 0.02f);
                var mask = Physics.DefaultRaycastLayers & ~(1 << LayerMask.NameToLayer("Runner"));

                // Pinned against a ledge: back off a step and try again, as a player would.
                var x = runner.transform.position.x;
                stuckSeconds = Mathf.Abs(x - lastX) < 0.002f ? stuckSeconds + Time.fixedDeltaTime : 0f;
                lastX = x;
                if (stuckSeconds > 0.4f)
                {
                    backOffUntil = elapsed + 0.3f;
                    stuckSeconds = 0f;
                }
                if (elapsed < backOffUntil)
                    return (-0.7f, false);

                if (!runner.IsGroundedNow)
                {
                    // In the air: steer for something safe to land on, braking when the ground runs out ahead.
                    bool SafeBelow(float dx) => SafeGround(dx, out _);
                    bool SafeGround(float dx, out Collider ground)
                    {
                        ground = null;
                        if (!Physics.Raycast(runner.transform.position + Vector3.right * dx, Vector3.down, out var hit, 8f, mask, QueryTriggerInteraction.Ignore))
                            return false;
                        ground = hit.collider;
                        return hit.collider.GetComponentInParent<Hazard>() == null && race.ToLevel(hit.point).y > race.PitHeight + 0.3f;
                    }
                    var falling = runner.GetComponent<Rigidbody>().linearVelocity.y < 0f;
                    // Still over where it jumped from: keep going, that's what the jump was for.
                    if (SafeGround(0f, out var under) && under == takeoff)
                        return (1f, false);
                    var below = SafeBelow(0f);
                    var ahead = SafeBelow(0.9f);
                    if (below && !ahead && falling)
                        return (0.05f, false);
                    if (!below && ahead)
                        return (1f, false);
                    // Nothing underneath yet: commit to the jump.
                    return (1f, false);
                }

                takeoff = Physics.Raycast(runner.transform.position, Vector3.down, out var standing, height, mask, QueryTriggerInteraction.Ignore) ? standing.collider : null;

                // Ground runs out just ahead.
                var probe = feet + Vector3.right * (radius + lookAhead * height) + Vector3.up * 0.2f * height;
                var gap = !Physics.Raycast(probe, Vector3.down, 0.9f * height, mask, QueryTriggerInteraction.Ignore)
                    // ...unless it only steps down to more ground: walk off instead of leaping past it.
                    && (!Physics.Raycast(probe + Vector3.right * 0.6f * height, Vector3.down, out var drop, 4f * height, mask, QueryTriggerInteraction.Ignore)
                        || drop.collider.GetComponentInParent<Hazard>() != null);
                // Something to climb.
                var wall = Physics.Raycast(feet + Vector3.up * 0.25f * height, Vector3.right, radius + 0.6f * height, mask, QueryTriggerInteraction.Ignore);
                // Something sharp coming up: jump early enough to clear it.
                var danger = Physics.SphereCastAll(runner.transform.position, radius * 0.8f, Vector3.right, radius + 2.6f * height, mask, QueryTriggerInteraction.Ignore)
                    .Any(hit => hit.collider.GetComponentInParent<Hazard>() != null);
                return (pace, gap || wall || danger);
            }
        }
    }
}
#endif
