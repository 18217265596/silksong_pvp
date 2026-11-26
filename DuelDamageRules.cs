using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static class DuelDamageRules
    {
        internal const int StandardMasks = 1;
        internal const int CrestBonusMasks = 2;
        internal const string Beast = "Warrior";
        internal const string Wanderer = "Wanderer";
        private static readonly FieldInfo HunterState = AccessTools.Field(typeof(HeroController), "hunterUpgState");

        internal static int FocusThreshold(string crest)
        {
            switch (crest)
            {
                case "Hunter_v2": return GlobalSettings.Gameplay.HunterComboHits;
                case "Hunter_v3": return GlobalSettings.Gameplay.HunterCombo2Hits + GlobalSettings.Gameplay.HunterCombo2ExtraHits;
                default: return 0;
            }
        }

        internal static int NeedleMasks(string crest, int focusHits, bool critical, bool raging, float roll)
        {
            int threshold = FocusThreshold(crest);
            bool bonus = threshold > 0 && focusHits >= threshold ||
                crest == Wanderer && critical || crest == Beast && raging && roll < 0.5f ||
                crest == "Witch";
            return bonus ? CrestBonusMasks : StandardMasks;
        }

        internal static bool IsNativeCrestNeedle(HitInstance hit, HeroController hero)
        {
            return hero && hit.Source && hit.IsNailDamage && !hit.RepresentingTool &&
                hit.Source.transform.IsChildOf(hero.transform) &&
                hit.Source.GetComponentInParent<NailAttackBase>();
        }

        internal static int NativeNeedleMasks(HitInstance hit, HeroController hero)
        {
            string crest = PlayerData.instance.CurrentCrestID;
            bool raging = crest == Beast && hero.WarriorState.IsInRageMode;
            return NeedleMasks(crest, hero.HunterUpgState.CurrentMeterHits, hit.CriticalHit, raging,
                raging ? Random.value : 1f);
        }

        internal static void AdvanceNativeFocus(HeroController hero)
        {
            int threshold = FocusThreshold(PlayerData.instance.CurrentCrestID);
            if (threshold == 0 || hero.cState.isMaggoted) return;
            var state = hero.HunterUpgState;
            if (state.CurrentMeterHits >= threshold) return;
            state.CurrentMeterHits++;
            // The duel opponent has no HealthManager, so stock NailHitEnemy does not advance the HUD meter.
            HunterState.SetValue(hero, state);
        }

        internal static void ResetNativeFocus(HeroController hero)
        {
            if (hero.HunterUpgState.CurrentMeterHits != 0)
                HunterState.SetValue(hero, new HeroController.HunterUpgCrestStateInfo());
        }
    }
}