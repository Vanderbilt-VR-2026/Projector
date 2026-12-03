#if UNITY_EDITOR
using System;
using System.Collections;
using UnityEngine;

namespace Projector.Demo
{
    // Films Graham's welcome outside the picture house (the TheaterExterior scene) for the pitch video, timed to his
    // lines in the script:
    //   0.0 s  "And I'm Graham, your tour guide for today."        wide on the street, pushing in; Graham waves
    //   4.0 s  "It's 1913, and we've just walked into a movie theater. Or, should I say, picture house."
    //                                                              he points at the doors and the marquee
    //  11.0 s  "Looks like Projector is playing today..."          he steps to the poster and taps it
    //  15.0 s  fade to black (the video fades up inside the theater)
    // The marquee bulbs chase the whole time. Editor only: started by Projector > Record Exterior Intro.
    public class ExteriorIntroDirector : MonoBehaviour
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        public static readonly Color GrahamPink = new Color(1f, 0.42f, 0.68f);

        // Same layout as TheaterExteriorBuilder (the facade's front is z = 0, facing -z).
        static readonly Vector3 Doors = new Vector3(0f, 1.4f, 0f);
        static readonly Vector3 Marquee = new Vector3(0f, 3.5f, -0.9f);
        static readonly Vector3 Poster = new Vector3(5.5f, 1.9f, -0.03f);

        public string OutputFolder;
        public event Action Finished;

        DemoFilm film;
        DemoPuppet graham;
        Renderer bulbsA, bulbsB;
        MaterialPropertyBlock bright, dim;

        void Start()
        {
            film = gameObject.AddComponent<DemoFilm>();
            film.OutputFolder = OutputFolder;
            film.Drift = 0.02f;
            film.Setup();
            bulbsA = GameObject.Find("Marquee Bulbs A")?.GetComponent<Renderer>();
            bulbsB = GameObject.Find("Marquee Bulbs B")?.GetComponent<Renderer>();
            bright = new MaterialPropertyBlock();
            bright.SetColor(BaseColorId, new Color(1f, 0.9f, 0.6f));
            dim = new MaterialPropertyBlock();
            dim.SetColor(BaseColorId, new Color(0.35f, 0.25f, 0.15f));
            graham = new DemoPuppet(0, "Graham", new Vector3(4.4f, 0f, -1.5f), GrahamPink);

            StartCoroutine(Run());
        }

        Vector3 CameraPoint => film.Camera.transform.position;

        IEnumerator Run()
        {
            // "And I'm Graham, your tour guide for today."  Push in from the street to Graham, the poster behind him.
            film.Cut(new Vector3(1.0f, 1.7f, -9f), new Vector3(3.2f, 2.2f, 0f), 50f);
            film.Move(new Vector3(3.5f, 1.55f, -4.4f), new Vector3(4.8f, 1.55f, -0.8f), 44f, 4f);
            graham.LookAt(new Vector3(3.5f, 1.6f, -4.4f));
            yield return Seconds(0.8f);
            graham.Wave(true);
            yield return Seconds(1.8f);
            graham.Wave(false);
            yield return Seconds(1.4f);

            // "It's 1913, and we've just walked into a movie theater. Or, should I say, picture house."
            // Pull back to take in the doors and the marquee, Graham still at the right of frame.
            film.Move(new Vector3(1.8f, 1.7f, -6.6f), new Vector3(1.8f, 2.8f, -0.5f), 55f, 3f);
            graham.LookAt(Doors);
            graham.Point(Doors + Vector3.up * 0.3f);
            yield return Seconds(2.6f);
            graham.LookAt(Marquee);
            graham.Point(Marquee);
            yield return Seconds(2.2f);
            graham.Point(null);
            graham.LookAt(CameraPoint);
            yield return Seconds(2.2f);

            // "Looks like Projector is playing today..."  In close on Graham and the poster.
            film.Move(new Vector3(3.9f, 1.6f, -3.4f), new Vector3(5.0f, 1.7f, -0.5f), 42f, 2.4f);
            yield return graham.WalkTo(new Vector3(4.75f, 0f, -0.85f), Poster, 0.9f);
            graham.Busy = true;
            yield return graham.Reach(Poster + new Vector3(-0.3f, -0.1f, -0.06f), 0.45f);
            yield return graham.Reach(Poster + new Vector3(-0.3f, -0.1f, -0.25f), 0.2f);
            yield return graham.Reach(Poster + new Vector3(-0.3f, -0.1f, -0.06f), 0.2f);
            yield return graham.Reach(graham.RestHand, 0.4f);
            graham.Busy = false;
            graham.LookAt(CameraPoint);
            yield return Seconds(1.4f);

            // Fade to black; the next shot is inside the theater.
            for (var t = 0f; t < 1.6f; t += Time.deltaTime)
            {
                film.Fade = t / 1.6f;
                yield return null;
            }
            film.Fade = 1f;
            yield return Seconds(0.5f);
            Finished?.Invoke();
        }

        IEnumerator Seconds(float seconds)
        {
            var end = Time.time + seconds;
            while (Time.time < end)
                yield return null;
        }

        void Update()
        {
            if (graham != null)
                graham.Update(Time.deltaTime, film != null && film.Camera != null ? film.Camera.transform : null);

            // The marquee chases: the two sets of bulbs take turns, four times a second.
            var on = Mathf.FloorToInt(Time.time * 4f) % 2 == 0;
            if (bulbsA != null)
                bulbsA.SetPropertyBlock(on ? bright : dim);
            if (bulbsB != null)
                bulbsB.SetPropertyBlock(on ? dim : bright);
        }
    }
}
#endif
