using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace SilkDuel
{
    internal static class DuelSpellDamage
    {
        internal const int Masks = 2;

        private sealed class Cast
        {
            internal readonly string Tool;
            internal readonly int Round;
            internal bool HasHit;

            internal Cast(string tool, int round)
            {
                Tool = tool;
                Round = round;
            }
        }

        private static readonly FieldInfo HeroSilkFsm = AccessTools.Field(typeof(HeroController), "silkSpecialFSM");
        private static readonly Dictionary<string, Cast> LatestCast = new Dictionary<string, Cast>();
        private static readonly ConditionalWeakTable<GameObject, Cast> PooledCasts =
            new ConditionalWeakTable<GameObject, Cast>();

        private static int round;
        private static Cast currentCast;
        private static Cast spawningCast;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(TakeSilk), "OnEnter"),
                prefix: new HarmonyMethod(typeof(DuelSpellDamage), "BeginNativeCast"));

            foreach (var action in new[] { typeof(SpawnObjectFromGlobalPool), typeof(SpawnObjectFromGlobalPoolV2),
                typeof(SpawnRandomObjectsRadialRandom) })
            {
                harmony.Patch(AccessTools.DeclaredMethod(action, "OnEnter"),
                    prefix: new HarmonyMethod(typeof(DuelSpellDamage), "EnterSpawn"),
                    finalizer: new HarmonyMethod(typeof(DuelSpellDamage), "LeaveSpawn"));
            }

            harmony.Patch(AccessTools.DeclaredMethod(typeof(ObjectPool), "ActivateSpawningObject"),
                prefix: new HarmonyMethod(typeof(DuelSpellDamage), "BindPooledCast"));
        }

        internal static void ResetRound()
        {
            ++round;
            currentCast = null;
            LatestCast.Clear();
        }

        private static bool IsHeroSilkFsm(FsmStateAction action)
        {
            var hero = HeroController.SilentInstance;
            var silkFsm = hero ? HeroSilkFsm.GetValue(hero) as PlayMakerFSM : null;
            return silkFsm != null && ReferenceEquals(action.Fsm, silkFsm.Fsm);
        }

        private static string ToolForCastState(string state)
        {
            switch (state)
            {
                case "Start Throw": return BSettings.SilkSpear;
                case "A Sphere Start": return BSettings.ThreadSphere;
                case "Parry Start": return "Parry";
                case "Silk Charge Begin": return "Silk Charge";
                case "Silk Bomb Start":
                case "Silk Bomb Restart": return "Silk Bomb";
                case "BossNeedle Cast": return "Silk Boss Needle";
                default: return null;
            }
        }

        private static void BeginNativeCast(TakeSilk __instance)
        {
            if (!DuelPlugin.ArenaActive || !IsHeroSilkFsm(__instance)) return;
            // The repeat windup for Thread Sphere leads back to A Sphere Start.
            // Capture that actual cast once, alongside the other native release states.
            var tool = ToolForCastState(__instance.State.Name);
            if (tool == null) return;
            currentCast = new Cast(tool, round);
            LatestCast[tool] = currentCast;
        }

        private static void EnterSpawn(FsmStateAction __instance, out Cast __state)
        {
            __state = spawningCast;
            if (!DuelPlugin.ArenaActive) return;
            if (IsHeroSilkFsm(__instance))
            {
                spawningCast = currentCast;
                return;
            }

            // A Rune Rage cluster spawns several separate pooled hitboxes later.
            // They inherit the cluster's cast, including if a new cast has started.
            var parentCast = FindPooledCast(__instance.Owner);
            if (parentCast != null) spawningCast = parentCast;
        }

        private static void LeaveSpawn(Cast __state)
        {
            spawningCast = __state;
        }

        private static void BindPooledCast(GameObject __0)
        {
            // The same object can be reused by the native pool for a different cast.
            PooledCasts.Remove(__0);
            if (spawningCast != null) PooledCasts.Add(__0, spawningCast);
        }

        private static Cast FindPooledCast(GameObject source)
        {
            for (var node = source ? source.transform : null; node != null; node = node.parent)
            {
                Cast cast;
                if (PooledCasts.TryGetValue(node.gameObject, out cast)) return cast;
            }
            return null;
        }

        private static string SkillTool(HitInstance hit)
        {
            if (hit.RepresentingTool && hit.RepresentingTool.Type == ToolItemType.Skill)
                return hit.RepresentingTool.name;

            // The unmodified Cross Stitch's cross-slash hitbox has no ToolItem.
            for (var node = hit.Source ? hit.Source.transform : null; node != null; node = node.parent)
                if (node.name.StartsWith("Hornet_parry_stab_cross_slash_", StringComparison.Ordinal))
                    return "Parry";
            return null;
        }

        internal static bool IsHarpoonDash(HitInstance hit)
        {
            if (!hit.Source || hit.RepresentingTool) return false;
            switch (hit.Source.name)
            {
                case "Harpoon Damager":
                case "Harpoon Dash Damager":
                case "Harpoon Breaker":
                case "Harpoon Tinker":
                    return true;
                default:
                    return false;
            }
        }

        // null leaves ordinary damage to the duel's original conversion.
        internal static int? SkillMasks(HitInstance hit, out Action recordHit)
        {
            recordHit = null;
            var tool = SkillTool(hit);
            if (tool == null) return null;
            var cast = FindPooledCast(hit.Source);
            if (cast == null || cast.Tool != tool) LatestCast.TryGetValue(tool, out cast);
            if (cast == null || cast.Round != round || cast.HasHit) return 0;
            recordHit = () => cast.HasHit = true;
            return Masks;
        }
    }
}