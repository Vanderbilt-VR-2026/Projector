#if UNITY_EDITOR
using System.Collections;
using Projector.Gameplay;
using Unity.Netcode;
using UnityEngine;
using Item = global::ProjectorGame.Items.ItemMock;
using Game = Projector.Gameplay.ProjectorGame;

namespace Projector.Demo
{
    // Films the pitch's curtain call (2:15-2:50): the five of us in a line on the stage, in front of the closed
    // curtains. Each steps forward for their line, timed to the voice kit, with its point captioned:
    //   2:15  W02 Eileen    "We chose shadows..."                    your hands are the level editor
    //   2:22  X02 Jason     "Everyone builds in the same room..."    same room, same screen
    //   2:29  Y02 David     "The race runs on the screen..."         you stand still: no motion sickness
    //   2:36  Z02 Franklin  "Controls light up on your controller..." standalone on Quest 3
    //   2:43  G22 Graham    "That concludes our tour..."             everyone waves; the title; fade (2:50)
    // Editor only: Projector > Record Curtain Call.
    public class CurtainCallDirector : GameplayDemoDirector
    {
        public const float ClipStart = 135f;
        const float End = 170f;

        class Bow
        {
            public string Name;
            public int Slot;
            public Color Color;
            public float Speaks, Until;
            public string Caption;
            public Vector3 Spot;
            public DemoPuppet Puppet;
        }

        // Left to right as the audience sees them (+z is to the right, looking at the screen).
        static Bow[] Line() => new[]
        {
            new Bow { Name = "Eileen", Slot = 0, Color = PlayerColors.Get(0), Speaks = 135f, Until = 142f, Caption = "Your hands are the level editor" },
            new Bow { Name = "Jason", Slot = 1, Color = PlayerColors.Get(1), Speaks = 142f, Until = 149f, Caption = "Same room, same screen" },
            new Bow { Name = "Graham", Slot = 0, Color = ExteriorIntroDirector.GrahamPink, Speaks = 163f, Until = 170f, Caption = null },
            new Bow { Name = "David", Slot = 2, Color = PlayerColors.Get(2), Speaks = 149f, Until = 156f, Caption = "You stand still, so nobody gets motion sick" },
            new Bow { Name = "Franklin", Slot = 3, Color = PlayerColors.Get(3), Speaks = 156f, Until = 163f, Caption = "Standalone on Quest 3" },
        };

        const float LineX = -2.5f, CenterZ = 6.7f, Spacing = 1.5f, StepForward = 0.8f;

        float start;

        float VideoTime => ClipStart + Time.time - start;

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

            var line = Line();
            var audience = new Vector3(LineX + 6f, 1.6f, CenterZ);
            for (var i = 0; i < line.Length; i++)
            {
                line[i].Spot = new Vector3(LineX, 0f, CenterZ + (i - 2) * Spacing);
                line[i].Puppet = new DemoPuppet(line[i].Slot, line[i].Name, line[i].Spot, line[i].Color) { LabelScale = 1.4f };
                line[i].Puppet.StandAt(line[i].Spot, audience);
                puppets.Add(line[i].Puppet);
            }
            start = Time.time;

            // Fade up on the whole line, then in on each speaker.
            film.Cut(audience + new Vector3(1f, 0.3f, 0f), new Vector3(LineX, 1.2f, CenterZ), 52f);
            StartCoroutine(Fade(0f, 0.5f));
            foreach (var bow in new[] { line[0], line[1], line[3], line[4] })
                yield return Speak(bow, audience);

            // ---- G22 (2:43): Graham steps forward; everyone waves the audience goodbye.
            var graham = line[2];
            // Close enough that the line fills the frame (further back, the projector's beam hazes it over).
            film.Move(new Vector3(LineX + 5f, 1.5f, CenterZ), new Vector3(LineX, 1.1f, CenterZ), 48f, 2.5f);
            yield return Until(graham.Speaks + 0.2f);
            yield return graham.Puppet.WalkTo(graham.Spot + Vector3.right * StepForward, audience);
            graham.Puppet.Wave(true);
            yield return Until(165.6f);
            foreach (var bow in line)
                bow.Puppet.Wave(true);
            yield return Until(167f);
            film.Caption("Projector");
            yield return Until(End - 1.2f);
            yield return Fade(1f, 1.2f);
            Finish();
        }

        IEnumerator Speak(Bow bow, Vector3 audience)
        {
            yield return Until(bow.Speaks);
            var front = bow.Spot + Vector3.right * StepForward;
            // From the stalls side, a little off-center, so the neighbours show either side.
            var eye = new Vector3(front.x + 3.4f, 1.55f, front.z + (bow.Spot.z < CenterZ ? 0.6f : -0.6f));
            film.Move(eye, front + Vector3.up * 1.25f, 34f, 0.6f);
            yield return bow.Puppet.WalkTo(front, eye, 2f);
            bow.Puppet.Wave(true);
            yield return Until(bow.Speaks + 1.4f);
            bow.Puppet.Wave(false);
            film.Caption(bow.Caption);
            yield return Until(bow.Until - 0.7f);
            film.Caption(null);
            StartCoroutine(bow.Puppet.WalkTo(bow.Spot, audience, 2f));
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
