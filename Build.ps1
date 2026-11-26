param(
    [Parameter(Mandatory=$true)][string]$Game,
    [Parameter(Mandatory=$true)][string]$LoaderCore,
    [string]$Destination=(Join-Path $PSScriptRoot 'dist')
)
$ErrorActionPreference='Stop'
$managed=Join-Path $Game 'Hollow Knight Silksong_Data\Managed'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$core=Join-Path $Destination 'BepInEx\core'
$plugin=Join-Path $Destination 'BepInEx\plugins\SilkDuel'
foreach($dir in @($core,$plugin,(Join-Path $Destination 'BepInEx\config'))){[void][IO.Directory]::CreateDirectory($dir)}
foreach($file in (Get-ChildItem -Force -LiteralPath $LoaderCore -File -Filter '*.dll')){if(-not (Test-Path -LiteralPath (Join-Path $core $file.Name))){Copy-Item -LiteralPath $file.FullName -Destination $core}}
$config=Join-Path $Destination 'BepInEx\config\BepInEx.cfg'
if(-not (Test-Path -LiteralPath $config)){[IO.File]::WriteAllText($config,"[Logging.Console]`nEnabled = false`n[Logging.Disk]`nEnabled = true`nLogLevels = Fatal, Error, Warning, Message, Info`n")}
$refs=@('mscorlib.dll','System.dll','System.Core.dll','netstandard.dll','UnityEngine.dll','PlayMaker.dll','TeamCherry.TK2D.dll','TeamCherry.SharedUtils.dll','TeamCherry.Localization.dll','Unity.InputSystem.dll','Assembly-CSharp-firstpass.dll','Assembly-CSharp.dll','Unity.ResourceManager.dll','Unity.Addressables.dll','UnityEngine.UI.dll')
$refs+=@(Get-ChildItem -Force -LiteralPath $managed -Filter 'UnityEngine.*Module.dll' -Name)
$opts=@($refs|Select-Object -Unique|ForEach-Object {'/r:'+(Join-Path $managed $_)})
$opts+=('/r:'+(Join-Path $core 'BepInEx.dll'))
$opts+=('/r:'+(Join-Path $core '0Harmony.dll'))
$files=@(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs'|Where-Object {$_.Name -ne 'Launcher.cs'}|ForEach-Object {$_.FullName})
& $compiler '/nologo' '/noconfig' '/nostdlib+' '/codepage:65001' '/target:library' '/optimize+' ("/out:"+$plugin+"\SilkDuel.dll") @opts @files
if($LASTEXITCODE){throw 'Mod compilation failed'}
& $compiler '/nologo' '/codepage:65001' '/target:winexe' '/r:System.Windows.Forms.dll' ("/out:"+$Destination+"\丝刃对决.exe") (Join-Path $PSScriptRoot 'Launcher.cs')
if($LASTEXITCODE){throw 'Launcher compilation failed'}
