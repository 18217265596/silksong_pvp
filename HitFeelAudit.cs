using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal static partial class HitFeelAudit
    {
        private static readonly MethodInfo Needle = AccessTools.Method(typeof(HeroController), "Attack",
            new[] { typeof(AttackDirection) });
        private static readonly FieldInfo EnemyInvulnerability =
            AccessTools.Field(typeof(HealthManager), "evasionByHitRemaining");
        private static readonly FieldInfo EnemyInvulnerabilitySetting =
            AccessTools.Field(typeof(HealthManager), "invulnerableTime");
        private static readonly FieldInfo HeroAnimator =
            AccessTools.Field(typeof(HeroAnimationController), "animator");
        private static readonly FieldInfo FlashAmount = AccessTools.Field(typeof(SpriteFlash), "singleFlashAmount");
        private static Probe current;

        internal static IEnumerator Run(ArenaRuntime arena, Action<string> info, Action<string> fail,
            bool verifyCombatFeedback = false, Func<string, IEnumerator> capture = null)
        {
            Scene arenaScene = SceneManager.GetActiveScene();
            if (arenaScene.name != "Tut_03")
            {
                fail("Hit feel comparison requires the Moss Mother floor (Tut_03)");
                yield break;
            }

            var hero = HeroController.SilentInstance;
            var b = arena.Dummy;
            var bBody = b.GetComponent<Rigidbody2D>();
            var template = FindCrawler(arenaScene);
            if (template == null)
            {
                fail("The native MossBone Crawler fixture was not found");
                yield break;
            }

            // Separate Unity scene with shared physics. Only the diagnostic owns these
            // instances, so the practice area's periodic encounter cleanup stays in force.
            var fixture = SceneManager.CreateScene("SilkDuel Hit Feel Audit");
            var patches = new Harmony("local.hornet.duel.audit.hitfeel");
            var previousMode = arena.Settings.Mode;
            var previousCrest = arena.Settings.CrestId;
            Action unhookImpacts = null;
            try
            {
                AttachCounters(patches);
                if (verifyCombatFeedback)
                {
                    unhookImpacts = AttachStrictCounters(patches);
                    arena.Settings.CrestId = BSettings.DefaultCrest;
                }
                arena.Settings.Mode = BControlMode.Standing;
                arena.ResetRound();
                yield return new WaitForSecondsRealtime(0.4f);

                Vector2 bStart = bBody.position;
                float aY = hero.Body.position.y;
                var crawler = MakeCrawler(template, fixture, new Vector2(bStart.x - 4.5f, bStart.y), false);
                var stockBody = crawler.GetComponent<Rigidbody2D>();
                var stockHealth = crawler.GetComponent<HealthManager>();
                var stockRecoil = crawler.GetComponent<Recoil>();
                var stockEffects = crawler.GetComponent<EnemyHitEffectsRegular>();
                int nativeHitEffects = 0;
                stockEffects.ReceivedHitEffect += (hit, position) => ++nativeHitEffects;
                yield return new WaitForSecondsRealtime(0.35f);

                int stockStartingHp = stockHealth.hp;
                stockHealth.hp = Mathf.Max(stockStartingHp, PlayerData.instance.nailDamage * 3);
                info(string.Format(CultureInfo.InvariantCulture,
                    "Hit feel native fixture: base HP={0}, trial HP={1}, actor at {2}, hitbox {3}, A pivot y={4:0.00}",
                    stockStartingHp, stockHealth.hp, stockBody.position, crawler.GetComponent<Collider2D>().bounds, aY));
                PositionHero(hero, stockBody.position.x - 1.3f, aY, true);
                yield return new WaitForFixedUpdate();
                var stock = new Probe("A needle -> original Crawler", crawler, stockBody,
                    () => stockHealth.hp, () => (float)EnemyInvulnerability.GetValue(stockHealth) > 0f,
                    () => stockRecoil.IsRecoiling, crawler.GetComponent<tk2dSpriteAnimator>());
                yield return stock.Watch(() => Attack(hero), capture, "hit-feel-native-crawler");
                if (!Report(stock, info, fail)) yield break;
                info(string.Format(CultureInfo.InvariantCulture,
                    "Hit feel original Crawler: authored hit invulnerability={0:0.000}s; ReceivedHitEffect={1}",
                    (float)EnemyInvulnerabilitySetting.GetValue(stockHealth), nativeHitEffects));
                if (crawler != null) crawler.SetActive(false);

                arena.ResetRound();
                yield return new WaitForSecondsRealtime(0.35f);
                PositionHero(hero, bBody.position.x - 1.35f, aY, true);
                yield return new WaitForFixedUpdate();
                var duel = new Probe("A needle -> B", b.gameObject, bBody, () => b.Hp,
                    () => b.IsInvulnerable, () => b.State == PracticeDummy.Reaction.Recoil,
                    b.GetComponentInChildren<tk2dSpriteAnimator>());
                yield return duel.Watch(() => Attack(hero), capture, "hit-feel-a-hits-b");
                if (!Report(duel, info, fail)) yield break;
                if (verifyCombatFeedback && !VerifyBReaction(duel, hero, fail)) yield break;

                arena.ResetRound();
                yield return new WaitForSecondsRealtime(0.35f);
                var incoming = MakeCrawler(template, fixture,
                    new Vector2(hero.Body.position.x - 4.5f, aY), true);
                var incomingBody = incoming.GetComponent<Rigidbody2D>();
                var damage = incoming.GetComponent<DamageHero>();
                int nativeContacts = 0;
                damage.HeroDamaged += () => ++nativeContacts;
                yield return new WaitForSecondsRealtime(0.3f);
                var stockIncoming = ObserveHero("Original Crawler contact -> A", hero);
                yield return stockIncoming.Watch(() =>
                {
                    Place(incomingBody, new Vector2(hero.Body.position.x - 0.35f, incomingBody.position.y));
                    return true;
                }, capture, "hit-feel-native-contact");
                if (!Report(stockIncoming, info, fail)) yield break;
                if (verifyCombatFeedback && (stockIncoming.Freeze.Count != 1 || duel.Freeze[0] != stockIncoming.Freeze[0]))
                {
                    fail("B's hitstop profile differs from the original incoming enemy hit to A");
                    yield break;
                }
                info("Hit feel original Crawler DamageHero callbacks=" + nativeContacts);
                incoming.SetActive(false);

                arena.ResetRound();
                arena.Settings.Mode = BControlMode.Gamepad;
                yield return new WaitForSecondsRealtime(0.55f);
                PositionHero(hero, bBody.position.x - 1.15f, bBody.position.y, true);
                yield return new WaitForFixedUpdate();
                var duelIncoming = ObserveHero("B needle -> A", hero);
                int nativeNeedleHits = b.NeedleHits;
                yield return duelIncoming.Watch(b.TryNeedle, capture, "hit-feel-b-hits-a");
                if (!Report(duelIncoming, info, fail)) yield break;
                if (b.NeedleHits != nativeNeedleHits + 1)
                {
                    fail("B's native needle-contact path did not register exactly one hit");
                    yield break;
                }

                if (verifyCombatFeedback)
                {
                    if (!VerifyAReaction(duelIncoming, stockIncoming, fail)) yield break;
                    string problem = null;
                    Action<string> recordProblem = message => problem = message;
                    yield return CheckBInvulnerability(arena, hero, recordProblem, info);
                    if (problem == null) yield return CheckAInvulnerability(arena, hero, recordProblem, info);
                    if (problem == null) yield return CheckBNeedleWindow(arena, hero, recordProblem, info, capture);
                    if (problem != null) fail(problem);
                }
            }
            finally
            {
                current = null;
                if (unhookImpacts != null) unhookImpacts();
                patches.UnpatchSelf();
                if (fixture.isLoaded) SceneManager.UnloadSceneAsync(fixture);
                arena.Settings.Mode = previousMode;
                if (verifyCombatFeedback) arena.Settings.CrestId = previousCrest;
                if (arena.Active && hero != null && hero.isActiveAndEnabled)
                    arena.ResetRound();
            }
        }

        private static void AttachCounters(Harmony patches)
        {
            Patch(patches, typeof(GameManager), "FreezeMoment",
                new[] { typeof(float), typeof(float), typeof(float), typeof(float), typeof(Action) }, "FreezeRequested");
            Patch(patches, typeof(EnemyHitEffectsProfile), "SpawnEffects",
                new[] { typeof(Transform), typeof(Vector3), typeof(HitInstance), typeof(Color?), typeof(float) },
                "HitEffectRequested");
            Patch(patches, typeof(AudioEvent), "SpawnAndPlayOneShot",
                new[] { typeof(AudioSource), typeof(Vector3), typeof(float), typeof(Action) }, "AudioRequested");
        }

        private static void Patch(Harmony patches, Type type, string name, Type[] args, string prefix)
        {
            patches.Patch(AccessTools.Method(type, name, args),
                prefix: new HarmonyMethod(typeof(HitFeelAudit), prefix));
        }

        private static void FreezeRequested(float __0, float __1, float __2, float __3)
        {
            if (current == null) return;
            current.Freeze.Add(string.Format(CultureInfo.InvariantCulture,
                "down={0:0.000}/hold={1:0.000}/up={2:0.000}/speed={3:0.000}", __0, __1, __2, __3));
        }

        private static void HitEffectRequested(Transform __0)
        {
            if (current != null && current.Target != null && __0 != null &&
                (__0 == current.Target.transform || __0.IsChildOf(current.Target.transform)))
                ++current.HitEffects;
        }

        private static void AudioRequested(Vector3 __1)
        {
            if (current != null && current.Target != null && (current.Target.transform.position - __1).sqrMagnitude < 25f)
                ++current.NearbyAudioRequests;
        }

        private static GameObject FindCrawler(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
                foreach (var crawler in root.GetComponentsInChildren<Crawler>(true))
                    if (crawler.name == "MossBone Crawler Summon") return crawler.gameObject;
            return null;
        }

        private static GameObject MakeCrawler(GameObject template, Scene scene, Vector2 point, bool damagesHero)
        {
            var actor = UnityEngine.Object.Instantiate(template);
            actor.SetActive(false);
            SceneManager.MoveGameObjectToScene(actor, scene);
            // Isolate standing hit response from the native AI's movement and summon cue.
            actor.GetComponent<Crawler>().enabled = false;
            foreach (var fsm in actor.GetComponents<PlayMakerFSM>())
                fsm.enabled = false;
            actor.GetComponent<DamageHero>().enabled = damagesHero;
            // The scene stores this variant dormant. Normalize only the conditions
            // its stock Fall state opens before an ordinary hit can be received.
            actor.GetComponent<Collider2D>().enabled = true;
            actor.GetComponent<Renderer>().enabled = true;
            actor.GetComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Dynamic;
            actor.transform.position = new Vector3(point.x, point.y, 0f);
            actor.SetActive(true);
            Place(actor.GetComponent<Rigidbody2D>(), point);
            return actor;
        }

        private static bool Attack(HeroController hero)
        {
            Needle.Invoke(hero, new object[] { AttackDirection.normal });
            return true;
        }

        private static void PositionHero(HeroController hero, float x, float y, bool right)
        {
            hero.CancelAttack();
            hero.ResetVelocity();
            Place(hero.Body, new Vector2(x, y));
            if (right) hero.FaceRight();
            else hero.FaceLeft();
        }

        private static void Place(Rigidbody2D body, Vector2 point)
        {
            body.position = point;
            body.transform.position = new Vector3(point.x, point.y, body.transform.position.z);
            body.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
        }

        private static Probe ObserveHero(string name, HeroController hero)
        {
            return new Probe(name, hero.gameObject, hero.Body,
                () => PlayerData.instance.health + PlayerData.instance.healthBlue,
                () => hero.cState.Invulnerable,
                () => hero.cState.recoiling || hero.cState.recoilFrozen,
                HeroAnimator.GetValue(hero.AnimCtrl) as tk2dSpriteAnimator);
        }

        private static bool Report(Probe probe, Action<string> info, Action<string> fail)
        {
            info(probe.Summary());
            if (probe.Damage > 0) return true;
            fail("Hit feel audit did not observe damage in " + probe.Label);
            return false;
        }

        private sealed class Probe
        {
            internal readonly string Label;
            internal readonly GameObject Target;
            internal readonly List<string> Freeze = new List<string>();
            internal int HitEffects;
            internal int NearbyAudioRequests;
            internal int Damage;
            internal int NeedleImpactCount;
            internal int NeedleContactSamples;
            internal int NeedleMissSamples;
            internal int FighterBContacts;
            internal HitInstance FighterBLastHit;
            internal int InvulnerabilityStarts;
            internal int FlashRequests;
            internal int DamageFlashRequests;
            internal int WoundAudioRequests;
            internal float FlashPeak { get { return peakFlash; } }
            internal bool Launched { get { return peakX > 0f && peakUp > 0f && displacementX > 0.5f; } }
            internal float MinimumTimeScale { get { return minTimeScale; } }
            internal bool SawGravityHold { get; private set; }
            internal bool SawStun { get; private set; }
            internal bool RestoredGravity { get { return Mathf.Approximately(body.gravityScale, initialGravity); } }
            internal int FeedbackCount
            {
                get { return NeedleImpactCount + HitEffects + DamageFlashRequests + WoundAudioRequests + Freeze.Count; }
            }
            private readonly Rigidbody2D body;
            private readonly Func<int> health;
            private readonly Func<bool> invulnerable;
            private readonly Func<bool> recoiling;
            private readonly tk2dSpriteAnimator animator;
            private readonly AudioSource[] audio;
            private readonly SpriteFlash flash;
            private readonly tk2dBaseSprite sprite;
            private readonly Renderer renderer;
            private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
            private float initialGravity;
            private bool requested;
            private bool audioPlaying;
            private bool tintChanged;
            private float peakFlash;
            private float peakX;
            private float peakUp;
            private float displacementX;
            private float minTimeScale = 1f;
            private float maxUnscaledStep;
            private double hit = -1;
            private double hitReal = -1;
            private double startReal;
            private double recoilStart = -1;
            private double recoilEnd = -1;
            private double immunityStart = -1;
            private double immunityEnd = -1;
            private string damageClip = "";

            internal Probe(string label, GameObject target, Rigidbody2D body, Func<int> health,
                Func<bool> invulnerable, Func<bool> recoiling, tk2dSpriteAnimator animator)
            {
                Label = label;
                Target = target;
                this.body = body;
                this.health = health;
                this.invulnerable = invulnerable;
                this.recoiling = recoiling;
                this.animator = animator;
                audio = target.GetComponentsInChildren<AudioSource>();
                flash = target.GetComponentInChildren<SpriteFlash>();
                sprite = target.GetComponentInChildren<tk2dBaseSprite>();
                renderer = sprite == null ? null : sprite.GetComponent<Renderer>();
            }

            internal IEnumerator Watch(Func<bool> strike, Func<string, IEnumerator> capture = null, string frameName = null)
            {
                current = this;
                startReal = Time.realtimeSinceStartupAsDouble;
                int initialHealth = health();
                initialGravity = body.gravityScale;
                float startX = body.position.x;
                Color initialTint = sprite == null ? Color.white : sprite.color;
                requested = strike();
                bool captured = false;
                while (requested && Target != null && Time.realtimeSinceStartupAsDouble < startReal + 2.6)
                {
                    double now = Time.timeAsDouble;
                    minTimeScale = Mathf.Min(minTimeScale, Time.timeScale);
                    maxUnscaledStep = Mathf.Max(maxUnscaledStep, Time.unscaledDeltaTime);
                    if (hit < 0 && health() < initialHealth)
                    {
                        hit = now;
                        hitReal = Time.realtimeSinceStartupAsDouble;
                        Damage = initialHealth - health();
                    }
                    if (hit >= 0)
                    {
                        peakX = Mathf.Max(peakX, Mathf.Abs(body.linearVelocity.x));
                        peakUp = Mathf.Max(peakUp, body.linearVelocity.y);
                        displacementX = Mathf.Max(displacementX, Mathf.Abs(body.position.x - startX));
                        Track(recoiling(), now, ref recoilStart, ref recoilEnd);
                        Track(invulnerable(), now, ref immunityStart, ref immunityEnd);
                        if (damageClip.Length == 0 && animator != null && animator.CurrentClip != null)
                            damageClip = animator.CurrentClip.name;
                        foreach (var source in audio)
                            audioPlaying |= source != null && source.isPlaying;
                        peakFlash = Mathf.Max(peakFlash, ReadFlash());
                        tintChanged |= sprite != null && sprite.color != initialTint;
                        SawGravityHold |= Mathf.Abs(body.gravityScale) < 0.01f && recoiling();
                        SawStun |= animator != null && animator.CurrentClip != null &&
                            animator.CurrentClip.name == "Stun";
                        if (!captured && capture != null && frameName != null)
                        {
                            captured = true;
                            yield return capture(frameName);
                        }
                        if (Time.realtimeSinceStartupAsDouble > hitReal + 1.4 &&
                            (immunityStart < 0 || immunityEnd >= 0)) break;
                    }
                    yield return null;
                }
                current = null;
            }

            internal float ReadFlash()
            {
                float amount = flash == null ? 0f : (float)FlashAmount.GetValue(flash);
                if (renderer == null) return amount;
                renderer.GetPropertyBlock(properties);
                return Mathf.Max(amount, properties.GetFloat("_FlashAmount"));
            }

            internal string FeedbackSummary()
            {
                return "contact FX=" + NeedleImpactCount + ", enemy FX=" + HitEffects + ", freeze=" + Freeze.Count +
                    ", damage flash=" + DamageFlashRequests + ", all flashes=" + FlashRequests +
                    ", wound audio=" + WoundAudioRequests + ", immunity starts=" + InvulnerabilityStarts +
                    ", geometry checks=" + NeedleContactSamples + ", misses=" + NeedleMissSamples;
            }

            private static void Track(bool active, double now, ref double first, ref double after)
            {
                if (active && first < 0) first = now;
                if (!active && first >= 0 && after < 0) after = now;
            }

            private static string Window(double first, double after)
            {
                if (first < 0) return "not observed";
                if (after < 0) return "still active at sample end";
                return (after - first).ToString("0.000", CultureInfo.InvariantCulture) + " game s";
            }

            internal string Summary()
            {
                return string.Format(CultureInfo.InvariantCulture,
                    "Hit feel {0}: requested={1}, hp lost={2}, to-hit={3:0.000} real s, " +
                    "peak |vx|={4:0.00}, up vy={5:0.00}, |dx|={6:0.00}, first clip={7}, " +
                    "recoil={8}, invulnerability={9}, min timeScale={10:0.000}, freeze requests=[{11}], " +
                    "hit FX requests={12}, nearby stock audio requests={13}, victim audio playing={14}, " +
                    "flash={15:0.000}, tint changed={16}, max sample interval={17:0.000} real s, "+
                    "contact FX={18}, flash requests={19}, wound audio requests={20}, gravity hold={21}, Stun={22}, damage flash requests={23}",
                    Label, requested, Damage, hitReal < 0 ? -1 : hitReal - startReal, peakX, peakUp,
                    displacementX, damageClip, Window(recoilStart, recoilEnd), Window(immunityStart, immunityEnd),
                    minTimeScale, string.Join("; ", Freeze.ToArray()), HitEffects, NearbyAudioRequests,
                    audioPlaying, peakFlash, tintChanged, maxUnscaledStep, NeedleImpactCount, FlashRequests,
                    WoundAudioRequests, SawGravityHold, SawStun, DamageFlashRequests);
            }
        }
    }
}