using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using HutongGames.PlayMaker;

namespace SilkDuel
{
    internal sealed class BNativeInventory
    {
        // InventoryFloatingToolSlots uses the same blue slot ID in both native layouts.
        private const string FloatingBlue = "Defend1";
        private static BNativeInventory current;
        [ThreadStatic] private static int scopeDepth;
        private static BNativeInventory Editing { get { return scopeDepth > 0 ? current : null; } }

        private PlayerData data;
        private BSettings settings;
        private PracticeDummy dummy;
        private PlayerData originalPlayer;
        private int originalInventoryPane;
        private FsmInt originalPaneVariable;
        private int originalPaneNumber;
        private InventoryPaneList lockedPanes;
        private bool originalPaneSwapping;

        internal bool Active { get { return current == this; } }
        internal string EditingCrestId { get { return Active ? data.CurrentCrestID : null; } }

        internal bool Begin(BSettings playerSettings, PracticeDummy player)
        {
            if (current != null || playerSettings == null || player == null) return false;
            var shadow = new PlayerData
            {
                ToolEquips = new ToolCrestsData(),
                ExtraToolEquips = new FloatingCrestSlotsData(),
                Tools = new ToolItemsData(),
                CurrentCrestID = playerSettings.CrestId,
                PreviousCrestID = playerSettings.CrestId,
                UnlockedExtraBlueSlot = true,
                atBench = true,
                silk = player.Silk,
                silkMax = player.MaxSilk,
                maxHealth = player.MaxHealth
            };
            foreach (BLoadoutOption option in playerSettings.AvailableCrests)
            {
                ToolCrest crest = ToolItemManager.GetCrestByName(option.Id);
                if (!crest) continue;
                var slots = new List<ToolCrestsData.SlotData>(crest.Slots.Length);
                string[] saved = playerSettings.GetNativeSlots(option.Id);
                for (int i = 0; i < crest.Slots.Length; i++)
                {
                    ToolCrest.SlotInfo slot = crest.Slots[i];
                    string equipped = i < saved.Length ? saved[i] : "";
                    if (saved.Length == 0 || option.Id == shadow.CurrentCrestID)
                    {
                        if (slot.Type == ToolItemType.Red)
                            equipped = playerSettings.GetToolId(slot.AttackBinding);
                        else if (slot.Type == ToolItemType.Skill && slot.AttackBinding == AttackToolBinding.Neutral)
                            equipped = playerSettings.SkillId;
                    }
                    if (slot.Type == ToolItemType.Blue && option.Id == shadow.CurrentCrestID && !playerSettings.SpoolExtender)
                        equipped = "";
                    slots.Add(new ToolCrestsData.SlotData
                    {
                        IsUnlocked = IsSupportedSlot(slot),
                        EquippedTool = ValidateItem(slot, equipped)
                    });
                }
                shadow.ToolEquips.SetData(option.Id, new ToolCrestsData.Data { IsUnlocked = true, Slots = slots });
            }
            List<ToolCrestsData.SlotData> initialSlots = shadow.ToolEquips.GetData(shadow.CurrentCrestID).Slots;
            if (initialSlots == null) return false;
            ToolItem extender = GlobalSettings.Gameplay.SpoolExtenderTool;
            var floating = new ToolCrestsData.SlotData { IsUnlocked = true };
            if (playerSettings.SpoolExtender && extender &&
                (playerSettings.NativeFloatingBlue || !initialSlots.Exists(slot => slot.EquippedTool == extender.name)))
                floating.EquippedTool = extender.name;
            shadow.ExtraToolEquips.SetData(FloatingBlue, floating);
            RemoveFloatingDuplicate(initialSlots, floating.EquippedTool);

            foreach (ToolItem item in ToolItemManager.GetAllTools())
            {
                if (!IsSupportedItem(item)) continue;
                shadow.Tools.SetData(item.name, new ToolItemsData.Data
                {
                    IsUnlocked = true, HasBeenSeen = true, HasBeenSelected = true,
                    AmountLeft = player.Loadout.GetRemainingAmmo(item)
                });
            }
            data = shadow;
            settings = playerSettings;
            dummy = player;
            originalPlayer = PlayerData.instance;
            originalInventoryPane = originalPlayer.currentInvPane;
            PlayMakerFSM inventory = GameManager.SilentInstance.inventoryFSM;
            originalPaneVariable = inventory.FsmVariables.FindFsmInt("Current Pane Num");
            originalPaneNumber = originalPaneVariable.Value;
            current = this;
            ToolItemManager.IncrementVersion();
            return true;
        }

        internal void End(bool commit)
        {
            if (!Active) return;
            current = null;
            try
            {
                if (commit) Commit();
            }
            finally
            {
                originalPlayer.currentInvPane = originalInventoryPane;
                originalPlayer = null;
                originalPaneVariable.Value = originalPaneNumber;
                originalPaneVariable = null;
                if (lockedPanes) lockedPanes.CanSwitchPanes = originalPaneSwapping;
                lockedPanes = null;
                data = null;
                settings = null;
                dummy = null;
                ToolItemManager.IncrementVersion();
            }
        }

        private void Commit()
        {
            string crestId = data.CurrentCrestID;
            ToolCrest crest = ToolItemManager.GetCrestByName(crestId);
            List<ToolCrestsData.SlotData> slots = data.ToolEquips.GetData(crestId).Slots;
            if (!crest || slots == null) return;
            foreach (BLoadoutOption option in settings.AvailableCrests)
            {
                List<ToolCrestsData.SlotData> saved = data.ToolEquips.GetData(option.Id).Slots;
                if (saved != null) settings.SetNativeSlots(option.Id, saved.Select(slot => slot.EquippedTool));
            }
            settings.CrestId = crestId;
            string[] tools = new string[3];
            string skill = "";
            for (int i = 0; i < slots.Count; i++)
            {
                ToolCrest.SlotInfo info = crest.Slots[i];
                if (info.Type == ToolItemType.Red) tools[(int)info.AttackBinding] = slots[i].EquippedTool;
                else if (info.Type == ToolItemType.Skill && info.AttackBinding == AttackToolBinding.Neutral)
                    skill = slots[i].EquippedTool;
            }
            for (int i = 0; i < tools.Length; i++) settings.SetToolId((AttackToolBinding)i, tools[i]);
            settings.SkillId = skill;
            ToolItem extender = GlobalSettings.Gameplay.SpoolExtenderTool;
            settings.NativeFloatingBlue = extender && data.ExtraToolEquips.GetData(FloatingBlue).EquippedTool == extender.name;
            settings.SpoolExtender = extender && (settings.NativeFloatingBlue || slots.Exists(slot => slot.EquippedTool == extender.name));
            dummy.ApplySettings();
        }

        private static bool IsSupportedItem(ToolItem item)
        {
            return item && (BCombatActions.SupportsTool(item) || BCombatActions.SupportsSkill(item) ||
                item == GlobalSettings.Gameplay.SpoolExtenderTool);
        }

        private static bool IsSupportedSlot(ToolCrest.SlotInfo slot)
        {
            return slot.Type != ToolItemType.Skill || slot.AttackBinding == AttackToolBinding.Neutral;
        }

        private static string ValidateItem(ToolCrest.SlotInfo slot, string id)
        {
            if (!IsSupportedSlot(slot) || string.IsNullOrEmpty(id)) return "";
            ToolItem item = ToolItemManager.GetToolByName(id);
            return IsSupportedItem(item) && item.Type == slot.Type ? id : "";
        }

        internal static void Install(Harmony harmony)
        {
            foreach (Type type in new[]
            {
                typeof(InventoryItemToolManager), typeof(InventoryToolCrestList), typeof(InventoryToolCrest),
                typeof(InventoryToolCrestSlot), typeof(InventoryFloatingToolSlots), typeof(InventoryItemTool)
            })
            {
                WrapInventoryMethods(harmony, type);
            }
            harmony.Patch(AccessTools.PropertyGetter(typeof(PlayerData), "instance"), prefix: Patch("ReadPlayerData"));
            harmony.Patch(AccessTools.Method(typeof(InventoryToolCrestList), "Setup"), transpiler: Patch("ReadScopedManagerData"));
            harmony.Patch(AccessTools.PropertyGetter(typeof(PlayerDataTest), "IsFulfilled"), transpiler: Patch("ReadScopedManagerData"));
            harmony.Patch(AccessTools.Method(typeof(InventoryPaneList), "BeginPane"), postfix: Patch("LockPane"));
            harmony.Patch(AccessTools.Method(typeof(InventoryPaneList), "OnOpeningInventory"), transpiler: Patch("ReadOpeningPaneCount"));
            harmony.Patch(AccessTools.PropertySetter(typeof(InventoryPaneList), "CanSwitchPanes"), prefix: Patch("KeepPaneLocked"));
            harmony.Patch(AccessTools.Method(typeof(ActionButtonIconBase), "GetButtonIcon"), transpiler: Patch("ReadCrestPromptSkin"));
            harmony.Patch(AccessTools.Method(typeof(InventoryItemToolManager), "GetItems"), postfix: Patch("FilterInventory"));
            harmony.Patch(AccessTools.PropertyGetter(typeof(InventoryItemToolManager), "CanUnlockSlot"), postfix: Patch("PreventSlotPurchase"));
            harmony.Patch(AccessTools.PropertyGetter(typeof(InventoryToolCrestSlot), "IsLocked"), postfix: Patch("LockExtraSkillSlots"));
            harmony.Patch(AccessTools.Method(typeof(InventoryItemToolManager), "PlaceTool"), prefix: Patch("ValidatePlacement"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "SetEquippedCrest"), prefix: Patch("SetCrest"));
            harmony.Patch(AccessTools.Method(typeof(InventoryToolCrestList), "SetCurrentCrest"), postfix: Patch("RefreshSelectedSlots"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "SetEquippedTools"), prefix: Patch("SetCrestSlots"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "SetExtraEquippedTool", new[] { typeof(string), typeof(string) }),
                prefix: Patch("SetFloatingSlot"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "UnequipTool"), prefix: Patch("Unequip"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "IsToolEquipped", new[] { typeof(ToolItem), typeof(ToolEquippedReadSource) }),
                prefix: Patch("IsEquipped"));
            harmony.Patch(AccessTools.PropertyGetter(typeof(ToolItemManager.ToolStatus), "IsEquipped"), prefix: Patch("ReadEquipped"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "SendEquippedChangedEvent"), prefix: Patch("SendEquips"));
            harmony.Patch(AccessTools.Method(typeof(ToolItemManager), "TryReplenishTools"), prefix: Patch("SkipInventoryReplenish"));
        }

        private static HarmonyMethod Patch(string name)
        {
            return new HarmonyMethod(AccessTools.Method(typeof(BNativeInventory), name));
        }

        private static void WrapInventoryMethods(Harmony harmony, Type type)
        {
            foreach (MethodInfo method in AccessTools.GetDeclaredMethods(type))
                if (!method.ContainsGenericParameters && method.GetMethodBody() != null)
                    harmony.Patch(method, prefix: Patch("Enter"), finalizer: Patch("Exit"));
            // UI animations and delayed native callbacks resume after the original scoped call.
            foreach (Type nested in type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic))
                WrapInventoryMethods(harmony, nested);
        }

        private static void Enter(out bool __state)
        {
            __state = current != null;
            if (__state) scopeDepth++;
        }

        private static Exception Exit(Exception __exception, bool __state)
        {
            if (__state) scopeDepth--;
            return __exception;
        }

        private static bool ReadPlayerData(ref PlayerData __result)
        {
            if (Editing == null) return true;
            __result = Editing.data;
            return false;
        }

        private static PlayerData SelectPlayerData(PlayerData original)
        {
            return Editing != null ? Editing.data : original;
        }

        private static IEnumerable<CodeInstruction> ReadScopedManagerData(IEnumerable<CodeInstruction> instructions)
        {
            FieldInfo field = AccessTools.Field(typeof(GameManager), "playerData");
            MethodInfo select = AccessTools.Method(typeof(BNativeInventory), "SelectPlayerData");
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (instruction.LoadsField(field)) yield return new CodeInstruction(OpCodes.Call, select);
            }
        }

        private static void LockPane(InventoryPaneList __instance)
        {
            if (current == null || current.lockedPanes) return;
            current.originalPaneSwapping = __instance.CanSwitchPanes;
            current.lockedPanes = __instance;
            __instance.CanSwitchPanes = false;
        }

        private static IEnumerable<CodeInstruction> ReadOpeningPaneCount(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo getCount = AccessTools.PropertyGetter(typeof(InventoryPaneList), "UnlockedPaneCount");
            MethodInfo select = AccessTools.Method(typeof(BNativeInventory), "OpeningPaneCount");
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (instruction.Calls(getCount)) yield return new CodeInstruction(OpCodes.Call, select);
            }
        }

        private static int OpeningPaneCount(int count) { return current != null ? 1 : count; }

        private static void KeepPaneLocked(InventoryPaneList __instance, ref bool __0)
        {
            if (current != null && current.lockedPanes == __instance) __0 = false;
        }

        private static IEnumerable<CodeInstruction> ReadCrestPromptSkin(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo getSkin = AccessTools.Method(typeof(UIButtonSkins), "GetButtonSkinFor",
                new[] { typeof(GlobalEnums.HeroActionButton) });
            FieldInfo skinProvider = AccessTools.Field(typeof(ActionButtonIconBase), "uibs");
            MethodInfo select = AccessTools.Method(typeof(BNativeInventory), "CrestPromptSkin");
            foreach (CodeInstruction instruction in instructions)
            {
                yield return instruction;
                if (!instruction.Calls(getSkin)) continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldfld, skinProvider);
                yield return new CodeInstruction(OpCodes.Call, select);
            }
        }

        private static ButtonSkin CrestPromptSkin(ButtonSkin native, ActionButtonIconBase icon, UIButtonSkins skins)
        {
            if (!DuelPlugin.ArenaActive || !(icon is MenuButtonIcon) || !icon.transform.parent ||
                icon.transform.parent.name != "Change Crest Action") return native;
            if (!Platform.Current.WasLastInputKeyboard && native != null && native.sprite && native.sprite != skins.blankKey &&
                !string.Equals(native.symbol, "None", StringComparison.OrdinalIgnoreCase)) return native;
            return new ButtonSkin(skins.squareKey, current != null ? "F7" : "F6", GlobalEnums.ButtonSkinType.SQUARE);
        }

        private static void FilterInventory(List<ToolItem> __result)
        {
            if (current != null) __result.RemoveAll(item => !IsSupportedItem(item));
        }

        private static void PreventSlotPurchase(ref bool __result)
        {
            if (current != null) __result = false;
        }

        private static void LockExtraSkillSlots(InventoryToolCrestSlot __instance, ref bool __result)
        {
            if (current != null && !IsSupportedSlot(__instance.SlotInfo)) __result = true;
        }

        private static bool ValidatePlacement(InventoryItemToolManager __instance, InventoryToolCrestSlot __0)
        {
            return current == null || !__0 || (IsSupportedSlot(__0.SlotInfo) && IsSupportedItem(__instance.PickedUpTool));
        }

        private static bool SetCrest(string __0)
        {
            if (Editing == null) return true;
            PlayerData shadow = Editing.data;
            ToolCrestsData.Data next = shadow.ToolEquips.GetData(__0);
            if (!next.IsUnlocked || next.Slots == null) return false;
            RemoveFloatingDuplicate(next.Slots, shadow.ExtraToolEquips.GetData(FloatingBlue).EquippedTool);
            if (shadow.CurrentCrestID == __0) return false;
            shadow.PreviousCrestID = shadow.CurrentCrestID;
            shadow.CurrentCrestID = __0;
            return false;
        }

        private static void RemoveFloatingDuplicate(List<ToolCrestsData.SlotData> slots, string floating)
        {
            if (string.IsNullOrEmpty(floating)) return;
            for (int i = 0; i < slots.Count; i++)
            {
                ToolCrestsData.SlotData slot = slots[i];
                if (slot.EquippedTool != floating) continue;
                slot.EquippedTool = "";
                slots[i] = slot;
            }
        }

        private static void RefreshSelectedSlots(InventoryToolCrest __0, bool __2)
        {
            if (current != null && __0 && __2) __0.GetEquippedForSlots();
        }

        private static bool SetCrestSlots(string __0, List<string> __1)
        {
            if (Editing == null) return true;
            PlayerData shadow = Editing.data;
            ToolCrest crest = ToolItemManager.GetCrestByName(__0);
            ToolCrestsData.Data saved = shadow.ToolEquips.GetData(__0);
            if (crest && saved.IsUnlocked && saved.Slots != null)
            {
                for (int i = 0; i < Math.Min(saved.Slots.Count, __1.Count); i++)
                {
                    ToolCrestsData.SlotData slot = saved.Slots[i];
                    slot.EquippedTool = ValidateItem(crest.Slots[i], __1[i]);
                    saved.Slots[i] = slot;
                }
                shadow.ToolEquips.SetData(__0, saved);
            }
            return false;
        }

        private static bool SetFloatingSlot(string __0, string __1)
        {
            if (Editing == null) return true;
            if (__0 == FloatingBlue)
            {
                ToolItem extender = GlobalSettings.Gameplay.SpoolExtenderTool;
                Editing.data.ExtraToolEquips.SetData(__0, new ToolCrestsData.SlotData
                {
                    IsUnlocked = true,
                    EquippedTool = extender && extender.name == __1 ? __1 : ""
                });
            }
            return false;
        }

        private static bool Unequip(ToolItem __0)
        {
            if (Editing == null) return true;
            PlayerData shadow = Editing.data;
            string id = __0.name;
            ToolCrestsData.Data saved = shadow.ToolEquips.GetData(shadow.CurrentCrestID);
            for (int i = 0; i < saved.Slots.Count; i++)
            {
                ToolCrestsData.SlotData slot = saved.Slots[i];
                if (slot.EquippedTool != id) continue;
                slot.EquippedTool = "";
                saved.Slots[i] = slot;
            }
            ToolCrestsData.SlotData floating = shadow.ExtraToolEquips.GetData(FloatingBlue);
            if (floating.EquippedTool == id)
            {
                floating.EquippedTool = "";
                shadow.ExtraToolEquips.SetData(FloatingBlue, floating);
            }
            return false;
        }

        private static bool IsEquipped(ToolItem __0, ref bool __result)
        {
            return ReadEquipped(__0, ref __result);
        }

        private static bool ReadEquipped(ToolItem ___tool, ref bool __result)
        {
            if (Editing == null) return true;
            PlayerData shadow = Editing.data;
            List<ToolCrestsData.SlotData> slots = shadow.ToolEquips.GetData(shadow.CurrentCrestID).Slots;
            __result = ___tool && ((slots != null && slots.Exists(slot => slot.EquippedTool == ___tool.name)) ||
                shadow.ExtraToolEquips.GetData(FloatingBlue).EquippedTool == ___tool.name);
            return false;
        }

        private static bool SendEquips() { return Editing == null; }

        private static bool SkipInventoryReplenish(ref bool __result)
        {
            if (current == null) return true;
            __result = false;
            return false;
        }
    }
}
