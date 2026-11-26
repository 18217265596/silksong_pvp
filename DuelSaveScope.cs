using System;
using System.IO;
using System.Reflection;
using BepInEx;
using HarmonyLib;

namespace SilkDuel {
    internal static class DuelSaveScope {
        internal static bool Enabled;
        private static string root;
        internal static void Install(Harmony harmony) {
            root=Path.GetFullPath(Path.Combine(Paths.ConfigPath,"..","DuelData"));
            Directory.CreateDirectory(root);
            Install(harmony,typeof(Platform),"get_UserDataDirectory","UserDirectory");
            Install(harmony,typeof(DesktopPlatform),"WriteSaveSlot","WriteSlot");
            Install(harmony,typeof(DesktopPlatform),"ReadSaveSlot","ReadSlot");
            Install(harmony,typeof(DesktopPlatform),"IsSaveSlotInUse","SlotInUse");
            Install(harmony,typeof(DesktopPlatform),"EnsureSaveSlotSpace","SlotSpace");
            Install(harmony,typeof(DesktopPlatform),"ClearSaveSlot","ClearSlot");
            Install(harmony,typeof(Platform),"PrepareForNewGame","Skip");
            Install(harmony,typeof(Platform),"CreateSaveRestorePoint","Restore");
            Install(harmony,typeof(Platform),"WriteSaveBackup","Backup");
            foreach(var platform in new[]{typeof(DesktopPlatform),typeof(Platform)}){
                foreach(var name in new[]{"PushAchievementUnlock","UpdateAchievementProgress","AddSocialStat"}){
                    var method=platform.GetMethod(name,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);
                    if(method!=null&&!method.IsAbstract)harmony.Patch(method,prefix:new HarmonyMethod(typeof(DuelSaveScope),"Skip"));
                }
            }
        }
        private static void Install(Harmony harmony,Type type,string name,string prefix){
            var method=AccessTools.DeclaredMethod(type,name);
            if(method!=null&&!method.IsAbstract)harmony.Patch(method,prefix:new HarmonyMethod(typeof(DuelSaveScope),prefix));
        }
        private static string FileName(int slot){return Path.Combine(root,"practice-"+slot+".dat");}
        private static bool UserDirectory(ref string __result){if(!Enabled)return true;__result=root;return false;}
        private static bool WriteSlot(int __0,byte[] __1,Action<bool> __2){
            if(!Enabled)return true;
            bool saved=false;
            try{File.WriteAllBytes(FileName(__0),__1);saved=true;}catch(IOException){}
            if(__2!=null)__2(saved);return false;
        }
        private static bool ReadSlot(int __0,Action<byte[]> __1){
            if(!Enabled)return true;
            byte[] data=null;var name=FileName(__0);
            if(File.Exists(name))data=File.ReadAllBytes(name);
            if(__1!=null)__1(data);return false;
        }
        private static bool SlotInUse(int __0,Action<bool> __1){
            if(!Enabled)return true;if(__1!=null)__1(File.Exists(FileName(__0)));return false;
        }
        private static bool ClearSlot(int __0,Action<bool> __1){
            if(!Enabled)return true;var name=FileName(__0);if(File.Exists(name))File.Delete(name);
            if(__1!=null)__1(true);return false;
        }
        private static bool SlotSpace(Action<bool> __1){if(!Enabled)return true;if(__1!=null)__1(true);return false;}
        private static bool Restore(Action<bool> __4){if(!Enabled)return true;if(__4!=null)__4(true);return false;}
        private static bool Backup(Action<bool> __2){if(!Enabled)return true;if(__2!=null)__2(true);return false;}
        private static bool Skip(){return !Enabled;}
    }
}