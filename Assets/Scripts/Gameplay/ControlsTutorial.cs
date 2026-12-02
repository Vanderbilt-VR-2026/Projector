using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Projector.Gameplay
{
    // First-spawn controller tutorial: white text floating beside each controller (left of the left one,
    // right of the right one), no background. Each line explains one control and the matching part of the
    // controller model pulses. Using the control fades that line out and stops the pulse.
    // Steps stay done for the rest of the app session, so coming back to the room doesn't repeat them.
    // Each step belongs to a game phase and shows only in that phase while not paused. The lobby (no game yet)
    // counts as building. Building steps teach moving, turning and grabbing; the race step, shown from the
    // countdown on, teaches that the left stick now drives the runner and A jumps (locomotion is off during the race).
    // The lobby also teaches the trigger, which presses the menu buttons there.
    // A highlighted part glows twice over: it turns emissive yellow, and a soft halo blooms around it (a UI image
    // behind the part, so no post-processing bloom is needed on Quest).
    public class ControlsTutorial : MonoBehaviour
    {
        enum Side { Left, Right }

        class Step
        {
            public string Text;
            public Side Side;
            public string[] PartNames;          // controller model parts to pulse, on this step's side
            public System.Func<bool> Done;
            public GamePhase Phase = GamePhase.Building;
            public bool LobbyOnly;
            public Text Label;
            public readonly List<Renderer> Parts = new List<Renderer>();
            public readonly List<Material> Originals = new List<Material>();
            public readonly List<Image> Halos = new List<Image>();
            public bool Glowing;
            public float FadeStart = -1f;
            public bool Finished;
        }

        const float FadeSeconds = 0.6f;
        const float SideOffset = 0.07f;     // metres beside the controller, in view space
        const float LineSpacing = 0.028f;
        const float CanvasScale = 0.0005f;  // 1 canvas px = 0.5 mm
        static readonly Color HighlightColor = new Color(1f, 0.8f, 0.2f);
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        // One shared emissive copy of the controller's own material, swapped onto highlighted parts so they glow
        // even in the dim room. The pulse animates this one material, so it costs nothing per part.
        static Material glowMaterial;
        static Sprite haloSprite;
        const float HaloScale = 0.001f;     // 1 halo canvas px = 1 mm

        [Tooltip("Font for the labels; ProjectorGame passes the room's instruction font. Built-in font if unset.")]
        public Font font;

        // Per app session: a finished step never comes back.
        static readonly HashSet<string> completed = new HashSet<string>();

        readonly List<Step> steps = new List<Step>();
        InputAction leftStick, rightStick, grip, trigger, jump;
        Transform leftController, rightController;
        Camera head;
        Transform canvasRoot;
        float nextSearch;

        void Awake()
        {
            leftStick = new InputAction("Tutorial Move", InputActionType.Value, "<XRController>{LeftHand}/{Primary2DAxis}");
            rightStick = new InputAction("Tutorial Turn", InputActionType.Value, "<XRController>{RightHand}/{Primary2DAxis}");
            grip = new InputAction("Tutorial Grab", InputActionType.Value);
            grip.AddBinding("<XRController>{LeftHand}/{Grip}");
            grip.AddBinding("<XRController>{RightHand}/{Grip}");
            trigger = new InputAction("Tutorial Press", InputActionType.Value);
            trigger.AddBinding("<XRController>{LeftHand}/{Trigger}");
            trigger.AddBinding("<XRController>{RightHand}/{Trigger}");
            jump = new InputAction("Tutorial Jump", InputActionType.Button, "<XRController>{RightHand}/{PrimaryButton}");
            leftStick.Enable();
            jump.Enable();
            rightStick.Enable();
            grip.Enable();
            trigger.Enable();

            steps.Add(new Step
            {
                Text = "Left thumbstick: move", Side = Side.Left, PartNames = new[] { "ThumbStick" },
                Done = () => leftStick.ReadValue<Vector2>().magnitude > 0.5f
            });
            steps.Add(new Step
            {
                Text = "Right thumbstick: turn", Side = Side.Right, PartNames = new[] { "ThumbStick" },
                Done = () => Mathf.Abs(rightStick.ReadValue<Vector2>().x) > 0.5f
            });
            steps.Add(new Step
            {
                Text = "Squeeze grip: pick up", Side = Side.Right, PartNames = new[] { "Bumper" },
                Done = () => grip.ReadValue<float>() > 0.5f
            });
            steps.Add(new Step
            {
                Text = "Pull trigger: press button", Side = Side.Right, PartNames = new[] { "Trigger" },
                LobbyOnly = true,
                Done = () => trigger.ReadValue<float>() > 0.5f
            });
            // Phase turns Racing when the countdown starts, so pushes during the countdown count.
            steps.Add(new Step
            {
                Text = "Toggle (L) to move", Side = Side.Left, PartNames = new[] { "ThumbStick" },
                Phase = GamePhase.Racing,
                Done = () => leftStick.ReadValue<Vector2>().magnitude > 0.5f
            });
            steps.Add(new Step
            {
                Text = "A to jump", Side = Side.Right, PartNames = new[] { "Button_A" },
                Phase = GamePhase.Racing,
                Done = () => jump.IsPressed()
            });
            steps.RemoveAll(step => completed.Contains(step.Text));
            if (steps.Count == 0)
                Destroy(this);
        }

        // In Start, not Awake, so the creator can set the font first.
        void Start()
        {
            canvasRoot = new GameObject("Controls Tutorial").transform;
            foreach (var step in steps)
                step.Label = CreateLabel(step);
        }

        void OnDestroy()
        {
            leftStick?.Dispose();
            rightStick?.Dispose();
            grip?.Dispose();
            trigger?.Dispose();
            jump?.Dispose();
            foreach (var step in steps)
                ClearHighlight(step);
            if (canvasRoot != null)
                Destroy(canvasRoot.gameObject);
        }

        Text CreateLabel(Step step)
        {
            var canvasObject = new GameObject(step.Text);
            canvasObject.transform.SetParent(canvasRoot, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rect = canvasObject.GetComponent<RectTransform>();
            rect.sizeDelta = new Vector2(520f, 60f);
            // The text grows away from the controller: right-anchored on the left side, left-anchored on the right.
            rect.pivot = new Vector2(step.Side == Side.Left ? 1f : 0f, 0.5f);
            canvasObject.transform.localScale = Vector3.one * CanvasScale;

            var label = new GameObject("Text").AddComponent<Text>();
            label.transform.SetParent(canvasObject.transform, false);
            label.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.fontSize = 44;
            label.fontStyle = FontStyle.Bold;
            label.color = Color.white;
            label.alignment = step.Side == Side.Left ? TextAnchor.MiddleRight : TextAnchor.MiddleLeft;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            label.text = step.Text;
            var labelRect = label.rectTransform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;
            // A thin dark edge keeps white text readable against the bright screen; it isn't a background.
            var outline = label.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.7f);
            outline.effectDistance = new Vector2(2f, -2f);
            return label;
        }

        static bool Visible(Step step)
        {
            var game = ProjectorGame.Current;
            if (step.LobbyOnly)
                return game == null;
            if (game == null)
                return step.Phase == GamePhase.Building;
            return game.Phase.Value == step.Phase && !game.IsLocallyPaused;
        }

        // The lobby has no game, so steps for other phases can never show there; they wait for the room's tutorial.
        static bool CanShowHere(Step step) => step.LobbyOnly
            ? ProjectorGame.Current == null
            : ProjectorGame.Current != null || step.Phase == GamePhase.Building;

        void LateUpdate()
        {
            FindRig();
            var rigFound = head != null && leftController != null && rightController != null;
            canvasRoot.gameObject.SetActive(rigFound);

            var pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 6f);
            if (glowMaterial != null)
                glowMaterial.SetColor(EmissionColorId, HighlightColor * Mathf.Lerp(0.6f, 1.5f, pulse));
            int leftLine = 0, rightLine = 0;
            // Two steps can share a part (the left stick in building and racing), so every glow is cleared before
            // any is applied; otherwise a step could take another step's glow as the part's original material.
            highlightQueue.Clear();
            foreach (var step in steps)
            {
                if (step.Finished)
                    continue;

                var visible = rigFound && Visible(step);
                if (visible && step.FadeStart < 0f && step.Done())
                {
                    step.FadeStart = Time.time;
                    completed.Add(step.Text);
                    ClearHighlight(step);
                }

                var alpha = 1f;
                if (step.FadeStart >= 0f)
                {
                    alpha = 1f - (Time.time - step.FadeStart) / FadeSeconds;
                    if (alpha <= 0f)
                    {
                        step.Finished = true;
                        step.Label.transform.parent.gameObject.SetActive(false);
                        continue;
                    }
                }
                step.Label.color = new Color(1f, 1f, 1f, alpha);

                step.Label.transform.parent.gameObject.SetActive(visible);
                if (!visible)
                {
                    ClearHighlight(step);
                    continue;
                }

                var controller = step.Side == Side.Left ? leftController : rightController;
                var line = step.Side == Side.Left ? leftLine++ : rightLine++;
                Place(step.Label.transform.parent, controller, step.Side, line);
                if (step.FadeStart < 0f)
                    highlightQueue.Add(step);
            }
            foreach (var step in highlightQueue)
            {
                Highlight(step, step.Side == Side.Left ? leftController : rightController);
                PlaceHalos(step, pulse);
            }

            if (steps.TrueForAll(step => step.Finished || !CanShowHere(step)))
                Destroy(this);
        }

        readonly List<Step> highlightQueue = new List<Step>();

        // Beside the controller as the player sees it, facing the head, lines stacked downward.
        void Place(Transform label, Transform controller, Side side, int line)
        {
            var camera = head.transform;
            var sideways = (side == Side.Left ? -1f : 1f) * SideOffset;
            label.position = controller.position + camera.right * sideways - camera.up * (line * LineSpacing);
            label.rotation = Quaternion.LookRotation(label.position - camera.position, camera.up);
        }

        void Highlight(Step step, Transform controller)
        {
            if (step.Glowing)
                return;
            if (step.Parts.Count == 0)
                foreach (var part in controller.GetComponentsInChildren<Transform>(true))
                    if (System.Array.IndexOf(step.PartNames, part.name) >= 0
                        && part.TryGetComponent<Renderer>(out var partRenderer))
                    {
                        step.Parts.Add(partRenderer);
                        step.Originals.Add(partRenderer.sharedMaterial);
                    }
            if (step.Parts.Count == 0)
                return;

            var glow = GlowMaterial(step.Originals[0]);
            foreach (var partRenderer in step.Parts)
                if (partRenderer != null)
                    partRenderer.sharedMaterial = glow;
            if (step.Halos.Count == 0)
                foreach (var partRenderer in step.Parts)
                    step.Halos.Add(CreateHalo(partRenderer.name));
            foreach (var halo in step.Halos)
                halo.transform.parent.gameObject.SetActive(true);
            step.Glowing = true;
        }

        // Labels and halos are reached through their parent canvas object, never Graphic.canvas: that returns null
        // while the canvas object is inactive, which is exactly when a hidden step needs to show it again.
        Image CreateHalo(string partName)
        {
            var canvasObject = new GameObject(partName + " Halo");
            canvasObject.transform.SetParent(canvasRoot, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvasObject.GetComponent<RectTransform>().sizeDelta = new Vector2(100f, 100f);
            canvasObject.transform.localScale = Vector3.one * HaloScale;
            var image = new GameObject("Glow").AddComponent<Image>();
            image.transform.SetParent(canvasObject.transform, false);
            image.sprite = HaloSprite();
            image.raycastTarget = false;
            var rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            canvasObject.SetActive(false);
            return image;
        }

        // Each halo sits just behind its part as seen from the head, so the part draws over its centre and the
        // light spills out around it. It breathes with the same pulse as the emissive part.
        void PlaceHalos(Step step, float pulse)
        {
            var camera = head.transform;
            for (var i = 0; i < step.Halos.Count && i < step.Parts.Count; i++)
            {
                var part = step.Parts[i];
                var halo = step.Halos[i];
                if (part == null || halo == null)
                    continue;
                var bounds = part.bounds;
                var toPart = (bounds.center - camera.position).normalized;
                var haloTransform = halo.transform.parent;
                haloTransform.position = bounds.center + toPart * bounds.extents.magnitude;
                haloTransform.rotation = Quaternion.LookRotation(toPart, camera.up);
                // About twice the part's size (never under 4 cm), so neighbouring parts keep separate halos.
                var size = Mathf.Max(0.04f, bounds.extents.magnitude * 4.5f) * Mathf.Lerp(0.85f, 1.15f, pulse);
                haloTransform.localScale = Vector3.one * (size / 100f);
                var color = HighlightColor;
                color.a = Mathf.Lerp(0.45f, 0.85f, pulse);
                halo.color = color;
            }
        }

        // A soft white radial falloff, made once; the halo image tints it.
        static Sprite HaloSprite()
        {
            if (haloSprite != null)
                return haloSprite;
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var dx = (x + 0.5f) / size * 2f - 1f;
                    var dy = (y + 0.5f) / size * 2f - 1f;
                    var falloff = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(falloff * falloff * 255f));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            haloSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            haloSprite.name = "Controls Tutorial Halo";
            return haloSprite;
        }

        static void ClearHighlight(Step step)
        {
            if (!step.Glowing)
                return;
            for (var i = 0; i < step.Parts.Count; i++)
                if (step.Parts[i] != null)
                    step.Parts[i].sharedMaterial = step.Originals[i];
            foreach (var halo in step.Halos)
                if (halo != null)
                    halo.transform.parent.gameObject.SetActive(false);
            step.Glowing = false;
        }

        static Material GlowMaterial(Material template)
        {
            if (glowMaterial != null)
                return glowMaterial;
            glowMaterial = template != null ? new Material(template) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            glowMaterial.name = "Controls Tutorial Glow";
            glowMaterial.SetColor(BaseColorId, HighlightColor);
            glowMaterial.EnableKeyword("_EMISSION");
            glowMaterial.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            glowMaterial.SetColor(EmissionColorId, HighlightColor);
            return glowMaterial;
        }

        // The rig belongs to the scene; look it up lazily (and again if it was replaced) a few times a second.
        void FindRig()
        {
            if ((head != null && leftController != null && rightController != null) || Time.time < nextSearch)
                return;
            nextSearch = Time.time + 0.5f;

            var origin = FindFirstObjectByType<XROrigin>();
            if (origin == null)
                return;
            head = origin.Camera;
            foreach (var child in origin.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == "Left Controller")
                    leftController = child;
                else if (child.name == "Right Controller")
                    rightController = child;
            }
        }
    }
}
