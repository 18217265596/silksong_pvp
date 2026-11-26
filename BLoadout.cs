using System;
using System.Collections.Generic;
using UnityEngine;

namespace SilkDuel
{
    internal sealed class BLoadout
    {
        private readonly BSettings settings;
        private readonly ToolItem[] byBinding = new ToolItem[3];
        // Keep spent counts for unequipped items until the next round.
        private readonly Dictionary<ToolItem, int> remaining = new Dictionary<ToolItem, int>();
        private int revision = -1;

        internal BLoadout(BSettings settings)
        {
            this.settings = settings;
            Refill();
        }

        internal int MaxHealth { get { return 10; } }
        internal int BasicSilk { get { return 21; } }
        internal int SilkSkillCost { get { return 4; } }
        internal int Silk { get; private set; }
        internal int MaxSilk { get; private set; }
        internal ToolCrest Crest { get; private set; }
        internal BControlMode Mode { get; private set; }
        internal ToolItem Skill { get; private set; }
        internal DuelHud.ToolReadout[] Tools { get; private set; }

        internal void ApplySettings()
        {
            if (revision == settings.Revision) return;
            revision = settings.Revision;
            Mode = settings.Mode;
            Crest = ToolItemManager.GetCrestByName(settings.CrestId);
            MaxSilk = BasicSilk + (settings.SpoolExtender ? GlobalSettings.Gameplay.SpoolExtenderSilk : 0);
            Silk = Mathf.Min(Silk, MaxSilk);
            Array.Clear(byBinding, 0, byBinding.Length);

            var readouts = new List<DuelHud.ToolReadout>(byBinding.Length);
            for (int index = 0; index < settings.ToolSlotCount; index++)
            {
                AttackToolBinding binding = settings.GetToolBinding(index);
                string id = settings.GetToolId(binding);
                if (id.Length == 0) continue;
                ToolItem tool = ToolItemManager.GetToolByName(id);
                if (!BCombatActions.SupportsTool(tool) || Array.IndexOf(byBinding, tool) != -1) continue;
                byBinding[(int)binding] = tool;
                if (!remaining.ContainsKey(tool)) remaining.Add(tool, tool.BaseStorageAmount);
                readouts.Add(DuelHud.CreateToolReadout(tool, binding, remaining[tool], tool.BaseStorageAmount, 0, false));
            }

            Skill = settings.AllowsSkill && settings.SkillId.Length != 0
                ? ToolItemManager.GetToolByName(settings.SkillId) : null;
            if (!BCombatActions.SupportsSkill(Skill)) Skill = null;
            if (Skill)
            {
                byBinding[(int)AttackToolBinding.Neutral] = Skill;
                readouts.Add(DuelHud.CreateToolReadout(Skill, AttackToolBinding.Neutral, 0, 0, SilkSkillCost, false));
            }
            Tools = readouts.ToArray();
        }

        internal void Refill()
        {
            remaining.Clear();
            revision = -1;
            ApplySettings();
            Silk = MaxSilk;
        }

        internal ToolItem GetTool(AttackToolBinding binding)
        {
            return byBinding[(int)binding];
        }

        internal int GetRemainingAmmo(ToolItem tool)
        {
            int amount;
            return remaining.TryGetValue(tool, out amount) ? amount : tool.BaseStorageAmount;
        }

        internal bool CanSpendTool(ToolItem tool)
        {
            int amount;
            return tool && Array.IndexOf(byBinding, tool) >= 0 && remaining.TryGetValue(tool, out amount) && amount > 0;
        }

        internal bool TrySpendTool(ToolItem tool)
        {
            if (!CanSpendTool(tool)) return false;
            int amount = --remaining[tool];
            for (int i = 0; i < Tools.Length; i++)
                if (GetTool(Tools[i].Binding) == tool) Tools[i].Ammo = amount;
            return true;
        }

        internal bool CanSpendSilk(int cost) { return cost > 0 && Silk >= cost; }

        internal bool TrySpendSilk(int cost)
        {
            if (!CanSpendSilk(cost)) return false;
            Silk -= cost;
            return true;
        }

        internal void GainSilk(int amount)
        {
            if (amount > 0) Silk = Mathf.Min(MaxSilk, Silk + amount);
        }
    }
}
