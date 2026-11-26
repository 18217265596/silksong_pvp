using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal sealed class NativeArenaMechanic : MonoBehaviour
    {
        private const string Clover = "Clover_19";
        private const string PadName = "Lilypad Plat";
        private const string Land = "Land";
        private static readonly FieldInfo HeroBodyCollider = typeof(HeroController).GetField(
            "col2d", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly List<FsmStateAction> soloLeaveActions = new List<FsmStateAction>();
        private Collider2D pad;
        private Collider2D aCollider;
        private Collider2D bCollider;
        private PlayMakerFSM control;
        private SpriteRenderer foregroundStem;
        private Color originalStemColor;

        internal static Collider2D FindPad(Scene scene)
        {
            if (!ArenaRuntime.SceneMatches(scene, Clover)) return null;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "Boss Scene" && root.name != "Group") continue;
                var leaf = root.transform.Find(PadName);
                if (leaf == null || !leaf.gameObject.activeInHierarchy) continue;
                var surface = leaf.GetComponent<BoxCollider2D>();
                if (surface != null && surface.enabled && !surface.isTrigger)
                    return surface;
            }

            return null;
        }

        internal static void Attach(Scene scene, Rigidbody2D fighter, Collider2D collider)
        {
            var pad = FindPad(scene);
            if (pad == null) return;

            var mechanic = fighter.gameObject.AddComponent<NativeArenaMechanic>();
            mechanic.pad = pad;
            mechanic.bCollider = collider;
            mechanic.aCollider = GetHeroCollider(HeroController.SilentInstance);
            mechanic.control = pad.GetComponent<PlayMakerFSM>();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "Group") continue;
                var stem = root.transform.Find("clover_stems (1)/clover___0017_stem_right (20)");
                if (stem == null) continue;
                mechanic.foregroundStem = stem.GetComponent<SpriteRenderer>();
                if (mechanic.foregroundStem != null)
                    mechanic.originalStemColor = mechanic.foregroundStem.color;
                break;
            }
            if (mechanic.control == null) return;

            // Stock LEAVE fires when any single rider exits. A duel leaves it occupied
            // until neither fighter is touching the top of the original solid collider.
            foreach (var state in mechanic.control.FsmStates)
            {
                if (state.Name != Land) continue;
                foreach (var action in state.Actions)
                {
                    var collision = action as Collision2dEventLayerV2;
                    if (collision != null && collision.Enabled && collision.sendEvent.Name == "LEAVE")
                    {
                        collision.Enabled = false;
                        mechanic.soloLeaveActions.Add(collision);
                    }
                }
            }
        }

        private static Collider2D GetHeroCollider(HeroController hero)
        {
            return HeroBodyCollider.GetValue(hero) as Collider2D;
        }

        private void OnDisable()
        {
            foreach (var action in soloLeaveActions)
                action.Enabled = true;
            soloLeaveActions.Clear();
            if (foregroundStem != null) foregroundStem.color = originalStemColor;
        }

        private void LateUpdate()
        {
            if (foregroundStem == null) return;
            var game = GameManager.SilentInstance;
            var camera = game == null || game.cameraCtrl == null ? null : game.cameraCtrl.cam;
            if (camera == null) return;
            bool covered = CoversFighter(camera, aCollider) || CoversFighter(camera, bCollider);
            var color = foregroundStem.color;
            float targetAlpha = originalStemColor.a * (covered ? 0.15f : 1f);
            if (Mathf.Approximately(color.a, targetAlpha)) return;
            color.a = Mathf.MoveTowards(color.a, targetAlpha, (covered ? 12f : 5f) * Time.unscaledDeltaTime);
            foregroundStem.color = color;
        }

        private bool CoversFighter(Camera camera, Collider2D fighter)
        {
            if (fighter == null || !fighter.isActiveAndEnabled) return false;
            var bounds = fighter.bounds;
            var head = bounds.center + Vector3.up * bounds.extents.y;
            return foregroundStem.bounds.IntersectRay(camera.ScreenPointToRay(camera.WorldToScreenPoint(head))) ||
                   foregroundStem.bounds.IntersectRay(camera.ScreenPointToRay(camera.WorldToScreenPoint(bounds.center)));
        }

        private void FixedUpdate()
        {
            if (control == null || !control.isActiveAndEnabled) return;

            string state = control.ActiveStateName;
            bool bRides = IsOnPad(bCollider, pad);
            if (state == Land)
            {
                if (!bRides && !IsOnPad(aCollider, pad))
                    control.SendEvent("LEAVE");
            }
            else if (bRides && (IsDrifting(state) || state == "Bop L" || state == "Bop R" ||
                state == "Wall L" || state == "Wall R"))
            {
                control.SendEvent("LAND");
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (control == null || collision.collider != pad || collision.contactCount == 0 ||
                !IsDrifting(control.ActiveStateName) || Mathf.Abs(collision.GetContact(0).normal.x) < 0.9f)
                return;

            control.SendEvent(bCollider.bounds.center.x < pad.bounds.center.x ? "BOP R" : "BOP L");
        }

        private static bool IsDrifting(string state)
        {
            return state == "Drift L" || state == "Drift R";
        }

        private static bool IsOnPad(Collider2D fighter, Collider2D pad)
        {
            if (fighter == null || pad == null || !fighter.isActiveAndEnabled || !pad.isActiveAndEnabled)
                return false;

            var rider = fighter.bounds;
            var leaf = pad.bounds;
            float left = Mathf.Max(rider.min.x, leaf.min.x);
            float right = Mathf.Min(rider.max.x, leaf.max.x);
            if (right <= left || rider.center.y <= leaf.center.y) return false;

            // Bounds.max includes the higher end of a tilted leaf. Read the actual
            // two solid shapes where the rider's foot crosses the original leaf.
            float x = Mathf.Clamp(rider.center.x, left, right);
            Vector2 surface = pad.ClosestPoint(new Vector2(x, rider.max.y));
            Vector2 sole = fighter.ClosestPoint(new Vector2(x, leaf.min.y));
            float gap = sole.y - surface.y;
            return Mathf.Abs(gap) <= 0.12f;
        }

        private static string ContactDetails(Collider2D fighter, Collider2D pad)
        {
            if (fighter == null) return "missing collider";
            var separation = fighter.Distance(pad);
            return string.Format("{0}/{1} trigger={2} min={3} max={4} touching={5} distance={6:F3} valid={7}",
                fighter.gameObject.name, fighter.GetType().Name, fighter.isTrigger, fighter.bounds.min,
                fighter.bounds.max, fighter.IsTouching(pad), separation.distance, separation.isValid);
        }

        internal static IEnumerator Audit(ArenaRuntime arena, Action<string> fail, Action<string> info,
            Func<string, IEnumerator> capture)
        {
            var unit = arena.Dummy;
            var scene = unit.gameObject.scene;
            if (!ArenaRuntime.SceneMatches(scene, Clover)) yield break;

            var pad = FindPad(scene);
            var control = pad == null ? null : pad.GetComponent<PlayMakerFSM>();
            var padBody = pad == null ? null : pad.attachedRigidbody;
            if (control == null || padBody == null || padBody.bodyType != RigidbodyType2D.Kinematic)
            {
                fail("White Cloverstag is missing the original moving Lilypad Plat");
                yield break;
            }

            var hero = HeroController.SilentInstance;
            var bodies = new[] { hero.Body, unit.GetComponent<Rigidbody2D>() };
            var colliders = new[] { GetHeroCollider(hero), unit.GetComponent<BoxCollider2D>() };
            var bank = new[] { new Vector2(38f, 12.15f), new Vector2(33f, 12.15f) };
            var previousMode = arena.Settings.Mode;
            var step = new WaitForFixedUpdate();
            try
            {
                arena.Settings.Mode = BControlMode.Standing;
                arena.ResetRound();
                yield return WaitFor(() => control.ActiveStateName == Land && IsOnPad(colliders[1], pad) &&
                    !IsOnPad(colliders[0], pad), 2f);
                if (control.ActiveStateName != Land || !IsOnPad(colliders[1], pad) || IsOnPad(colliders[0], pad))
                {
                    fail("White Cloverstag: B did not land alone on the original leaf; state=" +
                        control.ActiveStateName + ", A=" + bodies[0].position + ", B=" + bodies[1].position +
                        ", leaf=" + padBody.position + "/" + pad.GetType().Name + " trigger=" + pad.isTrigger +
                        " min=" + pad.bounds.min + " max=" + pad.bounds.max + "; A " +
                        ContactDetails(colliders[0], pad) + "; B " + ContactDetails(colliders[1], pad));
                    yield break;
                }
                if (capture != null) yield return capture("White-Cloverstag-B-on-leaf");
                Place(bodies[1], bank[1]);

                for (int rider = 0; rider < bodies.Length; ++rider)
                {
                    float start = padBody.position.x;
                    yield return WaitFor(() => IsDrifting(control.ActiveStateName) &&
                        Mathf.Abs(padBody.position.x - start) > 0.2f, 5f);
                    float drift = Mathf.Abs(padBody.position.x - start);
                    if (!IsDrifting(control.ActiveStateName) || drift <= 0.2f ||
                        IsOnPad(colliders[0], pad) || IsOnPad(colliders[1], pad))
                    {
                        fail("White Cloverstag: the empty original leaf did not resume drifting; state=" +
                            control.ActiveStateName + ", horizontal shift=" + drift);
                        yield break;
                    }
                    info("White Cloverstag empty leaf moved " + drift.ToString("F2") + " units in " + control.ActiveStateName);

                    int partner = 1 - rider;
                    string riderName = rider == 0 ? "A" : "B";
                    DropOnPad(bodies[rider], colliders[rider], pad, -0.7f);
                    yield return WaitFor(() => control.ActiveStateName == Land && IsOnPad(colliders[rider], pad), 2f);
                    if (control.ActiveStateName != Land || !IsOnPad(colliders[rider], pad))
                    {
                        fail("White Cloverstag: " + riderName + " failed to stop the leaf by landing on top; state=" +
                            control.ActiveStateName + ", position=" + bodies[rider].position);
                        yield break;
                    }
                    info("White Cloverstag " + riderName + " landed on the moving leaf and stopped it");

                    DropOnPad(bodies[partner], colliders[partner], pad, 0.7f);
                    yield return WaitFor(() => IsOnPad(colliders[partner], pad), 2f);
                    if (control.ActiveStateName != Land || !IsOnPad(colliders[rider], pad) ||
                        !IsOnPad(colliders[partner], pad))
                    {
                        fail("White Cloverstag: both fighters could not share the original leaf");
                        yield break;
                    }
                    if (rider == 0 && capture != null)
                    {
                        yield return new WaitForSecondsRealtime(0.35f);
                        yield return capture("White-Cloverstag-both-on-leaf");
                        var mechanic = unit.GetComponent<NativeArenaMechanic>();
                        if (mechanic != null && mechanic.foregroundStem != null)
                            info("Shared leaf foreground alpha=" + mechanic.foregroundStem.color.a);
                    }

                    Place(bodies[partner], bank[partner]);
                    float stopped = padBody.position.x;
                    float until = Time.realtimeSinceStartup + 0.35f;
                    do
                    {
                        yield return step;
                        if (control.ActiveStateName == Land && IsOnPad(colliders[rider], pad) &&
                            Mathf.Abs(padBody.position.x - stopped) < 0.08f) continue;
                        fail("White Cloverstag: partner left but the leaf failed to hold " + riderName +
                            "; state=" + control.ActiveStateName);
                        yield break;
                    } while (Time.realtimeSinceStartup < until);
                    info("White Cloverstag leaf stayed occupied by " + riderName + " after the partner left");
                    Place(bodies[rider], bank[rider]);
                }

                float last = padBody.position.x;
                yield return WaitFor(() => IsDrifting(control.ActiveStateName) &&
                    Mathf.Abs(padBody.position.x - last) > 0.2f, 5f);
                if (!IsDrifting(control.ActiveStateName) || Mathf.Abs(padBody.position.x - last) <= 0.2f)
                {
                    fail("White Cloverstag: the leaf did not drift after the last fighter left");
                    yield break;
                }
                info("White Cloverstag leaf resumed native drift after either fighter left last");

                arena.ResetRound();
                yield return WaitFor(() => IsOnPad(colliders[1], pad), 2f);
                if (!IsOnPad(colliders[1], pad))
                {
                    fail("White Cloverstag: B was not on the leaf before the AI route");
                    yield break;
                }

                arena.Settings.Mode = BControlMode.SimpleAI;
                Func<bool> atFightingDistance = () =>
                {
                    Vector2 difference = bodies[1].position - bodies[0].position;
                    return bodies[1].position.x <= 42f &&
                        Mathf.Abs(difference.x) <= 3.15f && Mathf.Abs(difference.y) <= 1.5f;
                };
                yield return WaitFor(atFightingDistance, 8f);
                if (!atFightingDistance())
                {
                    fail("White Cloverstag: B AI could not cross from leaf to the left bank; B=" +
                        bodies[1].position + ", A=" + bodies[0].position + ", swimming=" + unit.InWater);
                    yield break;
                }
                info("White Cloverstag B AI left the leaf and approached the bank: B=" +
                    bodies[1].position + ", A=" + bodies[0].position);

                arena.Settings.Mode = BControlMode.Standing;
                arena.ResetRound();
                Func<bool> atLeafCenter = () => IsOnPad(colliders[1], pad) &&
                    Mathf.Abs(bodies[1].position.x - pad.bounds.center.x) < 0.2f;
                yield return WaitFor(atLeafCenter, 2f);
                if (!atLeafCenter())
                {
                    fail("White Cloverstag: F5 reset did not return B to the drifting leaf's center; B=" +
                        bodies[1].position + ", leaf=" + padBody.position);
                    yield break;
                }
                info("White Cloverstag F5 reset used the leaf's current center at " + padBody.position);
            }
            finally
            {
                arena.Settings.Mode = previousMode;
                if (arena.Active) arena.ResetRound();
            }
        }

        private static IEnumerator WaitFor(Func<bool> ready, float seconds)
        {
            var step = new WaitForFixedUpdate();
            float until = Time.realtimeSinceStartup + seconds;
            while (!ready() && Time.realtimeSinceStartup < until)
                yield return step;
        }

        private static void DropOnPad(Rigidbody2D body, Collider2D fighter, Collider2D pad, float offset)
        {
            var bounds = pad.bounds;
            float feet = body.position.y - fighter.bounds.min.y;
            Place(body, new Vector2(bounds.center.x + offset, bounds.max.y + feet + 0.45f));
        }

        private static void Place(Rigidbody2D body, Vector2 point)
        {
            body.linearVelocity = Vector2.zero;
            body.position = point;
            body.transform.position = new Vector3(point.x, point.y, body.transform.position.z);
            Physics2D.SyncTransforms();
        }
    }
}

