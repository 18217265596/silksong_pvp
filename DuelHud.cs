using System.Globalization;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SilkDuel
{
    internal sealed class DuelHud
    {
        private static readonly AttackToolBinding[] QuickBindings =
        {
            AttackToolBinding.Neutral, AttackToolBinding.Up, AttackToolBinding.Down
        };

        private static readonly ToolReadout[] NoTools = new ToolReadout[0];
        private GUIStyle note;

        internal struct ToolReadout
        {
            internal string Name;
            internal int Ammo, MaxAmmo, SilkCost;
            internal bool Unlimited, UsableWhenEmpty;
            internal AttackToolBinding Binding;
            internal Sprite Icon, ReadyIcon;
            internal float IconScale;
            internal Color ToolColor;
        }

        internal void Draw(ArenaRuntime arena)
        {
            if (Event.current.type != EventType.Repaint || arena == null || !arena.Active) return;
            if (note == null)
            {
                note = new GUIStyle(GUI.skin.label);
                Font font = Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 16);
                if (font) note.font = font;
                note.fontSize = 13;
                note.alignment = TextAnchor.MiddleCenter;
                note.normal.textColor = new Color(.98f, .94f, .87f);
            }
            Rect safe = Screen.safeArea;
            float scale = Mathf.Clamp(safe.height / 820f, .82f, 1.35f);
            GUI.Label(new Rect(safe.xMin, Screen.height - safe.yMin - 32f * scale, safe.width, 20f * scale),
                "F5 重置   F6 A 纹章   F7 B 纹章   F8 场地与设置", note);
        }

        internal string GetAuditSummary(ArenaRuntime arena)
        {
            if (arena == null || !arena.Active || !PlayerData.HasInstance) return "HUD unavailable";
            PlayerData data = PlayerData.instance;
            PracticeDummy dummy = arena.Dummy;
            return "A " + AuditSide(data.health, data.CurrentMaxHealth, data.healthBlue, data.silk,
                data.CurrentSilkMax, ReadTools(data))
                + " | B " + AuditSide(dummy.Hp, dummy.MaxHealth, 0, dummy.Silk, dummy.MaxSilk, dummy.Tools ?? NoTools);
        }

        private static string AuditSide(int hp, int maxHp, int blue, int silk, int maxSilk, ToolReadout[] tools)
        {
            var result = new StringBuilder();
            result.AppendFormat(CultureInfo.InvariantCulture, "hp={0}/{1}; blue={2}; silk={3}/{4}; slots=",
                hp, maxHp, blue, silk, maxSilk);
            for (int i = 0; i < tools.Length; i++)
            {
                if (i > 0) result.Append(", ");
                ToolReadout tool = tools[i];
                string quantity = tool.Unlimited ? "unlimited" : tool.MaxAmmo > 0 ? tool.Ammo + "/" + tool.MaxAmmo : "—";
                result.AppendFormat(CultureInfo.InvariantCulture, "{0}:{1} ({2})", tool.Binding, tool.Name, quantity);
            }
            if (tools.Length == 0) result.Append("none");
            return result.ToString();
        }

        internal static ToolReadout[] ReadTools(PlayerData playerData)
        {
            if (playerData == null) return NoTools;
            var readouts = new List<ToolReadout>(QuickBindings.Length);
            bool custom = ToolItemManager.IsCustomToolOverride;
            foreach (AttackToolBinding binding in QuickBindings)
            {
                AttackToolBinding actual;
                ToolItem tool = ToolItemManager.GetBoundAttackTool(binding, ToolEquippedReadSource.Active, out actual);
                if (!tool || actual != binding) continue;
                bool skill = tool.Type == ToolItemType.Skill;
                int capacity = skill ? 0 : ToolItemManager.GetToolStorageAmount(tool);
                int ammo = capacity > 0 ? playerData.GetToolData(tool.name).AmountLeft : 0;
                ToolReadout readout = CreateToolReadout(tool, actual, ammo, capacity,
                    skill ? playerData.SilkSkillCost : 0, true);
                if (capacity > 0)
                {
                    readout.Unlimited = ToolItemManager.IsInfiniteToolUseEnabled;
                }
                readouts.Add(readout);
                if (custom) break;
            }
            return readouts.Count > 0 ? readouts.ToArray() : NoTools;
        }

        internal static ToolReadout CreateToolReadout(ToolItem tool, AttackToolBinding binding, int ammo,
            int capacity, int silkCost, bool playerModifiers)
        {
            string displayName = tool.GetPopupName();
            Sprite icon = playerModifiers ? tool.HudSpriteModified : tool.HudSpriteBase;
            var skill = tool as ToolItemSkill;
            return new ToolReadout
            {
                Name = string.IsNullOrEmpty(displayName) ? tool.name : displayName,
                Binding = binding,
                Icon = icon ? icon : (playerModifiers ? tool.InventorySpriteModified : tool.InventorySpriteBase),
                IconScale = icon ? 1.4f : .7f,
                ReadyIcon = skill ? skill.HudGlowSprite : null,
                Ammo = ammo,
                MaxAmmo = capacity,
                SilkCost = silkCost,
                ToolColor = GlobalSettings.UI.GetToolTypeColor(tool.Type),
                UsableWhenEmpty = playerModifiers && tool.UsableWhenEmpty
            };
        }
    }
}
