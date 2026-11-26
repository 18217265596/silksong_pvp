using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using UnityEngine.InputSystem;
using UnityEngine;

namespace SilkDuel
{
    internal enum BControlMode { Standing, SimpleAI, Gamepad }

    // Keep the original player controller in charge of player A. The practice target
    // listens on the native hit pipeline and drives only its own body and animator.
    public sealed class PracticeDummy : global::HitResponse, IHitResponder
    {
        internal const string CogflyToolName = BSettings.Cogfly;
        private static readonly Color IdleTint = new Color(0.65f, 0.83f, 1f, 1f);
        private static readonly Color DownTint = new Color(0.75f, 0.81f, 0.88f, 0.82f);
        private static readonly FieldInfo WoundAudio = HeroField("woundAudioTable");
        private static readonly FieldInfo WalkSpeed = HeroField("WALK_SPEED");
        private static readonly FieldInfo RunSpeed = HeroField("RUN_SPEED");
        private static readonly FieldInfo JumpSpeed = HeroField("JUMP_SPEED");
        private static readonly FieldInfo DashSpeed = HeroField("DASH_SPEED");
        private static readonly FieldInfo DashDuration = HeroField("DASH_TIME");
        private static readonly FieldInfo DashCooldown = HeroField("DASH_COOLDOWN");
        private static readonly FieldInfo FlashParents = typeof(SpriteFlash).GetField("parents", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo FlashChildren = typeof(SpriteFlash).GetField("children", BindingFlags.Instance | BindingFlags.NonPublic);
        private const int BindSilk = 9;
        private const int BindMasks = 3;
        // The original SpriteFlash.FlashEnemyHit holds for 0.07 s and fades for 0.05 s.
        private const float HitFlashTime = 0.12f;

        private ArenaRuntime arena;
        private Rigidbody2D body;
        private BoxCollider2D hitCollider;
        private tk2dBaseSprite sprite;
        private tk2dSpriteAnimator animator;
        private SpriteFlash hitFlash;
        private InvulnerablePulse invulnerablePulse;
        private AudioSource audio;
        private RandomAudioClipTable wound;
        private tk2dSpriteAnimationClip idle;
        private tk2dSpriteAnimationClip recoil;
        private tk2dSpriteAnimationClip airborne;
        private tk2dSpriteAnimationClip land;
        private int groundMask;
        private Vector2 spawn;
        private float xScaleFacingRight;
        private float normalGravity;
        private float invulnerableUntil;
        private float pulseStarts;
        private bool showHurtFlash;
        private bool pulsing;
        private bool combatRecoil;
        private Coroutine recoilLaunch;
        private int parryRecoilSteps;
        private float parryRecoilVelocity;
        private float stateEnds;
        private bool wasAirborne;
        private HeroController hero;
        private ToolCrest movementCrest;
        private BCombatActions combat;
        private tk2dSpriteAnimationClip run;
        private tk2dSpriteAnimationClip swim;
        private BArenaHazards hazards;
        private BControlMode mode;
        private bool controlsSuspended = true;
        private int facing = 1;
        private float moveSpeed;
        private float jumpSpeed;
        private float dashSpeed;
        private float dashDuration;
        private float dashCooldown;
        private float dashUntil;
        private float nextDash;
        private float bindUntil;
        private bool airDashUsed;
        private bool bindNeedsRelease;
        private float nextJump;
        private float nextAiTool;
        private float nextAiSkill;
        private float stickX;
        private float stickY;
        private bool jumpPressed;
        private bool needlePressed;
        private bool toolPressed;
        private bool skillPressed;
        private bool dashPressed;
        private bool bindHeld;

        internal enum Reaction { Idle, Recoil, Airborne, Landing, Defeated, Running, Swimming, Attacking, Dashing, Binding }
        internal int Hp { get; private set; }
        internal BLoadout Loadout { get; private set; }
        internal BNativeMoves Moves { get; private set; }
        internal int MaxHealth { get { return Loadout.MaxHealth; } }
        internal int Silk { get { return Loadout.Silk; } }
        internal int MaxSilk { get { return Loadout.MaxSilk; } }
        internal ToolCrest HudCrest { get { return Loadout.Crest; } }
        internal int HudBasicSilk { get { return Loadout.BasicSilk; } }
        internal DuelHud.ToolReadout[] Tools { get { return Loadout.Tools; } }
        internal int Facing { get { return facing; } }
        internal int NeedleUses { get { return combat.NeedleUses; } }
        internal int ToolUses { get { return combat.ToolUses; } }
        internal int SkillUses { get { return combat.SkillUses; } }
        internal int HitsOnHero { get { return combat.HitsOnHero; } }
        internal int NeedleHits { get { return combat.NeedleHits; } }
        internal int ToolHits { get { return combat.ToolHits; } }
        internal int SkillHits { get { return combat.SkillHits; } }
        internal int ParryCount { get { return combat.ParryCount; } }
        internal Vector2 LastParryPoint { get { return combat.LastParryPoint; } }
        internal int ProjectileCount { get { return combat.ProjectileCount; } }
        internal bool InWater { get; private set; }
        internal bool IsMaggoted { get { return hazards != null && hazards.IsMaggoted; } }
        internal int Dashes { get; private set; }
        internal int Binds { get; private set; }

        internal BControlMode ControlMode
        {
            get { return mode; }
            set
            {
                if (mode == value) return;
                mode = value;
                combat.Clear(false);
                CancelMobility();
                ClearInput();
            }
        }

        internal bool ControlsSuspended
        {
            get { return controlsSuspended; }
            set
            {
                if (controlsSuspended == value) return;
                controlsSuspended = value;
                if (value)
                {
                    combat.CancelWindup();
                    CancelMobility();
                    ClearInput();
                }
            }
        }
        internal bool IsInvulnerable { get { return Time.time < invulnerableUntil; } }
        internal Reaction State { get; private set; }
        internal string ClipName { get { return animator.CurrentClip == null ? "" : animator.CurrentClip.name; } }
        internal bool Grounded { get { return body != null && body.IsTouchingLayers(groundMask); } }

        internal string StateLabel
        {
            get
            {
                switch (State)
                {
                    case Reaction.Recoil: return "受击";
                    case Reaction.Airborne: return "腾空";
                    case Reaction.Landing: return "落地";
                    case Reaction.Defeated: return "击倒";
                    case Reaction.Running: return "移动";
                    case Reaction.Swimming: return "水中";
                    case Reaction.Attacking: return "攻击";
                    case Reaction.Dashing: return "冲刺";
                    case Reaction.Binding: return "缚丝";
                    default: return mode == BControlMode.Standing ? "站桩" : "待机";
                }
            }
        }

        protected override void Awake()
        {
            // HitResponse's usual renderer and FSM belong to prefab enemies.
        }

        internal void Setup(ArenaRuntime owner, HeroController hero, Rigidbody2D physics,
            tk2dBaseSprite appearance, tk2dSpriteAnimator targetAnimator, AudioSource audioSource,
            int layers, Vector2 point)
        {
            arena = owner;
            this.hero = hero;
            body = physics;
            normalGravity = body.gravityScale;
            hitCollider = GetComponent<BoxCollider2D>();
            sprite = appearance;
            animator = targetAnimator;
            hitFlash = sprite.gameObject.AddComponent<SpriteFlash>();
            // The stock prefab serializes these lists. B's renderer is created at runtime.
            FlashParents.SetValue(hitFlash, new List<SpriteFlash>());
            FlashChildren.SetValue(hitFlash, new List<SpriteFlash>());
            invulnerablePulse = sprite.gameObject.AddComponent<InvulnerablePulse>();
            var originalPulse = hero.GetComponentInChildren<InvulnerablePulse>(true);
            invulnerablePulse.pulseDuration = originalPulse && originalPulse.pulseDuration > 0f
                ? originalPulse.pulseDuration : 0.075f;
            if (originalPulse)
            {
                invulnerablePulse.flashColour = originalPulse.flashColour;
                invulnerablePulse.flashAmount = originalPulse.flashAmount;
            }
            audio = audioSource;
            groundMask = layers;
            spawn = point;
            Loadout = new BLoadout(owner.Settings);
            Moves = new BNativeMoves(hero);
            UpdateMoveCrest();
            combat = new BCombatActions(this, owner, hero, layers);
            mode = Loadout.Mode;
            hazards = new BArenaHazards(gameObject.scene, body, hitCollider, hero);
            xScaleFacingRight = hero.transform.lossyScale.x * (hero.cState.facingRight ? 1f : -1f);

            moveSpeed = ReadFloat(RunSpeed, hero, ReadFloat(WalkSpeed, hero, 7f));
            jumpSpeed = ReadFloat(JumpSpeed, hero, 14f);
            dashSpeed = ReadFloat(DashSpeed, hero, 22f);
            dashDuration = ReadFloat(DashDuration, hero, 0.16f);
            dashCooldown = ReadFloat(DashCooldown, hero, 0.65f);

            wound = WoundAudio == null ? null : WoundAudio.GetValue(hero) as RandomAudioClipTable;
        }

        internal void SetupLoadout(PlayerData data)
        {
            Loadout.Refill();
            UpdateMoveCrest();
        }

        internal void ApplySettings()
        {
            Loadout.ApplySettings();
            UpdateMoveCrest();
        }

        private void UpdateMoveCrest()
        {
            if (idle != null && movementCrest == Loadout.Crest) return;
            if (combat != null && movementCrest != Loadout.Crest) combat.ResetCrestDamage();
            movementCrest = Loadout.Crest;
            Moves.SetCrest(movementCrest);
            idle = Moves.GetClip("Idle");
            recoil = Moves.GetClip("Stun") ?? Moves.GetClip("Recoil");
            airborne = Moves.GetClip("Airborne");
            land = Moves.GetClip("Land");
            run = Moves.GetClip("Run") ?? idle;
            swim = Moves.GetClip("Surface Swim") ?? Moves.GetClip("Swim") ?? airborne;
            if (idle == null || recoil == null || airborne == null || land == null)
                throw new InvalidOperationException("The active hero animation library is missing a practice reaction clip.");
            if (animator.CurrentClip != null && State == Reaction.Idle)
                Play(Reaction.Idle, idle, 0f);
        }

        internal void ResetUnit(Vector2 point, bool facesRight)
        {
            spawn = point;
            Hp = MaxHealth;
            parryRecoilSteps = 0;
            FinishCombatRecoil(true);
            ClearHurtFlash();
            invulnerableUntil = 0f;
            wasAirborne = false;
            InWater = false;
            combat.Clear(true);
            ClearInput();
            nextJump = Time.time;
            nextDash = Time.time;
            airDashUsed = false;
            bindNeedsRelease = false;
            CancelMobility();
            nextAiTool = Time.time;
            nextAiSkill = Time.time + 0.8f;
            hazards.Reset(point);
            SetPosition(point);
            Face(facesRight);
            Play(Reaction.Idle, idle, 0f);
            sprite.color = IdleTint;
        }

        IHitResponder.HitResponse IHitResponder.Hit(HitInstance hit)
        {
            if (!isActiveAndEnabled || !arena.Active || arena.RoundEnding || Hp <= 0 || hit.DamageDealt <= 0)
                return IHitResponder.HitResponse.Default;

            bool isCogfly = hit.Source != null && hit.RepresentingTool != null &&
                hit.RepresentingTool.name == CogflyToolName &&
                hit.Source.GetComponentInParent<ClockworkHatchling>() != null;
            var hero = HeroController.SilentInstance;
            if (!hit.IsHeroDamage && !isCogfly && (hit.Source == null || hero == null ||
                !hit.Source.transform.IsChildOf(hero.transform)))
                return IHitResponder.HitResponse.Default;

            if (combat.BlocksIncomingNeedle(hit)) return IHitResponder.HitResponse.Default;

            // Enemy-specific IgnoreInvulnerable rules do not bypass the other player's recovery.
            if (IsInvulnerable)
            {
                if (isCogfly) FSMUtility.SendEventToGameObject(hit.Source, "ATTACK BLOCKED", false);
                return IHitResponder.HitResponse.Default;
            }

            Action recordSkillHit;
            int? skillMasks = DuelSpellDamage.SkillMasks(hit, out recordSkillHit);
            if (skillMasks == 0) return IHitResponder.HitResponse.Default;

            bool crestNeedle = !skillMasks.HasValue && !DuelSpellDamage.IsHarpoonDash(hit) &&
                DuelDamageRules.IsNativeCrestNeedle(hit, hero);
            int damage = skillMasks ?? (crestNeedle
                ? DuelDamageRules.NativeNeedleMasks(hit, hero) : DuelDamageRules.StandardMasks);

            int previousHp = Hp;
            Hp = Mathf.Max(hit.NonLethal ? 1 : 0, Hp - damage);
            if (Hp == previousHp) return IHitResponder.HitResponse.Default;
            if (recordSkillHit != null) recordSkillHit();
            if (crestNeedle) DuelDamageRules.AdvanceNativeFocus(hero);

            wasAirborne = !Grounded;
            if (hit.IsNailDamage && !hit.RepresentingTool)
                DuelImpact.PlayNeedleContact(hit, hitCollider);
            PlayDamageReaction();
            BeginCombatRecoil(hit);
            // The native Damager FSM forwards this to ClockworkHatchling. Its normal
            // hit coroutine handles recoil, the next attack cooldown, and durability.
            if (isCogfly) FSMUtility.SendEventToGameObject(hit.Source, "HIT LANDED", false);
            arena.RecordHit(this, hit, previousHp - Hp);
            return new IHitResponder.HitResponse(IHitResponder.Response.GenericHit, true);
        }

        private void ApplyArenaHazard(int damage, Vector2 point)
        {
            int before = Hp;
            Hp = Mathf.Max(0, Hp - damage);
            FinishCombatRecoil(true);
            SetPosition(point);
            InWater = false;
            wasAirborne = true;
            PlayDamageReaction();
            arena.RecordArenaHazard(this, before - Hp);
        }

        private void PlayDamageReaction()
        {
            parryRecoilSteps = 0;
            combat.OnOwnerHurt();
            CancelMobility();
            if (Hp == 0) combat.Clear(false);
            else combat.CancelWindup();
            invulnerableUntil = Time.time + hero.INVUL_TIME;
            Play(Hp == 0 ? Reaction.Defeated : Reaction.Recoil, recoil, hero.RECOIL_DURATION);
            sprite.color = Hp == 0 ? DownTint : IdleTint;
            ClearHurtFlash();
            hitFlash.FlashEnemyHit();
            showHurtFlash = true;
            pulseStarts = Time.time + HitFlashTime;
            if (wound != null)
            {
                var clip = wound.SelectClip(false);
                if (clip != null) audio.PlayOneShot(clip, 0.65f);
            }
        }

        private void BeginCombatRecoil(HitInstance hit)
        {
            float speed = hero.RECOIL_VELOCITY * Mathf.Clamp(hit.MagnitudeMultiplier > 0f ? hit.MagnitudeMultiplier : 1f, 0.55f, 1.4f);
            Vector2 velocity = Vector2.zero;
            var direction = hit.GetActualHitDirection(transform, HitInstance.TargetType.Regular);
            switch (direction)
            {
                case HitInstance.HitDirection.Left:
                    Face(true);
                    velocity = new Vector2(-speed, speed * 0.5f);
                    break;
                case HitInstance.HitDirection.Right:
                    Face(false);
                    velocity = new Vector2(speed, speed * 0.5f);
                    break;
                case HitInstance.HitDirection.Up:
                    velocity = new Vector2(0f, speed * 0.6f);
                    break;
                case HitInstance.HitDirection.Down:
                    velocity = new Vector2(0f, Grounded ? 0f : -speed * 0.5f);
                    break;
            }
            combatRecoil = true;
            if (!InWater) body.gravityScale = 0f;
            body.linearVelocity = Vector2.zero;
            stateEnds = float.PositiveInfinity;
            recoilLaunch = StartCoroutine(LaunchAfterFreeze(velocity));
        }

        private IEnumerator LaunchAfterFreeze(Vector2 velocity)
        {
            // Both hits in a physics step can reach their native handlers before choosing a freeze.
            yield return null;
            var game = GameManager.SilentInstance;
            if (game && !game.IsGamePaused() && !game.IsInSceneTransition && arena.Active && !arena.Transitioning)
            {
                if (!game.TimeSlowed && !hero.cState.recoilFrozen)
                    yield return game.StartCoroutine(game.FreezeMoment(hero.DAMAGE_FREEZE_DOWN, hero.DAMAGE_FREEZE_WAIT,
                        hero.DAMAGE_FREEZE_UP, hero.DAMAGE_FREEZE_SPEED, null));
                else
                    while (game && !game.IsInSceneTransition && (game.TimeSlowed || hero.cState.recoilFrozen))
                        yield return null;
            }
            recoilLaunch = null;
            if (!arena.Active || arena.Transitioning)
            {
                FinishCombatRecoil(true);
                stateEnds = Time.time;
                yield break;
            }
            body.linearVelocity = velocity;
            stateEnds = Time.time + hero.RECOIL_DURATION;
        }

        private void FinishCombatRecoil(bool stopMovement)
        {
            if (!combatRecoil) return;
            if (recoilLaunch != null) StopCoroutine(recoilLaunch);
            recoilLaunch = null;
            combatRecoil = false;
            body.gravityScale = normalGravity;
            if (stopMovement) body.linearVelocity = Vector2.zero;
        }

        private void ClearHurtFlash()
        {
            if (!showHurtFlash) return;
            if (pulsing) invulnerablePulse.StopInvulnerablePulse();
            hitFlash.CancelFlash();
            showHurtFlash = pulsing = false;
        }

        private void LateUpdate()
        {
            if (!showHurtFlash) return;
            if (!IsInvulnerable || (Hp == 0 && Time.time >= pulseStarts))
                ClearHurtFlash();
            else if (!pulsing && Hp > 0 && Time.time >= pulseStarts)
            {
                pulsing = true;
                invulnerablePulse.StartInvulnerablePulse();
            }
        }

        private bool CanControl
        {
            get
            {
                var game = GameManager.SilentInstance;
                return mode != BControlMode.Standing && !controlsSuspended && Hp > 0 && hero &&
                    !arena.Transitioning && !arena.RoundEnding && game && game.GameState == GameState.PLAYING &&
                    !game.IsInSceneTransition && !game.IsGamePaused();
            }
        }

        private bool Recoiling { get { return State == Reaction.Recoil && Time.time < stateEnds; } }
        private bool CanAct { get { return CanControl && !Recoiling && dashUntil == 0f && bindUntil == 0f; } }

        internal bool TryNeedle()
        {
            return CanAct && combat.UseNeedle(facing);
        }

        internal bool TryTool(AttackToolBinding binding)
        {
            return CanAct && combat.UseTool(Loadout.GetTool(binding), facing);
        }

        internal bool TrySkill()
        {
            return CanAct && combat.UseSkill(facing);
        }

        internal void BeginCombatAnimation(string name, int direction, float duration)
        {
            BeginCombatAnimation(Moves.GetClip(name), direction, duration);
        }

        internal void BeginCombatAnimation(tk2dSpriteAnimationClip clip, int direction, float duration)
        {
            Face(direction > 0);
            Play(Reaction.Attacking, clip ?? Moves.GetClip("Slash") ?? idle, duration);
        }

        private void Update()
        {
            if (mode != BControlMode.Gamepad || !CanControl) return;
            var gamepad = Gamepad.current;
            if (gamepad == null && Gamepad.all.Count != 0) gamepad = Gamepad.all[0];
            if (gamepad == null)
            {
                ClearInput();
                return;
            }

            Vector2 stick = gamepad.leftStick.ReadValue();
            Vector2 dpad = gamepad.dpad.ReadValue();
            stickX = Mathf.Abs(dpad.x) > Mathf.Abs(stick.x) ? dpad.x : stick.x;
            stickY = Mathf.Abs(dpad.y) > Mathf.Abs(stick.y) ? dpad.y : stick.y;
            var mapping = GameManager.SilentInstance.gameSettings.controllerMapping;
            jumpPressed |= BGamepad.Read(gamepad, mapping.jump);
            needlePressed |= BGamepad.Read(gamepad, mapping.attack);
            toolPressed |= BGamepad.Read(gamepad, mapping.quickCast);
            skillPressed |= BGamepad.Read(gamepad, mapping.dreamNail);
            dashPressed |= BGamepad.Read(gamepad, mapping.dash);
            bindHeld = BGamepad.Read(gamepad, mapping.cast, true);
        }

        private void DriveGamepad(bool grounded)
        {
            float move = Mathf.Abs(stickX) >= 0.25f ? stickX : 0f;
            if (move != 0f && !combat.WindingUp && dashUntil == 0f && bindUntil == 0f) Face(move > 0f);
            if (dashPressed) TryDash();
            if (bindHeld || bindUntil != 0f) BindWithShoulder();
            if (!bindHeld) bindNeedsRelease = false;
            if (jumpPressed && CanAct) Jump(grounded);
            if (needlePressed) TryNeedle();
            if (toolPressed)
            {
                var binding = stickY > 0.45f ? AttackToolBinding.Up :
                    stickY < -0.45f ? AttackToolBinding.Down : AttackToolBinding.Neutral;
                if (binding != AttackToolBinding.Neutral || BCombatActions.SupportsTool(Loadout.GetTool(binding)))
                    TryTool(binding);
                else TrySkill();
            }
            if (skillPressed) TrySkill();
            jumpPressed = needlePressed = toolPressed = skillPressed = dashPressed = false;
            Move(move);
        }

        private void DriveArtificialOpponent(bool grounded)
        {
            var origin = body.position;
            var target = (Vector2)hero.transform.position;
            Vector2 relative = target - origin;
            float distance = Mathf.Abs(relative.x);
            bool inFront = relative.x * facing >= 0f;
            if (!inFront && !combat.WindingUp) Face(relative.x > 0f);

            if (combat.Ready && combat.CanReachNeedle(facing))
                TryNeedle();
            else if (combat.Ready && Mathf.Abs(relative.y) < 1.25f && combat.Visible(origin, target))
            {
                if (distance > 2.15f && distance <= 9f)
                {
                    if (Time.time >= nextAiSkill && distance <= (Loadout.Skill && Loadout.Skill.name == BSettings.ThreadSphere ? 3.1f : 8.5f) &&
                        TrySkill())
                        nextAiSkill = Time.time + 3.2f;
                    else if (Time.time >= nextAiTool &&
                        (TryTool(AttackToolBinding.Neutral) || TryTool(AttackToolBinding.Up) || TryTool(AttackToolBinding.Down)))
                        nextAiTool = Time.time + 2.2f;
                }
            }

            float stopDistance = Mathf.Clamp(combat.NeedleReach * 0.7f, 0.85f, 1.65f);
            float move = distance > stopDistance ? facing : 0f;
            if (move != 0f && grounded)
            {
                var ahead = origin + new Vector2(0.8f * facing, 0.25f);
                bool wall = !combat.Visible(origin + Vector2.up * 0.25f, ahead);
                bool ledge = combat.Visible(ahead, ahead + Vector2.down * 2.3f);
                var farther = origin + new Vector2(2.8f * facing, 3.2f);
                bool landingAhead = !combat.Visible(farther, farther + Vector2.down * 6.5f);
                if ((landingAhead && (wall || ledge || relative.y > 1.55f)) ||
                    (ledge && !wall && hazards.CanSwimBelow(ahead))) Jump(true);
                else if (wall || ledge) move = 0f;
            }
            if (InWater && relative.y > 0.55f && distance < 4.5f) Jump(false);
            Move(move);
        }

        internal bool TryDash()
        {
            if (!CanAct || !combat.Ready || Time.time < nextDash) return false;
            bool airborneDash = !Grounded && !InWater;
            if (airborneDash && airDashUsed) return false;
            airDashUsed |= airborneDash;
            nextDash = Time.time + dashCooldown;
            dashUntil = Time.time + dashDuration;
            var clip = Moves.GetClip(InWater ? "Swim Dash" : airborneDash ? "Air Dash" : "Dash") ?? run;
            Play(Reaction.Dashing, clip, dashDuration);
            Dashes++;
            return true;
        }

        private void BindWithShoulder()
        {
            if (!bindHeld)
            {
                if (bindUntil != 0f) stateEnds = 0f;
                bindUntil = 0f;
                return;
            }
            if (bindUntil == 0f)
            {
                if (bindNeedsRelease || !CanAct || !combat.Ready || InWater || (Hp >= MaxHealth && !combat.CanBindAtFullHealth) ||
                    !Loadout.CanSpendSilk(BindSilk)) return;
                bindUntil = Time.time + 0.86f;
                var charge = Moves.GetClip(Grounded ? "BindCharge Ground" : "BindCharge Air") ?? idle;
                Play(Reaction.Binding, charge, 0.86f);
                return;
            }
            if (Time.time < bindUntil) return;
            bindUntil = 0f;
            bindNeedsRelease = true;
            if (!Loadout.TrySpendSilk(BindSilk)) return;
            Hp = Mathf.Min(MaxHealth, Hp + BindMasks);
            combat.OnOwnerBound();
            Binds++;
            var burst = Moves.GetClip(Grounded ? "BindBurst Ground" : "BindBurst Air") ?? idle;
            Play(Reaction.Binding, burst, 0.22f);
        }

        private void CancelMobility()
        {
            dashUntil = 0f;
            bindUntil = 0f;
            if (State == Reaction.Dashing || State == Reaction.Binding) stateEnds = 0f;
        }

        private void Jump(bool grounded)
        {
            if ((!grounded && !InWater) || Time.time < nextJump) return;
            var velocity = body.linearVelocity;
            velocity.y = jumpSpeed * (InWater ? 0.8f : 1f);
            body.linearVelocity = velocity;
            nextJump = Time.time + 0.22f;
        }

        private void Move(float input)
        {
            if (dashUntil != 0f)
            {
                if (Time.time < dashUntil)
                {
                    body.linearVelocity = new Vector2(facing * dashSpeed * (InWater ? 0.58f : 1f), 0f);
                    return;
                }
                dashUntil = 0f;
            }
            float speed = moveSpeed * (mode == BControlMode.SimpleAI ? 0.72f : 1f);
            if (InWater) speed *= 0.55f;
            if (bindUntil != 0f)
            {
                speed = 0f;
                if (!Grounded) body.linearVelocity = Vector2.zero;
            }
            if (combat.WindingUp) speed *= 0.2f;
            var velocity = body.linearVelocity;
            velocity.x = Mathf.MoveTowards(velocity.x, input * speed, 65f * Time.fixedDeltaTime);
            body.linearVelocity = velocity;
        }

        private void ClearInput()
        {
            stickX = stickY = 0f;
            bindHeld = false;
            jumpPressed = needlePressed = toolPressed = skillPressed = dashPressed = false;
        }

        private void OnDisable()
        {
            parryRecoilSteps = 0;
            FinishCombatRecoil(true);
            ClearHurtFlash();
            if (combat != null) combat.Clear(false);
        }

        private void FixedUpdate()
        {
            if (body == null) return;
            if (State == Reaction.Defeated)
            {
                if (Time.time >= stateEnds)
                {
                    FinishCombatRecoil(true);
                    if (!animator.Paused)
                    {
                        animator.SetFrame(recoil.frames.Length - 1);
                        animator.Pause();
                    }
                }
                return;
            }

            bool grounded = Grounded;
            if (!controlsSuspended && !arena.Transitioning && !arena.RoundEnding)
            {
                int hazardDamage = hazards.Tick(grounded, Loadout);
                if (hazardDamage > 0)
                {
                    ApplyArenaHazard(hazardDamage, hazards.SafePivot);
                    return;
                }
                InWater = hazards.InWater;
                if (InWater && combatRecoil) body.gravityScale = normalGravity;
            }

            if (!InWater && body.position.y < spawn.y - 7f)
            {
                parryRecoilSteps = 0;
                if (combatRecoil)
                {
                    FinishCombatRecoil(true);
                    stateEnds = Time.time;
                }
                SetPosition(spawn);
                wasAirborne = true;
                combat.CancelWindup();
                grounded = false;
            }
            bool recovering = Recoiling;
            if (!recovering) FinishCombatRecoil(!InWater);
            if (grounded) airDashUsed = false;
            if (CanControl)
            {
                combat.Tick(Time.fixedDeltaTime);
                if (!controlsSuspended && !recovering)
                {
                    if (mode == BControlMode.Gamepad) DriveGamepad(grounded);
                    else DriveArtificialOpponent(grounded);
                }
                else if (!combatRecoil) DampHorizontalVelocity();
            }
            else if (!combatRecoil) DampHorizontalVelocity();

            if (parryRecoilSteps > 0)
            {
                var velocity = body.linearVelocity;
                velocity.x = parryRecoilVelocity;
                body.linearVelocity = velocity;
                parryRecoilSteps--;
            }

            if (!grounded && !InWater) wasAirborne = true;
            if (recovering || (State == Reaction.Attacking || State == Reaction.Dashing || State == Reaction.Binding) &&
                Time.time < stateEnds) return;
            if (State == Reaction.Landing && grounded && Time.time < stateEnds) return;

            if (InWater)
            {
                if (State != Reaction.Swimming) Play(Reaction.Swimming, swim, 0f);
            }
            else if (!grounded)
            {
                if (State != Reaction.Airborne) Play(Reaction.Airborne, airborne, 0f);
            }
            else if (wasAirborne)
            {
                wasAirborne = false;
                Play(Reaction.Landing, land, land.frames.Length / land.fps);
            }
            else if (mode != BControlMode.Standing && Mathf.Abs(body.linearVelocity.x) > 0.3f)
            {
                if (State != Reaction.Running) Play(Reaction.Running, run, 0f);
            }
            else if (State != Reaction.Idle)
                Play(Reaction.Idle, idle, 0f);

        }

        private void DampHorizontalVelocity()
        {
            var velocity = body.linearVelocity;
            if (Mathf.Abs(velocity.x) > 0.025f)
                body.linearVelocity = new Vector2(velocity.x * Mathf.Exp(-9f * Time.fixedDeltaTime), velocity.y);
        }

        internal void ParryRecoil(float direction, float speed, int steps)
        {
            if (!isActiveAndEnabled || Hp <= 0 || Recoiling) return;
            parryRecoilVelocity = Mathf.Sign(direction) * speed;
            parryRecoilSteps = steps;
        }

        private void Play(Reaction state, tk2dSpriteAnimationClip clip, float duration)
        {
            State = state;
            stateEnds = Time.time + duration;
            animator.Resume();
            animator.PlayFromFrame(clip, 0);
        }

        private void Face(bool right)
        {
            facing = right ? 1 : -1;
            var scale = transform.localScale;
            scale.x = right ? xScaleFacingRight : -xScaleFacingRight;
            transform.localScale = scale;
        }

        private void SetPosition(Vector2 point)
        {
            body.linearVelocity = Vector2.zero;
            body.position = point;
            transform.position = new Vector3(point.x, point.y, transform.position.z);
        }

        private static FieldInfo HeroField(string name)
        {
            return typeof(HeroController).GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static float ReadFloat(FieldInfo field, HeroController hero, float fallback)
        {
            var value = field == null ? 0f : (float)field.GetValue(hero);
            return value > 0f ? value : fallback;
        }
    }
}
