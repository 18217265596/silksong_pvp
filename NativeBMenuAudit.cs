using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SilkDuel
{
    internal static class NativeBMenuAudit
    {
        internal static IEnumerator Run(ArenaRuntime arena, BSettings settings, BNativeInventory editor,
            Action<bool> chooseOwner, Func<bool> opening, Action<string> fail, ManualLogSource log,
            Func<string,IEnumerator> capture)
        {
            var data=PlayerData.instance;
            var gm=GameManager.SilentInstance;
            settings.Mode=BControlMode.Standing;
            settings.CrestId="Wanderer";
            settings.SetToolId(AttackToolBinding.Up,BSettings.StraightPin);
            settings.SkillId=BSettings.SilkSpear;
            settings.SpoolExtender=false;
            ToolItemManager.SetEquippedCrest(BSettings.DefaultCrest);
            ToolItemManager.SendEquippedChangedEvent(true);
            arena.ResetRound();
            yield return new WaitForSecondsRealtime(.65f);

            // Put both players below full to catch inventory-close refills.
            var pin=ToolItemManager.GetToolByName(BSettings.StraightPin);
            var aPin=pin.SavedData;
            aPin.AmountLeft=2;
            pin.SavedData=aPin;
            data.TakeSilk(3);
            var b=arena.Dummy;
            b.Loadout.TrySpendTool(pin);
            b.Loadout.TrySpendSilk(4);
            data.currentInvPane=2;
            int lastAPane=data.currentInvPane;
            var paneIndex=gm.inventoryFSM.FsmVariables.GetFsmInt("Current Pane Num");
            paneIndex.Value=lastAPane;
            string originalA=RecordA(data);
            int bSilk=b.Silk;
            int pinLeft=Array.Find(b.Tools,t=>t.Binding==AttackToolBinding.Up).Ammo;
            chooseOwner(true);
            float until=Time.realtimeSinceStartup+8f;
            while(opening()&&Time.realtimeSinceStartup<until)yield return null;
            var picker=UnityEngine.Object.FindAnyObjectByType<InventoryToolCrestList>();
            if(!editor.Active||!picker||!picker.IsSwitchingCrests||picker.CurrentCrest.CrestData.name!="Wanderer"){
                fail("F7 did not open B's Wanderer in original picker: "+(picker&&picker.CurrentCrest?picker.CurrentCrest.CrestData.name:"missing")+" active="+editor.Active+" state="+gm.inventoryFSM.ActiveStateName);
                yield break;
            }
            yield return new WaitForSecondsRealtime(.65f);
            if(capture!=null)yield return capture("F7-B-crest");
            var move=AccessTools.Method(typeof(InventoryToolCrestList),"SwitchSelectedCrest");
            var choices=(List<InventoryToolCrest>)AccessTools.Field(typeof(InventoryToolCrestList),"unlockedCrests").GetValue(picker);
            int wanted=choices.FindIndex(c=>c.CrestData.name=="Reaper");
            until=Time.realtimeSinceStartup+5f;
            while(wanted>=0 && picker.CurrentCrest.CrestData.name!="Reaper" && Time.realtimeSinceStartup<until){
                move.Invoke(picker,new object[]{Math.Sign(wanted-choices.IndexOf(picker.CurrentCrest))});
                yield return new WaitForSecondsRealtime(.25f);
            }
            if(wanted<0||picker.CurrentCrest.CrestData.name!="Reaper"){fail("F7 failed to browse to Reaper");yield break;}
            AccessTools.Method(typeof(InventoryToolCrestList),"ApplyCurrentCrest").Invoke(picker,null);
            yield return new WaitForSecondsRealtime(.75f);
            var panes=UnityEngine.Object.FindAnyObjectByType<InventoryPaneList>();
            string bTitle=PaneTitle(panes);
            gm.inventoryFSM.SendEvent("MOVE PANE R QUICK");
            yield return new WaitForSecondsRealtime(.85f);
            if(PaneTitle(panes)!=bTitle || !picker.gameObject.activeInHierarchy){fail("F7 could switch out of B's native Tools pane");yield break;}
            var manager=UnityEngine.Object.FindAnyObjectByType<InventoryItemToolManager>();
            var ring=ToolItemManager.GetToolByName(BSettings.ShakraRing);
            var sphere=ToolItemManager.GetToolByName(BSettings.ThreadSphere);
            var extender=GlobalSettings.Gameplay.SpoolExtenderTool;
            foreach(var tool in new[]{ring,sphere,extender}){
                var slot=picker.CurrentCrest.GetSlots().FirstOrDefault(s=>s.Type==tool.Type &&
                    (tool==sphere || s.SlotInfo.AttackBinding==AttackToolBinding.Up));
                if(tool==extender){
                    slot=picker.CurrentCrest.GetSlots().FirstOrDefault(s=>s.Type==ToolItemType.Blue && !s.EquippedItem);
                }
                var item=UnityEngine.Object.FindObjectsByType<InventoryItemTool>(FindObjectsSortMode.None).FirstOrDefault(i=>i.ItemData==tool);
                if(item)manager.SetSelected(item,null,false);
                if(!slot || !manager.TryPickupOrPlaceTool(tool)){fail("Native F7 tool choice not selectable: "+tool.name);yield break;}
                if(manager.IsHoldingTool)manager.PlaceTool(slot,true);
                yield return new WaitForSecondsRealtime(.4f);
                if(slot.EquippedItem!=tool){fail("Original F7 inventory did not equip "+tool.name);yield break;}
            }
            var selected=UnityEngine.Object.FindObjectsByType<InventoryItemTool>(FindObjectsSortMode.None).FirstOrDefault(i=>i.ItemData==ring);
            if(selected)manager.SetSelected(selected,null,false);
            yield return new WaitForSecondsRealtime(.35f);
            if(capture!=null)yield return capture("F7-B-tools");
            if(originalA!=RecordA(data)){fail("A changed while B was editing");yield break;}
            gm.inventoryFSM.SendEvent("CLOSE");
            until=Time.realtimeSinceStartup+5f;
            while((editor.Active||gm.inventoryFSM.ActiveStateName!="Closed") && Time.realtimeSinceStartup<until)yield return null;
            if(editor.Active||originalA!=RecordA(data)||settings.CrestId!="Reaper"||
                settings.GetToolId(AttackToolBinding.Up)!=BSettings.ShakraRing||settings.SkillId!=BSettings.ThreadSphere||!settings.SpoolExtender||settings.NativeFloatingBlue||(data.currentInvPane!=lastAPane || paneIndex.Value!=lastAPane)||b.MaxSilk<=b.Loadout.BasicSilk||b.Silk!=bSilk){
                fail("F7 close/commit: B="+settings.CrestId+" tool="+settings.GetToolId(AttackToolBinding.Up)+" skill="+settings.SkillId+" Bsilk="+b.Silk+" A intact="+(originalA==RecordA(data))+" state="+gm.inventoryFSM.ActiveStateName);yield break;
            }
            settings.SetToolId(AttackToolBinding.Up,BSettings.StraightPin); b.ApplySettings();
            if(Array.Find(b.Tools,t=>t.Binding==AttackToolBinding.Up).Ammo!=pinLeft){fail("F7 edit changed spent B ammunition");yield break;}
            settings.SetToolId(AttackToolBinding.Up,BSettings.ShakraRing);b.ApplySettings();
            chooseOwner(true);
            until=Time.realtimeSinceStartup+8f;
            while(opening()&&Time.realtimeSinceStartup<until)yield return null;
            picker=UnityEngine.Object.FindAnyObjectByType<InventoryToolCrestList>();
            if(!editor.Active ||!picker||!picker.IsSwitchingCrests||picker.CurrentCrest.CrestData.name!="Reaper"){
                fail("F7 did not reopen B's saved crest");yield break;
            }
            yield return new WaitForSecondsRealtime(.65f);
            move.Invoke(picker,new object[]{-1});yield return new WaitForSecondsRealtime(.35f);
            chooseOwner(false); // Changing owner cancels an unconfirmed wheel selection.
            until=Time.realtimeSinceStartup+10f;
            while(opening()&&Time.realtimeSinceStartup<until)yield return null;
            picker=UnityEngine.Object.FindAnyObjectByType<InventoryToolCrestList>();
            if(editor.Active||!data.isInventoryOpen||!picker||picker.CurrentCrest.CrestData.name!=data.CurrentCrestID||
                settings.CrestId!="Reaper"||originalA!=RecordA(data)){
                fail("F6 did not return to A's original gear after cancelling B's preview: "+gm.inventoryFSM.ActiveStateName+" A intact="+(originalA==RecordA(data)));yield break;
            }
            yield return new WaitForSecondsRealtime(.65f);
            if(capture!=null)yield return capture("F6-A-tools");
            string aTitle=PaneTitle(panes);
            gm.inventoryFSM.SendEvent("MOVE PANE R QUICK");
            yield return new WaitForSecondsRealtime(.85f);
            if(!panes.CanSwitchPanes || PaneTitle(panes)==aTitle){fail("Original A inventory did not regain pane navigation");yield break;}
            chooseOwner(true); // F7 also works from another native A inventory page.
            until=Time.realtimeSinceStartup+10f;
            while(opening()&&Time.realtimeSinceStartup<until)yield return null;
            picker=UnityEngine.Object.FindAnyObjectByType<InventoryToolCrestList>();
            if(!editor.Active||!picker||!picker.IsSwitchingCrests||picker.CurrentCrest.CrestData.name!="Reaper"){
                fail("F7 did not switch from A's other inventory page to B");yield break;
            }
            yield return new WaitForSecondsRealtime(.75f);
            choices=(List<InventoryToolCrest>)AccessTools.Field(typeof(InventoryToolCrestList),"unlockedCrests").GetValue(picker);
            wanted=choices.FindIndex(c=>c.CrestData.name=="Warrior");
            until=Time.realtimeSinceStartup+5f;
            while(wanted>=0 && picker.CurrentCrest.CrestData.name!="Warrior" && Time.realtimeSinceStartup<until){
                move.Invoke(picker,new object[]{Math.Sign(wanted-choices.IndexOf(picker.CurrentCrest))});
                yield return new WaitForSecondsRealtime(.25f);
            }
            if(picker.CurrentCrest.CrestData.name!="Warrior"){fail("F7 could not select Beast: at="+picker.CurrentCrest.CrestData.name+" unlocked="+string.Join(",",choices.Select(c=>c.CrestData.name).ToArray())+" switching="+picker.IsSwitchingCrests+" state="+gm.inventoryFSM.ActiveStateName);yield break;}
            AccessTools.Method(typeof(InventoryToolCrestList),"ApplyCurrentCrest").Invoke(picker,null);
            yield return new WaitForSecondsRealtime(.65f);
            var floating=UnityEngine.Object.FindAnyObjectByType<InventoryFloatingToolSlots>();
            var blue=floating.GetSlots().FirstOrDefault(s=>s.Type==ToolItemType.Blue);
            var extenderItem=UnityEngine.Object.FindObjectsByType<InventoryItemTool>(FindObjectsSortMode.None).FirstOrDefault(i=>i.ItemData==extender);
            if(!blue || !extenderItem){fail("Floating B slot unavailable on Beast");yield break;}
            manager.SetSelected(blue,null,false);
            bool slotSubmitted=blue.Submit();
            manager.SetSelected(extenderItem,null,false);
            bool itemSubmitted=extenderItem.Submit();
            yield return new WaitForSecondsRealtime(.45f);
            if(blue.EquippedItem!=extender){fail("Beast's native floating socket did not receive the extender: slot="+slotSubmitted+" item="+itemSubmitted+" locked="+blue.IsLocked+" equipped="+(blue.EquippedItem?blue.EquippedItem.name:"empty")+" state="+manager.EquipState);yield break;}
            gm.inventoryFSM.SendEvent("CLOSE");
            until=Time.realtimeSinceStartup+5f;
            while((editor.Active||gm.inventoryFSM.ActiveStateName!="Closed")&&Time.realtimeSinceStartup<until)yield return null;
            if(data.isInventoryOpen||editor.Active||!settings.NativeFloatingBlue||!settings.SpoolExtender||b.MaxSilk<=b.Loadout.BasicSilk||originalA!=RecordA(data)){
                fail("B floating slot was not applied independently after close");yield break;
            }
            log.LogInfo("F7 native B picker, confirmed crest, actual tool and spell placement, remembered B ammunition, B reopen and unconfirmed selection cancellation to F6 passed; A crest, inventory, ammo, silk and health unchanged");
        }

        private static string PaneTitle(InventoryPaneList panes){
            var label=AccessTools.Field(typeof(InventoryPaneList),"currentPaneText").GetValue(panes);
            return (string)AccessTools.Property(label.GetType(),"text").GetValue(label,null);
        }

        private static string RecordA(PlayerData data)
        {
            var baseline=new List<string>{data.CurrentCrestID,data.health.ToString(),data.silk.ToString(),
                data.PreviousCrestID,
                data.ExtraToolEquips.GetData("Defend1").EquippedTool,
                data.ExtraToolEquips.GetData("Explore1").EquippedTool};
            foreach(var crest in ToolItemManager.GetAllCrests()){
                if(!crest)continue;
                var saved=crest.SaveData;
                if(saved.Slots!=null)baseline.Add(crest.name+"="+string.Join(",",saved.Slots.Select(s=>s.EquippedTool??"").ToArray()));
            }
            foreach(var item in ToolItemManager.GetAllTools())if(item)
                baseline.Add(item.name+"="+data.GetToolData(item.name).AmountLeft);
            return string.Join("|",baseline.ToArray());
        }
    }
}
