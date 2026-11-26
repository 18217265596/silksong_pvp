using System;
using System.Collections.Generic;
using BepInEx.Configuration;

namespace SilkDuel
{
    internal sealed class BLoadoutOption
    {
        internal readonly string Id;
        internal readonly string Label;

        internal BLoadoutOption(string id, string label)
        {
            Id = id;
            Label = label;
        }
    }

    internal sealed class BSettings
    {
        internal const string DefaultCrest = "Hunter_v3";
        internal const string StraightPin = "Straight Pin";
        internal const string ShakraRing = "Shakra Ring";
        internal const string Cogfly = "Cogwork Flier";
        internal const string SilkSpear = "Silk Spear";
        internal const string ThreadSphere = "Thread Sphere";

        private const string Section = "Player B";
        private static readonly AttackToolBinding[] StandardBindings =
        {
            AttackToolBinding.Up, AttackToolBinding.Down
        };
        private static readonly AttackToolBinding[] ToolmasterBindings =
        {
            AttackToolBinding.Up, AttackToolBinding.Neutral, AttackToolBinding.Down
        };
        private static readonly BLoadoutOption[] ToolOptions =
        {
            new BLoadoutOption("", "空槽"),
            new BLoadoutOption(StraightPin, "直针"),
            new BLoadoutOption(ShakraRing, "投掷环"),
            new BLoadoutOption(Cogfly, "齿轮蜂")
        };
        private static readonly BLoadoutOption[] SkillOptions =
        {
            new BLoadoutOption("", "无丝技"),
            new BLoadoutOption(SilkSpear, "丝之矛"),
            new BLoadoutOption(ThreadSphere, "灵丝风暴")
        };
        private static readonly BLoadoutOption[] CrestOptions =
        {
            new BLoadoutOption(DefaultCrest, "猎手"),
            new BLoadoutOption("Wanderer", "漫游者"),
            new BLoadoutOption("Reaper", "收割者"),
            new BLoadoutOption("Warrior", "野兽"),
            new BLoadoutOption("Witch", "女巫"),
            new BLoadoutOption("Toolmaster", "建筑师"),
            new BLoadoutOption("Spell", "萨满")
        };
        private readonly ConfigEntry<BControlMode> mode;
        private readonly ConfigEntry<string> crest, skill;
        private readonly ConfigEntry<string>[] tools = new ConfigEntry<string>[3];
        private readonly ConfigEntry<bool> spoolExtender;
        private readonly ConfigEntry<bool> nativeFloatingBlue;
        private readonly Dictionary<string, ConfigEntry<string>> nativeSlots = new Dictionary<string, ConfigEntry<string>>();

        internal BSettings(ConfigFile config)
        {
            mode = config.Bind(Section, "Mode", BControlMode.SimpleAI, "Standing, SimpleAI, or Gamepad.");
            crest = config.Bind(Section, "Crest", DefaultCrest, "Independent B crest and tool slot layout.");
            skill = config.Bind(Section, "SilkSkill", SilkSpear, "Native item ID of B's silk skill.");
            spoolExtender = config.Bind(Section, "SpoolExtender", false, "Equip B's silk spool extender.");
            tools[(int)AttackToolBinding.Up] = config.Bind(Section, "ToolUp", StraightPin, "Native item ID for B's upper slot.");
            tools[(int)AttackToolBinding.Down] = config.Bind(Section, "ToolDown", "", "Native item ID for B's lower slot.");
            tools[(int)AttackToolBinding.Neutral] = config.Bind(Section, "ToolNeutral", "", "Native item ID for B's center slot.");
            nativeFloatingBlue = config.Bind(Section, "NativeFloatingBlue", false, "Place B's spool extender in the native floating slot.");
            foreach (BLoadoutOption option in CrestOptions)
                nativeSlots.Add(option.Id, config.Bind(Section, "NativeSlots" + option.Id, "",
                    "B's native per-crest sockets in their original display order."));
        }

        internal int Revision { get; private set; }
        internal BControlMode Mode { get { return mode.Value; } set { Set(mode, value); } }
        internal string CrestId
        {
            get { return KnownId(CrestOptions, crest.Value, DefaultCrest); }
            set { Set(crest, KnownId(CrestOptions, value, DefaultCrest)); }
        }
        internal string SkillId
        {
            get { return KnownId(SkillOptions, skill.Value, ""); }
            set { Set(skill, KnownId(SkillOptions, value, "")); }
        }
        internal bool SpoolExtender { get { return spoolExtender.Value; } set { Set(spoolExtender, value); } }
        internal bool NativeFloatingBlue { get { return nativeFloatingBlue.Value; } set { Set(nativeFloatingBlue, value); } }
        internal BLoadoutOption[] AvailableTools { get { return ToolOptions; } }
        internal BLoadoutOption[] AvailableSkills { get { return SkillOptions; } }
        internal BLoadoutOption[] AvailableCrests { get { return CrestOptions; } }
        internal bool AllowsSkill { get { return CrestId != "Toolmaster"; } }
        internal int ToolSlotCount
        {
            get
            {
                switch (CrestId)
                {
                    case "Spell": return 0;
                    case "Wanderer": return 1;
                    case "Toolmaster": return 3;
                    default: return 2;
                }
            }
        }

        internal AttackToolBinding GetToolBinding(int index)
        {
            return CrestId == "Toolmaster" ? ToolmasterBindings[index] : StandardBindings[index];
        }

        internal string GetToolId(AttackToolBinding binding)
        {
            return KnownId(ToolOptions, tools[(int)binding].Value, "");
        }

        internal void SetToolId(AttackToolBinding binding, string id)
        {
            id = KnownId(ToolOptions, id, "");
            for (int i = 0; i < tools.Length && id.Length != 0; i++)
                if (i != (int)binding && tools[i].Value == id)
                    Set(tools[i], "");
            Set(tools[(int)binding], id);
        }

        internal string[] GetNativeSlots(string crestId)
        {
            string stored = nativeSlots[crestId].Value;
            return stored.Length == 0 ? new string[0] : stored.Split('|');
        }

        internal void SetNativeSlots(string crestId, IEnumerable<string> slots)
        {
            Set(nativeSlots[crestId], string.Join("|", slots));
        }

        private void Set<T>(ConfigEntry<T> entry, T value)
        {
            if (Equals(entry.Value, value)) return;
            entry.Value = value;
            Revision++;
        }

        private static string KnownId(BLoadoutOption[] options, string value, string defaultValue)
        {
            foreach (BLoadoutOption option in options)
                if (string.Equals(option.Id, value, StringComparison.Ordinal)) return option.Id;
            return defaultValue;
        }
    }
}
