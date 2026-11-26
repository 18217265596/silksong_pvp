using System;
using UnityEngine;

namespace SilkDuel
{
    internal static class DuelImpact
    {
        private const string NeedleImpactPrefabName = "Slash Impact R";
        private static GameObject needleImpact;

        internal static event Action<Transform, Vector2> NeedleContactPlayed;

        internal static void PlayNeedleContact(HitInstance hit, Collider2D target)
        {
            if (!target || !hit.Source || !hit.IsNailDamage || hit.RepresentingTool) return;
            var slash = hit.Source.GetComponentInParent<NailSlash>();
            if (!slash) return;

            Vector2 contact = target.ClosestPoint(slash.transform.position);
            var blade = slash.GetComponent<PolygonCollider2D>();
            if (blade && blade.isActiveAndEnabled)
            {
                ColliderDistance2D overlap = blade.Distance(target);
                if (overlap.isValid && overlap.isOverlapped)
                    contact = (overlap.pointA + overlap.pointB) * .5f;
            }
            PlayNeedleContact(hit, target, contact);
        }

        internal static void PlayNeedleContact(HitInstance hit, Collider2D target, Vector2 contact)
        {
            if (!target || !hit.IsNailDamage || hit.RepresentingTool) return;
            // The enemy slash impact is a separate prefab from HeroController's
            // mask damage burst. Use the native pooled visual at the contact.
            if (!needleImpact)
                foreach (var animator in Resources.FindObjectsOfTypeAll<tk2dSpriteAnimator>())
                    if (animator.name == NeedleImpactPrefabName && !animator.transform.parent &&
                        !animator.gameObject.scene.IsValid())
                    {
                        needleImpact = animator.gameObject;
                        break;
                    }
            if (!needleImpact) return;

            float rotation = UnityEngine.Random.Range(-20f, 20f);
            float scaleX = 1.7f;
            switch (hit.GetActualHitDirection(target.transform, HitInstance.TargetType.Regular))
            {
                case HitInstance.HitDirection.Left: scaleX = -scaleX; break;
                case HitInstance.HitDirection.Up: rotation += 90f; break;
                case HitInstance.HitDirection.Down: rotation = 180f - hit.GetOverriddenDirection(target.transform, HitInstance.TargetType.Regular); break;
            }
            var position = new Vector3(contact.x, contact.y, target.transform.position.z - .02f);
            var effect = needleImpact.Spawn(position, Quaternion.Euler(0f, 0f, rotation));
            effect.transform.localScale = new Vector3(scaleX, 1.7f, 1.7f);
            var played = NeedleContactPlayed;
            if (played != null) played(target.transform, contact);
        }
    }
}
