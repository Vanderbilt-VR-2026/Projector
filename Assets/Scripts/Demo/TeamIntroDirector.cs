#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEngine;
using Projector.Gameplay;

namespace Projector.Demo
{
    // Films the pitch's opening, the four of us in a 2x2 split screen outside the picture house (the TheaterExterior
    // scene), timed to the cue sheet (Builds/Demo/voice-kit/cues.csv):
    //   0.0 s  W01 Eileen    "Hi! I'm Eileen."   upper left
    //   2.0 s  X01 Jason     "I'm Jason."        upper right
    //   3.0 s  Y01 David     "I'm David."        bottom left
    //   4.0 s  Z01 Franklin  "I'm Franklin."     bottom right
    //   6.0 s  cut to Graham (ExteriorIntroDirector)
    // Whoever is talking waves, at full brightness with a border in their color; the others wait, dimmed.
    // Eileen sits out of the game; Jason, David and Franklin keep these colors when they race with Graham.
    // Editor only: started by Projector > Record Team Intro.
    public class TeamIntroDirector : MonoBehaviour
    {
        const float Gap = 0.004f;
        const float Seconds = 6f;

        class Member
        {
            public string Name;
            public int Slot;
            public Vector3 Spot;
            public Rect Viewport;
            public float Speaks, Until;
            public DemoPuppet Puppet;
            public DemoFilm.Panel Panel;
        }

        // Spread along the facade so no one shows up in someone else's shot: by the left poster, the doors, the right
        // poster, each poster beside rather than behind its speaker so the names stay readable.
        static Member[] Team() => new[]
        {
            new Member { Name = "Eileen", Slot = 0, Spot = new Vector3(-4.2f, 0f, -1.4f), Viewport = Quadrant(0, 1), Speaks = 0f, Until = 2f },
            new Member { Name = "Jason", Slot = 1, Spot = new Vector3(-1.7f, 0f, -1.9f), Viewport = Quadrant(1, 1), Speaks = 2f, Until = 3f },
            new Member { Name = "David", Slot = 2, Spot = new Vector3(1.7f, 0f, -1.9f), Viewport = Quadrant(0, 0), Speaks = 3f, Until = 4f },
            new Member { Name = "Franklin", Slot = 3, Spot = new Vector3(4.2f, 0f, -1.4f), Viewport = Quadrant(1, 0), Speaks = 4f, Until = 6f },
        };

        static Rect Quadrant(int column, int row)
            => new Rect(column * 0.5f + (column == 0 ? 0f : Gap), row * 0.5f + (row == 0 ? 0f : Gap), 0.5f - Gap, 0.5f - Gap);

        public string OutputFolder;
        public event Action Finished;

        DemoFilm film;
        Member[] team;
        float start;

        void Start()
        {
            film = gameObject.AddComponent<DemoFilm>();
            film.OutputFolder = OutputFolder;
            film.Setup();
            team = Team();
            foreach (var member in team)
            {
                member.Puppet = new DemoPuppet(member.Slot, member.Name, member.Spot, PlayerColors.Get(member.Slot)) { LabelScale = 2.2f };
                // Each camera sits a little toward the middle of the street, so the shots angle in on the theater.
                var eye = member.Spot + new Vector3(-Mathf.Sign(member.Spot.x) * 0.35f, 1.6f, -2.5f);
                member.Panel = film.AddPanel(member.Viewport, eye, member.Spot + Vector3.up * 1.5f, 36f);
                member.Puppet.LookAt(eye);
            }
            start = Time.time;
            StartCoroutine(Run());
        }

        IEnumerator Run()
        {
            for (var t = 0f; t < 0.4f; t += Time.deltaTime)
            {
                film.Fade = 1f - t / 0.4f;
                yield return null;
            }
            film.Fade = 0f;
            while (Time.time - start < Seconds)
                yield return null;
            Finished?.Invoke();
        }

        void Update()
        {
            if (team == null)
                return;
            var now = Time.time - start;
            foreach (var member in team)
            {
                var speaking = now >= member.Speaks && now < member.Until;
                // Brighten a moment before the line starts, so the eye is already there.
                var lit = Mathf.Clamp01((now - member.Speaks + 0.15f) / 0.2f) * (now < member.Until - 0.1f ? 1f : Mathf.Clamp01((member.Until + 0.1f - now) / 0.2f));
                if (member == team[team.Length - 1] && now >= member.Speaks)
                    lit = 1f; // the last one stays lit into the cut
                member.Panel.Dim = Mathf.Lerp(0.5f, 0f, lit);
                var color = PlayerColors.Get(member.Slot);
                color.a = lit;
                member.Panel.Highlight = color;
                member.Puppet.Wave(speaking && now - member.Speaks > 0.05f);
                member.Puppet.Update(Time.deltaTime, member.Panel.Camera.transform);
            }
        }
    }
}
#endif
