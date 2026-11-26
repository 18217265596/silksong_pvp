using System;
using System.Collections;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static partial class HitFeelAudit
    {
        private static readonly FieldInfo BInvulnerableUntil =
            AccessTools.Field(typeof(PracticeDummy), "invulnerableUntil");

        private static readonly FieldInfo HeroWoundAudio =
            AccessTools.Field(typeof(HeroController), "woundAudioTable");

        private static Action AttachStrictCounters(Harmony patches)
        {
            Patch(patches, typeof(SpriteFlash), "Flash", new[] { typeof(Color), typeof(float), typeof(float),
                typeof(float), typeof(float), typeof(float), typeof(bool), typeof(int), typeof(int), typeof(bool) },
                "FighterFlashRequested");
            Patch(patches, typeof(SpriteFlash), "FlashEnemyHit", Type.EmptyTypes, "DamageFlashRequested");
            Patch(patches, typeof(RandomAudioClipTableExtensions), "SpawnAndPlayOneShot",
                new[] { typeof(RandomAudioClipTable), typeof(Vector3), typeof(bool) }, "HeroWoundRequested");
            Patch(patches, typeof(AudioSource), "PlayOneShot", new[] { typeof(AudioClip), typeof(float) },
                "FighterAudioRequested");
            Patch(patches, typeof(HeroController), "StartInvulnerable", new[] { typeof(float) }, "AImmunityStarted");

            var responder = typeof(PracticeDummy).GetInterfaceMap(typeof(IHitResponder));
            for (int i = 0; i < responder.InterfaceMethods.Length; i++)
            {
                if (responder.InterfaceMethods[i].Name != "Hit") continue;
                patches.Patch(responder.TargetMethods[i],
                    prefix: new HarmonyMethod(typeof(HitFeelAudit), "BNativeHitReceived"));
                break;
            }
            patches.Patch(AccessTools.Method(typeof(BCombatActions), "NeedleContact"),
                postfix: new HarmonyMethod(typeof(HitFeelAudit), "BNeedleGeometryChecked"));

            // Keep the measurement buildable against the old release so the same four-route
            // baseline can be run without a dependency on the new production impact helper.
            var impact = AccessTools.TypeByName("SilkDuel.DuelImpact");
            var evt = impact == null ? null : impact.GetEvent("NeedleContactPlayed", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (evt == null) return null;
            Action<Transform, Vector2> receive = ContactImpactObserved;
            evt.GetAddMethod(true).Invoke(null, new object[] { receive });
            return () => evt.GetRemoveMethod(true).Invoke(null, new object[] { receive });
        }

        private static bool IsObservedFighter(Transform target)
        {
            return current != null && current.Target != null && target != null &&
                (target == current.Target.transform || target.IsChildOf(current.Target.transform));
        }

        private static void FighterFlashRequested(SpriteFlash __instance)
        {
            if (IsObservedFighter(__instance.transform)) ++current.FlashRequests;
        }

        private static void DamageFlashRequested(SpriteFlash __instance)
        {
            // InvulnerablePulse repeats the general Flash call throughout a single wound.
            if (IsObservedFighter(__instance.transform)) ++current.DamageFlashRequests;
        }

        private static void HeroWoundRequested(RandomAudioClipTable __0)
        {
            var hero = HeroController.SilentInstance;
            if (hero != null && __0 != null && IsObservedFighter(hero.transform) &&
                ReferenceEquals(__0, HeroWoundAudio.GetValue(hero))) ++current.WoundAudioRequests;
        }

        private static void FighterAudioRequested(AudioSource __instance, AudioClip __0)
        {
            if (__0 != null && IsObservedFighter(__instance.transform)) ++current.WoundAudioRequests;
        }

        private static void AImmunityStarted(HeroController __instance)
        {
            if (IsObservedFighter(__instance.transform)) ++current.InvulnerabilityStarts;
        }

        private static void BNativeHitReceived(PracticeDummy __instance, HitInstance __0)
        {
            if (!IsObservedFighter(__instance.transform)) return;
            ++current.FighterBContacts;
            current.FighterBLastHit = __0;
        }

        private static void BNeedleGeometryChecked(bool __result)
        {
            if (current == null) return;
            ++current.NeedleContactSamples;
            if (!__result) ++current.NeedleMissSamples;
        }

        private static void ContactImpactObserved(Transform target, Vector2 point)
        {
            if (IsObservedFighter(target)) ++current.NeedleImpactCount;
        }

        private static bool VerifyBReaction(Probe duel, HeroController hero, Action<string> fail)
        {
            if (duel.Damage == 1 && duel.SawStun && duel.SawGravityHold && duel.RestoredGravity && duel.Launched &&
                duel.FlashPeak > 0.1f && duel.DamageFlashRequests == 1 && duel.NeedleImpactCount == 1 &&
                duel.Freeze.Count == 1 && duel.MinimumTimeScale <= hero.DAMAGE_FREEZE_SPEED + 0.05f)
                return true;

            fail("Accepted A needle did not give B exactly one native contact effect with Stun, knockback, gravity hold and release, freeze and visible flash");
            return false;
        }

        private static bool VerifyAReaction(Probe duelIncoming, Probe stockIncoming, Action<string> fail)
        {
            if (duelIncoming.Damage == 1 && duelIncoming.SawStun && duelIncoming.FlashPeak > 0.1f &&
                duelIncoming.NeedleImpactCount == 1 && duelIncoming.Freeze.Count == 1 &&
                stockIncoming.Freeze.Count == 1 && duelIncoming.Freeze[0] == stockIncoming.Freeze[0] &&
                duelIncoming.MinimumTimeScale <= stockIncoming.MinimumTimeScale + 0.05f)
                return true;

            fail("Accepted B needle did not give A one contact effect and the original incoming-hit Stun, flash and freeze");
            return false;
        }

        private static IEnumerator CheckBInvulnerability(ArenaRuntime arena, HeroController hero,
            Action<string> fail, Action<string> info)
        {
            arena.Settings.Mode = BControlMode.Standing;
            arena.ResetRound();
            yield return new WaitForSecondsRealtime(0.35f);

            var b = arena.Dummy;
            var body = b.GetComponent<Rigidbody2D>();
            var trace = new Probe("A's repeated needle during B invulnerability", b.gameObject, body, () => b.Hp,
                () => b.IsInvulnerable, () => b.State == PracticeDummy.Reaction.Recoil,
                b.GetComponentInChildren<tk2dSpriteAnimator>());
            current = trace;

            ArrangeANeedle(hero, body);
            yield return new WaitForFixedUpdate();
            int full = b.Hp;
            Attack(hero);
            yield return WaitUntil(() => b.Hp != full, 0.8);
            if (b.Hp != full - 1 || !b.IsInvulnerable || trace.FighterBContacts == 0)
            {
                fail("Could not open B's invulnerability with a physical A needle");
                yield break;
            }

            HitInstance nativeHit = trace.FighterBLastHit;
            float windowEnd = (float)BInvulnerableUntil.GetValue(b);
            yield return new WaitForSeconds(0.48f);
            int feedback = trace.FeedbackCount;
            int contacts = trace.FighterBContacts;
            int blockedHealth = b.Hp;
            ArrangeANeedle(hero, body);
            yield return new WaitForFixedUpdate();
            Attack(hero);
            yield return WaitUntil(() => trace.FighterBContacts > contacts || !b.IsInvulnerable, 0.45);
            if (trace.FighterBContacts <= contacts || !b.IsInvulnerable || b.Hp != blockedHealth)
            {
                fail("A's second physical needle did not reach B during the protected window, or incorrectly dealt health damage");
                yield break;
            }

            nativeHit.IgnoreInvulnerable = true;
            ((IHitResponder)b).Hit(nativeHit);
            yield return null;
            if (b.Hp != blockedHealth || trace.FeedbackCount != feedback ||
                (float)BInvulnerableUntil.GetValue(b) != windowEnd)
            {
                fail("B's protected replay changed masks, feedback or expiry: masks " + blockedHealth + " -> " +
                    b.Hp + ", prior feedback=" + feedback + ", expiry " + windowEnd + " -> " +
                    BInvulnerableUntil.GetValue(b) + ", " + trace.FeedbackSummary());
                yield break;
            }

            yield return WaitUntil(() => !b.IsInvulnerable, 1.3);
            if (b.IsInvulnerable)
            {
                fail("B's protected window did not end");
                yield break;
            }

            ArrangeANeedle(hero, body);
            yield return new WaitForFixedUpdate();
            int impacts = trace.NeedleImpactCount;
            Attack(hero);
            yield return WaitUntil(() => b.Hp != blockedHealth, 0.8);
            if (b.Hp != blockedHealth - 1 || trace.NeedleImpactCount != impacts + 1)
            {
                fail("A's third physical needle failed to deal exactly one mask and one contact effect after B recovered");
                yield break;
            }

            current = null;
            info("B invulnerability: a real second A needle and a replay of the same native hit marked IgnoreInvulnerable were blocked without replaying feedback or extending expiry; the post-window needle hit once");
        }

        private static IEnumerator CheckAInvulnerability(ArenaRuntime arena, HeroController hero,
            Action<string> fail, Action<string> info)
        {
            arena.Settings.Mode = BControlMode.Gamepad;
            arena.ResetRound();
            yield return new WaitForSecondsRealtime(0.4f);
            var b = arena.Dummy;
            var body = b.GetComponent<Rigidbody2D>();
            var trace = ObserveHero("B's repeated needle during A invulnerability", hero);
            current = trace;

            ArrangeBNeedle(hero, body);
            yield return new WaitForFixedUpdate();
            int full = CurrentAHp();
            if (!b.TryNeedle())
            {
                fail("B could not attempt the first real needle for A's invulnerability audit");
                yield break;
            }
            yield return WaitUntil(() => CurrentAHp() != full, 0.8);
            if (CurrentAHp() != full - 1 || !hero.cState.Invulnerable || trace.InvulnerabilityStarts != 1)
            {
                fail("Could not observe one protected A window starting from the real B needle");
                yield break;
            }

            int hurtHp = CurrentAHp();
            int firstHit = b.NeedleHits;
            yield return new WaitForSeconds(0.48f);
            int feedback = trace.FeedbackCount;
            int attackUses = b.NeedleUses;
            int contactProbes = trace.NeedleContactSamples - trace.NeedleMissSamples;
            ArrangeBNeedle(hero, body);
            yield return new WaitForFixedUpdate();
            if (!b.TryNeedle())
            {
                fail("B's real second needle did not start during A's protected window");
                yield break;
            }
            yield return WaitUntil(() => trace.NeedleContactSamples - trace.NeedleMissSamples > contactProbes ||
                !hero.cState.Invulnerable, 0.45);
            if (b.NeedleUses <= attackUses || !hero.cState.Invulnerable ||
                trace.NeedleContactSamples - trace.NeedleMissSamples <= contactProbes)
            {
                fail("B's second needle never geometrically reached A during the protected window");
                yield break;
            }

            // A's native damage signature has no IgnoreInvulnerable field. Exercise
            // its real combat entry once directly alongside the second physical swing.
            hero.TakeDamage(b.gameObject, CollisionSide.right, 1, HazardType.ENEMY);
            yield return null;
            if (CurrentAHp() != hurtHp || b.NeedleHits != firstHit || trace.FeedbackCount != feedback ||
                trace.InvulnerabilityStarts != 1)
            {
                fail("A's protected hit changed masks, feedback or expiry: masks " + hurtHp + " -> " +
                    CurrentAHp() + ", B needle hits " + firstHit + " -> " + b.NeedleHits +
                    ", prior feedback=" + feedback + ", " + trace.FeedbackSummary());
                yield break;
            }

            yield return WaitUntil(() => !hero.cState.Invulnerable && hero.CanTakeDamage(), 1.3);
            if (hero.cState.Invulnerable || !hero.CanTakeDamage())
            {
                fail("A's protected window did not end");
                yield break;
            }
            ArrangeBNeedle(hero, body);
            yield return new WaitForFixedUpdate();
            int impacts = trace.NeedleImpactCount;
            if (!b.TryNeedle())
            {
                fail("B's real post-window needle did not start");
                yield break;
            }
            yield return WaitUntil(() => CurrentAHp() != hurtHp, 0.8);
            if (CurrentAHp() != hurtHp - 1 || b.NeedleHits != firstHit + 1 ||
                trace.NeedleImpactCount != impacts + 1)
            {
                fail("B's post-window needle failed to deal exactly one mask and one contact effect after A recovered");
                yield break;
            }

            current = null;
            info("A invulnerability: a real second B swing and a second native enemy-damage entry were blocked without replaying feedback or opening a new window; the post-window needle hit once");
        }

        private static IEnumerator CheckBNeedleWindow(ArenaRuntime arena, HeroController hero,
            Action<string> fail, Action<string> info, Func<string, IEnumerator> capture)
        {
            arena.Settings.Mode = BControlMode.Gamepad;
            arena.ResetRound();
            yield return new WaitForSecondsRealtime(0.4f);

            var b = arena.Dummy;
            var body = b.GetComponent<Rigidbody2D>();
            var trace = ObserveHero("B's empty and late-contact swings", hero);
            Func<bool> heroRecovered = () => !hero.cState.Invulnerable && !hero.cState.recoiling &&
                !hero.cState.recoilFrozen && hero.CanTakeDamage() && trace.ReadFlash() < 0.01f;
            yield return WaitUntil(heroRecovered, 1.6);
            if (!heroRecovered())
            {
                fail("A did not recover from the preceding hit before the empty swing: invulnerable=" +
                    hero.cState.Invulnerable + ", recoil=" + hero.cState.recoiling +
                    ", frozen=" + hero.cState.recoilFrozen + ", can take damage=" + hero.CanTakeDamage() +
                    ", flash=" + trace.ReadFlash());
                yield break;
            }
            current = trace;
            int hp = CurrentAHp();
            int hits = b.NeedleHits;
            PositionHero(hero, body.position.x - 7f, body.position.y, true);
            yield return new WaitForFixedUpdate();

            if (!b.TryNeedle())
            {
                fail("B's empty swing did not start");
                yield break;
            }
            yield return WaitUntil(() => trace.NeedleMissSamples > 0, 0.8);
            if (trace.NeedleMissSamples == 0)
            {
                fail("The active empty swing never evaluated contact");
                yield break;
            }
            if (capture != null) yield return capture("hit-feel-b-empty-swing");
            yield return new WaitForSeconds(0.58f);
            if (CurrentAHp() != hp || b.NeedleHits != hits || trace.FeedbackCount != 0)
            {
                fail("B's empty swing emitted accepted-hit feedback or damage: masks " + hp + " -> " +
                    CurrentAHp() + ", B needle hits " + hits + " -> " + b.NeedleHits + ", " + trace.FeedbackSummary());
                yield break;
            }

            int previousMisses = trace.NeedleMissSamples;
            if (!b.TryNeedle())
            {
                fail("B's second swing for late entry did not start");
                yield break;
            }

            var physics = new WaitForFixedUpdate();
            double deadline = Time.realtimeSinceStartupAsDouble + 0.7;
            while (trace.NeedleMissSamples == previousMisses && Time.realtimeSinceStartupAsDouble < deadline)
                yield return physics;
            if (trace.NeedleMissSamples == previousMisses || CurrentAHp() != hp)
            {
                fail("B's second swing did not evaluate an initial miss before the late entry");
                yield break;
            }

            ArrangeBNeedle(hero, body);
            yield return WaitUntil(() => CurrentAHp() != hp, 0.7);
            if (CurrentAHp() != hp - 1 || b.NeedleHits != hits + 1 || trace.NeedleImpactCount != 1)
            {
                fail("A entered after B's first active miss, but the same swing did not hit once: masks " + hp +
                    " -> " + CurrentAHp() + ", B needle hits " + hits + " -> " + b.NeedleHits + ", " + trace.FeedbackSummary());
                yield break;
            }
            if (capture != null) yield return capture("hit-feel-b-late-contact");
            yield return new WaitForSeconds(0.32f);
            if (CurrentAHp() != hp - 1 || b.NeedleHits != hits + 1 || trace.NeedleImpactCount != 1)
            {
                fail("A single B swing produced a second damage or contact effect");
                yield break;
            }

            current = null;
            info("B's empty swing showed no accepted-hit feedback; entering range after the first active miss of the next swing produced one mask and one native contact effect");
        }

        private static IEnumerator WaitUntil(Func<bool> condition, double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (!condition() && Time.realtimeSinceStartupAsDouble < until)
                yield return null;
        }

        private static void ArrangeANeedle(HeroController hero, Rigidbody2D b)
        {
            PositionHero(hero, b.position.x - 1.35f, b.position.y, true);
        }

        private static void ArrangeBNeedle(HeroController hero, Rigidbody2D b)
        {
            PositionHero(hero, b.position.x - 1.15f, b.position.y, true);
        }

        private static int CurrentAHp()
        {
            return PlayerData.instance.health + PlayerData.instance.healthBlue;
        }
    }
}