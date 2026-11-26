using System;
using System.Collections.Generic;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal sealed class BCombatActions
    {

        private const float RingTimeWithoutImpact = 0.7f;
        private const float RingTerrainRadius = 0.29f;
        private const float RingSearchRange = 16.28f;
        private const int RingImpacts = 3;
        private enum Action { None, Needle, Pin, Ring, Cogfly, Spear, Sphere }

        private static BCombatActions incomingBHit;
        private int pendingDamageMasks;
        private int needleMasks;
        private int focusHits;
        private float rageUntil;
        private string CrestId { get { return owner.Loadout.Crest ? owner.Loadout.Crest.name : string.Empty; } }
        internal bool CanBindAtFullHealth { get { return CrestId == DuelDamageRules.Beast; } }

        private readonly PracticeDummy owner;
        private readonly ArenaRuntime arena;
        private readonly HeroController hero;
        private readonly Collider2D heroBody;
        private readonly BoxCollider2D heroHurtbox;
        private readonly DuelParry parry;
        private readonly AudioSource audio;
        private readonly RaycastHit2D[] terrainHits = new RaycastHit2D[1];
        private readonly ContactFilter2D terrain;
        private readonly List<Shot> shots = new List<Shot>();

        private Action pending;
        private ToolItem pendingTool;
        private BNativeMoves.Needle pendingNeedle;
        private bool alternateNeedle;
        private float elapsed;
        private float activationAt;
        private int needleAnimationEvents;
        private bool needleResolved;
        private float readyAt;
        private int facing;
        private bool knockout;
        private GameObject needleEffect;
        private tk2dSpriteAnimator needleAnimator;

        internal int NeedleUses { get; private set; }
        internal int ToolUses { get; private set; }
        internal int SkillUses { get; private set; }
        internal int HitsOnHero { get; private set; }
        internal int NeedleHits { get; private set; }
        internal int ParryCount { get { return parry.Count; } }
        internal Vector2 LastParryPoint { get { return parry.LastContact; } }
        internal bool HasActiveNeedle
        {
            get { return pending == Action.Needle && needleAnimator && needleAnimationEvents == 1 && !needleResolved; }
        }
        internal int ToolHits { get; private set; }
        internal int SkillHits { get; private set; }
        internal bool Ready { get { return pending == Action.None && elapsed >= readyAt; } }
        internal bool WindingUp { get { return pending != Action.None; } }
        internal int ProjectileCount { get { return shots.Count; } }
        internal float NeedleReach { get { return owner.Moves.GetNeedle(alternateNeedle).Reach; } }

        internal BCombatActions(PracticeDummy unit, ArenaRuntime runtime, HeroController player, int groundMask)
        {
            owner = unit;
            arena = runtime;
            hero = player;
            heroBody = player.GetComponent<Collider2D>();
            heroHurtbox = player.heroBox ? player.heroBox.GetComponent<BoxCollider2D>() : null;
            parry = new DuelParry(owner, player);
            audio = unit.GetComponent<AudioSource>();
            terrain = new ContactFilter2D();
            terrain.SetLayerMask(groundMask);
            terrain.useTriggers = false;
        }

        internal static bool SupportsTool(ToolItem tool)
        {
            return tool && (tool.name == BSettings.StraightPin || tool.name == BSettings.ShakraRing ||
                tool.name == PracticeDummy.CogflyToolName);
        }

        internal static bool SupportsSkill(ToolItem tool)
        {
            return tool && (tool.name == BSettings.SilkSpear || tool.name == BSettings.ThreadSphere);
        }

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(PlayerData), "TakeHealth",
                new[] { typeof(int), typeof(bool), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(BCombatActions), "KeepHeroInPracticeRound"));
        }

        private static void KeepHeroInPracticeRound(PlayerData __instance, ref int amount)
        {
            if (!DuelPlugin.ArenaActive || __instance != PlayerData.instance || amount <= 0) return;
            if (incomingBHit == null)
            {
                amount = DuelDamageRules.StandardMasks;
                return;
            }
            if (incomingBHit.pendingDamageMasks > 0)
            {
                // Fix the direct hit after native modifiers. Overflow from blue health keeps its remainder.
                amount = incomingBHit.pendingDamageMasks;
                incomingBHit.pendingDamageMasks = 0;
            }
            int health = __instance.health == __instance.maxHealth ? __instance.CurrentMaxHealth : __instance.health;
            int total = health + Mathf.Max(0, __instance.healthBlue);
            if (health <= 0 || amount < total) return;
            var fracturedMask = GlobalSettings.Gameplay.FracturedMaskTool;
            if (fracturedMask && fracturedMask.IsEquipped && fracturedMask.SavedData.AmountLeft > 0) return;
            // Let the native hit perform its usual damage/recoil while keeping the duel in this scene.
            amount = total - 1;
            incomingBHit.knockout = true;
        }

        internal bool UseNeedle(int direction)
        {
            if (!Ready || knockout) return false;
            pendingNeedle = owner.Moves.GetNeedle(alternateNeedle);
            var swing = pendingNeedle.SwingEffect;
            if (!pendingNeedle.SwingArt || swing == null || swing.frames.Length == 0) return false;
            if (!Begin(Action.Needle, null, direction, 0f, pendingNeedle.Cooldown)) return false;
            alternateNeedle = !alternateNeedle;
            needleAnimationEvents = 0;
            needleResolved = false;
            needleMasks = 0;
            owner.BeginCombatAnimation(pendingNeedle.Clip, direction, pendingNeedle.Duration);
            PlayNeedleEffect(pendingNeedle);
            return true;
        }

        internal bool CanReachNeedle(int direction)
        {
            Vector2 contact;
            return NeedleContact(owner.Moves.GetNeedle(alternateNeedle), direction, out contact);
        }

        internal bool UseTool(ToolItem tool, int direction)
        {
            if (!Ready || !SupportsTool(tool) || !owner.Loadout.CanSpendTool(tool) || !tool.Usage.ThrowPrefab)
                return false;
            Action action = tool.name == BSettings.StraightPin ? Action.Pin :
                tool.name == BSettings.ShakraRing ? Action.Ring : Action.Cogfly;
            if (action == Action.Cogfly && shots.Exists(shot => shot.Kind == Action.Cogfly)) return false;
            if (!Begin(action, tool, direction, 0.13f, Mathf.Max(0.42f, tool.Usage.ThrowCooldown))) return false;
            owner.BeginCombatAnimation("ToolThrow Q", direction, 0.26f);
            return true;
        }

        internal bool UseSkill(int direction)
        {
            var loadout = owner.Loadout;
            var skill = loadout.Skill;
            if (!Ready || !SupportsSkill(skill) || !loadout.CanSpendSilk(loadout.SilkSkillCost)) return false;
            Action action = skill.name == BSettings.SilkSpear ? Action.Spear : Action.Sphere;
            if (!Template(action, skill) || !Begin(action, skill, direction, 0.18f, 1.02f)) return false;
            owner.BeginCombatAnimation(action == Action.Spear ? "NeedleThrow AnticG" : "AirSphere Antic",
                direction, 0.31f);
            return true;
        }

        private bool Begin(Action action, ToolItem tool, int direction, float windup, float delay)
        {
            if (!Ready || knockout) return false;
            pending = action;
            pendingTool = tool;
            facing = direction;
            activationAt = elapsed + windup;
            readyAt = elapsed + delay;
            return true;
        }

        internal void CancelWindup()
        {
            ClearNeedleEffect();
            ClearPending();
        }

        private void ClearPending()
        {
            pending = Action.None;
            pendingTool = null;
        }

        internal void Clear(bool newRound)
        {
            CancelWindup();
            foreach (var shot in shots) Destroy(shot.Visual);
            shots.Clear();
            readyAt = elapsed;
            if (newRound)
            {
                knockout = false;
                alternateNeedle = false;
                ResetCrestDamage();
                parry.ResetRound();
            }
        }

        internal void ResetCrestDamage()
        {
            focusHits = 0;
            rageUntil = 0f;
        }

        internal void OnOwnerHurt()
        {
            focusHits = 0;
            if (rageUntil > Time.time) rageUntil -= GlobalSettings.Gameplay.WarriorRageDamagedRemoveTime;
        }

        internal void OnOwnerBound()
        {
            if (CrestId == DuelDamageRules.Beast)
                rageUntil = Time.time + GlobalSettings.Gameplay.WarriorRageDuration;
        }

        internal void Tick(float delta)
        {
            if (knockout) return;
            elapsed += delta;
            if (pending == Action.Needle)
                TickNeedle();
            else if (pending != Action.None && elapsed >= activationAt)
            {
                var action = pending;
                var tool = pendingTool;
                ClearPending();
                Release(action, tool);
            }
            for (int i = shots.Count - 1; i >= 0 && !knockout; i--)
            {
                if (Advance(shots[i], delta)) continue;
                Destroy(shots[i].Visual);
                shots.RemoveAt(i);
            }
            if (knockout) Clear(false);
        }

        internal bool BlocksIncomingNeedle(HitInstance hit)
        {
            if (parry.AlreadyClashed(hit)) return true;
            if (!HasActiveNeedle || !parry.IsPlayerNeedle(hit)) return false;
            return TryClash();
        }

        private bool TryClash()
        {
            if (!parry.TryClash(pendingNeedle)) return false;
            needleResolved = true;
            return true;
        }

        private void TickNeedle()
        {
            if (!HasActiveNeedle) return;
            if (TryClash()) return;
            Vector2 contact;
            if (!NeedleContact(pendingNeedle, facing, out contact)) return;
            if (needleMasks == 0)
            {
                if (!hero.CanTakeDamage()) return;
                string crest = CrestId;
                float roll = UnityEngine.Random.value;
                bool critical = crest == DuelDamageRules.Wanderer && owner.Silk >= 9 && !owner.IsMaggoted &&
                    roll < GlobalSettings.Gameplay.WandererCritChance;
                needleMasks = DuelDamageRules.NeedleMasks(crest, focusHits, critical, Time.time < rageUntil, roll);
            }
            if (!HitHero(owner.gameObject, needleMasks, Action.Needle)) return;
            needleResolved = true;
            int threshold = DuelDamageRules.FocusThreshold(CrestId);
            if (!owner.IsMaggoted && focusHits < threshold) focusHits++;
            owner.Loadout.GainSilk(1);
            var hit = new HitInstance
            {
                Source = owner.gameObject,
                AttackType = AttackTypes.Nail,
                DamageDealt = needleMasks,
                Direction = facing < 0 ? 180f : 0f
            };
            DuelImpact.PlayNeedleContact(hit, heroHurtbox, contact);
        }

        private void Release(Action action, ToolItem tool)
        {
            var center = new Vector2(owner.transform.position.x, owner.transform.position.y + 0.15f);
            var origin = center + Vector2.right * facing * 0.57f;
            var template = Template(action, tool);
            if (!template) return;
            Vector3 start = new Vector3(origin.x, origin.y, owner.transform.position.z - 0.002f);
            tk2dSpriteAnimator animator;
            var visual = CreateVisual(template, start, facing, out animator);
            if (!visual) return;
            bool skill = action == Action.Spear || action == Action.Sphere;
            var loadout = owner.Loadout;
            if (skill ? !loadout.TrySpendSilk(loadout.SilkSkillCost) : !loadout.TrySpendTool(tool))
            {
                Destroy(visual);
                return;
            }
            if (skill)
            {
                SkillUses++;
                owner.BeginCombatAnimation(action == Action.Spear ? "NeedleThrow Throwing" : "AirSphere Attack", facing, 0.24f);
            }
            else ToolUses++;

            float speed = skill ? 42f : Mathf.Abs(tool.Usage.ThrowVelocity.x);
            var shot = new Shot
            {
                Kind = action,
                Visual = visual,
                Animator = animator,
                Velocity = new Vector2(speed * facing, 0f),
                Radius = action == Action.Spear ? 0.56f : action == Action.Ring ? 0.58f : 0.31f,
                Lifetime = action == Action.Cogfly ? float.PositiveInfinity : 0.85f,
                Durability = action == Action.Cogfly ? 5 : 1
            };
            if (action == Action.Sphere)
            {
                visual.transform.position = new Vector3(center.x, center.y, start.z);
                shot.Radius = 2.55f;
            }
            if (action == Action.Cogfly) PlayEffect(shot, "Fly");
            if (action == Action.Ring)
            {
                shot.Durability = RingImpacts;
                shot.Lifetime = RingTimeWithoutImpact;
                var particles = template.transform.Find("Break Effects/Pt Shatter");
                if (particles) shot.Shatter = particles.GetComponent<ParticleSystem>();
            }
            shots.Add(shot);
        }

        private void PlayNeedleEffect(BNativeMoves.Needle needle)
        {
            if (audio && needle.SwingAudio && needle.SwingAudio.clip)
                audio.PlayOneShot(needle.SwingAudio.clip, needle.SwingAudio.volume);
            else if (hero.attackAudioTable && audio)
            {
                var clip = hero.attackAudioTable.SelectClip(false);
                if (clip) audio.PlayOneShot(clip);
            }

            ClearNeedleEffect();
            var art = needle.SwingArt;
            var swing = needle.SwingEffect;

            // Render the authored slash on B without cloning NailSlash, its colliders or event handlers.
            var visual = new GameObject("SilkDuel B Needle Swing");
            needleEffect = visual;
            visual.layer = art.gameObject.layer;
            visual.transform.SetParent(owner.transform, false);
            visual.transform.localPosition = needle.SwingPosition;
            visual.transform.localRotation = needle.SwingRotation;
            visual.transform.localScale = needle.SwingScale;

            var sprite = visual.AddComponent<tk2dSprite>();
            var first = swing.frames[0];
            sprite.SetSprite(first.spriteCollection, first.spriteId);
            sprite.scale = art.scale;
            sprite.color = art.color;
            var nativeRenderer = art.GetComponent<Renderer>();
            var renderer = sprite.GetComponent<Renderer>();
            if (nativeRenderer && renderer)
            {
                renderer.sortingLayerID = nativeRenderer.sortingLayerID;
                renderer.sortingOrder = nativeRenderer.sortingOrder;
            }

            needleAnimator = visual.AddComponent<tk2dSpriteAnimator>();
            needleAnimator.Library = needle.SwingLibrary;
            needleAnimator.playAutomatically = false;
            needleAnimator.AnimationEventTriggered += OnNeedleFrame;
            needleAnimator.AnimationCompleted += OnNeedleCompleted;
            // NailSlash uses this same start, including the callback on frame zero.
            needleAnimator.Play(swing, Mathf.Epsilon, swing.fps);
        }

        private void OnNeedleFrame(tk2dSpriteAnimator animator, tk2dSpriteAnimationClip clip, int frame)
        {
            if (animator != needleAnimator || pending != Action.Needle || clip.frames[frame].eventInfo == "Bounce")
                return;

            // The first native trigger enables the blade collider and the second disables it.
            needleAnimationEvents++;
            if (needleAnimationEvents == 1) NeedleUses++;
            else if (needleAnimationEvents == 2) ClearPending();
        }

        private void OnNeedleCompleted(tk2dSpriteAnimator animator, tk2dSpriteAnimationClip clip)
        {
            if (animator != needleAnimator) return;
            if (pending == Action.Needle) ClearPending();
            ClearNeedleEffect();
        }

        private void ClearNeedleEffect()
        {
            if (needleAnimator)
            {
                needleAnimator.AnimationEventTriggered -= OnNeedleFrame;
                needleAnimator.AnimationCompleted -= OnNeedleCompleted;
            }
            needleAnimator = null;
            Destroy(needleEffect);
            needleEffect = null;
        }

        private GameObject Template(Action action, ToolItem tool)
        {
            if (action == Action.Sphere)
            {
                var ball = hero.transform.Find("Special Attacks/Sphere Ball/Ball");
                return ball ? ball.gameObject : null;
            }
            if (action == Action.Spear)
            {
                var pin = ToolItemManager.GetToolByName(BSettings.StraightPin);
                var effect = pin && pin.Usage.ThrowPrefab ? pin.Usage.ThrowPrefab.transform.Find("NeedleThrow Effect") : null;
                return effect ? effect.gameObject : null;
            }
            return tool ? tool.Usage.ThrowPrefab : null;
        }

        private bool Advance(Shot shot, float delta)
        {
            if (!shot.Visual || !hero || !heroBody) return false;
            shot.Age += delta;
            if (shot.Age >= shot.Lifetime)
            {
                if (shot.Kind == Action.Ring && !shot.Inert) ShatterRing(shot);
                return false;
            }
            Vector2 at = shot.Visual.transform.position;
            if (shot.Kind == Action.Cogfly) return AdvanceCogfly(shot, at, delta);
            if (shot.Kind == Action.Ring) return AdvanceRing(shot, at, delta);
            if (shot.Kind == Action.Sphere)
            {
                var center = (Vector2)owner.transform.position + Vector2.up * 0.15f;
                Move(shot, center);
                if (!shot.DidHit && Visible(center, heroBody.bounds.center) && Contact(center, center, shot.Radius))
                    shot.DidHit = HitHero(shot.Visual, DuelSpellDamage.Masks, shot.Kind);
                return true;
            }

            Vector2 intended = at + shot.Velocity * delta;
            Vector2 next = ClipPath(at, intended);
            if (Contact(at, next, shot.Radius))
            {
                HitHero(shot.Visual, shot.Kind == Action.Spear ? DuelSpellDamage.Masks : 1, shot.Kind);
                return false;
            }
            if (next != intended) return false;
            Move(shot, next);
            return true;
        }

        private bool AdvanceRing(Shot shot, Vector2 at, float delta)
        {
            if (shot.Inert)
            {
                shot.Velocity += Vector2.down * (24f * delta);
                Vector2 intended = at + shot.Velocity * delta;
                Vector2 next = ClipPath(at, intended);
                if (next != intended)
                {
                    shot.Velocity = Vector2.zero;
                    shot.Lifetime = Mathf.Min(shot.Lifetime, shot.Age + 0.45f);
                }
                else if (shot.Velocity.sqrMagnitude > 0.1f)
                    shot.Visual.transform.Rotate(0f, 0f, 320f * delta);
                Move(shot, next);
                return true;
            }

            float distance = shot.Velocity.magnitude * delta;
            Vector2 direction = shot.Velocity.normalized;
            bool wall = Physics2D.CircleCast(at, RingTerrainRadius, direction, terrain, terrainHits, distance) > 0;
            RaycastHit2D wallHit = wall ? terrainHits[0] : default(RaycastHit2D);
            Vector2 endpoint = wall ? wallHit.centroid : at + direction * distance;

            // A is the only opponent. As in the native ring, its damage cannot repeat on an already hit target.
            Vector2 contact;
            if (!shot.DidHit && Contact(at, endpoint, shot.Radius, out contact))
            {
                Move(shot, contact);
                if (HitHero(shot.Visual, 1, shot.Kind))
                {
                    shot.DidHit = true;
                    if (--shot.Durability == 0)
                    {
                        ShatterRing(shot);
                        return false;
                    }
                    shot.Velocity = Rotate(shot.Velocity, UnityEngine.Random.Range(150f, 220f));
                    shot.Lifetime = shot.Age + RingTimeWithoutImpact;
                    return true;
                }
            }

            if (wall)
            {
                endpoint += wallHit.normal * 0.035f;
                Move(shot, endpoint);
                if (UnityEngine.Random.value < 0.15f)
                {
                    shot.Inert = true;
                    float rollDirection = wallHit.normal.x > 0f ? 1f : -1f;
                    shot.Velocity = new Vector2(rollDirection * UnityEngine.Random.Range(3f, 8f), 10f);
                    shot.Lifetime = shot.Age + 1.5f;
                    return true;
                }
                if (--shot.Durability == 0)
                {
                    ShatterRing(shot);
                    return false;
                }

                Vector2 towardHero = (Vector2)heroBody.bounds.center - endpoint;
                shot.Velocity = !shot.DidHit && towardHero.sqrMagnitude <= RingSearchRange * RingSearchRange &&
                    Vector2.Dot(towardHero, wallHit.normal) > 0f && Visible(endpoint, heroBody.bounds.center)
                    ? Rotate(towardHero.normalized * shot.Velocity.magnitude, UnityEngine.Random.Range(-10f, 10f))
                    : Rotate(Vector2.Reflect(shot.Velocity, wallHit.normal), UnityEngine.Random.Range(-20f, 20f));
                if (Vector2.Dot(shot.Velocity, wallHit.normal) < 0f)
                    shot.Velocity = Vector2.Reflect(shot.Velocity, wallHit.normal);
                shot.Lifetime = shot.Age + RingTimeWithoutImpact;
            }

            shot.Visual.transform.Rotate(0f, 0f, -850f * delta);
            Move(shot, endpoint);
            return true;
        }

        private static Vector2 Rotate(Vector2 direction, float degrees)
        {
            return Quaternion.Euler(0f, 0f, degrees) * (Vector3)direction;
        }

        private static void ShatterRing(Shot shot)
        {
            if (!shot.Shatter) return;
            var dust = UnityEngine.Object.Instantiate(shot.Shatter, shot.Visual.transform.position, Quaternion.identity);
            dust.gameObject.SetActive(true);
            dust.Play();
            UnityEngine.Object.Destroy(dust.gameObject, 2f);
        }

        private bool AdvanceCogfly(Shot shot, Vector2 at, float delta)
        {
            if (shot.Durability == 0) return true;
            Vector2 follower = (Vector2)owner.transform.position + new Vector2(-owner.Facing * 0.8f, 1.25f);
            Vector2 target = heroBody.bounds.center;
            if ((follower - at).sqrMagnitude > 15f * 15f)
            {
                Move(shot, follower);
                shot.NextContact = elapsed + 0.3f;
                return true;
            }
            bool charging = shot.Age >= 0.35f && elapsed >= shot.NextContact &&
                (target - follower).sqrMagnitude <= 10.99f * 10.99f && Visible(at, target);
            Vector2 desired = charging ? target : follower;
            float speed = charging ? 24f : 9f;
            PlayEffect(shot, charging ? "Attack" : "Fly");
            int direction = desired.x >= at.x ? 1 : -1;
            var scale = shot.Visual.transform.localScale;
            scale.x = -direction * Mathf.Abs(scale.x);
            shot.Visual.transform.localScale = scale;
            Vector2 next = ClipPath(at, Vector2.MoveTowards(at, desired, speed * delta));
            if (charging && Contact(at, next, 0.40f))
            {
                if (HitHero(shot.Visual, 1, shot.Kind))
                {
                    shot.Durability--;
                    shot.NextContact = elapsed + 0.35f + UnityEngine.Random.Range(0.5f, 1f);
                    if (shot.Durability == 0)
                    {
                        PlayEffect(shot, "Burst");
                        shot.Lifetime = shot.Age + 0.55f;
                    }
                }
                else shot.NextContact = elapsed + 0.3f;
            }
            Move(shot, next);
            return true;
        }

        internal bool Visible(Vector2 from, Vector2 to)
        {
            return Physics2D.Linecast(from, to, terrain, terrainHits) == 0;
        }

        private Vector2 ClipPath(Vector2 from, Vector2 to)
        {
            return Physics2D.Linecast(from, to, terrain, terrainHits) == 0 ? to : terrainHits[0].point;
        }

        private bool NeedleContact(BNativeMoves.Needle needle, int direction, out Vector2 contact)
        {
            contact = Vector2.zero;
            if (!heroHurtbox || !heroHurtbox.isActiveAndEnabled || HeroBox.Inactive) return false;

            Transform body = owner.transform;
            Vector2 pivot = (Vector2)body.position + Vector2.up * needle.VerticalOffset;
            Vector2 closest = heroHurtbox.ClosestPoint(pivot);
            if (!Visible(pivot, closest)) return false;
            bool flip = direction != owner.Facing;
            if (needle.Paths == null) return false;
            if (needle.HitboxContains(body, closest, flip))
            {
                contact = closest;
                return true;
            }

            // Work in the current HeroBox's local space. The movement collider has
            // a different shape and does not follow the native combat poses.
            Transform hurtbox = heroHurtbox.transform;
            Matrix4x4 toHurtbox = hurtbox.worldToLocalMatrix * body.localToWorldMatrix;
            var rect = new Bounds(heroHurtbox.offset, new Vector3(heroHurtbox.size.x, heroHurtbox.size.y, 1f));
            foreach (Vector2[] polygon in needle.Paths)
            {
                if (polygon.Length == 0) continue;
                Vector2 from = ToHurtbox(polygon[polygon.Length - 1], toHurtbox, flip);
                foreach (Vector2 vertex in polygon)
                {
                    Vector2 to = ToHurtbox(vertex, toHurtbox, flip);
                    if (rect.Contains(from))
                    {
                        contact = hurtbox.TransformPoint(from);
                        return true;
                    }
                    Vector2 edge = to - from;
                    float length = edge.magnitude;
                    float distance;
                    if (length > 0f && rect.IntersectRay(new Ray(from, edge / length), out distance) &&
                        distance <= length)
                    {
                        contact = hurtbox.TransformPoint(from + edge * (distance / length));
                        return true;
                    }
                    from = to;
                }
            }
            return false;
        }

        private static Vector2 ToHurtbox(Vector2 point, Matrix4x4 transform, bool flip)
        {
            if (flip) point.x = -point.x;
            return transform.MultiplyPoint3x4(point);
        }

        private bool Contact(Vector2 from, Vector2 to, float radius)
        {
            Vector2 contact;
            return Contact(from, to, radius, out contact);
        }

        private bool Contact(Vector2 from, Vector2 to, float radius, out Vector2 contact)
        {
            contact = from;
            if (!heroBody || !heroBody.isActiveAndEnabled) return false;
            var bounds = heroBody.bounds;
            bounds.Expand(radius * 2f);
            Vector3 origin = new Vector3(from.x, from.y, bounds.center.z);
            if (bounds.Contains(origin)) return true;
            Vector2 offset = to - from;
            float length = offset.magnitude;
            float distance;
            if (length == 0f || !bounds.IntersectRay(new Ray(origin, offset / length), out distance) ||
                distance > length) return false;
            contact = from + offset * (distance / length);
            return true;
        }

        private bool HitHero(GameObject source, int masks, Action kind)
        {
            if (!hero || !hero.CanTakeDamage() || knockout) return false;
            var data = PlayerData.instance;
            int healthBefore = data.health + data.healthBlue;
            incomingBHit = this;
            pendingDamageMasks = masks;
            try
            {
                CollisionSide side = source.transform.position.x < hero.transform.position.x
                    ? CollisionSide.left : CollisionSide.right;
                hero.TakeDamage(source, side, masks, HazardType.ENEMY);
            }
            finally
            {
                pendingDamageMasks = 0;
                incomingBHit = null;
            }
            if (!knockout && data.health + data.healthBlue >= healthBefore) return false;
            HitsOnHero++;
            if (kind == Action.Needle) NeedleHits++;
            else if (kind == Action.Sphere || kind == Action.Spear) SkillHits++;
            else ToolHits++;
            if (knockout) arena.RecordHeroKnockout();
            return true;
        }

        private GameObject CreateVisual(GameObject template, Vector3 start, int direction, out tk2dSpriteAnimator animator)
        {
            animator = null;
            var art = template.GetComponent<tk2dBaseSprite>();
            var image = template.GetComponent<SpriteRenderer>();
            if (!art && (!image || !image.sprite)) return null;

            // Borrow the native art without enabling the projectile scripts bound to player A.
            var visual = new GameObject("SilkDuel B " + template.name);
            visual.layer = owner.gameObject.layer;
            visual.transform.position = start;
            var scale = template.transform.localScale;
            visual.transform.localScale = new Vector3(-direction * Mathf.Abs(scale.x), scale.y, 1f);
            if (art)
            {
                var sprite = visual.AddComponent<tk2dSprite>();
                sprite.SetSprite(art.Collection, art.spriteId);
                sprite.scale = art.scale;
                var nativeAnimator = template.GetComponent<tk2dSpriteAnimator>();
                if (nativeAnimator && nativeAnimator.Library)
                {
                    animator = visual.AddComponent<tk2dSpriteAnimator>();
                    animator.Library = nativeAnimator.Library;
                    animator.playAutomatically = false;
                    var clip = nativeAnimator.CurrentClip ?? animator.GetClipById(nativeAnimator.DefaultClipId);
                    if (clip != null) animator.Play(clip);
                }
            }
            else
            {
                var sprite = visual.AddComponent<SpriteRenderer>();
                sprite.sprite = image.sprite;
                sprite.color = image.color;
                sprite.sortingLayerID = image.sortingLayerID;
                sprite.sortingOrder = image.sortingOrder;
            }
            return visual;
        }

        private static void PlayEffect(Shot shot, string name)
        {
            if (!shot.Animator) return;
            var clip = shot.Animator.GetClipByName(name);
            if (clip != null && shot.Animator.CurrentClip != clip) shot.Animator.Play(clip);
        }

        private static void Move(Shot shot, Vector2 point)
        {
            shot.Visual.transform.position = new Vector3(point.x, point.y, shot.Visual.transform.position.z);
        }

        private static void Destroy(GameObject visual)
        {
            if (!visual) return;
            visual.SetActive(false);
            UnityEngine.Object.Destroy(visual);
        }

        private sealed class Shot
        {
            internal Action Kind;
            internal GameObject Visual;
            internal tk2dSpriteAnimator Animator;
            internal Vector2 Velocity;
            internal ParticleSystem Shatter;
            internal float Radius;
            internal float Lifetime;
            internal float Age;
            internal float NextContact;
            internal int Durability;
            internal bool Inert;
            internal bool DidHit;
        }
    }
}
