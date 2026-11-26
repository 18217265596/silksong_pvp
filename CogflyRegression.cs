using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static class CogflyRegression
    {
        private static readonly MethodInfo ThrowTool = AccessTools.Method(
            typeof(HeroController), "ThrowTool", new[] { typeof(bool) });
        private static readonly MethodInfo ClearFly = AccessTools.Method(typeof(ClockworkHatchling), "ClearEffectInstant");
        private static readonly FieldInfo SelectedTool = AccessTools.Field(typeof(HeroController), "willThrowTool");
        private static readonly FieldInfo FlyDurability = AccessTools.Field(typeof(ClockworkHatchling), "hpCurrent");

        internal static IEnumerator Run(ArenaRuntime arena, HeroController hero, ManualLogSource log, Action<string> fail, Func<string,IEnumerator> capture)
        {
            var data = PlayerData.instance;
            var crest = ToolItemManager.GetCrestByName(data.CurrentCrestID);
            var tool = ToolItemManager.GetToolByName(PracticeDummy.CogflyToolName);
            if (!crest || !tool || ThrowTool == null || ClearFly == null || SelectedTool == null || FlyDurability == null)
            {
                fail("Native Cogfly tool, crest or combat method missing");
                yield break;
            }

            int slot = Array.FindIndex(crest.Slots, item => item.Type == ToolItemType.Red);
            var target = arena.Dummy;
            var ammo = tool.SavedData;
            int existingFlies = ActiveFlies().Length;
            if (!target || slot < 0 || ammo.AmountLeft < 1 || existingFlies != 0)
            {
                fail(string.Format("Native Cogfly preparation failed: crest={0}, redSlot={1}, B={2}, ammo={3}, existingCogflies={4}",
                    crest.name, slot, target != null, ammo.AmountLeft, existingFlies));
                yield break;
            }

            var crestId = crest.name;
            var originalEquips = data.ToolEquips.GetData(crestId).Slots.ConvertAll(item => item.EquippedTool);
            var equipped = new List<string>(new string[crest.Slots.Length]);
            equipped[slot] = tool.name;
            ClockworkHatchling fly = null;
            string error = null;
            try
            {
                var lastCharge=ammo;
                lastCharge.AmountLeft=1;
                tool.SavedData=lastCharge;
                SetTools(crestId, equipped);
                arena.ResetRound();
                var targetPosition = (Vector2)target.transform.position;
                var playerPosition = targetPosition - new Vector2(4f, 0f);
                hero.Body.position = playerPosition;
                hero.transform.position = new Vector3(playerPosition.x, playerPosition.y, hero.transform.position.z);
                hero.FaceRight();
                Physics2D.SyncTransforms();
                yield return new WaitForFixedUpdate();

                var bTool=Array.Find(target.Tools, item=>item.Binding==AttackToolBinding.Up);
                if(bTool.Ammo<=0 || bTool.Ammo!=bTool.MaxAmmo){fail("B did not start with its own full Cogfly supply");yield break;}
                int masksBefore = target.Hp;
                int hitsBefore = arena.HitsTaken;
                int playerMasks = data.health;
                int playerBlueMasks = data.healthBlue;
                var binding = ToolItemManager.GetAttackToolBinding(tool);
                var boundTool = binding.HasValue
                    ? ToolItemManager.GetBoundAttackTool(binding.Value, ToolEquippedReadSource.Active)
                    : null;
                bool canThrow = hero.CanThrowTool(false);
                if (boundTool != tool || !canThrow)
                {
                    error = string.Format("Native Cogfly unavailable: crest={0}, redSlot={1}, binding={2}, boundTool={3}, canThrow={4}, ammo={5}",
                        crestId, slot, binding, boundTool ? boundTool.name : "none", canThrow, tool.SavedData.AmountLeft);
                }
                else
                {
                    // Supply the tool selected by the crest binding, then let the native
                    // release validate, spend the charge, and spawn the actual prefab.
                    SelectedTool.SetValue(hero, tool);
                    try
                    {
                        ThrowTool.Invoke(hero, new object[] { false });
                    }
                    finally
                    {
                        SelectedTool.SetValue(hero, null);
                    }
                    var spawned = ActiveFlies();
                    if (spawned.Length != 1 || tool.SavedData.AmountLeft != 0)
                    {
                        error = string.Format("One native tool release created {0} Cogflies and spent {1} ammo",
                            spawned.Length, 1 - tool.SavedData.AmountLeft);
                    }
                    else
                    {
                        fly = spawned[0];
                        Func<bool> aUnchanged = () => data.health == playerMasks &&
                            data.healthBlue == playerBlueMasks && tool.SavedData.AmountLeft == 0 &&
                            Array.Find(target.Tools,item=>item.Binding==AttackToolBinding.Up).Ammo==bTool.Ammo;
                        yield return Observe(arena, target, fly, masksBefore, hitsBefore, aUnchanged, log,
                            value => error = value);
                        if(error==null && capture!=null)yield return capture("A-empty-B-full");
                        if (error == null && ActiveFlies().Length != 0)
                            error = "A Cogfly remained active after the original instance completed its lifespan";
                    }
                }
            }
            finally
            {
                if (fly && fly.isActiveAndEnabled) ClearFly.Invoke(fly, null);
                SetTools(crestId, originalEquips);
                tool.SavedData = ammo;
                ToolItemManager.ReportAllBoundAttackToolsUpdated();
                arena.ResetRound();
            }

            if (error != null) fail(error);
            else log.LogInfo("Audited one native Cogfly use through five hits, B's invulnerability, original removal and unchanged A health");
        }

        private static IEnumerator Observe(ArenaRuntime arena, PracticeDummy target, ClockworkHatchling fly,
            int masksBefore, int hitsBefore, Func<bool> aUnchanged, ManualLogSource log, Action<string> fail)
        {
            int durability = (int)FlyDurability.GetValue(fly);
            int id = fly.GetInstanceID();
            if (durability != 5 || masksBefore <= durability)
            {
                fail(string.Format("Cogfly {0} lifespan audit requires five native charges and a surviving B, got {1} and {2}",
                    id, durability, masksBefore));
                yield break;
            }

            float deadline = Time.realtimeSinceStartup + 22f;
            float lastHit = 0f;
            int confirmed = 0;
            bool sawAttack = false;
            bool invulnerabilityEnded = true;

            while (fly && fly.isActiveAndEnabled && Time.realtimeSinceStartup < deadline)
            {
                if (!aUnchanged())
                {
                    fail("Native Cogfly altered A's health or used more than one tool charge");
                    yield break;
                }

                int count = arena.HitsTaken - hitsBefore;
                if (count > durability || count > confirmed + 1 || target.Hp != masksBefore - count)
                {
                    fail(string.Format("Cogfly {0} dealt unexpected damage: hits={1}, B={2} masks",
                        id, count, target.Hp));
                    yield break;
                }

                var state = fly.CurrentState;
                int remaining = (int)FlyDurability.GetValue(fly);
                if (count == confirmed)
                {
                    sawAttack |= state == ClockworkHatchling.State.Attack;
                    invulnerabilityEnded |= !target.IsInvulnerable;
                }
                else if (remaining == durability - count)
                {
                    bool recovered = count == durability
                        ? state == ClockworkHatchling.State.None
                        : state == ClockworkHatchling.State.Recoil;
                    if (!sawAttack || !invulnerabilityEnded || !target.IsInvulnerable || !recovered)
                    {
                        fail(string.Format("Cogfly {0} hit {1} missed native attack, recoil/burst or B's i-frames: " +
                            "attack={2}, iFramesEnded={3}, iFramesActive={4}, state={5}",
                            id, count, sawAttack, invulnerabilityEnded, target.IsInvulnerable, state));
                        yield break;
                    }

                    if (count == 1)
                        log.LogInfo(string.Format("Cogfly {0} first hit: B {1} -> {2} masks",
                            id, masksBefore, target.Hp));
                    else if (count == 2)
                        log.LogInfo(string.Format("Cogfly {0} second hit: B {1} masks, durability {2} -> {3}, delay {4:F2}s",
                            id, target.Hp, durability, remaining, Time.time - lastHit));
                    else
                        log.LogInfo(string.Format("Cogfly {0} hit {1}/{2}: B {3} masks, durability {4}, delay {5:F2}s",
                            id, count, durability, target.Hp, remaining, Time.time - lastHit));

                    confirmed = count;
                    lastHit = Time.time;
                    sawAttack = false;
                    invulnerabilityEnded = false;
                }
                yield return null;
            }

            bool destroyed = !fly;
            bool inactive = fly && !fly.gameObject.activeInHierarchy;
            if (confirmed == durability && (destroyed || inactive) && aUnchanged() &&
                arena.HitsTaken == hitsBefore + durability && target.Hp == masksBefore - durability)
            {
                log.LogInfo(string.Format("Cogfly {0} {1} after all {2} hits using one charge",
                    id, destroyed ? "natively destroyed" : "returned inactive to the native pool", durability));
                yield break;
            }

            fail(string.Format("Cogfly {0} did not complete its native lifespan: hits={1}/{2}, B={3}/{4}, " +
                "state={5}, active={6}, AUnchanged={7}", id, confirmed, durability, target.Hp, masksBefore,
                fly ? fly.CurrentState.ToString() : "gone", fly && fly.isActiveAndEnabled, aUnchanged()));
        }

        private static ClockworkHatchling[] ActiveFlies()
        {
            return UnityEngine.Object.FindObjectsByType<ClockworkHatchling>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        }

        private static void SetTools(string crestId, List<string> tools)
        {
            ToolItemManager.SetEquippedTools(crestId, tools);
            ToolItemManager.SendEquippedChangedEvent(true);
            ToolItemManager.ReportAllBoundAttackToolsUpdated();
        }
    }
}
