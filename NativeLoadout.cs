using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static class NativeLoadout
    {
        private const string ToolsPane = "Tools";
        private const string OpenInventoryEvent = "BUTTON PRESSED";
        private static PlayerData activePlayer;
        private static bool previousEquipAnywhere;

        internal static string InventoryStatus { get; private set; }
        private static readonly System.Reflection.FieldInfo CrestManager = AccessTools.Field(typeof(InventoryToolCrestList), "manager");
        private static readonly System.Reflection.FieldInfo PendingPaneEnd = AccessTools.Field(typeof(InventoryToolCrestList), "queuedPaneEnded");
        private static readonly System.Reflection.MethodInfo StartNativeCrestPicker = AccessTools.Method(typeof(InventoryToolCrestList), "StartSwitchingCrests");

        internal static InventoryToolCrestList OpenNativeCrestPicker()
        {
            if (!IsActive() || !activePlayer.isInventoryOpen) return null;
            foreach (var list in UnityEngine.Object.FindObjectsByType<InventoryToolCrestList>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!list.isActiveAndEnabled || !list.CurrentCrest || !list.CanChangeCrests()) continue;
                var pane = list.GetComponentInParent<InventoryPaneBase>();
                // Let the stock inventory finish the previous page's exit before starting a new wheel.
                if (!pane || !pane.IsPaneActive || (bool)PendingPaneEnd.GetValue(list)) continue;
                if (list.IsSwitchingCrests) return list;
                var manager = CrestManager.GetValue(list) as InventoryItemToolManager;
                if (!manager || !manager.BeginSwitchingCrest()) continue;
                StartNativeCrestPicker.Invoke(list, null);
                return list;
            }
            return null;
        }

        private static bool IsActive()
        {
            if (!DuelSaveScope.Enabled || activePlayer == null || !PlayerData.HasInstance ||
                !ReferenceEquals(activePlayer, PlayerData.instance))
                return false;
            var manager = GameManager.SilentInstance;
            return manager && manager.IsGameplayScene();
        }

        // The caller must activate the session's save guard and isolate PlayerData first.
        internal static bool Activate()
        {
            if (!DuelSaveScope.Enabled) return false;
            var manager = GameManager.SilentInstance;
            if (!manager || !manager.hero_ctrl || !manager.IsGameplayScene() || !PlayerData.HasInstance)
                return false;

            var data = PlayerData.instance;
            if (ReferenceEquals(activePlayer, data)) return true;

            var crests = ToolItemManager.GetAllCrests();
            var tools = ToolItemManager.GetAllTools().Where(tool => tool).ToList();
            if (crests == null || crests.Count == 0 || tools.Count == 0)
                return false;

            UnlockAbilities(data);
            UnlockCrests(data, crests);
            UnlockTools(data, tools);
            GrantInventoryItems(data);

            ToolItemManager.IncrementVersion();
            ToolItemManager.SendEquippedChangedEvent(true);
            ToolItemManager.ReportAllBoundAttackToolsUpdated();
            manager.hero_ctrl.MaxHealth();
            manager.hero_ctrl.RefillSilkToMaxSilent();

            if (activePlayer == null)
                previousEquipAnywhere = CheatManager.CanChangeEquipsAnywhere;
            CheatManager.CanChangeEquipsAnywhere = true;
            activePlayer = data;
            return true;
        }

        internal static void Deactivate()
        {
            if (activePlayer == null) return;
            CheatManager.CanChangeEquipsAnywhere = previousEquipAnywhere;
            activePlayer = null;
        }

        // The native opening transition checks permissions, pauses the game, and selects the pane.
        internal static bool OpenCrests()
        {
            if (!IsActive()) return InventoryWait("practice loadout inactive");
            if (activePlayer.isInventoryOpen)
            {
                InventoryStatus = "native inventory open";
                return true;
            }

            var manager = GameManager.SilentInstance;
            var hero = manager.hero_ctrl;
            if (!hero) return InventoryWait("hero unavailable");

            var inventory = manager.inventoryFSM;
            if (!inventory || !inventory.isActiveAndEnabled)
                return InventoryWait("native inventory FSM unavailable");

            var fsm = inventory.Fsm;
            var state = fsm.ActiveState;
            if (state == null) return InventoryWait("native inventory FSM has no active state");

            var route = state.Transitions.FirstOrDefault(transition => transition.EventName == OpenInventoryEvent);
            if (route == null)
                return InventoryWait("native inventory waiting in " + state.Name);

            if (!hero.CanOpenInventory())
            {
                return InventoryWait("native inventory rejected in " + state.Name +
                    "; paused=" + manager.isPaused + ", respawning=" + manager.RespawningHero +
                    ", transition=" + hero.cState.transitioning + ", hero=" + hero.hero_state +
                    ", blocked=" + hero.IsInputBlocked() + ", canInput=" + hero.CanInput() +
                    ", relinquished=" + hero.controlReqlinquished + ", recoiling=" + hero.cState.recoiling +
                    ", hazard=" + (hero.cState.hazardDeath || hero.cState.hazardRespawning) +
                    ", cutscene=" + hero.cState.isInCutsceneMovement + ", disableInventory=" + activePlayer.disableInventory +
                    ", disablePause=" + activePlayer.disablePause);
            }

            InventoryPaneList.SetNextOpen(ToolsPane);
            fsm.Event(route.FsmEvent);
            InventoryStatus = "native inventory request sent; state=" + fsm.ActiveStateName;
            return true;
        }

        private static bool InventoryWait(string reason)
        {
            InventoryStatus = reason;
            return false;
        }

        private static void UnlockAbilities(PlayerData data)
        {
            data.GetAllPowerups();
            data.hasSuperJump = true;
            data.hasHarpoonDash = true;
            data.hasNeedolin = true;
            data.hasChargeSlash = true;
            data.hasSilkSpecial = true;
            data.hasNeedleThrow = true;
            data.hasThreadSphere = true;
            data.hasParry = true;
            data.hasSilkCharge = true;
            data.hasSilkBomb = true;
            data.hasSilkBossNeedle = true;
            data.disableInventory = false;
            data.disableSilkAbilities = false;

            // The native upgrades award achievements; set their resulting values in memory instead.
            data.nailUpgrades = Math.Max(data.nailUpgrades, 4);
            data.maxHealthBase = Math.Max(data.maxHealthBase, 10);
            data.maxHealth = Math.Max(data.maxHealth, data.maxHealthBase);

            data.silkMax = Math.Max(data.silkMax, 21);
            data.silkRegenMax = Math.Max(data.silkRegenMax, 3);
            data.IsSilkSpoolBroken = false;
            data.UnlockSilkFinalCutscene = false;
            data.silk = data.silkMax;
        }

        private static void UnlockCrests(PlayerData data, List<ToolCrest> crests)
        {
            data.UnlockedExtraBlueSlot = true;
            data.UnlockedExtraYellowSlot = true;
            foreach (var crest in crests)
            {
                if (!crest) continue;

                var saved = crest.SaveData;
                if (saved.Slots == null) saved.Slots = new List<ToolCrestsData.SlotData>();
                var slots = crest.Slots;
                if (slots != null)
                {
                    while (saved.Slots.Count < slots.Length)
                        saved.Slots.Add(new ToolCrestsData.SlotData());
                    for (var index = 0; index < slots.Length; index++)
                    {
                        var slot = saved.Slots[index];
                        slot.IsUnlocked = true;
                        saved.Slots[index] = slot;
                    }
                }

                saved.IsUnlocked = true;
                saved.DisplayNewIndicator = false;
                crest.SaveData = saved;
            }

            var current = ToolItemManager.GetCrestByName(data.CurrentCrestID);
            if (!current || current.IsHidden || current.IsUpgradedVersionUnlocked)
            {
                var upgraded = ToolItemManager.GetCrestByName("Hunter_v3");
                var crest = upgraded ? upgraded : crests.FirstOrDefault(item => item && item.IsVisible);
                if (crest) ToolItemManager.SetEquippedCrest(crest.name);
            }
        }

        private static void UnlockTools(PlayerData data, List<ToolItem> tools)
        {
            data.SeenToolGetPrompt = true;
            data.SeenToolWeaponGetPrompt = true;
            data.SeenToolEquipPrompt = true;
            data.SeenToolUsePrompt = true;
            foreach (var tool in tools)
            {
                var saved = tool.SavedData;
                saved.IsUnlocked = true;
                saved.IsHidden = false;
                saved.HasBeenSeen = true;
                saved.AmountLeft = Math.Max(saved.AmountLeft, ToolItemManager.GetToolStorageAmount(tool));
                tool.SavedData = saved;

                // Liquid tools track refills separately from their equipped charges.
                var liquid = tool as ToolItemStatesLiquid;
                if (!liquid) continue;
                var refills = data.ToolLiquids.GetData(tool.name);
                refills.RefillsLeft = Math.Max(refills.RefillsLeft, liquid.RefillsMax);
                data.ToolLiquids.SetData(tool.name, refills);
            }
        }

        private static void GrantInventoryItems(PlayerData data)
        {
            var collectables = CollectableItemManager.SilentInstance;
            if (collectables)
            {
                foreach (var item in collectables.GetAllCollectables())
                {
                    // Granting cargo starts its delivery quest and adds a damage meter to the player HUD.
                    if (!item || item is CollectableItemPlayerDataStack || item is DeliveryQuestItem) continue;
                    var saved = data.Collectables.GetData(item.name);
                    saved.Amount = Math.Max(saved.Amount, 1);
                    data.Collectables.SetData(item.name, saved);
                }
                CollectableItemManager.IncrementVersion();
            }

            if (!CollectableRelicManager.SilentInstance) return;
            foreach (var relic in CollectableRelicManager.GetAllRelics())
            {
                if (!relic) continue;
                var saved = relic.SavedData;
                saved.IsCollected = true;
                saved.IsDeposited = false;
                relic.SavedData = saved;
            }
        }
    }
}
