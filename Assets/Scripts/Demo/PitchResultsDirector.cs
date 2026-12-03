#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using Projector.Gameplay;
using UnityEngine;
using Game = Projector.Gameplay.ProjectorGame;

namespace Projector.Demo
{
    // Films the pitch's results scene (2:00-2:15). It plays the race scene again and carries on in the same take, so
    // the scoreboard is that race's. Timed to the voice kit:
    //   2:00  G19 "And the credits roll! A thousand points for first..."  the scoreboard on the screen, scoring captioned
    //   2:06  G20 "Pull the rope for an encore..."                       Graham pulls the rope; round two starts with
    //                                                                     the old props still in the beam, new ones on
    //                                                                     the table
    //   2:12  G21 "Two quick pulls, and the curtains close."             two pulls; the curtains close; fade (2:15)
    // Editor only: Projector > Record Pitch Results (the frames from 2:00 on are this scene's).
    public class PitchResultsDirector : PitchRaceDirector
    {
        const float End = 135f;
        static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        PullRope pullRope;
        Transform ropeBody;
        Vector3 ropeRest;
        float ropeDrop;
        bool drivingRope;

        protected override IEnumerator AfterRace()
        {
            var game = Game.Current;
            var screen = ScreenCenter();
            foreach (var puppet in puppets)
            {
                puppet.Raise(false);
                puppet.Wave(false);
            }

            // ---- G19 (2:00): the race is over (Franklin is the last home); the scoreboard is projected.
            if (game.Phase.Value == GamePhase.Racing)
                race.EndNow();
            film.Move(screen + Flat(Audience().position - screen).normalized * 5.2f + Vector3.up * 0.1f, screen, 46f, 2.2f);
            yield return Until(121.4f);
            film.Caption("First place +1000    Coin +100    Fall -50");
            yield return Until(125.6f);
            film.Caption(null);

            // ---- G20 (2:06): over to the rope. One pull plays again.
            pullRope = FindFirstObjectByType<PullRope>();
            ropeBody = (Transform)typeof(PullRope).GetField("rope", Hidden).GetValue(pullRope);
            ropeRest = ropeBody.localPosition;
            film.BeforeRender += DriveRope;
            var tassel = Tassel();
            // Back far enough to read the instructions in the square of light beside it.
            var atRope = tassel + Flat(lens - tassel).normalized * 1.1f;
            atRope.y = 1.62f;
            var ropeLook = tassel + Vector3.up * 0.75f;
            yield return Until(126f);
            film.Cut(atRope, ropeLook, 64f);
            yield return Until(126.5f);
            yield return Pull(tassel, 0.5f);
            yield return Until(128.2f);
            game.PlayAgain();
            ready = 0; // round two: nobody has confirmed yet
            grahamConfirmed = false;
            // The level stays up and the props stay in the beam; new ones arrive on the table, and the team heads over.
            for (var slot = 1; slot < puppets.Count; slot++)
                StartCoroutine(puppets[slot].WalkTo(StandingSpot(slot), lens));
            // At the table, the new props; then up along the beam to the old ones, still hanging there.
            yield return Until(128.9f);
            var own = StandingSpot(0) + Vector3.up * 1.62f;
            var newProps = FindObjectsByType<global::ProjectorGame.Items.ItemMock>(FindObjectsSortMode.None)
                .Select(item => item.transform.position).Where(p => p.y < 1.3f).ToArray();
            var table = newProps.Length > 0 ? newProps.Aggregate(Vector3.zero, (sum, p) => sum + p) / newProps.Length
                : new Vector3(0f, 0.9f, 0.15f);
            film.Cut(own, table, 62f);
            yield return Until(129.9f);
            film.Move(own + Vector3.up * 0.1f, Vector3.Lerp(targets[Trampoline].position, ScreenCenter(), 0.15f), 62f, 1.8f);

            // ---- G21 (2:12): two quick pulls, and the curtains close.
            yield return Until(131.5f);
            film.Cut(atRope, ropeLook, 64f);
            yield return Until(131.7f);
            yield return Pull(tassel, 0.28f);
            StartCoroutine(Pull(tassel, 0.28f));
            yield return Seconds(0.4f); // the second tug's at the bottom
            graham.SetVisible(false);
            var back = Audience();
            film.Cut(back.position + Vector3.up * 0.25f, screen + Vector3.up * 0.4f, 68f);
            if (TheaterCurtains.Current != null)
                _ = TheaterCurtains.Current.CloseAsync();
            yield return Until(End - 0.35f);
            var fadeFrom = VideoTime;
            while (VideoTime < End)
            {
                film.Fade = Mathf.Clamp01((VideoTime - fadeFrom) / (End - fadeFrom));
                yield return null;
            }
            film.Fade = 1f;
        }

        // The bottom of the rope, where the tassel hangs.
        Vector3 Tassel()
        {
            var renderers = ropeBody.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
                return ropeBody.position;
            var bounds = renderers.Aggregate(renderers[0].bounds, (b, r) => { b.Encapsulate(r.bounds); return b; });
            return new Vector3(bounds.center.x, bounds.min.y + 0.08f, bounds.center.z);
        }

        // Graham's hand takes the tassel and pulls it down; the rope follows the hand and springs back after.
        IEnumerator Pull(Vector3 tassel, float seconds)
        {
            graham.Busy = true;
            yield return graham.Reach(tassel, seconds * 0.6f);
            drivingRope = true;
            for (var t = 0f; t < seconds; t += Time.deltaTime)
            {
                ropeDrop = Mathf.SmoothStep(0f, 0.24f, t / seconds);
                graham.HoldAt(tassel + Vector3.down * ropeDrop);
                yield return null;
            }
            drivingRope = false;
            yield return graham.Reach(graham.RestHand, seconds * 0.5f);
            graham.Busy = false;
        }

        // After the rope's own update, which only follows a real hand.
        void DriveRope()
        {
            if (ropeBody == null)
                return;
            if (!drivingRope)
                ropeDrop = Mathf.MoveTowards(ropeDrop, 0f, 1.5f * Time.deltaTime);
            ropeBody.localPosition = ropeRest + Vector3.down * ropeDrop;
        }
    }
}
#endif
