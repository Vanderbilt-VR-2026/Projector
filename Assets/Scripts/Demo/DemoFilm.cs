#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Projector.Demo
{
    // The camera crew for the recorded videos (editor only): a free camera that cuts or eases between shots, renders
    // every frame at a fixed 30 fps (game time steps 1/30 s per frame however slowly frames render) and saves each
    // one as a JPEG for ffmpeg. Fade darkens the picture toward black.
    public class DemoFilm : MonoBehaviour
    {
        public const int Fps = 30;
        const int Width = 1920;
        const int Height = 1080;

        public string OutputFolder;
        [Range(0f, 1f)] public float Fade;
        // How far the camera drifts, as if handheld.
        public float Drift = 0.03f;

        public Camera Camera { get; private set; }
        public int FramesSaved => frameIndex;
        // Called each frame once the camera is placed, before it renders (for things that follow the camera).
        public event System.Action BeforeRender;

        // Split screen: while any panels exist, each panel's camera draws into its own part of the frame (in place of
        // the main camera), over Gutter. Dim darkens a panel; Highlight draws a border around it.
        public class Panel
        {
            public Camera Camera;
            public Rect Viewport; // 0..1, origin bottom-left
            [Range(0f, 1f)] public float Dim;
            public Color Highlight; // alpha 0 = no border
        }
        public readonly List<Panel> Panels = new List<Panel>();
        public Color Gutter = new Color(0.04f, 0.04f, 0.06f);
        const int Border = 8;

        Text caption;

        // A line of text across the bottom of the picture, in the game's instruction font (null or "" hides it).
        public void Caption(string text)
        {
            if (caption == null)
            {
                var canvas = new GameObject("Demo Captions").AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = Camera;
                canvas.planeDistance = Camera.nearClipPlane + 0.02f;
                var scaler = canvas.gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(Width, Height);
                caption = new GameObject("Caption").AddComponent<Text>();
                caption.transform.SetParent(canvas.transform, false);
                caption.font = UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Art/Fonts/JosefinSans-Regular.ttf");
                caption.fontSize = 72;
                caption.alignment = TextAnchor.MiddleCenter;
                caption.color = Color.white;
                var outline = caption.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.9f);
                outline.effectDistance = new Vector2(3f, -3f);
                var rect = caption.rectTransform;
                rect.anchorMin = new Vector2(0f, 0f);
                rect.anchorMax = new Vector2(1f, 0f);
                rect.pivot = new Vector2(0.5f, 0f);
                rect.sizeDelta = new Vector2(0f, 140f);
                rect.anchoredPosition = new Vector2(0f, 70f);
            }
            caption.text = text ?? "";
            caption.enabled = !string.IsNullOrEmpty(text);
        }

        RenderTexture frame;
        Texture2D readback;
        int frameIndex;
        bool rolling;
        readonly List<Camera> offscreenCameras = new List<Camera>();

        Vector3 shotFrom, shotTo, shotLookFrom, shotLookTo;
        float shotFov = 55f, shotFovFrom = 55f, shotStart, shotSeconds = 1f;

        void Awake()
        {
            Time.captureFramerate = Fps;
            Application.runInBackground = true;
        }

        // Copies the look of the scene's main camera; cameras that draw into textures (the projection stage) are
        // rendered before each frame so what they draw is current.
        public void Setup(Color? background = null)
        {
            var main = Camera.main;
            Camera = new GameObject("Demo Camera").AddComponent<Camera>();
            if (main != null)
            {
                Camera.cullingMask = main.cullingMask;
                Camera.clearFlags = main.clearFlags;
                Camera.backgroundColor = main.backgroundColor;
            }
            if (background.HasValue)
            {
                Camera.clearFlags = CameraClearFlags.SolidColor;
                Camera.backgroundColor = background.Value;
            }
            Camera.nearClipPlane = 0.05f;
            Camera.farClipPlane = 100f;
            var data = Camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;

            frame = new RenderTexture(new RenderTextureDescriptor(Width, Height, RenderTextureFormat.ARGB32, 24) { sRGB = true, msaaSamples = 4 });
            frame.Create();
            Camera.targetTexture = frame;
            Camera.enabled = false;
            readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            foreach (var camera in FindObjectsByType<Camera>(FindObjectsSortMode.None))
                if (camera != Camera && camera.targetTexture != null)
                    offscreenCameras.Add(camera);
        }

        // A camera for one part of a split-screen frame. Recording starts with the first panel.
        public Panel AddPanel(Rect viewport, Vector3 position, Vector3 lookAt, float fov)
        {
            var camera = Instantiate(Camera.gameObject).GetComponent<Camera>();
            camera.name = "Demo Panel Camera";
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(lookAt - position));
            camera.fieldOfView = fov;
            camera.rect = viewport;
            camera.enabled = false;
            var panel = new Panel { Camera = camera, Viewport = viewport };
            Panels.Add(panel);
            rolling = true;
            return panel;
        }

        // Jump straight to a shot. The first cut starts the recording.
        public void Cut(Vector3 position, Vector3 lookAt, float fov)
        {
            rolling = true;
            shotFrom = shotTo = position;
            shotLookFrom = shotLookTo = lookAt;
            shotFovFrom = shotFov = fov;
            shotStart = Time.time;
            shotSeconds = 0.01f;
        }

        // Ease from wherever the camera is now to a new shot.
        public void Move(Vector3 position, Vector3 lookAt, float fov, float seconds)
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
            if (Camera == null || !rolling)
                return;

            foreach (var camera in offscreenCameras)
                if (camera != null && camera.isActiveAndEnabled)
                    camera.Render();

            if (Panels.Count > 0)
            {
                var active = RenderTexture.active;
                RenderTexture.active = frame;
                GL.Clear(true, true, Gutter);
                RenderTexture.active = active;
                foreach (var panel in Panels)
                {
                    panel.Camera.rect = panel.Viewport;
                    panel.Camera.Render();
                }
                Save();
                return;
            }

            var t = ShotT();
            var position = Vector3.Lerp(shotFrom, shotTo, t);
            position += new Vector3(Mathf.Sin(Time.time * 0.7f), Mathf.Sin(Time.time * 0.53f), Mathf.Cos(Time.time * 0.61f)) * Drift;
            Camera.transform.position = position;
            Camera.transform.rotation = Quaternion.LookRotation(Vector3.Lerp(shotLookFrom, shotLookTo, t) - position);
            Camera.fieldOfView = Mathf.Lerp(shotFovFrom, shotFov, t);
            BeforeRender?.Invoke();
            Camera.Render();
            Save();
        }

        void Save()
        {
            var previous = RenderTexture.active;
            RenderTexture.active = frame;
            readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            RenderTexture.active = previous;
            var touchesPanels = Panels.Exists(p => p.Dim > 0f || p.Highlight.a > 0f);
            if (Fade > 0f || touchesPanels)
            {
                var pixels = readback.GetPixels32();
                foreach (var panel in Panels)
                    PaintPanel(pixels, panel);
                if (Fade > 0f)
                {
                    var keep = 1f - Mathf.Clamp01(Fade);
                    for (var i = 0; i < pixels.Length; i++)
                        pixels[i] = new Color32((byte)(pixels[i].r * keep), (byte)(pixels[i].g * keep), (byte)(pixels[i].b * keep), 255);
                }
                readback.SetPixels32(pixels);
            }
            readback.Apply(false);
            File.WriteAllBytes(Path.Combine(OutputFolder, $"frame_{frameIndex++:00000}.jpg"), readback.EncodeToJPG(92));
        }

        static void PaintPanel(Color32[] pixels, Panel panel)
        {
            var x0 = Mathf.RoundToInt(panel.Viewport.xMin * Width);
            var x1 = Mathf.RoundToInt(panel.Viewport.xMax * Width);
            var y0 = Mathf.RoundToInt(panel.Viewport.yMin * Height);
            var y1 = Mathf.RoundToInt(panel.Viewport.yMax * Height);
            var keep = 1f - Mathf.Clamp01(panel.Dim);
            var border = (Color32)panel.Highlight;
            var blend = panel.Highlight.a;
            for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var i = y * Width + x;
                var c = pixels[i];
                if (blend > 0f && (x < x0 + Border || x >= x1 - Border || y < y0 + Border || y >= y1 - Border))
                    pixels[i] = Color32.Lerp(c, new Color32(border.r, border.g, border.b, 255), blend);
                else if (keep < 1f)
                    pixels[i] = new Color32((byte)(c.r * keep), (byte)(c.g * keep), (byte)(c.b * keep), 255);
            }
        }

        void OnDestroy()
        {
            Time.captureFramerate = 0;
            if (frame != null)
                frame.Release();
        }
    }
}
#endif
