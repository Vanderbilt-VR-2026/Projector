#if UNITY_EDITOR
using System.Collections;
using Projector.Gameplay;
using Unity.Netcode;
using UnityEngine;
using Item = global::ProjectorGame.Items.ItemMock;
using Game = Projector.Gameplay.ProjectorGame;

namespace Projector.Demo
{
    // Films the pitch's sign-off (7 s) in Kevin's eyes: the four devs in a line on the stage, in front of the closed
    // curtains, wave him goodbye and he waves back. Timed to the voice kit:
    //   0 s  G22 Kevin  "That concludes our tour..."   the wave; the title; fade
    // Editor only: Projector > Record Curtain Call.
    public class CurtainCallDirector : GameplayDemoDirector
    {
        const float End = 7f;
        const float LineX = -2.5f, CenterZ = 6.7f, Spacing = 1.3f;

        static readonly (string name, int slot)[] Devs = { ("Eileen", 0), ("Jason", 1), ("David", 2), ("Franklin", 3) };

        float start;
        DemoPuppet kevin;
        float waveFrom = float.NaN;

        float VideoTime => Time.time - start;

        IEnumerator Until(float videoTime)
        {
            while (VideoTime < videoTime)
                yield return null;
        }

        protected override IEnumerator Run()
        {
            while (Game.Current == null || !Game.Current.IsSpawned)
                yield return null;
            for (var i = 0; i < 10; i++)
                yield return null;
            KeepPlaying();
            HideTutorials();
            film.Setup();
            foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
                if (item.TryGetComponent<NetworkObject>(out var spawned) && spawned.IsSpawned)
                    spawned.Despawn(true);

            // The curtains closed at the end of the last scene.
            if (TheaterCurtains.Current != null)
            {
                _ = TheaterCurtains.Current.CloseAsync();
                yield return Seconds(1.8f);
            }

            // Kevin stands at the front of the stage, facing the line.
            var eye = new Vector3(LineX + 3.3f, 1.62f, CenterZ);
            var lineLook = new Vector3(LineX, 1.1f, CenterZ);
            var devs = new DemoPuppet[Devs.Length];
            for (var i = 0; i < Devs.Length; i++)
            {
                var spot = new Vector3(LineX, 0f, CenterZ + (i - 1.5f) * Spacing);
                devs[i] = new DemoPuppet(Devs[i].slot, Devs[i].name, spot, PlayerColors.Get(Devs[i].slot)) { LabelScale = 1.3f };
                devs[i].StandAt(spot, eye);
                puppets.Add(devs[i]);
            }
            kevin = new DemoPuppet(0, "Kevin", eye, ExteriorIntroDirector.KevinPink);
            kevin.MakePov();
            film.BeforeRender += FollowEyes;
            start = Time.time;

            film.Cut(eye, lineLook, 56f);
            film.Move(eye + Vector3.left * 0.4f, lineLook, 54f, End);
            StartCoroutine(Fade(0f, 0.5f));

            // ---- G22 (0 s): they wave him goodbye; he waves back.
            yield return Until(0.6f);
            foreach (var dev in devs)
                dev.Wave(true);
            yield return Until(1.2f);
            kevin.Busy = true;
            waveFrom = VideoTime;
            yield return Until(3.6f);
            film.Caption("Projector");
            yield return Until(End - 1.2f);
            yield return Fade(1f, 1.2f);
            Finish();
        }

        // Kevin's eyes are the camera; his hand waves in front of it.
        void FollowEyes()
        {
            var cam = film.Camera.transform;
            kevin.Follow(cam.position, cam.position + cam.forward * 2f);
            if (!float.IsNaN(waveFrom))
            {
                // Low and to the right, clear of the line.
                var sway = Mathf.Sin((VideoTime - waveFrom) * 7f) * 0.05f;
                kevin.HoldAt(cam.position + cam.forward * 0.45f + cam.right * (0.3f + sway) + cam.up * -0.12f);
            }
            kevin.Update(Time.deltaTime, cam);
        }

        IEnumerator Fade(float to, float seconds)
        {
            var from = to == 0f ? 1f : 0f;
            for (var t = 0f; t < seconds; t += Time.deltaTime)
            {
                film.Fade = Mathf.Lerp(from, to, t / seconds);
                yield return null;
            }
            film.Fade = to;
        }
    }
}
#endif
