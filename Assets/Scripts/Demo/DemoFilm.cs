#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering.Universal;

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

            var t = ShotT();
            var position = Vector3.Lerp(shotFrom, shotTo, t);
            position += new Vector3(Mathf.Sin(Time.time * 0.7f), Mathf.Sin(Time.time * 0.53f), Mathf.Cos(Time.time * 0.61f)) * Drift;
            Camera.transform.position = position;
            Camera.transform.rotation = Quaternion.LookRotation(Vector3.Lerp(shotLookFrom, shotLookTo, t) - position);
            Camera.fieldOfView = Mathf.Lerp(shotFovFrom, shotFov, t);

            foreach (var camera in offscreenCameras)
                if (camera != null && camera.isActiveAndEnabled)
                    camera.Render();
            Camera.Render();

            var previous = RenderTexture.active;
            RenderTexture.active = frame;
            readback.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            RenderTexture.active = previous;
            if (Fade > 0f)
            {
                var pixels = readback.GetPixels32();
                var keep = 1f - Mathf.Clamp01(Fade);
                for (var i = 0; i < pixels.Length; i++)
                    pixels[i] = new Color32((byte)(pixels[i].r * keep), (byte)(pixels[i].g * keep), (byte)(pixels[i].b * keep), 255);
                readback.SetPixels32(pixels);
            }
            readback.Apply(false);
            File.WriteAllBytes(Path.Combine(OutputFolder, $"frame_{frameIndex++:00000}.jpg"), readback.EncodeToJPG(92));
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
