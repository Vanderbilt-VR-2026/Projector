#if UNITY_EDITOR
using System.Collections;
using UnityEngine;

namespace Projector.Demo
{
    // Films the pitch's look under the hood (24 s, cut into the stage scene at 1:25.4, before DONE BUILDING), in
    // Kevin's eyes with the course built and waiting. Timed to the voice kit:
    //   0 s   T01 "Here's the trick: every face the lens can see..."   from behind the lens, down the beam; the plank tilts
    //   8 s   T02 "There's no resize code..."                          Kevin's hand draws the block toward the lens and back
    //   16 s  T03 "The beam glows softly..."                           the cone of light from the side
    // Editor only: Projector > Record Pitch Tech.
    public class PitchTechDirector : PitchStageDirector
    {
        const float End = 24f;
        protected override float ClipFrom => 0f;

        protected override IEnumerator Run()
        {
            yield return SetUp();

            // The course is in: everything on its spot and locked.
            for (var i = 0; i < PitchCourse.Length; i++)
            {
                props[i].HasBeenInteractedWith.Value = true;
                props[i].transform.SetPositionAndRotation(targets[i].position, targets[i].rotation);
                props[i].Locked.Value = true;
            }
            var screen = ScreenCenter();
            for (var slot = 1; slot < puppets.Count; slot++)
                puppets[slot].StandAt(StandingSpot(slot), screen);

            // ---- T01 (0 s): how a prop is cast. Behind the lens, looking down the beam; the plank tilts and its
            // drawing follows.
            var plankDrawing = WallPoint(new Vector2(-9.7f, 2f));
            var beam = (plankDrawing - lens).normalized;
            var side = Vector3.Cross(Vector3.up, beam).normalized;
            // From the side of the beam, so the lens, the plank and its drawing are all in the frame.
            var away = Vector3.Dot(StandingSpot(1) - lens, side) > 0f ? -side : side;
            var plank = targets[Plank].position;
            var look = Vector3.Lerp(plank, plankDrawing, 0.4f);
            var plankEye = plank - beam * 1.1f + away * 1.9f;
            plankEye.y = plank.y + 0.45f;
            film.Cut(plankEye, look, 62f);
            film.Move(plankEye + beam * 0.5f, look, 58f, 7.6f);
            // The others wait at the table, out of these close shots (their name tags would cross the captions).
            for (var slot = 1; slot < puppets.Count; slot++)
                puppets[slot].SetVisible(false);
            props[Plank].Locked.Value = false;
            yield return Until(0.8f);
            film.Caption("What the lens sees is drawn, and becomes a platform");
            var tiltFrom = Time.time;
            while (VideoTime < 7.4f)
            {
                var angle = Mathf.Sin((Time.time - tiltFrom) * 1.6f) * 14f * Mathf.Clamp01((Time.time - tiltFrom) / 0.6f);
                props[Plank].transform.rotation = Quaternion.AngleAxis(angle, beam) * targets[Plank].rotation;
                yield return null;
            }
            props[Plank].transform.SetPositionAndRotation(targets[Plank].position, targets[Plank].rotation);
            props[Plank].Locked.Value = true;
            film.Caption(null);

            // ---- T02 (8 s): no resize code, just perspective. Kevin's hand draws the block toward the lens (bigger)
            // and back past its spot (smaller).
            yield return Until(8f);
            var block = targets[Block].position;
            var blockDrawing = WallPoint(new Vector2(-8.5f, 6.3f));
            var blockBeam = (blockDrawing - lens).normalized;
            var blockSide = Vector3.Cross(Vector3.up, blockBeam).normalized;
            // Just behind and below the block (it hangs high), looking up past it at its drawing.
            var eye = block - blockBeam * 0.8f + blockSide * 0.35f;
            eye.y = Mathf.Clamp(block.y - 0.15f, 1.35f, 2f);
            film.Cut(eye, Vector3.Lerp(block, blockDrawing, 0.2f), 66f);
            props[Block].Locked.Value = false;
            yield return Until(8.4f);
            kevin.Busy = true;
            yield return kevin.Reach(block, 0.45f);
            yield return Until(8.8f);
            film.Caption("Nearer the lens, bigger on the screen");
            (float to, float seconds)[] legs = { (0.62f, 2f), (1.4f, 2.3f), (1f, 1.5f) };
            var k = 1f;
            foreach (var (to, seconds) in legs)
            {
                var from = k;
                for (var t = 0f; t < seconds; t += Time.deltaTime)
                {
                    k = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t / seconds));
                    props[Block].transform.position = lens + (block - lens) * k;
                    kevin.HoldAt(props[Block].transform.position);
                    yield return null;
                }
                k = to;
            }
            props[Block].transform.position = block;
            props[Block].Locked.Value = true;
            yield return kevin.Reach(kevin.RestHand, 0.4f);
            kevin.Busy = false;
            yield return Until(15.4f);
            film.Caption(null);

            // ---- T03 (16 s): the soft beam, from the side: a glow with no hard edges, its light baked in the room.
            yield return Until(16f);
            var across = away;
            for (var slot = 1; slot < puppets.Count; slot++)
                puppets[slot].SetVisible(true);
            var high = Vector3.up * 0.35f;
            film.Cut(Vector3.Lerp(lens, screen, 0.25f) + across * 4.2f + high, Vector3.Lerp(lens, screen, 0.42f), 62f);
            film.Move(Vector3.Lerp(lens, screen, 0.45f) + across * 4.2f + high, Vector3.Lerp(lens, screen, 0.6f), 62f, 7.8f);
            yield return Until(16.8f);
            film.Caption("A soft beam, light baked in: free on Quest 3");
            yield return Until(23.4f);
            film.Caption(null);
            yield return Until(End);
            Finish();
        }
    }
}
#endif
