using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal sealed class DuelParry
    {
        private static readonly PropertyInfo PlayerSlash = AccessTools.Property(typeof(HeroController), "SlashComponent");
        private const int Terrain = (1 << (int)PhysLayers.TERRAIN) | (1 << (int)PhysLayers.SOFT_TERRAIN);
        private readonly PracticeDummy opponent;
        private readonly HeroController hero;
        private readonly List<Vector2> playerPath = new List<Vector2>();
        private NailSlash cachedSlash, parriedSlash;
        private PolygonCollider2D playerBlade;
        private int parriedSwing = -1;

        internal int Count { get; private set; }
        internal Vector2 LastContact { get; private set; }

        internal DuelParry(PracticeDummy opponent, HeroController hero)
        {
            this.opponent = opponent;
            this.hero = hero;
        }

        internal void ResetRound()
        {
            parriedSlash = null;
            parriedSwing = -1;
            Count = 0;
            LastContact = Vector2.zero;
        }

        internal bool IsPlayerNeedle(HitInstance hit)
        {
            if (!hit.Source || hit.RepresentingTool || !hero || !hit.Source.transform.IsChildOf(hero.transform)) return false;
            return hit.Source.GetComponentInParent<NailSlash>();
        }

        internal bool AlreadyClashed(HitInstance hit)
        {
            return parriedSlash && parriedSwing == hero.cState.attackCount && hit.Source && !hit.RepresentingTool &&
                hit.Source.transform.IsChildOf(parriedSlash.transform);
        }

        internal bool TryClash(BNativeMoves.Needle needle)
        {
            if (!hero || needle.ClashPaths == null || hero.cState.attackCount == parriedSwing) return false;
            var slash = (NailSlash)PlayerSlash.GetValue(hero, null);
            if (!slash || !slash.isActiveAndEnabled) return false;
            if (slash != cachedSlash)
            {
                cachedSlash = slash;
                var tink = slash.transform.Find("Clash Tink");
                playerBlade = tink ? tink.GetComponent<PolygonCollider2D>() : null;
                if (!playerBlade) playerBlade = slash.GetComponent<PolygonCollider2D>();
            }
            if (!playerBlade || !playerBlade.isActiveAndEnabled) return false;
            Vector2 point;
            if (!Overlap(needle, out point)) return false;

            // Native damage callbacks and the B fixed update can observe the same swing in either order.
            parriedSwing = hero.cState.attackCount;
            parriedSlash = slash;
            LastContact = point;
            Count++;
            var effect = GlobalSettings.Effects.NailClashParryEffect;
            if (effect) effect.Spawn(point, Quaternion.identity);
            GlobalSettings.Effects.NailClashParrySound.SpawnAndPlayOneShot(GlobalSettings.Audio.DefaultAudioSourcePrefab, point);
            GlobalSettings.Effects.NailClashTinkShake.DoShake(opponent, true);
            float away = opponent.transform.position.x - hero.transform.position.x;
            if (Mathf.Abs(away) < .01f) away = hero.cState.facingRight ? 1f : -1f;
            if (away > 0f) hero.RecoilLeft();
            else hero.RecoilRight();
            opponent.ParryRecoil(away, hero.RECOIL_HOR_VELOCITY, hero.RECOIL_HOR_STEPS);
            return true;
        }

        private bool Overlap(BNativeMoves.Needle needle, out Vector2 contact)
        {
            contact = Vector2.zero;
            var bSpace = opponent.transform;
            Vector2 middle = (hero.transform.position + bSpace.position) * .5f;
            if (playerBlade.OverlapPoint(middle) && needle.ClashContains(bSpace, middle) && HasLineOfSight(middle))
            {
                contact = middle;
                return true;
            }
            var aToB = bSpace.worldToLocalMatrix * playerBlade.transform.localToWorldMatrix;
            for (int index = 0; index < playerBlade.pathCount; index++)
            {
                playerBlade.GetPath(index, playerPath);
                for (int i = 0; i < playerPath.Count; i++)
                    playerPath[i] = aToB.MultiplyPoint3x4(playerPath[i] + playerBlade.offset);

                // Crossing blade edges and both forms of full containment matter at point-blank range.
                foreach (var b in needle.ClashPaths)
                {
                    for (int a = 0; a < playerPath.Count; a++)
                    {
                        var from = playerPath[a];
                        var to = playerPath[(a + 1) % playerPath.Count];
                        for (int j = 0; j < b.Length; j++)
                        {
                            Vector2 p;
                            if (!Intersect(from, to, b[j], b[(j + 1) % b.Length], out p)) continue;
                            contact = bSpace.TransformPoint(p);
                            if (HasLineOfSight(contact)) return true;
                        }
                    }
                    foreach (var vertex in b)
                    {
                        contact = bSpace.TransformPoint(vertex);
                        if (playerBlade.OverlapPoint(contact) && HasLineOfSight(contact)) return true;
                    }
                }
                foreach (var vertex in playerPath)
                {
                    contact = bSpace.TransformPoint(vertex);
                    if (needle.ClashContains(bSpace, contact) && HasLineOfSight(contact)) return true;
                }
            }
            return false;
        }

        private bool HasLineOfSight(Vector2 contact)
        {
            return !Physics2D.Linecast(hero.transform.position, contact, Terrain) &&
                !Physics2D.Linecast(opponent.transform.position, contact, Terrain);
        }

        private static bool Intersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 at)
        {
            at = a;
            Vector2 ab = b - a, cd = d - c, delta = c - a;
            float cross = ab.x * cd.y - ab.y * cd.x;
            if (Mathf.Abs(cross) < 0.000001f)
            {
                float lengthSquared = ab.sqrMagnitude;
                if (lengthSquared < 0.000001f || Mathf.Abs(delta.x * ab.y - delta.y * ab.x) > 0.000001f) return false;
                float cAlong = Vector2.Dot(delta, ab) / lengthSquared;
                float dAlong = Vector2.Dot(d - a, ab) / lengthSquared;
                float start = Mathf.Max(0f, Mathf.Min(cAlong, dAlong));
                float end = Mathf.Min(1f, Mathf.Max(cAlong, dAlong));
                if (end < start) return false;
                at = a + ab * ((start + end) * .5f);
                return true;
            }
            float t = (delta.x * cd.y - delta.y * cd.x) / cross;
            float u = (delta.x * ab.y - delta.y * ab.x) / cross;
            if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
            at = a + t * ab;
            return true;
        }
    }
}
