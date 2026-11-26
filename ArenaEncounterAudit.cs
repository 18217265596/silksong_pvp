using System;
using System.Collections;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal static class ArenaEncounterAudit
    {
        private static readonly MethodInfo StartBattle = AccessTools.Method(typeof(BattleScene), "StartBattle");
        private static readonly FieldInfo BattleStarted = AccessTools.Field(typeof(BattleScene), "started");
        private static readonly MethodInfo LoadRoutine =
            AccessTools.Method(typeof(SceneAdditiveLoadConditional), "LoadRoutine");
        private static readonly MethodInfo Attack = AccessTools.Method(typeof(HeroController), "Attack",
            new[] { typeof(GlobalEnums.AttackDirection) });

        internal static IEnumerator Run(ArenaRuntime arena, DuelArena selected, Action<string> fail, Action<string> info)
        {
            var scene = SceneManager.GetActiveScene();
            var hero = HeroController.SilentInstance;
            float entryX = selected.EncounterEntryX;
            float triggerX = selected.EncounterTriggerX;
            float farX = selected.EncounterExitX;

            arena.ResetRound();
            float y = hero.Body.position.y;
            var fixedUpdate = new WaitForFixedUpdate();
            string failure = null;
            try
            {
                foreach (var root in scene.GetRootGameObjects())
                {
                    // Stock BattleScene.OnTriggerEnter2D calls this method. Invoke it as well
                    // as crossing the collider so a disabled behaviour alone cannot pass.
                    foreach (var battle in root.GetComponentsInChildren<BattleScene>(true))
                        StartBattle.Invoke(battle, null);

                    foreach (var loader in root.GetComponentsInChildren<SceneAdditiveLoadConditional>(true))
                    {
                        var routine = LoadRoutine.Invoke(loader, new object[] { false, loader }) as IEnumerator;
                        if (routine == null || routine.MoveNext())
                        {
                            failure = "a stock additive loader still started a load";
                            break;
                        }
                    }
                    if (failure != null) break;
                }

                if (failure == null)
                {
                    Place(hero, new Vector2(entryX, y));
                    yield return fixedUpdate;
                    for (float x = entryX; x <= triggerX; x += 0.5f)
                    {
                        Place(hero, new Vector2(x, y));
                        yield return fixedUpdate;
                    }
                    Place(hero, new Vector2(triggerX, y));
                    yield return fixedUpdate;

                    if (!SendEncounterEvents(scene))
                        failure = "a stock encounter event was unavailable";

                    Attack.Invoke(hero, new object[] { GlobalEnums.AttackDirection.normal });
                    float until = Time.realtimeSinceStartup + 2.2f;
                    while (failure == null && Time.realtimeSinceStartup < until)
                    {
                        failure = Observe(scene, hero);
                        if (failure != null) break;
                        Place(hero, new Vector2(triggerX, y));
                        yield return fixedUpdate;
                    }
                }

                if (failure == null)
                {
                    for (float x = triggerX; x <= farX; x += 0.5f)
                    {
                        Place(hero, new Vector2(x, y));
                        yield return fixedUpdate;
                    }
                    failure = Observe(scene, hero);
                }

                // Force each native variant through Unity's actual additive activation.
                // This exercises the loaded-scene cleanup independently of blocked loaders.
                foreach (string name in selected.AdditiveEncounters)
                {
                    if (failure != null) break;
                    yield return CheckLateArrival(name, result => failure = result);
                    if (failure == null) failure = Observe(scene, hero);
                    if (failure == null) info("Forced additive encounter quarantined and unloaded: " + name);
                }
            }
            finally
            {
                if (arena.Active && hero.isActiveAndEnabled && SceneManager.GetActiveScene() == scene)
                    arena.ResetRound();
            }

            if (failure != null)
                fail(scene.name + " encounter audit: " + failure);
            else
                info(string.Format("Audited native start paths in {0}: crossed x={1:0.0} through {2:0.0} to {3:0.0} at y={4:0.00} and attacked in the trigger",
                    scene.name, entryX, triggerX, farX, y));
        }

        private static void Place(HeroController hero, Vector2 position)
        {
            hero.ResetVelocity();
            hero.Body.position = position;
            hero.transform.position = new Vector3(position.x, position.y, hero.transform.position.z);
            Physics2D.SyncTransforms();
        }

        private static bool SendEncounterEvents(Scene scene)
        {
            switch (scene.name)
            {
                case "Tut_03":
                    return SendTransition(scene, "RE ENCOUNTER", "State 3");
                case "Clover_19":
                    EventRegister.SendEvent("BOSS START", null);
                    EventRegister.SendEvent("WHITE CLOVERSTAG POP", null);
                    return true;
                case "Bone_East_08":
                    return SendTransition(scene, "MEET READY", "Meet Ready") &&
                        SendTransition(scene, "ENTER", "Wake") &&
                        SendTransition(scene, "DROP", "Set Drop");
                default:
                    return true;
            }
        }

        private static bool SendTransition(Scene scene, string eventName, string nextState, string fsmName = null)
        {
            bool delivered = false;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var fsm in root.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (fsmName != null && fsm.FsmName != fsmName) continue;
                    bool hasTransition = HasTransition(fsm.FsmGlobalTransitions, eventName, nextState);
                    foreach (var state in fsm.FsmStates)
                        hasTransition |= HasTransition(state.Transitions, eventName, nextState);
                    if (!hasTransition) continue;
                    fsm.SendEvent(eventName);
                    delivered = true;
                }
            return delivered;
        }

        private static bool HasTransition(HutongGames.PlayMaker.FsmTransition[] transitions, string eventName, string nextState)
        {
            foreach (var transition in transitions)
                if (transition.EventName == eventName && transition.ToState == nextState)
                    return true;
            return false;
        }

        private static string Observe(Scene scene, HeroController hero)
        {
            var game = GameManager.SilentInstance;
            if (SceneManager.GetActiveScene() != scene || game.GameState != GlobalEnums.GameState.PLAYING ||
                !hero.isActiveAndEnabled || !hero.acceptingInput)
                return "stock encounter interrupted gameplay or took Hornet's input";

            string bossScenePrefix = scene.name + "_boss";
            for (int i = 0; i < SceneManager.sceneCount; ++i)
            {
                var loaded = SceneManager.GetSceneAt(i);
                if (loaded.isLoaded && loaded.name.StartsWith(bossScenePrefix, StringComparison.OrdinalIgnoreCase))
                    return "stock encounter scene remains loaded: " + loaded.name;
            }

            foreach (var root in scene.GetRootGameObjects())
            {
                if (scene.name == DuelArena.PaleCloverstag.Scene && root.name == "Boss Scene")
                {
                    foreach (Transform child in root.transform)
                        if (child.gameObject.activeInHierarchy &&
                            (child.name == "Cloverstag White Boss" || child.name == "Gates" ||
                             child.name == "CamLock B" || child.name == "CamLock Roar"))
                            return "stock encounter enabled " + child.name;
                }

                foreach (var health in root.GetComponentsInChildren<HealthManager>(false))
                    if (health.gameObject.activeInHierarchy && health.gameObject.layer == (int)GlobalEnums.PhysLayers.ENEMIES)
                        return "stock enemy became active: " + health.gameObject.name;

                foreach (var battle in root.GetComponentsInChildren<BattleScene>(false))
                    if ((bool)BattleStarted.GetValue(battle) || battle.currentWave != 0 || battle.currentEnemies != 0)
                        return "stock battle started a wave: " + battle.gameObject.name;
            }
            return null;
        }

        private static IEnumerator CheckLateArrival(string name, Action<string> result)
        {
            Scene arrival = default(Scene);
            string activeRoot = null;
            UnityEngine.Events.UnityAction<Scene, LoadSceneMode> capture = (scene, mode) =>
            {
                if (scene.name != name) return;
                arrival = scene;
                foreach (var root in scene.GetRootGameObjects())
                    if (root.activeInHierarchy)
                    {
                        activeRoot = root.name;
                        break;
                    }
            };

            SceneManager.sceneLoaded += capture;
            try
            {
                var loading = Addressables.LoadSceneAsync("Scenes/" + name, LoadSceneMode.Additive);
                float until = Time.realtimeSinceStartup + 12f;
                while (!arrival.IsValid() && loading.IsValid() && !loading.IsDone && Time.realtimeSinceStartup < until)
                    yield return null;
                if (!arrival.IsValid())
                {
                    result("forced additive did not reach sceneLoaded: " + name);
                    yield break;
                }
                if (activeRoot != null)
                {
                    result("forced additive actor remained active on its load frame: " + name + "/" + activeRoot);
                    yield break;
                }
                while (arrival.isLoaded && Time.realtimeSinceStartup < until)
                    yield return null;
                if (arrival.isLoaded)
                    result("forced additive was not unloaded: " + name);
            }
            finally
            {
                SceneManager.sceneLoaded -= capture;
            }
        }
    }
}