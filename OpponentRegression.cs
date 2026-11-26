using System;
using System.Collections;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace SilkDuel
{
    internal static class OpponentRegression
    {
        internal static IEnumerator Run(ArenaRuntime arena,BSettings cfg,DuelMenu menu,ManualLogSource log,
            Action<string> fail,Func<string,IEnumerator> capture)
        {
            var b=arena.Dummy;
            var hero=HeroController.SilentInstance;
            var data=PlayerData.instance;
            var originalMode=cfg.Mode;
            string originalCrest=cfg.CrestId,originalSkill=cfg.SkillId;
            string up=cfg.GetToolId(AttackToolBinding.Up),down=cfg.GetToolId(AttackToolBinding.Down),
                middle=cfg.GetToolId(AttackToolBinding.Neutral);
            bool extended=cfg.SpoolExtender;
            Gamepad pad=null;
            var nativeSettings=GameManager.SilentInstance.gameSettings;
            var originalMapping=nativeSettings.controllerMapping;
            var previousFocusBehavior=InputSystem.settings.backgroundBehavior;
            string problem=null;
            try{
                cfg.Mode=BControlMode.Standing;
                cfg.CrestId=BSettings.DefaultCrest;
                cfg.SkillId=BSettings.SilkSpear;
                cfg.SpoolExtender=false;
                cfg.SetToolId(AttackToolBinding.Up,BSettings.StraightPin);
                cfg.SetToolId(AttackToolBinding.Down,BSettings.ShakraRing);
                arena.ResetRound();
                yield return new WaitForSecondsRealtime(.5f);
                var original=b.transform.position;
                var hp=data.health;
                int oldActions=b.ToolUses+b.SkillUses+b.NeedleUses;
                yield return new WaitForSecondsRealtime(1.15f);
                if(Mathf.Abs(b.transform.position.x-original.x)>.12f || oldActions!=b.ToolUses+b.SkillUses+b.NeedleUses || data.health!=hp)
                {fail("Idle B moved or attacked");yield break;}

                cfg.Mode=BControlMode.SimpleAI;
                int toolUses=b.ToolUses,skillUses=b.SkillUses,needles=b.NeedleUses,hits=b.HitsOnHero;
                int aPin=data.GetToolData(BSettings.StraightPin).AmountLeft;
                float end=Time.realtimeSinceStartup+17f;
                bool moved=false,frame=false;
                while(Time.realtimeSinceStartup<end){
                    moved|=Mathf.Abs(b.transform.position.x-original.x)>.65f;
                    if(!frame && capture!=null && b.HitsOnHero>hits){
                        frame=true;yield return capture("B-ai-duel");
                    }
                    if(moved && b.ToolUses>toolUses && b.SkillUses>skillUses && b.NeedleUses>needles && b.HitsOnHero>hits)break;
                    // Give the opponent another mid-range approach after reaching melee range.
                    if(b.NeedleUses>needles && (b.ToolUses==toolUses||b.SkillUses==skillUses) &&
                        Mathf.Abs(b.transform.position.x-hero.transform.position.x)<2.4f)
                        PlaceHero(hero,b,5.5f);
                    yield return null;
                }
                if(!moved||b.ToolUses<=toolUses||b.SkillUses<=skillUses||b.NeedleUses<=needles||b.HitsOnHero<=hits ||
                    data.GetToolData(BSettings.StraightPin).AmountLeft!=aPin){
                    fail(string.Format("AI combat moved={0}, tool={1}, skill={2}, melee={3}, hit={4}, A HP={5}",
                        moved,b.ToolUses-toolUses,b.SkillUses-skillUses,b.NeedleUses-needles,b.HitsOnHero-hits,data.health));yield break;
                }
                log.LogInfo("B AI pursued A, used its own tool, spell and needle, and damaged A without spending A ammo");
                cfg.Mode=BControlMode.Gamepad;
                arena.ResetRound();
                yield return new WaitForSecondsRealtime(.6f);
                // The diagnostic pad is software-driven even when the launcher window is in the background.
                InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
                nativeSettings.controllerMapping=new ControllerMapping();
                pad=InputSystem.AddDevice<Gamepad>();
                InputSystem.EnableDevice(pad);
                yield return null;yield return null;
                float startA=hero.transform.position.x,startB=b.transform.position.x;
                InputSystem.QueueStateEvent(pad,new GamepadState{leftStick=Vector2.left});
                float physicsStart=Time.fixedTime;
                float sampleEnd=Time.realtimeSinceStartup+.8f;
                float minAxis=0f,peakSpeed=0f;
                bool currentPad=false,suspended=false;
                var body=b.GetComponent<Rigidbody2D>();
                while(Time.realtimeSinceStartup<sampleEnd){
                    minAxis=Mathf.Min(minAxis,pad.leftStick.ReadValue().x);
                    peakSpeed=Mathf.Max(peakSpeed,Mathf.Abs(body.linearVelocity.x));
                    currentPad|=Gamepad.current==pad;
                    suspended|=b.ControlsSuspended;
                    if(minAxis<-.5f && Time.fixedTime-physicsStart>=.32f && startB-body.position.x>.7f)break;
                    InputSystem.QueueStateEvent(pad,new GamepadState{leftStick=Vector2.left});
                    yield return null;
                }
                InputSystem.QueueStateEvent(pad,new GamepadState());
                yield return new WaitForSecondsRealtime(.2f);
                if(b.transform.position.x>=startB-.6f||Mathf.Abs(hero.transform.position.x-startA)>.2f ||
                    !ReferenceEquals(GameManager.SilentInstance.inputHandler.inputActions.Device,InControl.InputDevice.Null)){
                    fail("Gamepad movement isolation failed: A="+(hero.transform.position.x-startA)+" B="+(b.transform.position.x-startB)+" axis="+minAxis+" speed="+peakSpeed+" fixedElapsed="+(Time.fixedTime-physicsStart)+" current="+currentPad+" suspended="+suspended+" mode="+b.ControlMode+" pos="+body.position+" state="+b.State+" deviceEnabled="+pad.enabled+" appFocus="+Application.isFocused+" updateMode="+InputSystem.settings.updateMode);yield break;
                }
                float floor=b.transform.position.y;
                nativeSettings.controllerMapping.jump=InControl.InputControlType.Action4;
                nativeSettings.controllerMapping.dreamNail=InControl.InputControlType.Action1;
                InputSystem.QueueStateEvent(pad,new GamepadState().WithButton(GamepadButton.North));
                yield return new WaitForSecondsRealtime(.15f);
                InputSystem.QueueStateEvent(pad,new GamepadState());
                nativeSettings.controllerMapping.jump=InControl.InputControlType.Action1;
                nativeSettings.controllerMapping.dreamNail=InControl.InputControlType.Action4;
                if(b.transform.position.y<floor+.3f){fail("B did not follow the native remapped jump button");yield break;}
                yield return new WaitForSecondsRealtime(1.1f);
                log.LogInfo("Gamepad left stick and jump moved B while keyboard player A stayed in place");

                int dashCount=b.Dashes;
                float dashStart=b.transform.position.x;
                InputSystem.QueueStateEvent(pad,new GamepadState{rightTrigger=1f});
                yield return new WaitForSecondsRealtime(.18f);
                InputSystem.QueueStateEvent(pad,new GamepadState());
                if(b.Dashes!=dashCount+1||Mathf.Abs(b.transform.position.x-dashStart)<.55f){
                    fail("B shoulder dash did not move its own character");yield break;
                }
                arena.ResetRound();
                PlaceHero(hero,b,1.32f);
                hero.FaceRight();
                yield return new WaitForSecondsRealtime(.5f);
                var attack=HarmonyLib.AccessTools.Method(typeof(HeroController),"Attack",new[]{typeof(GlobalEnums.AttackDirection)});
                attack.Invoke(hero,new object[]{GlobalEnums.AttackDirection.normal});
                yield return new WaitForSecondsRealtime(.95f);
                if(b.Hp!=b.MaxHealth-1){fail("Native A needle did not wound B for the bind test");yield break;}
                int silkBeforeBind=b.Silk;
                int aSilkBeforeBind=data.silk;
                InputSystem.QueueStateEvent(pad,new GamepadState().WithButton(GamepadButton.East));
                yield return new WaitForSecondsRealtime(1.15f);
                InputSystem.QueueStateEvent(pad,new GamepadState());
                yield return null;
                if(b.Hp!=b.MaxHealth||b.Silk!=silkBeforeBind-9||data.silk!=aSilkBeforeBind){
                    fail("B bind did not restore its own mask with nine of its own silk");yield break;
                }
                log.LogInfo("B shoulder dash moved B and B bind healed a native A needle wound using its own silk");

                for(int i=0;i<5;i++){
                    bool spell=i>=3;
                    string id=i==0?BSettings.StraightPin:i==1?BSettings.ShakraRing:i==2?BSettings.Cogfly:i==3?BSettings.SilkSpear:BSettings.ThreadSphere;
                    cfg.SkillId=spell?id:BSettings.SilkSpear;
                    cfg.SetToolId(AttackToolBinding.Up,spell?BSettings.StraightPin:id);
                    arena.ResetRound();
                    PlaceHero(hero,b,i==4?1.1f:2.8f);
                    yield return new WaitForSecondsRealtime(1.1f);
                    int beforeHits=spell?b.SkillHits:b.ToolHits;
                    int resources=spell?b.Silk:Amount(b,AttackToolBinding.Up);
                    int aAmmo=data.GetToolData(spell?BSettings.StraightPin:id).AmountLeft;
                    int aSilk=data.silk;
                    var input=new GamepadState().WithButton(i==4?GamepadButton.North:GamepadButton.RightShoulder);
                    if(!spell)input.leftStick=Vector2.up;
                    InputSystem.QueueStateEvent(pad,input);
                    yield return new WaitForSecondsRealtime(.12f);
                    InputSystem.QueueStateEvent(pad,new GamepadState());
                    float limit=Time.realtimeSinceStartup+4f;
                    while((spell?b.SkillHits:b.ToolHits)==beforeHits && Time.realtimeSinceStartup<limit)yield return null;
                    int remaining=spell?b.Silk:Amount(b,AttackToolBinding.Up);
                    if((spell?b.SkillHits:b.ToolHits)==beforeHits||remaining!=resources-(spell?b.Loadout.SilkSkillCost:1)||
                        data.GetToolData(spell?BSettings.StraightPin:id).AmountLeft!=aAmmo||data.silk!=aSilk){
                        fail(string.Format("B {0} use failed: hit={1} B {2}->{3}, A silk={4}->{5}, B pos={6}, A pos={7}",
                            id,(spell?b.SkillHits:b.ToolHits)-beforeHits,resources,remaining,aSilk,data.silk,b.transform.position,hero.transform.position));yield break;
                    }
                    if(i==0){
                        cfg.SetToolId(AttackToolBinding.Up,"");
                        yield return null;yield return null;
                        cfg.SetToolId(AttackToolBinding.Up,id);
                        yield return null;yield return null;
                        if(Amount(b,AttackToolBinding.Up)!=remaining){fail("Unequipping and reequipping B tool reset its ammunition");yield break;}
                    }
                    log.LogInfo("Audited B attack "+id+" B resource "+resources+" -> "+remaining+", independent A resources intact");
                }
                cfg.SetToolId(AttackToolBinding.Up,BSettings.Cogfly);
                arena.ResetRound();
                yield return new WaitForSecondsRealtime(.5f);
                InputSystem.QueueStateEvent(pad,new GamepadState {leftStick=Vector2.up}.WithButton(GamepadButton.RightShoulder));
                float flyDeadline=Time.realtimeSinceStartup+1.5f;
                while(b.ProjectileCount==0 && Time.realtimeSinceStartup<flyDeadline)yield return null;
                InputSystem.QueueStateEvent(pad,new GamepadState());
                if(b.ProjectileCount!=1){fail("No active B cogfly for menu pause");yield break;}
                menu.Open();
                yield return null;yield return null;
                int menuHp=data.health, menuAmmo=Amount(b,AttackToolBinding.Up), menuHits=b.HitsOnHero;
                yield return new WaitForSecondsRealtime(1.2f);
                if(!b.ControlsSuspended || b.ProjectileCount!=1 || data.health!=menuHp ||
                    b.HitsOnHero!=menuHits || Amount(b,AttackToolBinding.Up)!=menuAmmo){
                    fail("B continued attacking while the settings menu was open");yield break;
                }
                menu.Close();
                // Switching to standing also removes tools already in flight.
                cfg.Mode=BControlMode.Standing;
                yield return new WaitForSecondsRealtime(.45f);
                int stoppedHits=b.HitsOnHero;
                yield return new WaitForSecondsRealtime(.9f);
                if(b.HitsOnHero!=stoppedHits||b.ProjectileCount!=0){fail("B's attack continued after returning to standing");yield break;}

                cfg.Mode=BControlMode.Gamepad;
                arena.ResetRound();
                string aCrest=data.CurrentCrestID;
                float wandererCooldown=0f;
                foreach(var option in cfg.AvailableCrests){
                    var crestId=option.Id;
                    cfg.CrestId=crestId;
                    arena.ResetRound();
                    PlaceHero(hero,b,1.25f);
                    yield return new WaitForSecondsRealtime(1f);
                    yield return WaitForVulnerable(hero);
                    PlaceHero(hero,b,1.25f);
                    var crest=ToolItemManager.GetCrestByName(crestId);
                    if(!crest){fail("Native crest is missing: "+crestId);yield break;}
                    var native=crest.HeroConfig;
                    if(!native){
                        var groups=(HeroController.ConfigGroup[])HarmonyLib.AccessTools.Field(typeof(HeroController),"configs").GetValue(hero);
                        native=groups[0].Config;
                    }
                    var needle=b.Moves.GetNeedle(false);
                    if(needle.Paths==null || needle.Clip==null || !Mathf.Approximately(needle.Duration,native.AttackDuration) ||
                        !Mathf.Approximately(needle.Cooldown,Mathf.Max(native.AttackDuration,native.AttackCooldownTime)) ||
                        crestId=="Reaper" && Mathf.Approximately(wandererCooldown,needle.Cooldown)){
                        fail("B native needle configuration mismatch for "+crestId);yield break;
                    }
                    if(crestId=="Wanderer")wandererCooldown=needle.Cooldown;
                    int startHits=b.NeedleHits;
                    var animator=b.GetComponentInChildren<tk2dSpriteAnimator>();
                    bool sawClip=false;
                    bool canBeHit=hero.CanTakeDamage();
                    float limit=Time.realtimeSinceStartup+1f;
                    InputSystem.QueueStateEvent(pad,new GamepadState().WithButton(GamepadButton.West));
                    while(Time.realtimeSinceStartup<limit && (!sawClip || startHits==b.NeedleHits)){
                        sawClip|=ReferenceEquals(animator.CurrentClip,needle.Clip);
                        yield return null;
                    }
                    InputSystem.QueueStateEvent(pad,new GamepadState());
                    if(sawClip && b.NeedleHits>startHits && capture!=null && (crestId=="Reaper"||crestId=="Wanderer"))
                        yield return capture("B-needle-"+crestId);
                    if(!sawClip||b.NeedleHits!=startHits+1||data.CurrentCrestID!=aCrest){
                        fail("B crest attack "+crestId+" native pose="+sawClip+" hits="+(b.NeedleHits-startHits)+" uses="+b.NeedleUses+" A vulnerable at start="+canBeHit+" reach="+needle.Reach+" radius="+needle.Radius+" offset="+needle.VerticalOffset+" facing="+b.Facing+" from "+b.transform.position+" against "+hero.transform.position);yield break;
                    }
                    log.LogInfo("B native needle "+crestId+" hit A, pose "+needle.Clip.name+" duration "+needle.Duration+" cooldown "+needle.Cooldown+" reach "+needle.Reach);
                }
                cfg.CrestId=BSettings.DefaultCrest;
                arena.ResetRound();
                PlaceHero(hero,b,1.35f);
                yield return new WaitForSecondsRealtime(1f);
                yield return WaitForVulnerable(hero);
                PlaceHero(hero,b,1.35f);
                int wins=arena.RoundsWonByB;
                int koNeedles=b.NeedleUses,koHits=b.NeedleHits;
                bool koVulnerable=hero.CanTakeDamage();
                data.health=1;EventRegister.SendEvent(EventRegisterEvents.HealthUpdate,null);
                InputSystem.QueueStateEvent(pad,new GamepadState().WithButton(GamepadButton.West));
                yield return new WaitForSecondsRealtime(.14f);
                InputSystem.QueueStateEvent(pad,new GamepadState());
                float until=Time.realtimeSinceStartup+5f;
                while((arena.RoundsWonByB==wins||arena.RoundEnding)&&Time.realtimeSinceStartup<until)yield return null;
                if(arena.RoundsWonByB!=wins+1||!arena.Active||data.health!=data.CurrentMaxHealth||hero.cState.dead||
                    b.Hp!=b.MaxHealth){problem="B victory failed to restart inside the duel: "+data.health+", wins "+arena.RoundsWonByB+", ready="+koVulnerable+", needle uses="+(b.NeedleUses-koNeedles)+", hits="+(b.NeedleHits-koHits);}
                else log.LogInfo("A knockout by B needle restarted the same arena with both health pools full");
            }
            finally{
                if(menu.IsOpen)menu.Close();
                nativeSettings.controllerMapping=originalMapping;
                if(pad!=null)InputSystem.RemoveDevice(pad);
                InputSystem.settings.backgroundBehavior=previousFocusBehavior;
                cfg.CrestId=originalCrest;cfg.SkillId=originalSkill;cfg.SpoolExtender=extended;
                cfg.SetToolId(AttackToolBinding.Up,up);cfg.SetToolId(AttackToolBinding.Down,down);
                cfg.SetToolId(AttackToolBinding.Neutral,middle);
                cfg.Mode=originalMode;
                if(arena.Active)arena.ResetRound();
            }
            if(problem!=null){fail(problem);yield break;}
            // Removing the test controller goes through InputHandler.ControllerDetached,
            // which opens the original pause menu. Resume normally before exercising F6.
            yield return new WaitForSecondsRealtime(.6f);
            var game=GameManager.SilentInstance;
            if(game.IsGamePaused()){
                float fadeDeadline=Time.realtimeSinceStartup+3f;
                while(UIManager.instance.IsFadingMenu && Time.realtimeSinceStartup<fadeDeadline)yield return null;
                yield return game.PauseGameToggleByMenu();
                if(game.IsGamePaused()){fail("Could not resume after disconnecting the test gamepad");yield break;}
                log.LogInfo("Resumed the original pause menu after the test gamepad disconnected");
            }
        }

        private static IEnumerator WaitForVulnerable(HeroController hero){
            float deadline=Time.realtimeSinceStartup+4f;
            while(!hero.CanTakeDamage() && Time.realtimeSinceStartup<deadline)yield return null;
        }

        private static void PlaceHero(HeroController hero,PracticeDummy b,float left){
            var pos=b.transform.position;
            pos.x-=left;
            pos.z=hero.transform.position.z;
            hero.ResetVelocity();
            hero.Body.position=pos;hero.transform.position=pos;
            Physics2D.SyncTransforms();
        }
        private static int Amount(PracticeDummy b,AttackToolBinding binding){
            return Array.Find(b.Tools,tool=>tool.Binding==binding).Ammo;
        }
    }
}
