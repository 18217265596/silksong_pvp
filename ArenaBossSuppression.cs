using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal static class ArenaBossSuppression
    {
        private const string Chorus = "Bone_East_08";
        private static readonly FieldInfo LoadSceneField =
            AccessTools.Field(typeof(SceneAdditiveLoadConditional), "sceneNameToLoad");
        private static readonly FieldInfo AlternateSceneField =
            AccessTools.Field(typeof(SceneAdditiveLoadConditional), "altSceneNameToLoad");
        private static readonly MethodInfo LoaderSceneGetter =
            AccessTools.PropertyGetter(typeof(SceneAdditiveLoadConditional), "SceneNameToLoad");
        private static readonly MethodInfo LoaderUnload =
            AccessTools.Method(typeof(SceneAdditiveLoadConditional), "Unload", Type.EmptyTypes);
        private static string requestedScene;

        internal static void Install(Harmony harmony)
        {
            var loader = typeof(SceneAdditiveLoadConditional);
            Patch(harmony, loader, "TryTestLoad", "SkipLoadTest");
            Patch(harmony, loader, "LoadRoutine", "SkipLoadRoutine");
            Patch(harmony, loader, "OnWasLoaded", "SkipLoadedCallback");

            // Unity also sends 2D trigger messages to disabled behaviours.
            Patch(harmony, typeof(BattleScene), "StartBattle", "SkipBattleStart");
        }

        private static void Patch(Harmony harmony, Type type, string method, string prefix)
        {
            harmony.Patch(AccessTools.Method(type, method),
                prefix: new HarmonyMethod(typeof(ArenaBossSuppression), prefix));
        }

        internal static void SetRequestedScene(string sceneName)
        {
            requestedScene = ArenaRuntime.SceneKey(sceneName);
        }

        internal static bool IsRequestedBossScene(Scene scene)
        {
            return scene.IsValid() && IsBossForArena(scene.name, requestedScene);
        }

        private static bool IsBossForArena(string scene, string arena)
        {
            string key = ArenaRuntime.SceneKey(scene);
            string owner = ArenaRuntime.SceneKey(arena);
            foreach (var selected in DuelArena.Catalog)
            {
                if (!owner.Equals(selected.Scene, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (string additive in selected.AdditiveEncounters)
                    if (key.Equals(additive, StringComparison.OrdinalIgnoreCase))
                        return true;
                break;
            }
            return false;
        }

        internal static void QuarantineBossScene(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                // Finish active PlayMaker states while their actor children can still detach.
                foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(false))
                    DisableBehaviour(fsm);
                DisableObject(root);
            }
        }

        internal static void UnloadBossScene(Scene scene)
        {
            // An in-flight native load can register its handle after sceneLoaded.
            // Native unload also removes that loader from GameManager's additive-load list.
            for (int i = 0; i < SceneManager.sceneCount; ++i)
            {
                var parent = SceneManager.GetSceneAt(i);
                if (!parent.isLoaded || !IsBossForArena(scene.name, parent.name)) continue;
                foreach (var root in parent.GetRootGameObjects())
                {
                    foreach (var loader in root.GetComponentsInChildren<SceneAdditiveLoadConditional>(true))
                    {
                        var target = LoaderSceneGetter.Invoke(loader, null) as string;
                        if (ArenaRuntime.SceneMatches(scene, target) && LoaderUnload.Invoke(loader, null) != null)
                            return;
                    }
                }
            }
            SceneManager.UnloadSceneAsync(scene);
        }

        internal static void Prepare(Scene scene)
        {
            if (!ArenaRuntime.SceneMatches(scene, requestedScene)) return;
            string arena = ArenaRuntime.SceneKey(scene.name);

            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var battle in root.GetComponentsInChildren<BattleScene>(true))
                    SuppressBattle(battle, arena);

                foreach (var battle in root.GetComponentsInChildren<BossSceneController>(true))
                    DisableBehaviour(battle);

                if (root.name == "Boss Scene")
                    SuppressBossScene(root, arena);

                foreach (var enemy in root.GetComponentsInChildren<BattleSceneEnemy>(true))
                    DisableObject(enemy.gameObject);
                foreach (var enemy in root.GetComponentsInChildren<HealthManager>(false))
                {
                    int layer = enemy.gameObject.layer;
                    if (layer != (int)GlobalEnums.PhysLayers.TERRAIN && layer != (int)GlobalEnums.PhysLayers.SOFT_TERRAIN &&
                        enemy.GetComponent<Breakable>() == null)
                        DisableObject(enemy.gameObject);
                }
            }
        }

        private static void SuppressBattle(BattleScene battle, string arena)
        {
            DisableBehaviour(battle);
            foreach (var collider in battle.GetComponents<Collider2D>())
                if (collider.isTrigger) collider.enabled = false;

            DisableObject(battle.gates);
            DisableObject(battle.camLocks);
            if (battle.endScene != null) DisableBehaviour(battle.endScene);
            foreach (var wave in battle.waves)
                if (wave != null) DisableObject(wave.gameObject);

            DisableFsms(battle.gameObject);
            if (arena == "Tut_03")
                DisableChildren(battle.gameObject, "Trap Cocoons", "Stals");
            else if (arena == "Shadow_18")
            {
                var trap = battle.transform.Find("stake_trap_swing_repeater");
                if (trap != null) DisableFsms(trap.gameObject);
                DisableChildren(battle.gameObject, "Boss Summon Crew", "stake_trap_swing_repeater", "Audio Boss Tension");
            }
        }

        private static void SuppressBossScene(GameObject root, string arena)
        {
            switch (arena)
            {
                case "Clover_19":
                    foreach (var responder in root.GetComponents<EventResponder>())
                        DisableBehaviour(responder);
                    DisableChildren(root, "Cloverstag White Boss", "Gates", "CamLock Roar", "CamLock B",
                        "Song Region Control", "Memory Orb Group (1)", "Gate Disappear Effects");
                    foreach (Transform child in root.transform)
                        if (child.name == "thread_memory_orb_source")
                            DisableObject(child.gameObject);
                    break;
                case Chorus:
                    DisableFsms(root);
                    DisableChildren(root, "song_golem", "Golem_rest", "Start Range", "CamLock Boss", "Wall L",
                        "Wall R", "Lava Rocks", "Lava Rock Damager", "Big Drop Bomb", "Big Drop Bomb Return",
                        "Refight Rumble Loop", "Silk Heart");
                    // The base room owns the stone platforms used by the practice round.
                    var platforms = root.transform.Find("Lava Plats");
                    if (platforms != null && !platforms.gameObject.activeSelf)
                        platforms.gameObject.SetActive(true);
                    break;
            }
        }

        private static void DisableChildren(GameObject parent, params string[] names)
        {
            foreach (string name in names)
            {
                var target = parent.transform.Find(name);
                if (target != null) DisableObject(target.gameObject);
            }
        }

        private static void DisableFsms(GameObject obj)
        {
            foreach (var fsm in obj.GetComponents<PlayMakerFSM>())
                DisableBehaviour(fsm);
        }

        private static void DisableObject(GameObject obj)
        {
            if (obj != null && obj.activeSelf) obj.SetActive(false);
        }

        private static void DisableBehaviour(MonoBehaviour behaviour)
        {
            if (!behaviour.enabled) return;
            behaviour.StopAllCoroutines();
            behaviour.enabled = false;
        }

        private static bool IsRequestedArena(Scene scene)
        {
            return !string.IsNullOrEmpty(requestedScene) &&
                requestedScene.Equals(ArenaRuntime.SceneKey(scene.name), StringComparison.OrdinalIgnoreCase);
        }

        private static bool SkipBattleStart(BattleScene __instance)
        {
            return !IsRequestedArena(__instance.gameObject.scene);
        }

        private static bool SkipLoadTest(SceneAdditiveLoadConditional __instance, ref bool __result)
        {
            if (!ShouldBlockLoader(__instance)) return true;
            __result = false;
            return false;
        }

        private static bool SkipLoadRoutine(SceneAdditiveLoadConditional __instance, ref IEnumerator __result)
        {
            if (!ShouldBlockLoader(__instance)) return true;
            __result = EmptyRoutine();
            return false;
        }

        private static bool SkipLoadedCallback(SceneAdditiveLoadConditional __instance)
        {
            return !ShouldBlockLoader(__instance);
        }

        private static IEnumerator EmptyRoutine()
        {
            yield break;
        }

        private static bool ShouldBlockLoader(SceneAdditiveLoadConditional loader)
        {
            var scene = loader.gameObject.scene;
            return IsRequestedArena(scene) &&
                (IsBossForArena(LoadSceneField.GetValue(loader) as string, scene.name) ||
                    IsBossForArena(AlternateSceneField.GetValue(loader) as string, scene.name));
        }
    }
}