using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Logging;
using GlobalEnums;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal sealed class ArenaRuntime : IDisposable
    {
        internal const string PracticeEntry = "door_silkduel_start";
        private const int GroundMask = (1 << (int)PhysLayers.TERRAIN) | (1 << (int)PhysLayers.SOFT_TERRAIN);
        private static readonly FieldInfo HeroAnimatorField = typeof(HeroAnimationController).GetField(
            "animator", BindingFlags.Instance | BindingFlags.NonPublic);
        private static readonly FieldInfo HeroColliderField = typeof(HeroController).GetField(
            "col2d", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly MonoBehaviour host;
        private readonly ManualLogSource log;
        private readonly RaycastHit2D[] groundHits = new RaycastHit2D[12];
        private readonly HashSet<int> pendingBossUnloads = new HashSet<int>();
        private PracticeDummy dummy;
        private Coroutine entering;
        private Coroutine resetAfterKo;
        private string requestedScene;
        private Vector2? requestedSpawnA;
        private bool createPracticeEntry;
        private GameObject practiceDoor;
        private Vector2 roundSpawnA;
        private Vector2 roundSpawnB;
        private float opponentFeetDepth;
        private float nextSuppression;
        private bool sessionArrived;
        private bool disposed;

        internal ArenaRuntime(MonoBehaviour host, ManualLogSource log, BSettings settings)
        {
            Settings = settings;
            this.host = host;
            this.log = log;
            Status = "F8 进入训练";
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        internal BSettings Settings { get; private set; }
        internal bool RoundEnding { get { return resetAfterKo != null; } }
        internal int RoundsWonByB { get; private set; }
        private HeroController defeatedHero;
        internal bool Active { get { return dummy != null; } }
        internal bool Transitioning { get; private set; }
        internal string Status { get; private set; }
        internal int DummyHp { get { return dummy == null ? 0 : dummy.Hp; } }
        internal int DummyMaxHp { get { return dummy == null ? 0 : dummy.MaxHealth; } }
        internal int HitsTaken { get; private set; }
        internal int RoundsWon { get; private set; }
        internal Transform DummyTransform { get { return dummy == null ? null : dummy.transform; } }
        internal bool DummyGrounded { get { return dummy != null && dummy.Grounded; } }
        internal string DummyStateLabel { get { return dummy == null ? "" : dummy.StateLabel; } }
        internal PracticeDummy Dummy { get { return dummy; } }

        internal void PrimeScene(string sceneName, Vector2 spawnA)
        {
            if (disposed || string.IsNullOrWhiteSpace(sceneName)) return;
            requestedScene = sceneName;
            ArenaBossSuppression.SetRequestedScene(sceneName);
            requestedSpawnA = spawnA;
            createPracticeEntry = true;
        }

        internal void Enter(string sceneName, string entryGate, Vector2? spawnA = null, Vector2? spawnB = null)
        {
            if (disposed || Transitioning || string.IsNullOrWhiteSpace(sceneName)) return;
            var game = GameManager.SilentInstance;
            var hero = HeroController.SilentInstance;
            if (game == null || hero == null || !game.IsGameplayScene() || game.IsInSceneTransition)
            {
                Status = "角色仍在载入";
                return;
            }

            ClearDummy();
            sceneName = ResolveSceneName(sceneName);
            requestedScene = sceneName;
            ArenaBossSuppression.SetRequestedScene(sceneName);
            requestedSpawnA = spawnA;
            HitsTaken = 0;
            RoundsWon = 0;
            RoundsWonByB = 0;
            createPracticeEntry = spawnA.HasValue;
            Transitioning = true;
            Status = "正在进入擂台";
            entering = host.StartCoroutine(EnterRoutine(game, sceneName, entryGate, spawnA, spawnB));
        }

        internal void Tick()
        {
            if (!sessionArrived || Transitioning) return;
            var scene = SceneManager.GetActiveScene();
            if (!Active || !SceneMatches(scene, requestedScene))
            {
                ClearSession();
                Status = "已离开训练擂台";
                return;
            }
            if (Time.unscaledTime >= nextSuppression)
            {
                nextSuppression = Time.unscaledTime + 0.35f;
                PrepareScene(scene);
            }
        }

        internal void ResetRound()
        {
            if (!Active || Transitioning) return;
            if (resetAfterKo != null)
            {
                host.StopCoroutine(resetAfterKo);
                resetAfterKo = null;
            }

            var hero = HeroController.SilentInstance;
            if (hero == null) return;
            DuelSpellDamage.ResetRound();
            DuelDamageRules.ResetNativeFocus(hero);
            ReleaseDefeatedHero();
            if (SceneMatches(dummy.gameObject.scene, DuelArena.PaleCloverstag.Scene))
            {
                var pad = NativeArenaMechanic.FindPad(dummy.gameObject.scene);
                // The pad may have drifted while both fighters were on the bank.
                roundSpawnB = pad != null ? StandingOnPad(pad) : roundSpawnA + Vector2.right * 2f;
            }
            MoveHero(hero, roundSpawnA, roundSpawnB.x >= roundSpawnA.x);
            dummy.SetupLoadout(PlayerData.instance);
            dummy.ResetUnit(roundSpawnB, roundSpawnA.x >= roundSpawnB.x);
            Status = "对练已重置";
            log.LogInfo("Practice round reset");
        }

        internal void Exit()
        {
            if (disposed) return;
            var game = GameManager.SilentInstance;
            ClearSession();
            Status = "已退出训练";
            if (game != null && !game.IsMenuScene())
                game.ReturnToMainMenuNoSave();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            SceneManager.sceneLoaded -= OnSceneLoaded;
            ClearSession();
        }

        private IEnumerator EnterRoutine(GameManager game, string sceneName, string entryGate,
            Vector2? spawnA, Vector2? spawnB)
        {
            // Yield once so entering is assigned even if the scene is already open.
            yield return null;
            if (!SceneMatches(SceneManager.GetActiveScene(), sceneName))
            {
                if (!BeginTransition(game, sceneName, entryGate))
                    yield break;
            }

            float deadline = Time.realtimeSinceStartup + 30f;
            while (Time.realtimeSinceStartup < deadline)
            {
                var scene = SceneManager.GetActiveScene();
                var hero = HeroController.SilentInstance;
                if (SceneMatches(scene, sceneName) && hero != null && hero.Body != null &&
                    game.IsGameplayScene() && !game.IsInSceneTransition && game.HasFinishedEnteringScene)
                {
                    PrepareScene(scene);
                    Physics2D.SyncTransforms();
                    if (TryStartRound(scene, hero, spawnA, spawnB))
                    {
                        Transitioning = false;
                        entering = null;
                        sessionArrived = true;
                        Status = "训练开始";
                        log.LogInfo(string.Format("SilkDuel ready: scene={0}; A={1}; B={2}",
                            scene.name, roundSpawnA, roundSpawnB));
                        yield break;
                    }
                    if (!Transitioning)
                        yield break;
                }
                yield return null;
            }
            Fail("未能在目标地图找到已加载的角色和可站立的地面", sceneName);
        }

        private bool BeginTransition(GameManager game, string sceneName, string entryGate)
        {
            try
            {
                game.BeginSceneTransition(new GameManager.SceneLoadInfo
                {
                    SceneName = sceneName,
                    EntryGateName = createPracticeEntry ? PracticeEntry : entryGate ?? string.Empty,
                    EntrySkip = true,
                    Visualization = GameManager.SceneLoadVisualizations.Default,
                    WaitForSceneTransitionCameraFade = true
                });
                return true;
            }
            catch (Exception error)
            {
                Fail("无法进入擂台", error.ToString());
                return false;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (QueueBossUnload(scene)) return;
            if (!SceneMatches(scene, requestedScene)) return;
            try
            {
                if (createPracticeEntry && requestedSpawnA.HasValue &&
                    (practiceDoor == null || practiceDoor.scene != scene))
                    CreateEntryPoint(scene, requestedSpawnA.Value);
                PrepareScene(scene);
            }
            catch (Exception error)
            {
                log.LogError("Preparing practice scene failed: " + error);
            }
        }

        private void CreateEntryPoint(Scene scene, Vector2 position)
        {
            var gate = new GameObject(PracticeEntry);
            gate.SetActive(false);
            SceneManager.MoveGameObjectToScene(gate, scene);
            gate.transform.position = new Vector3(position.x, position.y, 0.01f);
            var point = gate.AddComponent<TransitionPoint>();
            point.isADoor = true;
            point.dontWalkOutOfDoor = true;
            point.isInactive = true;
            point.nonHazardGate = true;
            point.entryDelay = 0f;
            var marker = gate.AddComponent<RespawnMarker>();
            marker.respawnFacingRight = true;
            marker.customFadeDuration = new TeamCherry.SharedUtils.OverrideFloat();
            gate.SetActive(true);
            practiceDoor = gate;
        }

        private bool QueueBossUnload(Scene scene)
        {
            if (!scene.isLoaded || !ArenaBossSuppression.IsRequestedBossScene(scene)) return false;
            if (pendingBossUnloads.Add(scene.handle))
            {
                ArenaBossSuppression.QuarantineBossScene(scene);
                host.StartCoroutine(RemoveBossScene(scene));
            }
            return true;
        }

        private IEnumerator RemoveBossScene(Scene scene)
        {
            yield return null;
            var game = GameManager.SilentInstance;
            while (scene.isLoaded && game != null && game.IsInSceneTransition &&
                SceneAdditiveLoadConditional.LoadInSequence && SceneAdditiveLoadConditional.ShouldLoadBoss)
                yield return null;
            if (scene.isLoaded)
            {
                string bossSceneName = scene.name;
                ArenaBossSuppression.UnloadBossScene(scene);
                while (scene.isLoaded)
                    yield return null;
                log.LogInfo("Removed isolated encounter scene "+bossSceneName);
            }
            pendingBossUnloads.Remove(scene.handle);
        }

        private void PrepareScene(Scene scene)
        {
            ArenaBossSuppression.Prepare(scene);
            for (int i = 0; i < SceneManager.sceneCount; ++i)
                QueueBossUnload(SceneManager.GetSceneAt(i));
            MossArenaCamera.Prepare(scene);
        }

        private bool TryStartRound(Scene scene, HeroController hero, Vector2? spawnA, Vector2? spawnB)
        {
            var template = HeroColliderField == null ? null : HeroColliderField.GetValue(hero) as BoxCollider2D;
            if (template == null) template = hero.GetComponent<BoxCollider2D>();
            if (template == null)
            {
                Fail("无法找到角色躯干碰撞体", scene.name);
                return false;
            }

            float feetDepth = (template.size.y * 0.5f - template.offset.y) * Mathf.Abs(hero.transform.lossyScale.y);
            opponentFeetDepth = feetDepth;
            Vector2 positionA = spawnA ?? (Vector2)hero.transform.position;
            Vector2 positionB = spawnB ?? positionA + new Vector2(6f, 0f);
            if (SceneMatches(scene, DuelArena.PaleCloverstag.Scene))
            {
                var pad = NativeArenaMechanic.FindPad(scene);
                if (pad == null) return false;
                positionB = StandingOnPad(pad);
            }
            if (!TryGroundedPivot(positionA, feetDepth, out roundSpawnA) ||
                !TryGroundedPivot(positionB, feetDepth, out roundSpawnB))
                return false;

            try
            {
                var primaryAnimator = HeroAnimator(hero);
                if (primaryAnimator == null || primaryAnimator.Sprite == null || primaryAnimator.Library == null)
                {
                    Fail("原生角色动画尚不可用", scene.name);
                    return false;
                }

                MoveHero(hero, roundSpawnA, roundSpawnB.x >= roundSpawnA.x);
                dummy = CreateDummy(scene, hero, template, primaryAnimator, roundSpawnB);
                return true;
            }
            catch (Exception error)
            {
                Fail("无法创建训练假人", error.ToString());
                return false;
            }
        }

        private Vector2 StandingOnPad(Collider2D pad)
        {
            return new Vector2(pad.bounds.center.x, pad.bounds.max.y + opponentFeetDepth + 0.045f);
        }

        private bool TryGroundedPivot(Vector2 point, float feetDepth, out Vector2 pivot)
        {
            var filter = new ContactFilter2D();
            filter.SetLayerMask(GroundMask);
            filter.useTriggers = false;
            Vector2 origin = new Vector2(point.x, point.y - feetDepth + 0.65f);
            float groundY = float.NegativeInfinity;
            int count = Physics2D.Raycast(origin, Vector2.down, filter, groundHits, 2.2f);
            for (int i = 0; i < count; ++i)
            {
                if (groundHits[i].fraction > 0f && groundHits[i].normal.y > 0.45f)
                    groundY = Mathf.Max(groundY, groundHits[i].point.y);
            }
            pivot = new Vector2(point.x, groundY + feetDepth + 0.045f);
            return !float.IsNegativeInfinity(groundY);
        }

        private static tk2dSpriteAnimator HeroAnimator(HeroController hero)
        {
            if (HeroAnimatorField != null && hero.AnimCtrl != null)
            {
                var animator = HeroAnimatorField.GetValue(hero.AnimCtrl) as tk2dSpriteAnimator;
                if (animator != null) return animator;
            }
            return hero.GetComponent<tk2dSpriteAnimator>();
        }

        private PracticeDummy CreateDummy(Scene scene, HeroController hero, BoxCollider2D template,
            tk2dSpriteAnimator source, Vector2 position)
        {
            var target = new GameObject("SilkDuel Practice Dummy");
            target.SetActive(false);
            SceneManager.MoveGameObjectToScene(target, scene);
            try
            {
                target.layer = (int)PhysLayers.ENEMIES;
                target.transform.position = new Vector3(position.x, position.y, hero.transform.position.z);
                var heroScale = hero.transform.lossyScale;
                target.transform.localScale = new Vector3(-heroScale.x, heroScale.y, heroScale.z);
                var body = target.AddComponent<Rigidbody2D>();
                body.bodyType = RigidbodyType2D.Dynamic;
                body.gravityScale = hero.Body.gravityScale > 0f ? hero.Body.gravityScale : 3f;
                body.freezeRotation = true;
                body.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
                body.interpolation = RigidbodyInterpolation2D.Interpolate;
                var collider = target.AddComponent<BoxCollider2D>();
                collider.size = template.size;
                collider.offset = template.offset;

                var appearance = new GameObject("Appearance");
                appearance.layer = source.Sprite.gameObject.layer;
                appearance.transform.SetParent(target.transform, false);
                appearance.transform.localPosition = hero.transform.InverseTransformPoint(source.Sprite.transform.position);
                appearance.transform.localRotation = Quaternion.Inverse(hero.transform.rotation) * source.Sprite.transform.rotation;
                Vector3 sourceScale = source.Sprite.transform.lossyScale;
                appearance.transform.localScale = new Vector3(sourceScale.x / heroScale.x,
                    sourceScale.y / heroScale.y, sourceScale.z / heroScale.z);

                var sprite = appearance.AddComponent<tk2dSprite>();
                sprite.SetSprite(source.Sprite.Collection, source.Sprite.spriteId);
                sprite.scale = source.Sprite.scale;
                var originalRenderer = source.Sprite.GetComponent<Renderer>();
                var renderer = sprite.GetComponent<Renderer>();
                if (originalRenderer != null && renderer != null)
                {
                    renderer.sortingLayerID = originalRenderer.sortingLayerID;
                    renderer.sortingOrder = originalRenderer.sortingOrder;
                }

                var animator = appearance.AddComponent<tk2dSpriteAnimator>();
                animator.Library = source.Library;
                animator.playAutomatically = false;
                animator.playAutomaticallyOnEnable = false;
                var audio = target.AddComponent<AudioSource>();
                audio.playOnAwake = false;
                audio.spatialBlend = 0.25f;
                var heroAudio = hero.GetComponent<AudioSource>();
                if (heroAudio != null) audio.outputAudioMixerGroup = heroAudio.outputAudioMixerGroup;

                var responder = target.AddComponent<PracticeDummy>();
                responder.Setup(this, hero, body, sprite, animator, audio, GroundMask, position);
                if (SceneMatches(scene, DuelArena.PaleCloverstag.Scene))
                    NativeArenaMechanic.Attach(scene, body, collider);
                target.SetActive(true);
                responder.ResetUnit(position, hero.transform.position.x >= position.x);
                return responder;
            }
            catch
            {
                UnityEngine.Object.Destroy(target);
                throw;
            }
        }

        private static void MoveHero(HeroController hero, Vector2 target, bool faceRight)
        {
            hero.CancelAttack();
            hero.ResetInputQueues();
            hero.ResetVelocity();
            hero.ResetAirMoves();
            hero.ResetHardLandingTimer();
            if (hero.cState.isMaggoted) hero.SetIsMaggoted(false);
            hero.RefillHealthToMax();
            hero.RefillSilkToMax();
            hero.Body.position = target;
            hero.transform.position = new Vector3(target.x, target.y, hero.transform.position.z);
            if (faceRight) hero.FaceRight(); else hero.FaceLeft();
            Physics2D.SyncTransforms();
            var game = GameManager.SilentInstance;
            if (game != null && game.GameState == GameState.PLAYING)
            {
                hero.StopRoarLock();
                hero.RegainControl();
                hero.AcceptInput();
                if (game.cameraCtrl != null) game.cameraCtrl.PositionToHeroInstant(true);
            }
        }

        internal void RecordHit(PracticeDummy target, HitInstance hit, int damage)
        {
            if (dummy != target || !Active || RoundEnding) return;
            ++HitsTaken;
            var hero = HeroController.SilentInstance;
            if (hero != null && hit.IsHeroDamage) hero.SilkGain(hit);
            log.LogInfo(string.Format("Practice hit {0}: damage={1}; hp={2}/{3}",
                HitsTaken, damage, target.Hp, target.MaxHealth));
            CompleteRoundIfOpponentDefeated(target);
        }

        internal void RecordArenaHazard(PracticeDummy target, int damage)
        {
            if (dummy != target || !Active || RoundEnding) return;
            log.LogInfo(string.Format("B arena hazard: damage={0}; hp={1}/{2}", damage, target.Hp, target.MaxHealth));
            CompleteRoundIfOpponentDefeated(target);
        }

        private void CompleteRoundIfOpponentDefeated(PracticeDummy target)
        {
            if (target.Hp > 0) return;
            ++RoundsWon;
            Status = "本回合完成";
            resetAfterKo = host.StartCoroutine(AutoReset());
        }

        internal void RecordHeroKnockout()
        {
            var hero=HeroController.SilentInstance;
            if (!hero || !Active || RoundEnding) return;
            ++RoundsWonByB;
            defeatedHero=hero;
            hero.AddInputBlocker(this);
            PlayerData.instance.health=0;
            EventRegister.SendEvent(EventRegisterEvents.HealthUpdate,null);
            dummy.ControlsSuspended=true;
            Status="B 赢得本回合";
            resetAfterKo=host.StartCoroutine(AutoReset());
        }

        private void ReleaseDefeatedHero()
        {
            if (defeatedHero) defeatedHero.RemoveInputBlocker(this);
            defeatedHero=null;
        }

        private IEnumerator AutoReset()
        {
            yield return new WaitForSeconds(1.15f);
            resetAfterKo = null;
            ResetRound();
        }

        private void Fail(string status, string details)
        {
            string sceneName = requestedScene;
            Transitioning = false;
            entering = null;
            ClearDummy();
            requestedScene = null;
            ArenaBossSuppression.SetRequestedScene(null);
            requestedSpawnA = null;
            createPracticeEntry = false;
            Status = status;
            log.LogError("SilkDuel: " + status + " (" + details + ")");
            var game = GameManager.SilentInstance;
            if (game != null && !game.IsInSceneTransition && SceneMatches(SceneManager.GetActiveScene(), sceneName))
                game.ReturnToMainMenuNoSave();
        }

        private void ClearSession()
        {
            if (entering != null)
            {
                host.StopCoroutine(entering);
                entering = null;
            }
            ClearDummy();
            if (practiceDoor != null)
            {
                UnityEngine.Object.Destroy(practiceDoor);
                practiceDoor = null;
            }
            requestedScene = null;
            ArenaBossSuppression.SetRequestedScene(null);
            requestedSpawnA = null;
            createPracticeEntry = false;
            sessionArrived = false;
            Transitioning = false;
        }

        private void ClearDummy()
        {
            DuelSpellDamage.ResetRound();
            ReleaseDefeatedHero();
            if (resetAfterKo != null)
            {
                host.StopCoroutine(resetAfterKo);
                resetAfterKo = null;
            }
            if (dummy != null)
            {
                dummy.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(dummy.gameObject);
                dummy = null;
            }
        }

        internal static string ResolveSceneName(string requested)
        {
            string shortName = SceneKey(requested);
            const string prefix = "Scenes/";
            foreach (var locator in Addressables.ResourceLocators)
            {
                foreach (var key in locator.Keys)
                {
                    string address = key as string;
                    if (address != null && address.StartsWith(prefix, StringComparison.Ordinal) &&
                        SceneKey(address).Equals(shortName, StringComparison.OrdinalIgnoreCase))
                        return address.Substring(prefix.Length);
                }
            }
            return shortName;
        }

        internal static bool SceneMatches(Scene scene, string requested)
        {
            return !string.IsNullOrEmpty(requested) && scene.IsValid() && scene.isLoaded &&
                string.Equals(SceneKey(scene.name), SceneKey(requested), StringComparison.OrdinalIgnoreCase);
        }

        internal static string SceneKey(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            int slash = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\'));
            string key = name.Substring(slash + 1);
            return key.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)
                ? key.Substring(0, key.Length - 6) : key;
        }
    }
}
