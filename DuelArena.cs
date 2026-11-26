using System;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SilkDuel
{
    internal sealed class DuelArena
    {
        internal static readonly DuelArena MossMother = new DuelArena(
            "Tut_03", "苔藓之母", "平地", "连续地面，适合贴身换位和练习对刀",
            new Vector2(51f, 17.65f), new Vector2(61f, 17.65f), 48f, 54f, 60f);

        internal static readonly DuelArena PaleCloverstag = new DuelArena(
            "Clover_19", "苍白苜鹿", "漂移荷叶", "空载荷叶沿水面漂移，踩上停住，两人都离开后继续漂移",
            new Vector2(38f, 12.15f), new Vector2(49.18f, 11.30f), 27f, 31.1f, 39f);

        internal static readonly DuelArena Glo = new DuelArena(
            "Shadow_18", "伟大的格洛", "污水低台", "在低跳台间换位，落入污水会流失丝量",
            new Vector2(55f, 11.55f), new Vector2(66.5f, 11.55f), 54f, 61f, 68f);

        internal static readonly DuelArena FourthChorus = new DuelArena(
            "Bone_East_08", "第四圣咏团", "熔岩石台", "跨熔岩跳石台，掉落扣一格面具并回到立足点",
            new Vector2(73.9f, 7.15f), new Vector2(87.4f, 7.15f), 72f, 78f, 87f,
            "Bone_East_08_boss_golem", "Bone_East_08_boss_golem_rest", "Bone_East_08_boss_beastfly");

        internal static readonly ReadOnlyCollection<DuelArena> Catalog = Array.AsReadOnly(new[]
        {
            MossMother, PaleCloverstag, Glo, FourthChorus
        });

        internal readonly string Scene;
        internal readonly string Name;
        internal readonly string Terrain;
        internal readonly string Description;
        internal readonly Vector2 SpawnA;
        internal readonly Vector2 SpawnB;
        internal readonly float EncounterEntryX;
        internal readonly float EncounterTriggerX;
        internal readonly float EncounterExitX;
        internal readonly string[] AdditiveEncounters;

        private DuelArena(string scene, string name, string terrain, string description,
            Vector2 spawnA, Vector2 spawnB, float encounterEntryX, float encounterTriggerX,
            float encounterExitX, params string[] additiveEncounters)
        {
            Scene = scene;
            Name = name;
            Terrain = terrain;
            Description = description;
            SpawnA = spawnA;
            SpawnB = spawnB;
            EncounterEntryX = encounterEntryX;
            EncounterTriggerX = encounterTriggerX;
            EncounterExitX = encounterExitX;
            AdditiveEncounters = additiveEncounters;
        }
    }
}
