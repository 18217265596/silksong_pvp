using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using BepInEx;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using GlobalEnums;
using InControl;

namespace SilkDuel {
    [BepInPlugin("local.hornet.duel","丝刃对决 · 本地对练","0.4.2")]
    public sealed class DuelPlugin:BaseUnityPlugin {
        private ArenaRuntime arena;
        private readonly DuelHud hud=new DuelHud();
        private readonly NativeArenaHud nativeHud=new NativeArenaHud();
        private DuelMenu menu;
        private BSettings settings;
        private HeroActions reservedActions;
        private InputDevice previousDevice;
        private bool dedicated;
        private bool titleShown;
        private bool busy;
        private string loadingMessage;
        private static DuelPlugin current;
        internal static bool ArenaActive { get { return current && current.arena!=null && current.arena.Active && DuelSaveScope.Enabled; } }
        private GameManager bootGame;
        private string firstArena;
        private Harmony harmony;
        private bool testing;
        private bool leavePreviewOpen;
        private bool auditMoss;
        private bool auditOpponent;
        private bool auditBCrest;
        private bool auditVisual;
        private float started;
        private bool playingSaw;
        private string diagnosticDir;
        private bool auditStarted;
        private bool openingCrests;
        private bool sawOpponentInventory;
        private readonly BNativeInventory opponentInventory=new BNativeInventory();
        private float nextIntroCheck;
        private bool introSkipped;
        private void Awake(){
            var args=Environment.GetCommandLineArgs();
            dedicated=Array.IndexOf(args,"--silk-duel")>=0;
            int verify=Array.IndexOf(args,"--silk-duel-verify");
            testing=verify>=0 && verify+1<args.Length;
            if(testing)diagnosticDir=args[verify+1];
            leavePreviewOpen=testing&&Array.IndexOf(args,"--silk-duel-leave-open")>=0;
            auditBCrest=testing&&Array.IndexOf(args,"--silk-duel-audit-b-crest")>=0;
            auditOpponent=testing&&Array.IndexOf(args,"--silk-duel-audit-opponent")>=0;
            auditMoss=testing&&Array.IndexOf(args,"--silk-duel-audit-moss")>=0;
            auditVisual=testing&&Array.IndexOf(args,"--silk-duel-verify-visual")>=0;
            started=Time.realtimeSinceStartup;
            DuelSaveScope.Enabled=dedicated||testing;
            harmony=new Harmony("local.hornet.duel");
            DuelSaveScope.Install(harmony);
            ArenaBossSuppression.Install(harmony);
            BCombatActions.Install(harmony);
            DuelSpellDamage.Install(harmony);
            BNativeInventory.Install(harmony);
            harmony.Patch(AccessTools.PropertyGetter(typeof(InventoryPane),"DisplayName"),
                postfix:new HarmonyMethod(typeof(DuelPlugin),"LabelEquipmentOwner"));
            DuelFraming.Install(harmony);
            current=this;
            harmony.Patch(AccessTools.Method(typeof(HollowKnightInputModule), "Process"),
                prefix:new HarmonyMethod(typeof(DuelPlugin),"AllowNativeMenuInput"));
            harmony.Patch(AccessTools.Method(typeof(GameManager),"GetRespawnInfo"),
                prefix:new HarmonyMethod(typeof(DuelPlugin),"ResolvePracticeRespawn"));
            var settingsFile=testing?new BepInEx.Configuration.ConfigFile(Path.Combine(diagnosticDir,"opponent-test.cfg"),false):Config;
            settings=new BSettings(settingsFile);
            if(testing)settings.Mode=BControlMode.Standing;
            arena=new ArenaRuntime(this,Logger,settings);
            menu=new DuelMenu(StartPractice,OpenCrests,IsLauncherTitle,settings);
            Logger.LogInfo("Native practice ready. F8 opens the arena menu.");
        }
        private static bool AllowNativeMenuInput(){
            return !current || current.menu == null || (!current.busy && !current.menu.BlocksNativeInput);
        }
        private static bool ResolvePracticeRespawn(GameManager __instance, ref string __0, ref string __1){
            if(!current || current.bootGame != __instance || current.firstArena == null) return true;
            __0=current.firstArena;
            __1=ArenaRuntime.PracticeEntry;
            current.firstArena=null;
            current.Logger.LogInfo("Selected first arena: "+__0);
            return false;
        }
        private static void LabelEquipmentOwner(ref string __result){
            if(current && current.opponentInventory.Active) __result="B · "+__result;
        }
        private bool IsLauncherTitle(){
            var gm=GameManager.SilentInstance;
            return dedicated && gm && gm.IsMenuScene();
        }
        private static bool TitleReady(GameManager gm){
            var ui=UIManager.instance;
            return gm && gm.IsMenuScene() && !gm.IsInSceneTransition && ui &&
                ui.menuState==MainMenuState.MAIN_MENU && !ui.IsFadingMenu && EventSystem.current;
        }
        private void Update(){
            if(menu==null)return;
            var gm=GameManager.SilentInstance;
            if(gm && gm.IsGameplayScene())playingSaw=true;
            if(gm && gm.IsMenuScene() && !gm.IsInSceneTransition){
                if(playingSaw&&!busy){
                    arena.Exit();NativeLoadout.Deactivate();DuelSaveScope.Enabled=dedicated||testing;
                    playingSaw=false;titleShown=false;
                }
                if((dedicated||testing)&&!titleShown&&!busy&&!DuelBindings.IsNativeEditorOpen&&TitleReady(gm)){
                    titleShown=true;
                    menu.Open();
                }
            }
            if(opponentInventory.Active){
                if(!gm || !PlayerData.HasInstance || !arena.Active || arena.Transitioning || gm.IsInSceneTransition || !gm.IsGameplayScene())
                    EndOpponentInventory(false);
                else if(PlayerData.instance.isInventoryOpen)
                    sawOpponentInventory=true;
                else if(sawOpponentInventory && gm.inventoryFSM && gm.inventoryFSM.ActiveStateName=="Closed")
                    EndOpponentInventory(true);
            }
            if(Input.GetKeyDown(KeyCode.F8)&&!busy&&!openingCrests&&!opponentInventory.Active){
                if(IsLauncherTitle()){if(TitleReady(gm)&&!DuelBindings.IsNativeEditorOpen)menu.Open();}
                else menu.Toggle();
            }
            if(arena.Active && !busy && !openingCrests){
                if(Input.GetKeyDown(KeyCode.F7)) ChooseEquipmentOwner(true);
                else if(Input.GetKeyDown(KeyCode.F6)) ChooseEquipmentOwner(false);
            }
            if(Input.GetKeyDown(KeyCode.F5)&&arena.Active&&!busy&&!openingCrests&&!opponentInventory.Active)arena.ResetRound();
            arena.Tick();
            nativeHud.Apply(!busy&&arena.Active&&!arena.Transitioning&&!menu.IsOpen,arena.Dummy);
            menu.Update();
            bool controlsEnabled=arena.Active && !busy && !openingCrests && !opponentInventory.Active && !arena.Transitioning && !arena.RoundEnding && !menu.BlocksNativeInput &&
                gm && gm.GameState==GameState.PLAYING && !gm.IsInSceneTransition && !gm.IsGamePaused() &&
                PlayerData.HasInstance && !PlayerData.instance.isInventoryOpen && !DuelBindings.IsNativeEditorOpen;
            if(arena.Dummy){
                arena.Dummy.ApplySettings();
                arena.Dummy.ControlMode=settings.Mode;
                arena.Dummy.ControlsSuspended=!controlsEnabled;
            }
            DuelFraming.SetArena(controlsEnabled?arena:null);
            ReserveGamepad(controlsEnabled && settings.Mode==BControlMode.Gamepad && gm.inputHandler ? gm.inputHandler.inputActions : null);
            if(testing){
                if(!auditStarted && Time.realtimeSinceStartup>nextIntroCheck){
                    nextIntroCheck=Time.realtimeSinceStartup+4;
                    string scene=SceneManager.GetActiveScene().name;
                    Logger.LogInfo("Native audit waiting: "+scene+", gm="+(gm!=null));
                    if(!introSkipped && scene.Equals("Pre_Menu_Intro",StringComparison.OrdinalIgnoreCase)){
                        var intro=UnityEngine.Object.FindAnyObjectByType<StartManager>();
                        var f=AccessTools.Field(typeof(StartManager),"loadop");
                        var op=intro&&f!=null?f.GetValue(intro) as AsyncOperation:null;
                        if(op!=null && op.progress>=.89f){op.allowSceneActivation=true;introSkipped=true;Logger.LogInfo("Audit continued past the studio logos");}
                    }
                }
                if(!auditStarted&&titleShown&&menu.IsOpen&&TitleReady(gm)){
                    auditStarted=true;StartCoroutine(auditBCrest?SmokeBCrest():auditMoss?SmokeMoss():auditOpponent?SmokeOpponent():Smoke());}
                else if(!auditStarted&&Time.realtimeSinceStartup-started>80)FinishTest(false,"Title did not initialize: "+SceneManager.GetActiveScene().name);
            }
        }
        private void ReserveGamepad(HeroActions actions){
            if(ReferenceEquals(actions,reservedActions))return;
            if(reservedActions!=null && ReferenceEquals(reservedActions.Device,InputDevice.Null))
                reservedActions.Device=previousDevice;
            reservedActions=actions;
            previousDevice=actions==null?null:actions.Device;
            if(actions!=null)actions.Device=InputDevice.Null;
        }

        private void StartPractice(DuelArena selected){
            if(!busy)StartCoroutine(EnterPractice(selected));
        }
        private IEnumerator EnterPractice(DuelArena selected){
            var gm=GameManager.SilentInstance;
            if(!gm){menu.Status="游戏正在载入，请稍候。";yield break;}
            if(!DuelSaveScope.Enabled&&!gm.IsMenuScene()){if(!menu.IsOpen)menu.Toggle();menu.Status="请先在原版菜单中保存并返回标题，再进入独立试玩存档。";yield break;}
            string target=ArenaRuntime.ResolveSceneName(selected.Scene);
            busy=true;
            loadingMessage="正在进入 "+selected.Name;
            menu.Close();
            DuelSaveScope.Enabled=true;
            try {
                if(gm.IsMenuScene()){
                    arena.PrimeScene(target,selected.SpawnA);
                    gm.profileID=1;
                    gm.playerData=PlayerData.CreateNewSingleton(false);
                    gm.playerData.profileID=1;
                    gm.playerData.respawnScene=target;
                    gm.playerData.respawnMarkerName=ArenaRuntime.PracticeEntry;
                    gm.playerData.respawnType=0;
                    bootGame=gm;
                    firstArena=target;
                    Logger.LogInfo("Starting isolated practice directly in "+target);
                    gm.ContinueGame();
                    float until=Time.realtimeSinceStartup+48;
                    while(Time.realtimeSinceStartup<until && (!HeroController.SilentInstance||
                        !ArenaRuntime.SceneMatches(SceneManager.GetActiveScene(),target)||
                        gm.IsInSceneTransition||!gm.HasFinishedEnteringScene))yield return null;
                    if(!HeroController.SilentInstance||!ArenaRuntime.SceneMatches(SceneManager.GetActiveScene(),target)||
                        gm.IsInSceneTransition||!gm.HasFinishedEnteringScene){
                        Fail("未能进入所选擂台（当前场景 "+SceneManager.GetActiveScene().name+"）");
                        yield break;
                    }
                }
                arena.Enter(target,"",selected.SpawnA,selected.SpawnB);
                float deadline=Time.realtimeSinceStartup+45;
                while(Time.realtimeSinceStartup<deadline&&arena.Transitioning)yield return null;
                if(!arena.Active||!ArenaRuntime.SceneMatches(SceneManager.GetActiveScene(),target)){
                    Fail("进场失败："+arena.Status);
                    yield break;
                }
                while(Time.realtimeSinceStartup<deadline&&!NativeLoadout.Activate())yield return null;
                arena.Dummy.SetupLoadout(PlayerData.instance);
                Logger.LogInfo("Practice arena active: "+SceneManager.GetActiveScene().name+", "+arena.Status);
            }
            finally {
                bootGame=null;
                firstArena=null;
                loadingMessage=null;
                busy=false;
            }
        }
        private void Fail(string why){Logger.LogWarning(why);menu.Open();menu.Status=why;}
        private void OpenCrests(){
            menu.Close();
            if(!arena.Active){if(!menu.IsOpen)menu.Toggle();menu.Status="先开始一局试玩，再选择纹章。";return;}
            ChooseEquipmentOwner(false);
        }
        private void ChooseEquipmentOwner(bool forB){
            if(openingCrests || !arena.Active || busy || arena.RoundEnding || DuelBindings.IsNativeEditorOpen)return;
            menu.Close();
            if(PlayerData.instance.isInventoryOpen && forB==opponentInventory.Active){
                NativeLoadout.OpenNativeCrestPicker();
                return;
            }
            if(forB || opponentInventory.Active || PlayerData.instance.isInventoryOpen)
                StartCoroutine(SwitchEquipmentOwner(forB));
            else
                StartCoroutine(OpenWhenReady());
        }
        private void EndOpponentInventory(bool commit){
            opponentInventory.End(commit);
            sawOpponentInventory=false;
        }
        private IEnumerator SwitchEquipmentOwner(bool forB){
            openingCrests=true;
            bool opened=false;
            var gm=GameManager.SilentInstance;
            try{
                var inventory=gm.inventoryFSM;
                if(PlayerData.instance.isInventoryOpen || opponentInventory.Active){
                    float closingUntil=Time.realtimeSinceStartup+4f;
                    var picker=UnityEngine.Object.FindAnyObjectByType<InventoryToolCrestList>();
                    if(picker && picker.IsSwitchingCrests){
                        var tools=picker.GetComponentInParent<InventoryItemToolManager>();
                        if(tools && tools.EndSwitchingCrest())picker.StopSwitchingCrests(false);
                    }
                    while(arena.Active && !gm.IsInSceneTransition && inventory.ActiveStateName!="Closed" &&
                        Time.realtimeSinceStartup<closingUntil){
                        if(inventory.ActiveStateName=="Opened")inventory.SendEvent("CLOSE");
                        yield return null;
                    }
                    if(inventory.ActiveStateName!="Closed")yield break;
                    if(opponentInventory.Active)EndOpponentInventory(true);
                }
                float deadline=Time.realtimeSinceStartup+5f;
                while(arena.Active && !gm.IsInSceneTransition && Time.realtimeSinceStartup<deadline){
                    if(NativeLoadout.Activate() && (PlayerData.instance.isInventoryOpen || gm.hero_ctrl.CanOpenInventory())){
                        if(forB && !opponentInventory.Active && !opponentInventory.Begin(settings,arena.Dummy))break;
                        if(!PlayerData.instance.isInventoryOpen)NativeLoadout.OpenCrests();
                        else if(inventory.ActiveStateName=="Opened" && (!forB || NativeLoadout.OpenNativeCrestPicker())){
                            sawOpponentInventory=forB;
                            opened=true;
                            yield break;
                        }
                    }
                    yield return null;
                }
            }finally{
                openingCrests=false;
                if(!opened && (!PlayerData.HasInstance || !PlayerData.instance.isInventoryOpen)){
                    if(opponentInventory.Active)EndOpponentInventory(false);
                    if(gm && arena.Active && !gm.IsInSceneTransition){
                        menu.Open();menu.Status="纹章界面尚未就绪，请在落地后重试。";
                    }
                }
            }
        }
        private IEnumerator OpenWhenReady(){
            openingCrests=true;float deadline=Time.realtimeSinceStartup+4;
            while(arena.Active&&Time.realtimeSinceStartup<deadline){
                if(NativeLoadout.Activate()&&NativeLoadout.OpenCrests()){
                    yield return null;
                    if(PlayerData.instance.isInventoryOpen){openingCrests=false;yield break;}
                }
                yield return null;
            }
            openingCrests=false;if(!menu.IsOpen)menu.Toggle();
            menu.Status="纹章页暂未就绪，请在角色可以移动时按 F6。";
            LogInventory();
        }
        private void LogInventory(){
            if(testing)File.AppendAllText(Path.Combine(diagnosticDir,"inventory.txt"),SceneManager.GetActiveScene().name+"; "+NativeLoadout.InventoryStatus+"; active="+arena.Active+"\n");
            var gm=GameManager.SilentInstance;if(!gm||!gm.hero_ctrl)return;
            var f=gm.inventoryFSM;
            if(testing)File.AppendAllText(Path.Combine(diagnosticDir,"inventory.txt"),"FSM="+(f?f.ActiveStateName:"none")+"; can="+gm.hero_ctrl.CanOpenInventory()+"; game="+gm.GameState+"\n");
            Logger.LogInfo("Inventory state="+(f?f.ActiveStateName:"none")+" canOpen="+gm.hero_ctrl.CanOpenInventory()+" grounded="+gm.hero_ctrl.cState.onGround+" game="+gm.GameState);
            if(f&&f.Fsm.ActiveState!=null)foreach(var a in f.Fsm.ActiveState.Actions)Logger.LogInfo("Current inventory action "+a.GetType().FullName);
        }
        private void OnGUI(){
            if(menu==null)return;
            if(loadingMessage!=null){
                menu.DrawLoading(loadingMessage);
                return;
            }
            menu.Draw();
            if(menu.IsOpen||openingCrests||opponentInventory.Active||!arena.Active||GameManager.SilentInstance==null||GameManager.SilentInstance.IsGamePaused()||(PlayerData.HasInstance&&PlayerData.instance.isInventoryOpen))return;
            hud.Draw(arena);
        }
        private IEnumerator SmokeBCrest(){
            yield return null;
            StartPractice(DuelArena.MossMother);
            yield return AuditArenaReady(DuelArena.MossMother,60f);
            if(!testing)yield break;
            yield return DuelParryAudit.Run(arena,message=>{Logger.LogInfo(message);File.AppendAllText(Path.Combine(diagnosticDir,"parry.txt"),message+Environment.NewLine);},
                message=>FinishTest(false,message),name=>CaptureAuditFrame(name,0f));
            if(!testing)yield break;
            yield return NativeBMenuAudit.Run(arena,settings,opponentInventory,ChooseEquipmentOwner,()=>openingCrests,
                message=>FinishTest(false,message),Logger,name=>CaptureAuditFrame(name,0f));
            if(!testing)yield break;
            yield return HitFeelAudit.Run(arena,message=>{Logger.LogInfo(message);File.AppendAllText(Path.Combine(diagnosticDir,"hit-feel.txt"),message+Environment.NewLine);},message=>FinishTest(false,message),true,name=>CaptureAuditFrame(name,0f));
            if(testing)FinishTest(true,"F7/F6, four actual combat routes, player invulnerability and impact feedback passed");
        }
        private IEnumerator SmokeOpponent(){
            yield return null;
            yield return AuditOpponentMenu();
            if(!testing)yield break;
            var selected=DuelArena.FourthChorus;
            StartPractice(selected);
            yield return AuditArenaReady(selected,65f);
            if(!testing)yield break;
            yield return AuditEncounters(selected);
            if(!testing)yield break;
            yield return DuelFraming.Audit(arena,message=>FinishTest(false,message),message=>Logger.LogInfo(message));
            if(!testing)yield break;
            yield return OpponentRegression.Run(arena,settings,menu,Logger,message=>FinishTest(false,message),
                name=>CaptureAuditFrame(name,0f));
            if(testing)FinishTest(true,"Local B controls, AI loadouts, shared camera and independent resources passed");
        }

        private IEnumerator SmokeMoss(){
            yield return null;
            var selected=DuelArena.MossMother;
            menu.ActivateArena(selected,false);
            yield return AuditArenaReady(selected,60f);
            if(!testing)yield break;
            var scene=SceneManager.GetActiveScene();
            yield return new WaitForSecondsRealtime(3.3f);
            yield return new WaitForEndOfFrame();
            var cameras=GameCameras.instance;
            var nativeCamera=cameras.mainCamera;
            var hero=HeroController.SilentInstance;
            var report=new System.Text.StringBuilder();
            report.AppendLine("Camera "+nativeCamera.transform.position+" projection="+nativeCamera.orthographic+
                " FOV="+nativeCamera.fieldOfView+" lock="+
                (cameras.cameraController.CurrentLockArea?cameras.cameraController.CurrentLockArea.name:"none"));
            report.AppendLine("A "+hero.transform.position+" viewport="+nativeCamera.WorldToViewportPoint(hero.transform.position));
            report.AppendLine("B "+arena.DummyTransform.position+" viewport="+nativeCamera.WorldToViewportPoint(arena.DummyTransform.position));
            report.AppendLine("Native HUD visible="+cameras.IsHudVisible+" globalHide="+HudGlobalHide.IsHidden);
            foreach(var root in scene.GetRootGameObjects()){
                if(root.name!="Black Thread States")continue;
                foreach(Transform child in root.transform)
                    if(child.name=="Normal World"||child.name=="Black Thread World")
                        report.AppendLine("World "+child.name+" active="+child.gameObject.activeInHierarchy);
            }
            var mask=hero.vignetteFSM?hero.vignetteFSM.FsmVariables.FindFsmInt("Darkness Level"):null;
            report.AppendLine("Darkness "+(mask!=null?mask.Value.ToString():"none"));
            report.AppendLine("Fade="+(cameras.cameraFadeFSM?cameras.cameraFadeFSM.ActiveStateName:"none")+
                " HUD reduced="+HudGlobalHide.IsReduced+" HUDcam="+cameras.hudCamera.enabled+" showHealthUI="+PlayerData.instance.showHealthUI);
            foreach(var fsm in cameras.hudCamera.GetComponentsInChildren<PlayMakerFSM>(true)){
                if(!System.Text.RegularExpressions.Regex.IsMatch(fsm.name+" "+fsm.FsmName,"Health|Heart|Mask|HUD|Spool",System.Text.RegularExpressions.RegexOptions.IgnoreCase))continue;
                report.AppendLine(fsm.name+"/"+fsm.FsmName+" "+fsm.ActiveStateName+" active="+fsm.gameObject.activeInHierarchy+" parent="+(fsm.transform.parent?fsm.transform.parent.name:"none"));
            }
            foreach(var root in scene.GetRootGameObjects()){
                foreach(var draw in root.GetComponentsInChildren<Renderer>(false)){
                    if(!draw.enabled || draw.bounds.min.x>55 || draw.bounds.max.x<55 ||
                        draw.bounds.min.y>21 || draw.bounds.max.y<21 || draw.bounds.center.z>1) continue;
                    var sprite=draw as SpriteRenderer;
                    report.AppendLine(draw.name+" "+draw.GetType().Name+" "+draw.bounds+" z="+draw.transform.position.z+
                        " sprite="+(sprite&&sprite.sprite?sprite.sprite.name:"none")+
                        " material="+(draw.sharedMaterial?draw.sharedMaterial.name:"none"));
                }
            }
            Directory.CreateDirectory(diagnosticDir);
            File.WriteAllText(Path.Combine(diagnosticDir,"moss-camera.txt"),report.ToString());
            var frame=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(diagnosticDir,"moss-arena.png"),frame.EncodeToPNG());
            Destroy(frame);
            leavePreviewOpen=false;
            FinishTest(nativeHud.Visible,"Moss Mother direct entry captured; original HUD visible="+nativeHud.Visible);
        }
        private IEnumerator Smoke(){
            yield return null;
            if(auditVisual)yield return CaptureAuditFrame("arena-menu-title",0f);
            yield return AuditOpponentMenu();
            if(!testing)yield break;
            yield return AuditBindings(false);
            if(!testing)yield break;

            var first=DuelArena.Glo;
            menu.Activate(2,false);
            menu.ActivateArena(first,true);
            menu.ActivateMain(DuelMenu.MainAction.Start);
            yield return AuditArenaReady(first,85f);
            if(!testing)yield break;
            Logger.LogInfo("Audited first entry from launcher into "+SceneManager.GetActiveScene().name);
            if(auditVisual)yield return CaptureAuditFrame("arena-"+first.Scene,2.9f);
            yield return AuditEncounters(first);
            if(!testing)yield break;

            menu.Open();
            yield return AuditBindings(false);
            if(!testing)yield break;
            if(GameManager.SilentInstance.IsGamePaused() || !ArenaRuntime.SceneMatches(SceneManager.GetActiveScene(),first.Scene)){
                FinishTest(false,"Bindings did not return to the running arena");yield break;
            }
            var flat=DuelArena.MossMother;
            menu.Activate(2,false);
            menu.ActivateArena(flat,false);
            yield return AuditArenaReady(flat,55f);
            if(!testing)yield break;
            if(auditVisual)yield return CaptureAuditFrame("arena-"+flat.Scene);
            yield return AuditEncounters(flat);
            if(!testing)yield break;
            Logger.LogInfo("Audit original Hero and standing target: "+HeroController.SilentInstance.transform.position+" / "+arena.DummyTransform.position);
            var hero=HeroController.SilentInstance;var b=arena.DummyTransform;var hb=hero.Body;var p=b.position;
            hb.position=new Vector2(p.x-1.35f,p.y);
            hero.transform.position=new Vector3(p.x-1.35f,p.y,hero.transform.position.z);hero.FaceRight();
            Physics2D.SyncTransforms();yield return new WaitForFixedUpdate();
            int before=arena.DummyHp;
            var attack=AccessTools.Method(typeof(HeroController),"Attack",new[]{typeof(GlobalEnums.AttackDirection)});
            attack.Invoke(hero,new object[]{GlobalEnums.AttackDirection.normal});
            float until=Time.realtimeSinceStartup+2;
            while(Time.realtimeSinceStartup<until&&arena.DummyHp==before)yield return null;
            if(arena.DummyHp!=before-1||arena.Dummy.State!=PracticeDummy.Reaction.Recoil||arena.Dummy.ClipName!="Stun"){
                FinishTest(false,"Original needle did not trigger a one-mask recoil: "+arena.DummyHp+", "+arena.Dummy.ClipName);
                yield break;
            }
            Logger.LogInfo("Audit original needle hit "+before+" -> "+arena.DummyHp+", original clip="+arena.Dummy.ClipName);
            yield return AuditDummyRecovery(hero);
            if(!testing)yield break;
            settings.CrestId="Hunter_v3";
            settings.SetToolId(AttackToolBinding.Up,BSettings.Cogfly);
            yield return CogflyRegression.Run(arena,hero,Logger,message=>FinishTest(false,message),
                auditVisual?new Func<string,IEnumerator>(name=>CaptureAuditFrame(name,.55f)):null);
            if(!testing)yield break;
            var wanted=ToolItemManager.GetCrestByName("Wanderer");
            if(!wanted||!wanted.SaveData.IsUnlocked){FinishTest(false,"Wanderer not available");yield break;}
            ToolItemManager.SetEquippedCrest(wanted.name);
            ToolItemManager.SendEquippedChangedEvent(true);
            yield return null;
            if(PlayerData.instance.CurrentCrestID!=wanted.name){FinishTest(false,"Crest selection did not apply");yield break;}
            foreach(var selected in DuelArena.Catalog){
                if(selected==flat || selected==DuelArena.FourthChorus)continue;
                yield return AuditArena(selected,selected!=first);
                if(!testing)yield break;
            }
            yield return AuditArena(DuelArena.FourthChorus,true);
            if(!testing)yield break;
            yield return AuditFourthChorusAndHud();
            if(!testing)yield break;
            yield return AuditSpoolExtender(PlayerData.instance);
            if(!testing)yield break;
            yield return DuelFraming.Audit(arena,message=>FinishTest(false,message),message=>Logger.LogInfo(message));
            if(!testing)yield break;
            yield return OpponentRegression.Run(arena,settings,menu,Logger,message=>FinishTest(false,message),
                auditVisual?new Func<string,IEnumerator>(name=>CaptureAuditFrame(name,0f)):null);
            if(!testing)yield break;
            if(leavePreviewOpen){
                FinishTest(true,"Launcher preview ready in Fourth Chorus with both HUDs rendered");
                yield break;
            }
            LogInventory();yield return OpenWhenReady();
            if(!PlayerData.instance.isInventoryOpen){LogInventory();FinishTest(false,"Original inventory did not open");yield break;}
            yield return AuditNativeCrestPicker();
            if(!testing)yield break;
            FinishTest(true,DuelArena.Catalog.Count+" arenas, original encounters suppressed, native arena hazards, independent ammunition and mirrored HUD, AI, remapped gamepad, native crest attacks, knockouts, and both menu return paths passed");
        }
        private IEnumerator AuditArenaReady(DuelArena selected,float timeout){
            float until=Time.realtimeSinceStartup+timeout;
            while(Time.realtimeSinceStartup<until &&
                (busy||!arena.Active||!ArenaRuntime.SceneMatches(SceneManager.GetActiveScene(),selected.Scene)))yield return null;
            if(busy||!arena.Active||!arena.DummyTransform||!HeroController.SilentInstance||
                !ArenaRuntime.SceneMatches(SceneManager.GetActiveScene(),selected.Scene)){
                FinishTest(false,"Arena unavailable "+selected.Scene+" (current "+SceneManager.GetActiveScene().name+"): "+arena.Status);
                yield break;
            }
            until=Time.realtimeSinceStartup+2f;
            while(!arena.DummyGrounded&&Time.realtimeSinceStartup<until)yield return new WaitForFixedUpdate();
            if(!arena.DummyGrounded){
                FinishTest(false,"Dummy has no ground on "+selected.Scene+" at "+arena.DummyTransform.position);
                yield break;
            }
            Logger.LogInfo("Audited arena "+selected.Scene+" with grounded opponent");
        }

        private IEnumerator AuditArena(DuelArena selected,bool verifyEncounter){
            StartPractice(selected);
            yield return AuditArenaReady(selected,55f);
            if(!testing)yield break;
            if(verifyEncounter){
                yield return AuditEncounters(selected);
                if(!testing)yield break;
            }
            if(selected==DuelArena.Glo||selected==DuelArena.FourthChorus){
                yield return BArenaHazards.Audit(arena,message=>FinishTest(false,message),message=>Logger.LogInfo(message));
                if(!testing)yield break;
            }
            if(selected==DuelArena.PaleCloverstag){
                yield return NativeArenaMechanic.Audit(arena,message=>FinishTest(false,message),message=>Logger.LogInfo(message),
                    auditVisual?new Func<string,IEnumerator>(name=>CaptureAuditFrame(name,0f)):null);
                if(!testing)yield break;
            }
            if(auditVisual&&selected!=DuelArena.Glo&&selected!=DuelArena.FourthChorus)
                yield return CaptureAuditFrame("arena-"+selected.Scene);
        }

        private IEnumerator AuditEncounters(DuelArena selected){
            yield return ArenaEncounterAudit.Run(arena,selected,message=>FinishTest(false,message),message=>Logger.LogInfo(message));
        }

        private IEnumerator AuditDummyRecovery(HeroController hero){
            var target=arena.Dummy;
            int hp=target.Hp;
            var repeatHit=new HitInstance {
                Source=hero.gameObject, DamageDealt=PlayerData.instance.nailDamage,
                Multiplier=1f, MagnitudeMultiplier=1f, IsHeroDamage=true
            };
            ((IHitResponder)target).Hit(repeatHit);
            if(target.Hp!=hp){FinishTest(false,"Dummy lost another mask during invulnerability");yield break;}

            float deadline=Time.realtimeSinceStartup+3f;
            bool landed=false;
            while(Time.realtimeSinceStartup<deadline&&target.State!=PracticeDummy.Reaction.Idle){
                landed|=target.State==PracticeDummy.Reaction.Landing;
                yield return null;
            }
            if(!landed||target.State!=PracticeDummy.Reaction.Idle||!target.Grounded){
                FinishTest(false,"Dummy failed to land and recover: "+target.State);
                yield break;
            }

            deadline=Time.realtimeSinceStartup+2f;
            while(target.IsInvulnerable && Time.realtimeSinceStartup<deadline)yield return null;
            if(target.IsInvulnerable){FinishTest(false,"B did not leave hit invulnerability");yield break;}
            repeatHit.DamageDealt=PlayerData.instance.nailDamage*target.MaxHealth;
            while(target.Hp>0){
                int before=target.Hp;
                ((IHitResponder)target).Hit(repeatHit);
                if(target.Hp!=before-1){FinishTest(false,"Ordinary hit did not remove exactly one mask");yield break;}
                if(target.Hp==0)break;
                deadline=Time.realtimeSinceStartup+2f;
                while(target.IsInvulnerable&&Time.realtimeSinceStartup<deadline)yield return null;
            }
            if(target.Hp!=0||target.State!=PracticeDummy.Reaction.Defeated){
                FinishTest(false,"Dummy did not enter the defeated state");
                yield break;
            }
            deadline=Time.realtimeSinceStartup+3f;
            while(Time.realtimeSinceStartup<deadline&&target.Hp==0)yield return null;
            if(target.Hp!=target.MaxHealth||target.State!=PracticeDummy.Reaction.Idle){
                FinishTest(false,"Round reset did not restore standing dummy state");
                yield break;
            }
            Logger.LogInfo("Audited recoil, invulnerability, landing, KO and round reset");
        }

        private IEnumerator AuditFourthChorusAndHud(){
            yield return new WaitForSecondsRealtime(2.2f);
            var platforms=GameObject.Find("Lava Plats");
            var lava=GameObject.Find("Lava Box");
            if(!platforms||!lava){
                FinishTest(false,"Fourth Chorus terrain: platforms="+(platforms!=null)+"; lava="+(lava!=null));
                yield break;
            }
            Logger.LogInfo("Audited Fourth Chorus lava and platforms");

            var data=PlayerData.instance;
            var crest=ToolItemManager.GetCrestByName(data.CurrentCrestID);
            var cogfly=ToolItemManager.GetToolByName(PracticeDummy.CogflyToolName);
            var skill=ToolItemManager.GetAllTools().FirstOrDefault(tool=>tool && tool.Type==ToolItemType.Skill);
            int toolSlot=Array.FindIndex(crest.Slots,slot=>slot.Type==ToolItemType.Red);
            int skillSlot=Array.FindIndex(crest.Slots,slot=>slot.Type==ToolItemType.Skill);
            if(!cogfly||!skill||toolSlot<0||skillSlot<0){FinishTest(false,"Cannot equip a real quick tool for HUD audit");yield break;}
            var equips=new List<string>(new string[crest.Slots.Length]);
            equips[toolSlot]=cogfly.name;
            equips[skillSlot]=skill.name;
            settings.CrestId=crest.name;
            settings.SkillId=skill.name;
            settings.SpoolExtender=false;
            for(int s=0;s<settings.ToolSlotCount;s++){
                var binding=settings.GetToolBinding(s);
                settings.SetToolId(binding,binding==crest.Slots[toolSlot].AttackBinding?cogfly.name:"");
            }
            ToolItemManager.SetEquippedTools(crest.name,equips);
            ToolItemManager.SendEquippedChangedEvent(true);
            ToolItemManager.ReportAllBoundAttackToolsUpdated();
            arena.ResetRound();
            yield return null;
            var a=DuelHud.ReadTools(data);
            var b=arena.Dummy.Tools;
            int ammoSlot=Array.FindIndex(a,readout=>readout.Ammo>0);
            int bSlot=Array.FindIndex(b,readout=>readout.Ammo>0);
            if(a.Length!=2||b.Length!=2||ammoSlot<0||bSlot<0||a[ammoSlot].Name!=b[bSlot].Name||a[ammoSlot].Binding!=b[bSlot].Binding||a[ammoSlot].Ammo!=b[bSlot].Ammo||
                arena.DummyHp!=data.CurrentMaxHealth||arena.Dummy.Silk!=data.CurrentSilkMax){
                FinishTest(false,"Mirrored HUD start: "+hud.GetAuditSummary(arena));yield break;
            }
            yield return new WaitForSecondsRealtime(0.8f);
            if(!nativeHud.Visible || !nativeHud.MirrorVisible){FinishTest(false,"One HUD is missing: "+nativeHud.GetMirrorAudit());yield break;}
            if(auditVisual)yield return CaptureAuditFrame("hud-full-both",0.8f);
            int originalSilk=data.silk;
            if(HeroController.SilentInstance.cState.isMaggoted || originalSilk!=data.CurrentSilkMax){
                FinishTest(false,"A carried a previous round status into the dry arena: silk="+originalSilk);yield break;
            }
            int originalAmmo=b[bSlot].Ammo;
            data.TakeSilk(3);
            var ammo=data.GetToolData(cogfly.name);
            ammo.AmountLeft--;
            data.SetToolData(cogfly.name,ammo);
            a=DuelHud.ReadTools(data);
            if(data.silk!=originalSilk-3||a.Length!=2||a[ammoSlot].Ammo!=originalAmmo-1||
                arena.Dummy.Silk!=originalSilk||arena.Dummy.Tools[bSlot].Ammo!=originalAmmo){
                FinishTest(false,"Independent HUD resources: "+hud.GetAuditSummary(arena));yield break;
            }
            ToolItemManager.ReportAllBoundAttackToolsUpdated();
            var attacker=HeroController.SilentInstance;
            var victim=arena.DummyTransform.position;
            var close=new Vector2(victim.x-1.35f,victim.y);
            attacker.Body.position=close;
            attacker.transform.position=new Vector3(close.x,close.y,attacker.transform.position.z);
            attacker.FaceRight();
            Physics2D.SyncTransforms();
            yield return new WaitForFixedUpdate();
            int hpBefore=arena.DummyHp;
            var slash=AccessTools.Method(typeof(HeroController),"Attack",new[]{typeof(AttackDirection)});
            slash.Invoke(attacker,new object[]{AttackDirection.normal});
            float timeout=Time.realtimeSinceStartup+2f;
            while(arena.DummyHp==hpBefore && Time.realtimeSinceStartup<timeout)yield return null;
            if(arena.DummyHp!=hpBefore-1 || data.health!=data.CurrentMaxHealth){
                FinishTest(false,"Expected damage exclusively to B before HUD capture");yield break;
            }
            // The needle grants A native silk. Spend some so the spools visibly differ.
            data.TakeSilk(Mathf.Max(0,data.silk-11));
            yield return new WaitForSecondsRealtime(1.3f);
            if(!nativeHud.Visible || !nativeHud.MirrorVisible){
                FinishTest(false,"One HUD vanished after resources diverged: "+nativeHud.GetMirrorAudit());yield break;
            }
            Logger.LogInfo("Audited both HUD readouts: "+hud.GetAuditSummary(arena)+" | "+nativeHud.GetMirrorAudit());
            if(leavePreviewOpen||auditVisual){
                int beforePaint=nativeHud.MirrorPaintCount;
                yield return new WaitForSecondsRealtime(0.65f);
                if(nativeHud.MirrorPaintCount==beforePaint){FinishTest(false,"The B-side HUD did not render");yield break;}
                yield return new WaitForEndOfFrame();
                var frame=ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(diagnosticDir,"arena-hud.png"),frame.EncodeToPNG());
                Destroy(frame);
            }
        }

        private IEnumerator AuditSpoolExtender(PlayerData data){
            var original=ToolItemManager.GetCrestByName(data.CurrentCrestID);
            var extender=GlobalSettings.Gameplay.SpoolExtenderTool;
            var crest=original;
            if(!extender){FinishTest(false,"Missing native spool extender");yield break;}
            if(!crest.Slots.Any(slot=>slot.Type==extender.Type))
                crest=ToolItemManager.GetAllCrests().FirstOrDefault(item=>item&&item.Slots.Any(slot=>slot.Type==extender.Type));
            if(!crest){FinishTest(false,"No unlocked crest with an extender slot");yield break;}
            var saved=data.ToolEquips.GetData(crest.name).Slots.ConvertAll(item=>item.EquippedTool);
            int slotIndex=Array.FindIndex(crest.Slots,slot=>slot.Type==extender.Type);
            var equipped=new List<string>(saved);
            equipped[slotIndex]=extender.name;
            try{
                settings.CrestId=crest.name;
                settings.SpoolExtender=true;
                ToolItemManager.SetEquippedCrest(crest.name);
                ToolItemManager.SetEquippedTools(crest.name,equipped);
                ToolItemManager.SendEquippedChangedEvent(true);
                arena.ResetRound();
                yield return new WaitForSecondsRealtime(1.0f);
                int full=data.CurrentSilkMax;
                if(full!=data.CurrentSilkMaxBasic+GlobalSettings.Gameplay.SpoolExtenderSilk||
                    arena.Dummy.Silk!=full||!nativeHud.MirrorShowsSpoolExtender){
                    FinishTest(false,"Missing equipped spool extender: "+nativeHud.GetMirrorAudit());yield break;
                }
                if(auditVisual)yield return CaptureAuditFrame("hud-extender-both");
                equipped[slotIndex]=null;
                ToolItemManager.SetEquippedTools(crest.name,equipped);
                ToolItemManager.SendEquippedChangedEvent(true);
                yield return new WaitForSecondsRealtime(1f);
                if(data.CurrentSilkMax!=data.CurrentSilkMaxBasic||arena.Dummy.MaxSilk!=full||
                    arena.Dummy.Silk!=full||!nativeHud.MirrorShowsSpoolExtender){
                    FinishTest(false,"B lost its independent extender: "+nativeHud.GetMirrorAudit());yield break;
                }
                Logger.LogInfo("Audited independent native spool extenders: A="+data.CurrentSilkMax+" B="+full);
                if(auditVisual)yield return CaptureAuditFrame("hud-extender-b-only");
            } finally {
                settings.SpoolExtender=false;
                settings.CrestId=original.name;
                ToolItemManager.SetEquippedTools(crest.name,saved);
                ToolItemManager.SetEquippedCrest(original.name);
                ToolItemManager.SendEquippedChangedEvent(true);
                if(arena.Active)arena.ResetRound();
            }
        }

        private IEnumerator AuditOpponentMenu(){
            menu.ActivateMain(DuelMenu.MainAction.Opponent);
            menu.ChangeOpponent(0,1);
            if(!menu.ShowingOpponent || settings.Mode!=BControlMode.SimpleAI){
                FinishTest(false,"Opponent settings did not switch to attacking AI from the title");yield break;
            }
            string firstTool=settings.GetToolId(AttackToolBinding.Up),firstSpell=settings.SkillId;
            menu.ChangeOpponent(2,1);
            menu.ChangeOpponent(2+settings.ToolSlotCount,1);
            if(settings.GetToolId(AttackToolBinding.Up)==firstTool || settings.SkillId==firstSpell){
                FinishTest(false,"Tool or spell selection did not change through the settings page");yield break;
            }
            if(auditVisual)yield return CaptureAuditFrame("opponent-settings-title");
            var saved=new BSettings(new BepInEx.Configuration.ConfigFile(Path.Combine(diagnosticDir,"opponent-test.cfg"),false));
            if(saved.Mode!=settings.Mode || saved.SkillId!=settings.SkillId || saved.CrestId!=settings.CrestId||saved.GetToolId(AttackToolBinding.Up)!=settings.GetToolId(AttackToolBinding.Up)){
                FinishTest(false,"Opponent configuration did not persist");yield break;
            }
            menu.ChangeOpponent(2,-1);
            menu.ChangeOpponent(2+settings.ToolSlotCount,-1);
            menu.ChangeOpponent(0,-1);
            menu.Activate(3+settings.ToolSlotCount+(settings.AllowsSkill?1:0),true);
        }

        private IEnumerator AuditBindings(bool controller){
            menu.ActivateMain(DuelMenu.MainAction.Bindings);
            menu.Activate(controller?1:0,false);
            var ui=UIManager.instance;
            var expected=controller?MainMenuState.REMAP_GAMEPAD_MENU:MainMenuState.KEYBOARD_MENU;
            float deadline=Time.realtimeSinceStartup+10;
            while(Time.realtimeSinceStartup<deadline&&(ui.menuState!=expected||ui.IsFadingMenu))yield return null;
            if(ui.menuState!=expected||ui.IsFadingMenu){
                FinishTest(false,"Native rebinding did not open: "+ui.menuState+" "+menu.Status);
                yield break;
            }
            if(auditVisual)yield return CaptureAuditFrame(arena.Active?"bindings-in-arena":"bindings-from-title");
            var screen=controller?ui.remapGamepadMenuScreen:ui.keyboardMenuScreen;
            if(!DuelBindings.SendEditorCancel(screen,onlyIfUnfocused:false)){
                FinishTest(false,"Could not send Escape through the native editor");
                yield break;
            }
            deadline=Time.realtimeSinceStartup+10;
            while(Time.realtimeSinceStartup<deadline&&!menu.ShowingBindings)yield return null;
            if(!menu.ShowingBindings||DuelBindings.IsNativeEditorOpen){
                FinishTest(false,"Escape returned to "+ui.menuState+" without reopening Mod bindings");
                yield break;
            }
            Logger.LogInfo("Audited Escape from native bindings to Mod on "+SceneManager.GetActiveScene().name);
        }
        private IEnumerator AuditNativeCrestPicker(){
            yield return new WaitForSecondsRealtime(0.45f);
            var picker=NativeLoadout.OpenNativeCrestPicker();
            if(!picker||!picker.IsSwitchingCrests){FinishTest(false,"Original crest picker could not open");yield break;}
            if(auditVisual)yield return CaptureAuditFrame("native-crest-picker");
            else yield return new WaitForSecondsRealtime(0.8f);
            var original=PlayerData.instance.CurrentCrestID;
            var move=AccessTools.Method(typeof(InventoryToolCrestList),"SwitchSelectedCrest");
            move.Invoke(picker,new object[]{1});
            if(picker.CurrentCrest.CrestData.name==original)move.Invoke(picker,new object[]{-1});
            picker.StopSwitchingCrests(true);
            yield return null;
            if(PlayerData.instance.CurrentCrestID==original){
                FinishTest(false,"Native picker confirmed without applying a different crest");yield break;
            }
            Logger.LogInfo("Audited exact native crest picker: "+original+" -> "+PlayerData.instance.CurrentCrestID);
        }
        private IEnumerator CaptureAuditFrame(string name,float delay=0.7f){
            yield return new WaitForSecondsRealtime(delay);
            yield return new WaitForEndOfFrame();
            var shot=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(diagnosticDir,name+".png"),shot.EncodeToPNG());
            Destroy(shot);
        }
        private void FinishTest(bool ok,string message){
            testing=false;Directory.CreateDirectory(diagnosticDir);File.WriteAllText(Path.Combine(diagnosticDir,"result.txt"),(ok?"PASS ":"FAIL ")+message);Logger.LogInfo(message);if(!ok||!leavePreviewOpen)Application.Quit(ok?0:1);
        }
        private void OnDestroy(){if(opponentInventory.Active)EndOpponentInventory(false);DuelFraming.Clear();ReserveGamepad(null);nativeHud.Restore();if(current==this)current=null;if(menu!=null)menu.Close();if(arena!=null)arena.Dispose();NativeLoadout.Deactivate();}
    }
}