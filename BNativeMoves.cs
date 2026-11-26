using System.Reflection;
using UnityEngine;

namespace SilkDuel
{
    // Read the loaded hero's authored assets. B never activates its attack objects
    // or changes the configuration of A's controller, animator, or colliders.
    internal sealed class BNativeMoves
    {
        private static readonly FieldInfo ConfigGroups = typeof(HeroController).GetField(
            "configs", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo BaseSlashScale = typeof(NailAttackBase).GetField(
            "scale", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly HeroController hero;
        private readonly HeroController.ConfigGroup[] groups;
        private readonly tk2dSpriteAnimation baseLibrary;
        private HeroControllerConfig config;
        private ToolCrest crest;
        private Needle normal, alternate;

        internal struct Needle
        {
            internal tk2dSpriteAnimationClip Clip, SwingEffect;
            internal tk2dSpriteAnimation SwingLibrary;
            internal tk2dBaseSprite SwingArt;
            internal AudioSource SwingAudio;
            internal Vector3 SwingPosition, SwingScale;
            internal Quaternion SwingRotation;
            internal float Duration, Cooldown, Reach, Radius, VerticalOffset;
            internal Vector2[][] Paths, ClashPaths;

            // Each path is in Hero_Hornet root coordinates, including the slash
            // object's authored offset and scale. B's facing is its root scale.
            internal bool HitboxContains(Transform body, Vector2 worldPoint, bool flip = false)
            {
                return Contains(Paths, body, worldPoint, flip);
            }

            internal bool ClashContains(Transform body, Vector2 worldPoint)
            {
                return Contains(ClashPaths, body, worldPoint, false);
            }

            private static bool Contains(Vector2[][] paths, Transform body, Vector2 worldPoint, bool flip)
            {
                if (paths == null) return false;
                Vector2 point = body.InverseTransformPoint(
                    new Vector3(worldPoint.x, worldPoint.y, body.position.z));
                if (flip) point.x = -point.x;
                foreach (Vector2[] path in paths)
                {
                    bool inside = false;
                    for (int i = 0, previous = path.Length - 1; i < path.Length; previous = i++)
                    {
                        Vector2 a = path[previous];
                        Vector2 b = path[i];
                        if ((a.y > point.y) == (b.y > point.y)) continue;
                        if (point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                            inside = !inside;
                    }
                    if (inside) return true;
                }
                return false;
            }
        }

        internal BNativeMoves(HeroController hero)
        {
            this.hero = hero;
            groups = (HeroController.ConfigGroup[])ConfigGroups.GetValue(hero);
            baseLibrary = hero.AnimCtrl.animator.Library;
        }

        internal void SetCrest(ToolCrest selected)
        {
            if (config && crest == selected) return;
            crest = selected;
            HeroController.ConfigGroup match = groups[0];
            HeroControllerConfig expected = selected ? selected.HeroConfig : null;
            if (expected)
                foreach (HeroController.ConfigGroup group in groups)
                    if (group.Config == expected) { match = group; break; }

            config = expected ? expected : match.Config;
            NailSlash primary = match.NormalSlash ? match.NormalSlash : groups[0].NormalSlash;
            NailSlash secondary = match.AlternateSlash;
            // The native controller toggles altAttack before its body animator
            // resolves Slash/SlashAlt. Pair each pose with its native effect.
            normal = ReadNeedle(primary, secondary ? "SlashAlt" : "Slash");
            alternate = secondary ? ReadNeedle(secondary, "Slash") : normal;
        }

        internal tk2dSpriteAnimationClip GetClip(string name)
        {
            return (config ? config.GetAnimationClip(name) : null) ?? baseLibrary.GetClipByName(name);
        }

        internal Needle GetNeedle(bool useAlternate)
        {
            return useAlternate ? alternate : normal;
        }

        private Needle ReadNeedle(NailSlash slash, string name)
        {
            float duration = config.AttackDuration;
            var needle = new Needle
            {
                Clip = GetClip(name) ?? GetClip("Slash"),
                Duration = duration,
                Cooldown = Mathf.Max(duration, config.AttackCooldownTime),
                Reach = 2.25f,
                Radius = .48f,
                VerticalOffset = .15f
            };
            if (!slash) return needle;

            Transform source = slash.transform;
            // NailAttackBase.scale is serialized, including for unopened crests.
            Vector3 scale = (Vector3)BaseSlashScale.GetValue(slash);
            if (scale.z == 0f) scale.z = source.localScale.z;
            Matrix4x4 parentToBody = hero.transform.worldToLocalMatrix * source.parent.localToWorldMatrix;
            Matrix4x4 toBody = parentToBody * Matrix4x4.TRS(source.localPosition, source.localRotation, scale);
            needle.SwingPosition = parentToBody.MultiplyPoint3x4(source.localPosition);
            needle.SwingScale = Vector3.Scale(parentToBody.lossyScale, scale);
            needle.SwingRotation = Quaternion.Inverse(hero.transform.rotation) * source.rotation;
            needle.SwingArt = slash.GetComponent<tk2dBaseSprite>();
            needle.SwingAudio = slash.GetComponent<AudioSource>();

            var animator = slash.GetComponent<tk2dSpriteAnimator>();
            tk2dSpriteAnimationClip effect = animator ? animator.GetClipByName(slash.animName) : null;
            if (effect != null && effect.fps > 0f)
            {
                needle.SwingLibrary = animator.Library;
                needle.SwingEffect = effect;
            }

            var collision = slash.GetComponent<PolygonCollider2D>();
            if (collision && collision.pathCount > 0) ReadHitbox(toBody, collision, ref needle);
            needle.ClashPaths = needle.Paths;
            Transform clash = source.Find("Clash Tink");
            var clashCollider = clash ? clash.GetComponent<PolygonCollider2D>() : null;
            if (clashCollider && clashCollider.pathCount > 0)
            {
                Matrix4x4 clashToBody = toBody * Matrix4x4.TRS(clash.localPosition, clash.localRotation, clash.localScale);
                needle.ClashPaths = ReadPaths(clashToBody, clashCollider);
            }
            return needle;
        }

        private void ReadHitbox(Matrix4x4 toBody, PolygonCollider2D collider, ref Needle needle)
        {
            float forward = 0f;
            float low = float.PositiveInfinity, high = float.NegativeInfinity;
            needle.Paths = ReadPaths(toBody, collider);
            foreach (Vector2[] path in needle.Paths)
            {
                foreach (Vector2 point in path)
                {
                    forward = Mathf.Max(forward, -point.x);
                    low = Mathf.Min(low, point.y);
                    high = Mathf.Max(high, point.y);
                }
            }

            Vector3 scale = hero.transform.lossyScale;
            needle.Reach = forward * Mathf.Abs(scale.x);
            needle.Radius = (high - low) * .5f * Mathf.Abs(scale.y);
            needle.VerticalOffset = (high + low) * .5f * scale.y;
        }

        private static Vector2[][] ReadPaths(Matrix4x4 toBody, PolygonCollider2D collider)
        {
            var paths = new Vector2[collider.pathCount][];
            for (int i = 0; i < paths.Length; i++)
            {
                Vector2[] path = collider.GetPath(i);
                for (int point = 0; point < path.Length; point++)
                    path[point] = toBody.MultiplyPoint3x4(path[point] + collider.offset);
                paths[i] = path;
            }
            return paths;
        }
    }
}
