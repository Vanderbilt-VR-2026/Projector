#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using System.Reflection;
using Projector.Gameplay;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Projector.Demo
{
    // A player's avatar with no headset behind it, for the recorded videos (editor only): the game's avatar model in
    // any color, stood, walked, turned and posed by a script.
    public class DemoPuppet
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        public readonly int Slot;
        // While busy, the right hand goes exactly where HoldAt/Reach put it.
        public bool Busy;
        // Grows the name above the head, for shots where it would otherwise be too small to read.
        public float LabelScale = 1f;
        Vector3 labelSize = Vector3.one;
        readonly GameObject root;
        readonly Transform head, body, leftHand, rightHand, label;
        Vector3 standing;
        Vector3 lookAt;
        Vector3 hand;
        bool raised;
        bool waving;
        Vector3? pointAt;
        float bob;

        // First person: only the hands show, held low in front of the eyes, as a headset wearer sees their own.
        public bool Pov { get; private set; }

        public Vector3 Standing => standing;
        public Vector3 RestHand => Pov
            ? Eyes + Forward * 0.5f + Right * 0.2f + Vector3.down * 0.26f
            : standing + Vector3.up * 0.95f + Forward * 0.25f + Right * 0.2f;
        public Vector3 Eyes => standing + Vector3.up * 1.62f;
        Vector3 Forward => Flat(lookAt - standing).sqrMagnitude > 0.001f ? Flat(lookAt - standing).normalized : Vector3.forward;
        Vector3 Right => Vector3.Cross(Vector3.up, Forward);

        public DemoPuppet(int slot, string name, Vector3 spot) : this(slot, name, spot, PlayerColors.Get(slot)) { }

        public DemoPuppet(int slot, string name, Vector3 spot, Color color)
        {
            Slot = slot;
            var prefab = Resources.Load<GameObject>("NetworkPrefabs/Player Avatar");
            root = Object.Instantiate(prefab);
            root.SetActive(false);
            root.name = "Demo Player " + name;

            var identity = root.GetComponent<PlayerIdentity>();
            var tinted = (Renderer[])typeof(PlayerIdentity).GetField("tinted", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(identity);
            var nameText = (Text)typeof(PlayerIdentity).GetField("nameLabel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(identity);
            foreach (var behaviour in root.GetComponentsInChildren<NetworkBehaviour>(true))
                Object.DestroyImmediate(behaviour);
            foreach (var networkObject in root.GetComponentsInChildren<NetworkObject>(true))
                Object.DestroyImmediate(networkObject);

            var block = new MaterialPropertyBlock();
            block.SetColor(BaseColorId, color);
            foreach (var target in tinted)
                if (target != null)
                    target.SetPropertyBlock(block);
            if (nameText != null)
            {
                nameText.text = name;
                nameText.color = color;
                // A dark edge so the name reads over light backgrounds (posters, the screen).
                var outline = nameText.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
                outline.effectDistance = new Vector2(1.5f, -1.5f);
            }

            head = Find(root.transform, "Head");
            body = Find(root.transform, "Body");
            leftHand = Find(root.transform, "Left Hand");
            rightHand = Find(root.transform, "Right Hand");
            label = Find(root.transform, "Name Label");
            if (label != null)
                labelSize = label.localScale;
            root.SetActive(true);

            standing = spot;
            lookAt = new Vector3(spot.x, 1.2f, spot.z + 1f);
            hand = RestHand;
            bob = slot * 1.7f;
        }

        static Transform Find(Transform root, string name)
            => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == name);

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v;
        }

        public void StandAt(Vector3 spot, Vector3 look)
        {
            standing = spot;
            lookAt = look;
            hand = RestHand;
        }

        public void LookAt(Vector3 point) => lookAt = point;

        public void SetVisible(bool visible) => root.SetActive(visible);

        // Turns this puppet into the camera's own hands: hides everything else and follows the eyes from then on
        // (call Follow every frame, after the camera moves).
        public void MakePov()
        {
            Pov = true;
            foreach (var part in new[] { head, body, label })
                if (part != null)
                    part.gameObject.SetActive(false);
        }

        public void Follow(Vector3 eyes, Vector3 look)
        {
            standing = eyes + Vector3.down * 1.62f;
            lookAt = look;
        }

        // Both hands up in front, as if pressing a button in the HUD.
        public void Raise(bool up) => raised = up;

        // Right hand up beside the head, waving.
        public void Wave(bool on) => waving = on;

        // Right arm out toward a point (null to drop it).
        public void Point(Vector3? point) => pointAt = point;

        public void HoldAt(Vector3 point)
        {
            hand = point + Flat(standing - point).normalized * 0.06f;
            lookAt = point;
        }

        public IEnumerator Reach(Vector3 point, float seconds)
        {
            var from = hand;
            lookAt = point;
            for (var t = 0f; t < seconds; t += Time.deltaTime)
            {
                hand = Vector3.Lerp(from, point, Mathf.SmoothStep(0f, 1f, t / seconds));
                yield return null;
            }
            hand = point;
        }

        public IEnumerator WalkTo(Vector3 spot, Vector3 look, float speed = 1.3f)
        {
            spot.y = 0f;
            lookAt = look;
            while (Vector3.Distance(standing, spot) > 0.02f)
            {
                standing = Vector3.MoveTowards(standing, spot, speed * Time.deltaTime);
                yield return null;
            }
        }

        public void Update(float deltaTime, Transform viewer)
        {
            if (head == null)
                return;
            bob += deltaTime;
            var eyes = standing + Vector3.up * (1.62f + (Pov ? 0f : Mathf.Sin(bob * 1.3f) * 0.01f));
            var look = lookAt - eyes;
            if (Pov)
                look = Forward;
            head.SetPositionAndRotation(eyes, Quaternion.LookRotation(look.sqrMagnitude > 0.001f ? look : Forward));

            var yaw = Quaternion.LookRotation(Forward);
            if (body != null)
                body.SetPositionAndRotation(eyes + Vector3.down * 0.2f + yaw * Vector3.back * 0.07f, yaw);

            var ease = 1f - Mathf.Exp(-12f * deltaTime);
            var restLeft = RestHand - Right * 0.4f;
            var leftTarget = raised ? eyes + Forward * 0.45f - Right * 0.15f + Vector3.down * 0.15f : restLeft;
            if (leftHand != null)
                leftHand.SetPositionAndRotation(Vector3.Lerp(leftHand.position, leftTarget, ease), yaw);
            if (rightHand != null)
            {
                Vector3 target;
                if (Busy)
                    target = hand;
                else if (raised)
                    target = eyes + Forward * 0.5f + Right * 0.15f;
                else if (waving)
                    target = eyes + Right * (0.32f + Mathf.Sin(bob * 9f) * 0.08f) + Vector3.up * 0.12f + Forward * 0.12f;
                else if (pointAt.HasValue)
                    target = eyes + Vector3.down * 0.2f + (pointAt.Value - (eyes + Vector3.down * 0.2f)).normalized * 0.6f;
                else
                    target = RestHand;
                rightHand.SetPositionAndRotation(Busy ? target : Vector3.Lerp(rightHand.position, target, ease), yaw);
            }
            if (label != null)
            {
                label.localScale = labelSize * LabelScale;
                label.position = eyes + Vector3.up * (0.2f + 0.08f * LabelScale);
                if (viewer != null)
                    label.rotation = Quaternion.LookRotation(label.position - viewer.position);
            }
        }
    }
}
#endif
