using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;
class Launcher {
    private static string FindSteamGame()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
        {
            var steam = key == null ? null : key.GetValue("SteamPath") as string;
            return string.IsNullOrEmpty(steam) ? null : Path.Combine(steam,
                @"steamapps\common\Hollow Knight Silksong\Hollow Knight Silksong.exe");
        }
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            string dir=AppDomain.CurrentDomain.BaseDirectory;
            string configured=Path.Combine(dir,"游戏路径.txt");
            string selected = File.Exists(configured) ? File.ReadAllText(configured).Trim().Trim('"') : FindSteamGame();
            if(!File.Exists(selected)){
                using(var dialog=new OpenFileDialog()){dialog.Title="选择本机《丝之歌》主程序";dialog.Filter="Hollow Knight Silksong.exe|Hollow Knight Silksong.exe";if(dialog.ShowDialog()!=DialogResult.OK)return 1;selected=dialog.FileName;}
                File.WriteAllText(configured,selected);
            }
            string preloader=Path.Combine(dir,@"BepInEx\core\BepInEx.Preloader.dll");
            string gameDir=Path.GetDirectoryName(selected);
            if(!File.Exists(preloader)||!File.Exists(Path.Combine(gameDir,"winhttp.dll")))throw new FileNotFoundException("缺少 BepInEx 或游戏目录中的 Doorstop 加载器。");
            foreach(var other in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(selected))){
                using(other){if(!other.HasExited){MessageBox.Show("《丝之歌》已经在运行。请在该窗口保存并退出，再打开丝刃对决。","丝刃对决",MessageBoxButtons.OK,MessageBoxIcon.Information);return 1;}}
            }
            var start=new ProcessStartInfo(selected);
            start.WorkingDirectory=gameDir;start.UseShellExecute=false;
            start.Arguments="--doorstop-enabled true --doorstop-target-assembly \""+preloader+"\" --silk-duel";
            if(args.Length==2 && (args[0]=="--verify" || args[0]=="--preview" || args[0]=="--preview-moss" || args[0]=="--verify-visual" || args[0]=="--verify-opponent" || args[0]=="--verify-crest")){
                string diagnostics=Path.GetFullPath(args[1]);
                Directory.CreateDirectory(diagnostics);
                start.Arguments+=" --silk-duel-verify \""+diagnostics+"\" -logFile \""+Path.Combine(diagnostics,"player.log")+"\"";
                if(args[0]=="--preview" || args[0]=="--preview-moss"){
                    start.Arguments+=" --silk-duel-leave-open";
                    if(args[0]=="--preview-moss")start.Arguments+=" --silk-duel-audit-moss";
                }
                else if(args[0]=="--verify-visual" || args[0]=="--verify-opponent" || args[0]=="--verify-crest"){
                    start.Arguments+=" --silk-duel-verify-visual";
                    if(args[0]=="--verify-opponent")start.Arguments+=" --silk-duel-audit-opponent";
                    if(args[0]=="--verify-crest")start.Arguments+=" --silk-duel-audit-b-crest";
                }
                else {
                    start.Arguments+=" -batchmode -force-d3d11 -screen-fullscreen 0";
                    start.WindowStyle=ProcessWindowStyle.Hidden;
                }
            }
            using(var child=Process.Start(start)){return child==null?2:0;}
        } catch(Exception e){MessageBox.Show(e.Message,"丝刃对决",MessageBoxButtons.OK,MessageBoxIcon.Error);return 2;}
    }
}