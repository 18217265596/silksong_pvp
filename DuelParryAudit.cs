using System;
using System.Collections;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static class DuelParryAudit
    {
        internal static IEnumerator Run(ArenaRuntime arena, Action<string> info, Action<string> fail,
            Func<string,IEnumerator> capture)
        {
            var b = arena.Dummy;
            var hero = HeroController.SilentInstance;
            var data = PlayerData.instance;
            var originalMode = arena.Settings.Mode;
            string bCrest = arena.Settings.CrestId, aCrest = data.CurrentCrestID;
            var swing = AccessTools.Method(typeof(HeroController),"Attack",new[]{typeof(AttackDirection)});
            try
            {
                arena.Settings.Mode = BControlMode.Gamepad;
                arena.Settings.CrestId = BSettings.DefaultCrest;
                ToolItemManager.SetEquippedCrest(BSettings.DefaultCrest);
                ToolItemManager.SendEquippedChangedEvent(true);
                string[] otherCrests = { "Wanderer", "Reaper", "Warrior", "Witch", "Toolmaster", "Spell" };
                for (int trial = 0; trial < 5 + otherCrests.Length; trial++)
                {
                    bool matchedCrests = trial >= 5;
                    bool expectClash = trial < 2 || matchedCrests;
                    if (matchedCrests)
                    {
                        string crest=otherCrests[trial-5];
                        arena.Settings.CrestId=crest;
                        ToolItemManager.SetEquippedCrest(crest);
                        ToolItemManager.SendEquippedChangedEvent(true);
                    }
                    arena.ResetRound();
                    yield return new WaitForSecondsRealtime(trial == 0 ? 4f : .5f);
                    bool reverse = trial == 1;
                    float side = reverse ? 1f : -1f;
                    var origin = (Vector2)b.transform.position;
                    b.ResetUnit(origin,reverse || trial == 4);
                    b.ControlMode = BControlMode.Gamepad;
                    // Give both blades room to meet before either can reach a body. Also replay
                    // the close-range Beast case that caught a physics/animation timing mismatch.
                    float distance = matchedCrests ? b.Moves.GetNeedle(false).Reach * 1.39f : 8f;
                    if (matchedCrests && arena.Settings.CrestId == "Warrior") distance = 2f;
                    if (trial == 0 || trial == 4) distance = 3f;
                    if (trial == 1) distance = 1.4f;
                    Place(hero, origin.x + side * distance, !reverse && trial != 4);
                    yield return new WaitForFixedUpdate();
                    data.TakeSilk(3);
                    b.Loadout.TrySpendSilk(3);
                    int aHp = data.health, bHp = b.Hp, aSilk = data.silk, bSilk = b.Silk;
                    int contacts = arena.HitsTaken, needleHits = b.NeedleHits;
                    float aX = hero.Body.position.x, bX = b.transform.position.x;
                    if (reverse && !b.TryNeedle()){fail("Could not start B's reverse parry test");yield break;}
                    swing.Invoke(hero,new object[]{AttackDirection.normal});
                    if (trial == 3)
                    {
                        yield return new WaitForSecondsRealtime(.5f);
                        Place(hero,origin.x-1.25f,true);
                        yield return new WaitForFixedUpdate();
                    }
                    if (!reverse && !b.TryNeedle()){fail("Could not start B's parry test "+trial);yield break;}
                    float end = Time.realtimeSinceStartup + .7f;
                    while (b.ParryCount == 0 && Time.realtimeSinceStartup < end) yield return null;
                    if (trial < 2 && b.ParryCount > 0 && capture != null && trial == 0) yield return capture("needle-parry");
                    yield return new WaitForSecondsRealtime(.35f);
                    info("Parry trial "+trial+" "+arena.Settings.CrestId+" count="+b.ParryCount+" contact="+b.LastParryPoint+
                        " A="+aHp+"->"+data.health+" B="+bHp+"->"+b.Hp+" B needle hits="+(b.NeedleHits-needleHits)+
                        " movement A="+(hero.Body.position.x-aX)+" B="+(b.transform.position.x-bX)+" facing="+b.Facing);
                    if (expectClash)
                    {
                        if (b.ParryCount != 1 || data.health != aHp || b.Hp != bHp || b.NeedleHits != needleHits ||
                            arena.HitsTaken != contacts || data.silk != aSilk || b.Silk != bSilk ||
                            (!matchedCrests && (side*(hero.Body.position.x-aX) <= .02f || side*(b.transform.position.x-bX) >= -.02f)))
                        {fail("Overlapping needles did not produce one clean two-sided parry, trial "+trial);yield break;}
                        if (trial == 0)
                        {
                            Place(hero, b.transform.position.x - 1.25f, true);
                            yield return new WaitForFixedUpdate();
                            swing.Invoke(hero,new object[]{AttackDirection.normal});
                            float until = Time.realtimeSinceStartup + .8f;
                            while (b.Hp == bHp && Time.realtimeSinceStartup < until) yield return null;
                            if (b.Hp != bHp-1 || b.ParryCount != 1 || arena.HitsTaken != contacts+1)
                            {fail("A new uncontested needle was not accepted after a parry");yield break;}
                            // Finish the native victim feedback before setting up the next round.
                            until = Time.realtimeSinceStartup + 2f;
                            while (b.IsInvulnerable && Time.realtimeSinceStartup < until) yield return null;
                            if (b.IsInvulnerable){fail("B did not recover from the hit following a parry");yield break;}
                        }
                    }
                    else if (b.ParryCount != 0 || b.Hp != bHp || arena.HitsTaken != contacts ||
                        (trial != 3 ? data.health != aHp || b.NeedleHits != needleHits : data.health != aHp-1 || b.NeedleHits != needleHits+1))
                    {fail("Whiff or expired swing incorrectly clashed, trial "+trial);yield break;}
                }
            }
            finally
            {
                arena.Settings.Mode = originalMode;
                arena.Settings.CrestId = bCrest;
                ToolItemManager.SetEquippedCrest(aCrest);
                ToolItemManager.SendEquippedChangedEvent(true);
                if (arena.Active) arena.ResetRound();
            }
        }

        private static void Place(HeroController hero, float x, bool right)
        {
            var point = hero.transform.position;
            point.x = x;
            hero.Body.position = point;
            hero.transform.position = point;
            hero.ResetVelocity();
            if (right) hero.FaceRight(); else hero.FaceLeft();
            Physics2D.SyncTransforms();
        }
    }
}
