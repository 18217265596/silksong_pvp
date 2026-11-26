using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SilkDuel
{
    internal sealed class BArenaHazards
    {
        private const float WaterSilkInterval = 0.5f;
        private const float NativeWaterOffset = 0.4f;
        private static readonly FieldInfo MaggotWater = typeof(MaggotRegion).GetField(
            "surfaceWater", BindingFlags.Instance | BindingFlags.NonPublic);

        private readonly Rigidbody2D body;
        private readonly Collider2D fighterCollider;
        private readonly HeroController nativeHero;
        private readonly List<TerrainDamage> damage = new List<TerrainDamage>();
        private readonly List<SurfaceWaterRegion> waters = new List<SurfaceWaterRegion>();
        private readonly List<MaggotRegion> maggots = new List<MaggotRegion>();
        private Vector2 safePivot;
        private SurfaceWaterRegion currentWater;
        private bool inMaggotWater;
        private float nextWaterDrain;
        private float nextDryDrain;
        private int silkAtDryDrain;

        private struct TerrainDamage
        {
            internal DamageHero Source;
            internal Collider2D Collider;
        }

        internal BArenaHazards(Scene scene, Rigidbody2D body, Collider2D fighterCollider, HeroController nativeHero)
        {
            this.body = body;
            this.fighterCollider = fighterCollider;
            this.nativeHero = nativeHero;
            foreach (var root in scene.GetRootGameObjects())
            {
                waters.AddRange(root.GetComponentsInChildren<SurfaceWaterRegion>(true));
                maggots.AddRange(root.GetComponentsInChildren<MaggotRegion>(true));
                foreach (var hazard in root.GetComponentsInChildren<DamageHero>(true))
                {
                    if (hazard.hazardType != HazardType.LAVA && hazard.hazardType != HazardType.SPIKES)
                        continue;
                    var collider = hazard.GetComponent<Collider2D>();
                    if (collider != null)
                        damage.Add(new TerrainDamage { Source = hazard, Collider = collider });
                }
            }
        }

        internal bool InWater { get { return currentWater != null; } }
        internal bool IsMaggoted { get; private set; }
        internal Vector2 SafePivot { get { return safePivot; } }

        internal void Reset(Vector2 point)
        {
            safePivot = point;
            currentWater = null;
            IsMaggoted = false;
            inMaggotWater = false;
            nextWaterDrain = 0f;
            nextDryDrain = 0f;
            silkAtDryDrain = 0;
        }

        internal int Tick(bool grounded, BLoadout loadout)
        {
            foreach (var terrain in damage)
            {
                if (terrain.Source != null && terrain.Source.isActiveAndEnabled &&
                    terrain.Source.damageDealt > 0 && terrain.Source.CanCauseDamage && terrain.Collider.enabled &&
                    terrain.Collider.Distance(fighterCollider).isOverlapped)
                    return DuelDamageRules.StandardMasks;
            }

            currentWater = FindWater();
            if (currentWater != null)
                FloatAtSurface(currentWater.transform.position.y + NativeWaterOffset);
            else if (grounded && Mathf.Abs(body.linearVelocity.y) < 0.1f)
                safePivot = body.position;

            TickMaggots(loadout);
            return 0;
        }

        private SurfaceWaterRegion FindWater()
        {
            Vector2 point = body.position;
            float feet = fighterCollider.bounds.min.y;
            foreach (var water in waters)
            {
                if (water == null || !water.isActiveAndEnabled) continue;
                Bounds bounds = water.Bounds;
                if (point.x < bounds.min.x || point.x > bounds.max.x || point.y < bounds.min.y) continue;
                if (feet <= bounds.max.y &&
                    (water == currentWater || body.linearVelocity.y <= 0f || point.y <= bounds.max.y))
                    return water;
            }
            return null;
        }

        internal bool CanSwimBelow(Vector2 ledge)
        {
            foreach (var water in waters)
            {
                if (water == null || !water.isActiveAndEnabled) continue;
                var bounds = water.Bounds;
                if (ledge.x < bounds.min.x || ledge.x > bounds.max.x ||
                    bounds.max.y > ledge.y || ledge.y - bounds.max.y > 4.5f) continue;
                foreach (var maggot in maggots)
                    if (maggot != null && maggot.IsActive && MaggotWater.GetValue(maggot) as SurfaceWaterRegion == water)
                        return false;
                return true;
            }
            return false;
        }

        private void FloatAtSurface(float surface)
        {
            var velocity = body.linearVelocity;
            if (velocity.y >= 5f) return;
            float counterGravity = -Physics2D.gravity.y * body.gravityScale * Time.fixedDeltaTime;
            velocity.y = Mathf.Clamp((surface - body.position.y) * 8f + counterGravity, -2f, 4.8f);
            body.linearVelocity = velocity;
        }

        private void TickMaggots(BLoadout loadout)
        {
            bool wet = false;
            if (currentWater != null)
            {
                foreach (var maggot in maggots)
                {
                    if (maggot == null || !maggot.IsActive ||
                        MaggotWater.GetValue(maggot) as SurfaceWaterRegion != currentWater) continue;
                    wet = true;
                    break;
                }
            }

            float now = Time.time;
            if (wet)
            {
                IsMaggoted = true;
                nextDryDrain = 0f;
                if (!inMaggotWater && (nextWaterDrain == 0f || now > nextWaterDrain + 1f))
                    nextWaterDrain = now + WaterSilkInterval;
                if (now >= nextWaterDrain)
                {
                    loadout.TrySpendSilk(1);
                    nextWaterDrain = now + WaterSilkInterval;
                }
            }
            else if (!IsMaggoted || currentWater != null || loadout.Silk == 0)
            {
                nextDryDrain = 0f;
            }
            else
            {
                float duration = nativeHero.MAGGOTED_SILK_EAT_DURATION;
                if (nextDryDrain == 0f)
                    nextDryDrain = now + nativeHero.MAGGOTED_SILK_EAT_DELAY_FIRST + duration;
                else if (loadout.Silk != silkAtDryDrain)
                    nextDryDrain = Mathf.Max(nextDryDrain, now + duration);

                if (now >= nextDryDrain)
                {
                    loadout.TrySpendSilk(1);
                    nextDryDrain = now + nativeHero.MAGGOTED_SILK_EAT_DELAY + duration;
                }
                silkAtDryDrain = loadout.Silk;
            }
            inMaggotWater = wet;
        }

        internal static IEnumerator Audit(ArenaRuntime arena, Action<string> fail, Action<string> info)
        {
            var unit = arena.Dummy;
            string scene = unit.gameObject.scene.name;
            if (scene != "Bone_East_08" && scene != "Shadow_18") yield break;

            var previousMode = arena.Settings.Mode;
            try
            {
                arena.Settings.Mode = BControlMode.Standing;
                arena.ResetRound();
                var step = new WaitForFixedUpdate();
                float until = Time.realtimeSinceStartup + 2f;
                while (!unit.Grounded && Time.realtimeSinceStartup < until)
                    yield return step;
                if (!unit.Grounded)
                {
                    fail("B has no safe footing before arena hazard audit: " + scene);
                    yield break;
                }
                yield return step;

                var data = PlayerData.instance;
                int aHealth = data.health;
                int aSilk = data.silk;
                var fighterBody = unit.GetComponent<Rigidbody2D>();
                Vector2 stable = fighterBody.position;
                if (scene == "Bone_East_08")
                {
                    var originalLava = GameObject.Find("Lava Box");
                    var lava = originalLava == null ? null : originalLava.GetComponent<DamageHero>();
                    if (lava == null || lava.hazardType != HazardType.LAVA || lava.damageDealt != 2)
                    {
                        fail("Fourth Chorus is missing the original two-mask lava");
                        yield break;
                    }
                    int before = unit.Hp;
                    int hits = arena.HitsTaken;
                    float top = lava.GetComponent<Collider2D>().bounds.max.y;
                    Place(fighterBody, new Vector2(stable.x, top - 0.5f));
                    until = Time.realtimeSinceStartup + 2f;
                    while (Time.realtimeSinceStartup < until &&
                        (unit.Hp == before || !unit.Grounded))
                        yield return step;
                    if (unit.Hp != before - DuelDamageRules.StandardMasks || !unit.Grounded ||
                        Vector2.Distance(fighterBody.position, stable) > 0.8f ||
                        arena.HitsTaken != hits || data.health != aHealth || data.silk != aSilk)
                    {
                        fail(string.Format("Fourth Chorus native lava: B masks {0} -> {1}; grounded={2}; position={3}; safe={4}",
                            before, unit.Hp, unit.Grounded, fighterBody.position, stable));
                        yield break;
                    }
                    info(string.Format("B touched original lava, lost one mask and returned to safe stone at {0}; A resources unchanged", stable));
                    var hero = HeroController.SilentInstance;
                    var aBody = hero.Body;
                    int bHealth = unit.Hp, bSilk = unit.Silk;
                    float aStandingY = aBody.position.y;
                    Place(aBody, new Vector2(80.8f, top - 0.5f));
                    until = Time.realtimeSinceStartup + 7f;
                    while (Time.realtimeSinceStartup < until &&
                        (data.health == aHealth || hero.cState.hazardDeath || hero.cState.hazardRespawning ||
                         !hero.cState.onGround || !hero.acceptingInput))
                        yield return step;
                    Vector2 landed = aBody.position;
                    var stones = GameObject.Find("Lava Plats");
                    bool overStone = false;
                    if (stones != null)
                        foreach (var stone in stones.GetComponentsInChildren<Collider2D>())
                        {
                            if (!stone.enabled || stone.isTrigger) continue;
                            var bounds = stone.bounds;
                            if (landed.x >= bounds.min.x && landed.x <= bounds.max.x &&
                                Mathf.Abs(landed.y - aStandingY) < 1f) { overStone = true; break; }
                        }
                    if (data.health != aHealth - DuelDamageRules.StandardMasks || !overStone || !hero.cState.onGround ||
                        !hero.acceptingInput || unit.Hp != bHealth || unit.Silk != bSilk)
                    {
                        fail(string.Format("A lava return: masks {0}->{1}, pos={2}, stone={3}, grounded={4}, input={5}",
                            aHealth, data.health, landed, overStone, hero.cState.onGround, hero.acceptingInput));
                        yield break;
                    }
                    info(string.Format("A touched original lava, lost {0} masks and regained control on a stone at {1}; B resources unchanged",
                        aHealth - data.health, landed));
                }
                else
                {
                    var region = UnityEngine.Object.FindAnyObjectByType<MaggotRegion>();
                    var surface = region == null ? null : MaggotWater.GetValue(region) as SurfaceWaterRegion;
                    if (surface == null || !region.IsActive)
                    {
                        fail("Bilewater is missing the original active MaggotRegion surface");
                        yield break;
                    }
                    int silk = unit.Silk;
                    int health = unit.Hp;
                    Place(fighterBody, new Vector2(61.5f, surface.Bounds.max.y - 0.25f));
                    until = Time.realtimeSinceStartup + 2f;
                    while (unit.Silk == silk && Time.realtimeSinceStartup < until)
                        yield return step;
                    if (!unit.InWater || !unit.IsMaggoted || unit.Silk != silk - 1 || unit.Hp != health)
                    {
                        fail(string.Format("Bilewater native contact: water={0}, maggots={1}, B silk {2} -> {3}, health {4} -> {5}",
                            unit.InWater, unit.IsMaggoted, silk, unit.Silk, health, unit.Hp));
                        yield break;
                    }

                    Place(fighterBody, stable);
                    yield return step;
                    yield return step;
                    int bankSilk = unit.Silk;
                    var hero = HeroController.SilentInstance;
                    until = Time.realtimeSinceStartup + hero.MAGGOTED_SILK_EAT_DELAY_FIRST +
                        hero.MAGGOTED_SILK_EAT_DURATION + 1.2f;
                    while (unit.Silk == bankSilk && Time.realtimeSinceStartup < until)
                        yield return step;
                    if (unit.InWater || !unit.IsMaggoted || unit.Silk != bankSilk - 1 ||
                        unit.Hp != health || data.silk != aSilk || data.health != aHealth)
                    {
                        fail(string.Format("Bilewater bank after exposure: water={0}, maggots={1}, B silk {2} -> {3}",
                            unit.InWater, unit.IsMaggoted, bankSilk, unit.Silk));
                        yield break;
                    }
                    info(string.Format("Bilewater took one of B's silk in water and one on the bank: {0} -> {1}; A resources unchanged",
                        silk, unit.Silk));
                    arena.ResetRound();
                    aSilk = data.silk;
                    int bSilk = unit.Silk, bHealth = unit.Hp;
                    Place(hero.Body, new Vector2(61.5f, surface.Bounds.max.y - 0.25f));
                    until = Time.realtimeSinceStartup + 3f;
                    while (data.silk == aSilk && Time.realtimeSinceStartup < until)
                        yield return step;
                    if (!MaggotRegion.IsInsideAny || !hero.cState.isMaggoted || data.silk >= aSilk ||
                        data.health != aHealth || unit.Silk != bSilk || unit.Hp != bHealth)
                    {
                        fail(string.Format("A Bilewater contact: wet={0}, maggots={1}, silk={2}->{3}, B silk={4}->{5}",
                            MaggotRegion.IsInsideAny, hero.cState.isMaggoted, aSilk, data.silk, bSilk, unit.Silk));
                        yield break;
                    }
                    info(string.Format("A entered original Bilewater and lost silk {0}->{1}; B resources unchanged", aSilk, data.silk));
                }
            }
            finally
            {
                arena.Settings.Mode = previousMode;
                if (arena.Active && HeroController.SilentInstance != null &&
                    HeroController.SilentInstance.isActiveAndEnabled)
                    arena.ResetRound();
            }
        }

        private static void Place(Rigidbody2D target, Vector2 point)
        {
            target.linearVelocity = Vector2.zero;
            target.position = point;
            target.transform.position = new Vector3(point.x, point.y, target.transform.position.z);
            Physics2D.SyncTransforms();
        }
    }
}