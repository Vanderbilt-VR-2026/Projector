#if UNITY_EDITOR
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Projector.Gameplay;
using Unity.Netcode;
using UnityEngine;
using Game = Projector.Gameplay.ProjectorGame;

namespace Projector.Demo
{
    // Films the pitch's race (1:30-2:00), picking up where the stage scene ends: everyone has confirmed, the drawings
    // freeze into platforms and the four runners race them. Timed to the voice kit:
    //   1:30  G14 "The drawings freeze into solid ground..."   from behind the projector to the audience; 3-2-1, GO!
    //   1:36  G15 "Left stick to run, A to jump..."            close on the pack as it runs and jumps (captioned)
    //   1:42  G16 "Ooh, touch the spikes..."                   Franklin, late off the line, runs into the spikes
    //   1:47  G17 "And that trampoline sends you sky-high..."  his second go: the trampoline, up through the coin
    //   1:53  G18 "The best part? You're not inside the game..." Graham's eyes again, among his friends, cheering
    // The course is the stage scene's, already built, so the setup skips straight to the confirm.
    // Editor only: Projector > Record Pitch Race.
    public class PitchRaceDirector : PitchStageDirector
    {
        public new const float ClipStart = 90f;
        protected override float ClipFrom => ClipStart;

        const int Franklin = 3;
        const float FranklinSets = 101.8f;   // Franklin finally sets off, straight for the spikes
        const float FranklinAgain = 104.4f;  // ...and tries again after he's sent back
        const float Go = 95.3f;
        const float ArriveAt = 119.6f;      // Franklin home, just before the results

        static readonly FieldInfo StartTimeField = typeof(RaceManager).GetField("startTime", BindingFlags.Instance | BindingFlags.NonPublic);

        protected RunnerController franklin;
        bool franklinHit, coinTaken;

        protected override IEnumerator Run()
        {
            yield return SetUp();
            var game = Game.Current;
            // The clip opens a beat before its start, on the stage scene's last shot.
            start += 0.6f;

            // The course is in: everything on its spot and locked, everyone ready.
            for (var i = 0; i < PitchCourse.Length; i++)
            {
                props[i].HasBeenInteractedWith.Value = true;
                props[i].transform.SetPositionAndRotation(targets[i].position, targets[i].rotation);
                props[i].Locked.Value = true;
            }
            grahamConfirmed = true;
            ready = puppets.Count;
            var screen = ScreenCenter();
            for (var slot = 1; slot < puppets.Count; slot++)
            {
                puppets[slot].StandAt(StandingSpot(slot), screen);
                puppets[slot].Raise(true);
            }

            // The stage scene's last shot: behind the projector, down the beam.
            var plankDrawing = WallPoint(new Vector2(-9.7f, 2f));
            var beam = (plankDrawing - lens).normalized;
            var side = Vector3.Cross(Vector3.up, beam).normalized;
            var across = Vector3.Dot(StandingSpot(1) - lens, side) > 0f ? -side : side;
            var toScreen = (screen - lens).normalized;
            var behind = lens - Flat(toScreen).normalized * 2.6f + across * 1.1f;
            behind.y = 1.62f;
            film.Cut(behind, screen + Vector3.up * 0.6f, 60f);

            StartCoroutine(LogFrameAt(90f));
            yield return Until(89.7f);
            race.TimeLimitSeconds = 60f; // the results are the next scene's
            game.ConfirmBuilding();
            while (game.Phase.Value != GamePhase.Racing)
                yield return null;
            // Hold the countdown until the line has room for it (the race would start it half a second in).
            race.StopAllCoroutines();
            SpawnBotRunners();
            HoldFranklin();

            // ---- G14 (1:30): the drawings are solid now. Everyone heads for a spot to watch from.
            foreach (var puppet in puppets)
                puppet.Raise(false);
            for (var slot = 1; slot < puppets.Count; slot++)
                StartCoroutine(puppets[slot].WalkTo(ViewingSpot(slot), screen));
            var seat = Audience();
            film.Move(seat.position, seat.look, 58f, 2.4f);

            // 3, 2, 1... on the video's clock: the network clock runs at its own pace while frames are recorded, so
            // the start is pinned to GO every frame until it arrives.
            yield return Until(Go - 3f);
            while (VideoTime < Go)
            {
                StartTime(Go - VideoTime);
                yield return null;
            }
            StartTime(0f);

            // ---- G15 (1:36): in close on the pack. Franklin hasn't noticed it's started.
            yield return Until(Go + 0.6f);
            graham.SetVisible(false);
            film.Caption("Left stick to run, A to jump");
            yield return FollowAll(r => r != franklin, Go + 0.6f, FranklinSets - 0.6f);

            // ---- G16 (1:42): back at the start line for Franklin, who runs into the spikes.
            film.Caption(null);
            var spikes = WallPoint(new Vector2(-11.6f, 2.6f));
            film.Cut(spikes + new Vector3(4.4f, -0.4f, -0.6f), spikes, 42f);
            film.Move(spikes + new Vector3(4.0f, -0.4f, -0.4f), spikes, 42f, 3f);
            yield return Until(FranklinAgain - 0.2f);

            // ---- G17 (1:47): his second go, over the block, off the trampoline and up through the coin.
            yield return FollowAll(r => r == franklin, FranklinAgain - 0.2f, 113f, 38f);

            // ---- G18 (1:53): Graham's eyes, among his friends at the screen. They cheer Franklin home.
            graham.SetVisible(true);
            var back = Audience();
            film.Cut(back.position, back.look, 60f);
            film.Move(back.position + Flat(back.position - screen).normalized * 0.8f, back.look, 64f, 6.5f);
            for (var slot = 1; slot < puppets.Count; slot++)
            {
                puppets[slot].Wave(slot != 2);
                puppets[slot].Raise(slot == 2);
            }
            var cheer = 0;
            while (VideoTime < 120f)
            {
                yield return Until(Mathf.Min(120f, 114.4f + cheer * 1.1f));
                cheer++;
                for (var slot = 1; slot < puppets.Count; slot++)
                {
                    var up = (slot + cheer) % 2 == 0;
                    puppets[slot].Raise(up);
                    puppets[slot].Wave(!up);
                }
            }
            Debug.Log($"[PitchRace] 2:00 is frame {film.FramesSaved}");
            yield return AfterRace();
            Finish();
        }

        // What follows the race in the same take (the results scene carries on from here).
        protected virtual IEnumerator AfterRace()
        {
            yield break;
        }

        IEnumerator LogFrameAt(float videoTime)
        {
            yield return Until(videoTime);
            Debug.Log($"[PitchRace] {videoTime} s is frame {film.FramesSaved}");
        }

        // Graham's place in the audience: just behind his friends, eyes on the screen.
        protected (Vector3 position, Vector3 look) Audience()
        {
            var screen = ScreenCenter();
            var middle = Vector3.Lerp(ViewingSpot(1), ViewingSpot(3), 0.5f);
            var eye = middle + Flat(middle - screen).normalized * 1.6f + Vector3.up * 1.62f;
            return (eye, screen + Vector3.down * 0.2f);
        }

        // The countdown, as the race starts it, but now.
        void StartTime(float seconds)
        {
            var variable = (NetworkVariable<double>)StartTimeField.GetValue(race);
            variable.Value = NetworkManager.Singleton.ServerTime.Time + seconds;
        }

        // Franklin is slow off the line, runs straight into the spikes, then stops a moment before trying again.
        void HoldFranklin()
        {
            franklin = FindObjectsByType<RunnerController>(FindObjectsSortMode.None)
                .FirstOrDefault(r => r.GetComponent<PlayerIdentity>().Slot.Value == Franklin);
            if (franklin == null)
                return;
            var think = franklin.BotInput;
            var lastX = float.NaN;
            franklin.BotInput = runner =>
            {
                var level = race.ToLevel(runner.transform.position).x;
                if (!float.IsNaN(lastX) && !franklinHit && lastX - level > 1f)
                {
                    franklinHit = true; // sent back to the start
                    Debug.Log($"[PitchRace] Franklin hits the spikes at {VideoTime:0.00}, frame {film.FramesSaved}");
                }
                lastX = level;
                if (VideoTime < FranklinSets)
                    return (0f, false);
                if (!franklinHit)
                    return (0.84f, false); // eyes on the screen, not on his feet
                if (VideoTime < FranklinAgain)
                    return (0f, false);
                // Past the coin, he takes his time, so he crosses the line as the clip ends (the race ends when
                // everyone is home, and the results are the next scene's).
                var (run, jump) = think(runner);
                // Off the trampoline, he steers up through the coin.
                var height = race.ToLevel(runner.transform.position).y;
                if (!runner.IsGroundedNow && level > -4.6f && level < 0.6f && height > 3f)
                    run = Mathf.Clamp((0.8f - level) * 1.5f, -1f, 1f);
                if (level > 1.5f)
                {
                    var left = Mathf.Max(0.3f, ArriveAt - VideoTime);
                    run *= Mathf.Clamp((race.FinishX - level) / (6f * left), 0.3f, 1f);
                    if (level > race.FinishX - 0.9f && VideoTime < ArriveAt - 0.4f)
                        run = 0f;
                }
                return (run, jump);
            };
        }

        // Each runner collects its own copy of a coin, but the editor shows the host's: keep it up for Franklin.
        protected override void Update()
        {
            base.Update();
            if (franklinHit && !coinTaken && VideoTime > FranklinAgain
                && FindObjectsByType<Coin>(FindObjectsInactive.Include, FindObjectsSortMode.None).Any(c => !c.gameObject.activeSelf))
            {
                coinTaken = true;
                Debug.Log($"[PitchRace] Franklin takes a coin at {VideoTime:0.00}");
            }
            if (start > 0f && VideoTime < FranklinAgain)
                foreach (var coin in FindObjectsByType<Coin>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (!coin.gameObject.activeSelf)
                        coin.gameObject.SetActive(true);
        }

        // Close on the wall, following the front of the chosen runners.
        IEnumerator FollowAll(Func<RunnerController, bool> who, float from, float until, float fov = 52f)
        {
            var follow = new Vector2(float.NaN, 0f);
            while (VideoTime < until)
            {
                var front = FindObjectsByType<RunnerController>(FindObjectsSortMode.None)
                    .Where(who).Where(r => !r.IsFinished)
                    .Select(r => race.ToLevel(r.transform.position)).Where(p => p.y > race.PitHeight)
                    .DefaultIfEmpty(new Vector2(race.FinishX, 3f)).OrderByDescending(p => p.x).First();
                var wanted = new Vector2(Mathf.Clamp(front.x + 2.5f, -8f, 8f), Mathf.Clamp(front.y + 1.2f, 3.4f, 6f));
                follow = float.IsNaN(follow.x) ? wanted : Vector2.Lerp(follow, wanted, 1f - Mathf.Exp(-2f * Time.deltaTime));
                var onWall = WallPoint(follow);
                film.Cut(onWall + new Vector3(6.2f, -0.9f, -1.2f), onWall, fov);
                yield return null;
            }
        }
    }
}
#endif
