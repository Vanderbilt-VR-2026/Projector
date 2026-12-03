#if UNITY_EDITOR
using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Projector.Gameplay;
using Unity.Netcode;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.UI;
using Item = global::ProjectorGame.Items.ItemMock;
using Game = Projector.Gameplay.ProjectorGame;

namespace Projector.Demo
{
    // Films the pitch's stage scene (0:50-1:30) in the projector room, through Graham's eyes, timed to the voice kit:
    //   0:50  G08 "Here's the auditorium..."            from a seat: the stage, the table, the devs waving him over
    //   0:57  G09 "Pick up a prop, hold it in the beam" his hand lifts a plank into the beam and tilts it
    //   1:04  G10 "Closer to the lens, bigger..."       Jason slides a block toward the lens and back
    //   1:11  G11 "Hold it still for two seconds..."    David's trampoline warms yellow and locks; Franklin pushes
    //                                                   the plank beside it into it and the plank turns red
    //   1:18  G12 "Each prop has a job..."              captioned close-ups on the screen
    //   1:25.5 G13 "Once everyone confirms..."          Graham presses DONE BUILDING; 4/4 players ready
    // The round is the gameplay demo's, played by Graham (pink, slot 0), Jason, David and Franklin. Props are moved
    // by script, so the tints a held prop shows (yellow while locking in, red while overlapping) are applied here.
    // Editor only: Projector > Record Pitch Stage.
    public class PitchStageDirector : GameplayDemoDirector
    {
        public const float ClipStart = 50f;
        static readonly string[] Cast = { "Graham", "Jason", "David", "Franklin" };
        protected override string[] PlayerNames => Cast;

        protected const int Plank = 0, Block = 1, Trampoline = 2, Stairs = 3, Spikes = 4, HighCoin = 5, HighPlank = 6, LowCoin = 7;

        // The gameplay demo's course, dealt out to the cast.
        protected static readonly Placement[] PitchCourse =
        {
            new Placement { Prefab = "Plank", Slot = 0, Left = -12.6f, Right = -6.8f, Top = 2.0f },
            // Lower than the gameplay demo's (8.6), so Jason and its drawing share the shot; still clear of jumps off
            // the plank below.
            new Placement { Prefab = "Block", Slot = 1, Left = -9.0f, Right = -8.0f, Top = 6.8f },
            new Placement { Prefab = "Trampoline", Slot = 2, Left = -4.6f, Right = -1.0f, Top = 2.3f },
            new Placement { Prefab = "Stairs", Slot = 2, Left = 9.4f, Right = 12.6f, Top = 3.2f },
            new Placement { Prefab = "Spike Strip", Slot = 0, Left = -11.0f, Right = -10.4f, Top = 2.0f, OnTop = true },
            new Placement { Prefab = "Coin", Slot = 1, Left = 0.8f, Right = 0.8f, Top = 7.2f },
            new Placement { Prefab = "Plank", Slot = 3, Left = 1.4f, Right = 8.4f, Top = 4.0f },
            new Placement { Prefab = "Coin", Slot = 3, Left = 5.2f, Right = 5.2f, Top = 4.6f },
        };

        static readonly BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly MethodInfo SetTintMethod = typeof(NetworkProp).GetMethod("SetTint", Hidden);
        static readonly Regex ReadyCount = new Regex(@"\d+/\d+ players ready");

        protected readonly NetworkProp[] props = new NetworkProp[PitchCourse.Length];
        protected readonly Pose[] targets = new Pose[PitchCourse.Length];
        protected DemoPuppet graham;
        Transform headset;
        protected Vector3 lens;
        Color slotZeroColor;
        protected float start;
        protected int ready;
        protected bool grahamConfirmed;

        // Where this clip starts in the finished video.
        protected virtual float ClipFrom => ClipStart;

        protected override void Start()
        {
            // Graham's color is pink everywhere slot 0's would show (his runner, too).
            slotZeroColor = PlayerColors.All[0];
            PlayerColors.All[0] = ExteriorIntroDirector.GrahamPink;
            base.Start();
        }

        void OnDestroy() => PlayerColors.All[0] = slotZeroColor;

        protected float VideoTime => ClipFrom + Time.time - start;

        protected IEnumerator Until(float videoTime)
        {
            while (VideoTime < videoTime)
                yield return null;
        }

        // The room, the cast and the course's props on the table; the clip's clock starts at the end.
        protected IEnumerator SetUp()
        {
            while (Game.Current == null || !Game.Current.IsSpawned || RaceManager.Current == null
                   || Game.Current.Phase.Value != GamePhase.Building)
                yield return null;
            for (var i = 0; i < 10; i++)
                yield return null;

            race = RaceManager.Current;
            capture = FindFirstObjectByType<ProjectionCapture>();
            lens = capture.transform.position;
            KeepPlaying();
            HideTutorials();
            film.Setup();

            foreach (var item in FindObjectsByType<Item>(FindObjectsSortMode.None))
                if (item.TryGetComponent<NetworkObject>(out var spawned) && spawned.IsSpawned)
                    spawned.Despawn(true);
            yield return null;

            graham = new DemoPuppet(0, "Graham", StandingSpot(0), PlayerColors.Get(0));
            graham.MakePov();
            puppets.Add(graham);
            for (var slot = 1; slot < Cast.Length; slot++)
                puppets.Add(new DemoPuppet(slot, Cast[slot], StandingSpot(slot)));
            var origin = FindFirstObjectByType<XROrigin>();
            headset = origin != null && origin.Camera != null ? origin.Camera.transform : null;
            film.BeforeRender += FollowEyes;

            var perSlot = new int[Cast.Length];
            for (var i = 0; i < PitchCourse.Length; i++)
            {
                var k = perSlot[PitchCourse[i].Slot]++;
                var onTable = new Vector3((PitchCourse[i].Slot - 1.5f) * 0.8f + (k == 0 ? -0.18f : 0.18f), 0.865f, 0.15f);
                props[i] = SpawnProp(PitchCourse[i].Prefab, onTable);
                targets[i] = Solve(props[i].transform, PitchCourse[i]);
            }
            yield return null;
            start = Time.time;
        }

        protected override IEnumerator Run()
        {
            yield return SetUp();
            var game = Game.Current;

            // ---- G08 (0:50): from a seat in the stalls. The devs at the table wave him over.
            // Well off to the side: the table runs away from the seats, so straight on the devs would hide one another
            // (and the projector would hide them all).
            var seat = new Vector3(12.6f, 1.2f, -5.2f);
            var table = Vector3.Lerp(StandingSpot(1), StandingSpot(2), 0.5f) + Vector3.up * 1.3f;
            for (var slot = 1; slot < Cast.Length; slot++)
                puppets[slot].StandAt(StandingSpot(slot), seat);
            film.Cut(seat, table + Vector3.up * 0.2f, 26f);
            film.Move(Vector3.Lerp(seat, table, 0.12f), table + Vector3.up * 0.1f, 20f, 6.8f);
            StartCoroutine(FadeIn(0.8f));
            yield return Until(52.2f);
            for (var slot = 1; slot < Cast.Length; slot++)
            {
                puppets[slot].Wave(true);
                yield return Until(52.6f + slot * 0.4f);
            }
            yield return Until(55.4f);
            for (var slot = 1; slot < Cast.Length; slot++)
                puppets[slot].Wave(false);

            // ---- G09 (0:57): at the table, Graham's hand lifts the plank into the beam and tilts it.
            yield return Until(56.9f);
            for (var slot = 1; slot < Cast.Length; slot++)
                puppets[slot].StandAt(StandingSpot(slot), props[PitchCourse.Length - 1].transform.position);
            var own = StandingSpot(0) + Vector3.up * 1.62f;
            film.Cut(own, props[Plank].transform.position, 64f);
            yield return Until(57.3f);
            graham.Busy = true;
            yield return graham.Reach(props[Plank].transform.position, 0.45f);
            props[Plank].HasBeenInteractedWith.Value = true;

            var plankDrawing = WallPoint(new Vector2(-9.7f, 2f));
            var beam = (plankDrawing - lens).normalized;
            var side = Vector3.Cross(Vector3.up, beam).normalized;
            // The watching shots stand across the beam from the table, so the devs face the camera instead of
            // blocking it.
            var across = Vector3.Dot(StandingSpot(1) - lens, side) > 0f ? -side : side;
            var eye = targets[Plank].position - beam * 0.75f + side * 0.3f;
            eye.y = Mathf.Clamp(targets[Plank].position.y + 0.35f, 1.35f, 1.9f);
            film.Move(eye, Vector3.Lerp(targets[Plank].position, plankDrawing, 0.55f), 64f, 1.8f);
            yield return Lift(graham, props[Plank], targets[Plank], 1.6f);
            // Tilting: the drawing follows.
            var tiltFrom = Time.time;
            while (VideoTime < 63.4f)
            {
                var angle = Mathf.Sin((Time.time - tiltFrom) * 2.2f) * 16f * Mathf.Clamp01((Time.time - tiltFrom) / 0.5f);
                props[Plank].transform.rotation = Quaternion.AngleAxis(angle, beam) * targets[Plank].rotation;
                graham.HoldAt(props[Plank].transform.position);
                yield return null;
            }
            props[Plank].transform.SetPositionAndRotation(targets[Plank].position, targets[Plank].rotation);

            // Jason brings the block meanwhile, David the trampoline, Franklin the stairs.
            StartCoroutine(Bring(puppets[1], props[Block], targets[Block], 60.6f));

            // ---- G10 (1:04): Jason slides the block toward the lens (bigger) and away (smaller).
            yield return Until(64f);
            props[Plank].Locked.Value = true;
            StartCoroutine(Release(graham));
            var blockDrawing = WallPoint(new Vector2(-8.5f, 6.3f));
            // Between Jason and the drawing, kept low enough that he isn't pushed into the corner.
            var blockLook = Vector3.Lerp(puppets[1].Eyes, blockDrawing, 0.4f);
            blockLook.y = Mathf.Min(blockLook.y, 2.4f);
            film.Move(Watch(targets[Block].position, beam, across), blockLook, 66f, 1.2f);
            StartCoroutine(Bring(puppets[2], props[Trampoline], targets[Trampoline], 68.9f));
            yield return Until(64.8f);
            yield return Swell(puppets[1], props[Block], targets[Block]);
            StartCoroutine(Bring(puppets[3], props[HighPlank], targets[HighPlank], 70.2f));

            // ---- G11 (1:11): David holds still and the trampoline locks; Franklin pushes the stairs into it.
            yield return Until(71f);
            props[Block].Locked.Value = true;
            StartCoroutine(Release(puppets[1]));
            var trampolineDrawing = WallPoint(new Vector2(-2.8f, 2.3f));
            film.Move(Watch(targets[Trampoline].position, beam, across), Vector3.Lerp(targets[Trampoline].position, trampolineDrawing, 0.12f), 62f, 1.2f);
            yield return Until(71.6f);
            yield return Confirm(puppets[2], props[Trampoline]);
            yield return Until(74.2f);
            yield return Push(puppets[3], props[HighPlank], targets[HighPlank], targets[Trampoline].position);
            StartCoroutine(Confirm(puppets[3], props[HighPlank]));

            // ---- G12 (1:18): what each prop does, on the screen. The rest of the course is in by now.
            yield return Until(78f);
            foreach (var i in new[] { Spikes, HighCoin, Stairs, LowCoin })
            {
                props[i].HasBeenInteractedWith.Value = true;
                props[i].transform.SetPositionAndRotation(targets[i].position, targets[i].rotation);
                props[i].Locked.Value = true;
            }
            graham.SetVisible(false);
            (float at, string caption, Vector2 level)[] montage =
            {
                (78f, "Plank: ground", new Vector2(-9.7f, 2f)),
                (79.9f, "Trampoline: launch", new Vector2(-2.8f, 2.3f)),
                (81.7f, "Spikes: back to start", new Vector2(-10.7f, 2.3f)),
                (83.6f, "Coin: +100", new Vector2(0.8f, 7.2f)),
            };
            foreach (var (at, caption, level) in montage)
            {
                yield return Until(at);
                var onWall = WallPoint(level);
                film.Cut(onWall + new Vector3(3.6f, -0.5f, 0.7f), onWall, 40f);
                film.Move(onWall + new Vector3(3.2f, -0.45f, 0.6f), onWall, 40f, 1.9f);
                film.Caption(caption);
            }

            // ---- G13 (1:25.5): back in Graham's eyes; he presses DONE BUILDING and the others follow.
            yield return Until(85.5f);
            film.Caption(null);
            graham.SetVisible(true);
            var screen = ScreenCenter();
            // Behind the projector, looking down the beam at the whole level, tipped up enough to see the HUD.
            var toScreen = (screen - lens).normalized;
            var watch = lens - Flat(toScreen).normalized * 2.6f + across * 1.1f;
            watch.y = 1.62f;
            film.Cut(watch, screen + Vector3.up * 0.6f, 60f);
            for (var slot = 1; slot < Cast.Length; slot++)
                puppets[slot].StandAt(StandingSpot(slot), screen);
            yield return Until(86.2f);
            yield return PressConfirm(game);
            grahamConfirmed = true;
            ready = 1;
            for (var slot = 1; slot < Cast.Length; slot++)
            {
                yield return Until(86.9f + slot * 0.7f);
                puppets[slot].Raise(true);
                ready = slot + 1;
            }
            yield return Until(89.7f);
            game.ConfirmBuilding();
            yield return Until(90f);
            Finish();
        }

        // Where Graham stands to watch someone else's prop: back along the beam and off to the side.
        protected static Vector3 Watch(Vector3 prop, Vector3 beam, Vector3 across)
        {
            var eye = prop - Flat(beam).normalized * 0.9f + across * 1.3f;
            eye.y = 1.62f;
            return eye;
        }

        protected IEnumerator FadeIn(float seconds)
        {
            for (var t = 0f; t < seconds; t += Time.deltaTime)
            {
                film.Fade = 1f - t / seconds;
                yield return null;
            }
            film.Fade = 0f;
        }

        // ------------------------------------------------------------ hands and props

        // Graham's eyes are the camera: his hands follow it, and so does the headset (the build HUD hangs off it).
        // The game counts one real player in the editor; the HUD and the screen count the cast instead.
        void FollowEyes()
        {
            var eye = film.Camera.transform;
            graham.Follow(eye.position, eye.position + eye.forward * 2f);
            graham.Update(Time.deltaTime, eye);
            if (headset != null)
                headset.SetPositionAndRotation(eye.position, eye.rotation);
            // The HUD hangs high to clear a headset's tall view; the video's view is shorter, so bring it down.
            if (Game.Current != null && GameField<Canvas>(Game.Current, "buildHud") is Canvas hud && hud.transform.parent == headset)
            {
                // In the headset it's always there; in the video it only shows when Graham reaches for it (G13).
                hud.enabled = VideoTime >= 85.4f && VideoTime < 90f;
                var offset = new Vector3(0f, 0.32f, 1f);
                hud.transform.localPosition = offset;
                hud.transform.localRotation = Quaternion.LookRotation(offset);
            }

            var game = Game.Current;
            if (game == null)
                return;
            foreach (var name in new[] { "hudText", "buildHudText" })
                if (GameField<Text>(game, name) is Text text && text.text != null)
                    text.text = ReadyCount.Replace(text.text, $"{ready}/{Cast.Length} players ready");
            if (grahamConfirmed && GameField<Text>(game, "confirmLabel") is Text label)
                label.text = "CONFIRMED - WAITING";
        }

        protected static T GameField<T>(Game game, string name) where T : class
            => typeof(Game).GetField(name, Hidden)?.GetValue(game) as T;

        protected override void Update()
        {
            if (Game.Current != null && Game.Current.IsSpawned && Game.Current.IsLocallyPaused)
                KeepPlaying();
            var viewer = film != null && film.Camera != null ? film.Camera.transform : null;
            foreach (var puppet in puppets)
                if (!puppet.Pov)
                    puppet.Update(Time.deltaTime, viewer);
        }

        static void Tint(NetworkProp prop, string colorField, float amount)
        {
            var color = (Color)typeof(NetworkProp).GetField(colorField, Hidden).GetValue(prop);
            SetTintMethod.Invoke(prop, new object[] { color, amount });
        }

        // From the table into the beam, in an arc.
        IEnumerator Lift(DemoPuppet puppet, NetworkProp prop, Pose target, float seconds)
        {
            var from = new Pose(prop.transform.position, prop.transform.rotation);
            for (var t = 0f; t < seconds; t += Time.deltaTime)
            {
                var s = Mathf.SmoothStep(0f, 1f, t / seconds);
                prop.transform.SetPositionAndRotation(Vector3.Lerp(from.position, target.position, s) + Vector3.up * Mathf.Sin(s * Mathf.PI) * 0.25f,
                    Quaternion.Slerp(from.rotation, target.rotation, s));
                puppet.HoldAt(prop.transform.position);
                yield return null;
            }
            prop.transform.SetPositionAndRotation(target.position, target.rotation);
            puppet.HoldAt(target.position);
        }

        // A dev picks a prop off the table at a set time and holds it at its spot in the beam (still holding after).
        IEnumerator Bring(DemoPuppet puppet, NetworkProp prop, Pose target, float at)
        {
            yield return Until(at);
            puppet.Busy = true;
            yield return puppet.Reach(prop.transform.position, 0.45f);
            prop.HasBeenInteractedWith.Value = true;
            var reachFrom = target.position + Flat(StandingSpot(puppet.Slot) - target.position).normalized * 0.55f;
            var walk = StartCoroutine(puppet.WalkTo(reachFrom, target.position, 1.1f));
            yield return Lift(puppet, prop, target, 1.6f);
            yield return walk;
        }

        IEnumerator Release(DemoPuppet puppet)
        {
            puppet.Busy = true;
            yield return puppet.Reach(puppet.RestHand, 0.4f);
            puppet.Busy = false;
        }

        // Held still, the prop warms to yellow over two seconds and locks.
        IEnumerator Confirm(DemoPuppet puppet, NetworkProp prop)
        {
            const float hold = 2f;
            for (var t = 0f; t < hold; t += Time.deltaTime)
            {
                Tint(prop, "confirmingColor", t / hold);
                yield return null;
            }
            Tint(prop, "confirmingColor", 0f);
            prop.Locked.Value = true;
            yield return Release(puppet);
        }

        // Slides the prop along the beam toward the lens (its drawing grows), then away (it shrinks), then back.
        IEnumerator Swell(DemoPuppet puppet, NetworkProp prop, Pose target)
        {
            (float to, float seconds)[] legs = { (0.62f, 2f), (1.4f, 2.3f), (1f, 1.5f) };
            var k = 1f;
            foreach (var (to, seconds) in legs)
            {
                var from = k;
                for (var t = 0f; t < seconds; t += Time.deltaTime)
                {
                    k = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / seconds));
                    prop.transform.position = lens + (target.position - lens) * k;
                    puppet.HoldAt(prop.transform.position);
                    yield return null;
                }
                k = to;
            }
            prop.transform.position = target.position;
        }

        // Shoves the prop into another; it shows red while they overlap, then goes back to its own spot.
        IEnumerator Push(DemoPuppet puppet, NetworkProp prop, Pose target, Vector3 into)
        {
            var inside = Vector3.Lerp(target.position, into, 0.85f);
            // Red from the moment it touches until it's clear again (the game's own check, plus a floor so the shot reads).
            var red = false;
            var pushing = true;
            IEnumerator Slide(Vector3 from, Vector3 to, float seconds)
            {
                for (var t = 0f; t < seconds; t += Time.deltaTime)
                {
                    prop.transform.position = Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / seconds));
                    puppet.HoldAt(prop.transform.position);
                    Tint(prop, "overlappingColor", red ? 1f : 0f);
                    yield return null;
                }
            }
            IEnumerator CheckOverlap()
            {
                while (pushing)
                {
                    red = prop.OverlapsAnotherProp() || Vector3.Distance(prop.transform.position, inside) < 0.12f;
                    yield return null;
                }
            }
            StartCoroutine(CheckOverlap());
            yield return Slide(target.position, inside, 0.6f);
            yield return Slide(inside, inside, 1.3f);
            yield return Slide(inside, target.position, 0.7f);
            pushing = false;
            Tint(prop, "overlappingColor", 0f);
        }

        // Graham's hand presses the HUD's DONE BUILDING (the real press would start the race at once with one player).
        IEnumerator PressConfirm(Game game)
        {
            var button = GameField<Button>(game, "confirmButton");
            if (button == null)
                yield break;
            var rect = (RectTransform)button.transform;
            var face = rect.TransformPoint(rect.rect.center);
            var toward = (face - film.Camera.transform.position).normalized;
            graham.Busy = true;
            yield return graham.Reach(face - toward * 0.15f, 0.4f);
            yield return graham.Reach(face - toward * 0.02f, 0.12f);
            var graphic = button.targetGraphic;
            var normal = graphic.color;
            graphic.color = normal * button.colors.pressedColor;
            yield return graham.Reach(face - toward * 0.15f, 0.15f);
            graphic.color = normal;
            yield return graham.Reach(graham.RestHand, 0.4f);
            graham.Busy = false;
        }
    }
}
#endif
