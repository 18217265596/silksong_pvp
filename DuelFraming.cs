using System;
using System.Collections;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static class DuelFraming
    {
        private static ArenaRuntime arena;
        private static PracticeDummy opponent;
        private static Rigidbody2D opponentBody;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(CameraController), "UpdateTargetDestinationDelta"),
                postfix: new HarmonyMethod(typeof(DuelFraming), "FrameBothFighters"));
            harmony.Patch(AccessTools.Method(typeof(HeroController), "FixedUpdate"),
                postfix: new HarmonyMethod(typeof(DuelFraming), "LimitHeroMovement"));
            harmony.Patch(AccessTools.Method(typeof(PracticeDummy), "FixedUpdate"),
                postfix: new HarmonyMethod(typeof(DuelFraming), "LimitOpponentMovement"));
        }

        internal static void SetArena(ArenaRuntime activeArena)
        {
            arena = activeArena;
            var nextOpponent = arena == null ? null : arena.Dummy;
            if (opponent == nextOpponent) return;
            opponent = nextOpponent;
            opponentBody = opponent == null ? null : opponent.GetComponent<Rigidbody2D>();
        }

        internal static void Clear()
        {
            SetArena(null);
        }

        private static bool TryGetFighters(CameraController camera, out HeroController hero)
        {
            hero = HeroController.SilentInstance;
            return arena != null && arena.Active && !arena.Transitioning && !arena.RoundEnding &&
                opponent != null && opponentBody != null && !opponent.ControlsSuspended &&
                opponent.ControlMode != BControlMode.Standing && hero != null && hero.Body != null &&
                camera != null && camera.cam != null && camera.camTarget != null &&
                !camera.AllowExitingSceneBounds &&
                (camera.mode == CameraController.CameraMode.FOLLOWING || camera.mode == CameraController.CameraMode.LOCKED) &&
                (camera.camTarget.mode == CameraTarget.TargetMode.FOLLOW_HERO ||
                    camera.camTarget.mode == CameraTarget.TargetMode.LOCK_ZONE);
        }

        private static void FrameBothFighters(CameraController __instance, ref float ___targetDeltaX,
            ref float ___targetDeltaY, ref float ___lookOffset)
        {
            HeroController hero;
            if (!TryGetFighters(__instance, out hero)) return;

            Vector2 a = hero.transform.position;
            Vector2 b = opponent.transform.position;
            Vector2 half = GetSafeHalfView(__instance.cam, hero.transform.position);
            Vector2 center = (a + b) * 0.5f;
            // Preserve the useful vertical part of the scene's native composition for close
            // fighters. As they separate, the available margin pulls the aim to their midpoint.
            float verticalRoom = Mathf.Max(0f, half.y - Mathf.Abs(a.y - b.y) * 0.5f);
            center.y += Mathf.Clamp(__instance.camTarget.transform.position.y - a.y,
                -verticalRoom, verticalRoom);
            if (__instance.CurrentLockArea != null)
                center = __instance.KeepWithinLockBounds(center);

            // CameraController still applies native smoothing, transitions and scene bounds.
            ___targetDeltaX = center.x;
            ___targetDeltaY = center.y;
            ___lookOffset = 0f;
        }

        private static Vector2 GetSafeHalfView(Camera camera, Vector3 at)
        {
            float depth = camera.WorldToViewportPoint(at).z;
            Vector3 min = camera.ViewportToWorldPoint(new Vector3(0.08f, 0.10f, depth));
            Vector3 max = camera.ViewportToWorldPoint(new Vector3(0.92f, 0.90f, depth));
            return new Vector2(Mathf.Abs(max.x - min.x), Mathf.Abs(max.y - min.y)) * 0.5f;
        }

        private static void LimitHeroMovement(HeroController __instance)
        {
            var game = GameManager.SilentInstance;
            HeroController hero;
            if (game != null && TryGetFighters(game.cameraCtrl, out hero) && hero == __instance)
                LimitHorizontalSpeed(game.cameraCtrl, hero.Body, opponentBody.position.x);
        }

        private static void LimitOpponentMovement(PracticeDummy __instance)
        {
            if (__instance != opponent) return;
            var game = GameManager.SilentInstance;
            HeroController hero;
            if (game != null && TryGetFighters(game.cameraCtrl, out hero))
                LimitHorizontalSpeed(game.cameraCtrl, opponentBody, hero.Body.position.x);
        }

        private static void LimitHorizontalSpeed(CameraController camera, Rigidbody2D body, float otherX)
        {
            Vector2 velocity = body.linearVelocity;
            if (Mathf.Approximately(velocity.x, 0f)) return;

            float halfWidth = GetSafeHalfView(camera.cam, body.transform.position).x;
            float minCenter = camera.sceneWidth - camera.xLimit;
            float maxCenter = camera.xLimit;
            if (camera.CurrentLockArea != null)
            {
                minCenter = Mathf.Max(minCenter, camera.xLockMin);
                maxCenter = Mathf.Min(maxCenter, camera.xLockMax);
            }
            if (minCenter > maxCenter) return;

            // Leave room for both fighters. Limit only the motion directed farther out;
            // terrain, gravity, swimming and the ability to walk back in remain native.
            float minX = Mathf.Max(minCenter - halfWidth, otherX - 2f * halfWidth);
            float maxX = Mathf.Min(maxCenter + halfWidth, otherX + 2f * halfWidth);
            float fixedStep = Time.fixedDeltaTime;
            if (velocity.x < 0f)
                velocity.x = Mathf.Max(velocity.x, Mathf.Min(0f, (minX - body.position.x) / fixedStep));
            else
                velocity.x = Mathf.Min(velocity.x, Mathf.Max(0f, (maxX - body.position.x) / fixedStep));
            body.linearVelocity = velocity;
        }

        internal static IEnumerator Audit(ArenaRuntime runtime, Action<string> fail, Action<string> info)
        {
            var hero = HeroController.SilentInstance;
            var cameraController = GameManager.SilentInstance.cameraCtrl;
            var camera = cameraController.cam;
            var previousMode = runtime.Settings.Mode;
            var scene = runtime.Dummy.gameObject.scene.name;
            if (scene != DuelArena.FourthChorus.Scene)
            {
                fail("No shared-camera audit positions for " + scene);
                yield break;
            }
            const float xA = 71.2f;
            const float xB = 90.3f;

            try
            {
                runtime.Settings.Mode = BControlMode.Standing;
                runtime.ResetRound();
                float y = hero.Body.position.y;
                hero.ResetVelocity();
                hero.Body.position = new Vector2(xA, y);
                hero.transform.position = new Vector3(xA, y, hero.transform.position.z);
                runtime.Dummy.ResetUnit(new Vector2(xB, y), false);
                Physics2D.SyncTransforms();
                yield return new WaitForSecondsRealtime(1.15f);

                var stockB = camera.WorldToViewportPoint(runtime.DummyTransform.position);
                var nativeMode = cameraController.mode;
                var nativeLock = cameraController.CurrentLockArea;
                float nativeFieldOfView = camera.fieldOfView;
                float nativeSize = camera.orthographicSize;
                runtime.Settings.Mode = BControlMode.Gamepad;
                yield return new WaitForSecondsRealtime(1.15f);

                var a = camera.WorldToViewportPoint(hero.transform.position);
                var b = camera.WorldToViewportPoint(runtime.DummyTransform.position);
                if (!InView(a) || !InView(b) || Mathf.Abs(b.x - 0.5f) > Mathf.Abs(stockB.x - 0.5f) - 0.04f ||
                    camera.fieldOfView != nativeFieldOfView || camera.orthographicSize != nativeSize ||
                    cameraController.mode != nativeMode || cameraController.CurrentLockArea != nativeLock)
                {
                    fail(string.Format("{0} shared camera did not frame A={1}, B={2}, stock B={3}, mode={4}, lock={5}",
                        scene, a, b, stockB, cameraController.mode, cameraController.CurrentLockArea));
                    yield break;
                }

                runtime.Settings.Mode = BControlMode.Standing;
                yield return new WaitForSecondsRealtime(1.15f);
                var restoredB = camera.WorldToViewportPoint(runtime.DummyTransform.position);
                if (Mathf.Abs(restoredB.x - stockB.x) > 0.06f)
                {
                    fail("Standing mode did not return to the native A-centered camera: " + restoredB);
                    yield break;
                }

                info(string.Format("{0} shared camera keeps both fighters in the native viewport: A={1}; B={2}; standing B={3}",
                    scene, a, b, restoredB));
            }
            finally
            {
                runtime.Settings.Mode = previousMode;
                if (runtime.Active && hero != null && hero.isActiveAndEnabled)
                    runtime.ResetRound();
            }
        }

        private static bool InView(Vector3 point)
        {
            return point.z > 0f && point.x > 0.04f && point.x < 0.96f && point.y > 0.04f && point.y < 0.96f;
        }
    }
}