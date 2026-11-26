# 丝刃对决 · Silksong PvP

Windows 本地双人对战 Mod，使用本机安装的《空洞骑士：丝之歌》。包含平地、漂移荷叶、污水低台和熔岩石台四座擂台。试玩存档与原作存档分开。

## 安装 0.4.2

1. 准备本机游戏和适用于该版本的 Windows x64 Mono BepInEx 5。按 BepInEx 的安装方式把 Doorstop 放到原游戏目录，确认原游戏目录下有 winhttp.dll。
2. 下载仓库中的 [SilkDuel-0.4.2.zip](downloads/SilkDuel-0.4.2.zip)，解压到单独的目录。
3. 将已安装的 BepInEx 的 core 文件夹复制进解压目录的 BepInEx 文件夹，使启动器旁有 BepInEx\core\BepInEx.Preloader.dll。保留压缩包自带的 BepInEx\plugins\SilkDuel\SilkDuel.dll。
4. 双击「丝刃对决.exe」。如果 Steam 默认库里找不到游戏，按提示选择 Hollow Knight Silksong.exe。等原游戏退出再开启动器。

下载包包含 Mod、启动器和试玩说明。游戏和 BepInEx 由玩家自行准备。

## 本地对战

在 F8 的「B 玩家设置」选择「手柄玩家」。A 用原版键盘绑定，B 用第一只已连接手柄。B 读取原版手柄改键。菜单里也可把 B 设为主动攻击或木桩。

- F5 重置本局。
- F6 打开 A 的原版工具页，在工具页再次按 F6 打开纹章轮盘。
- F7 打开 B 的原版纹章轮盘。确认纹章后可调 B 的装备。两人的配装分别保存。
- F8 打开选场、控制模式和改键。

B 支持七种纹章、直针、投掷环、齿轮蜂、丝之矛和灵丝风暴。A 控制原版大黄蜂。B 的按键使用原版手柄映射，角色动作和适配范围由 Mod 实现。

## 0.4.2 伤害

| 来源 | 面具伤害 |
|---|---:|
| 普通伤害、飞针冲刺、熔岩 | 1 |
| 每次丝技施放的第一次有效命中 | 2 |
| 同一次丝技施放的其余命中 | 0 |
| 猎手满专注的针击 | 2 |
| 漫游者的针击暴击 | 2 |
| 野兽缚丝进入狂怒后，每次针击有 50% 概率 | 2 |
| 女巫的普通针击 | 2 |

伤害加成不叠加。两把织针形成有效拼刀时，双方都保留面具。伟大的格洛的污水消耗灵丝。

## 从源码构建

使用 PowerShell，传入原游戏目录和现有的 BepInEx core 目录。运行环境为 Windows 和 .NET Framework。

~~~powershell
.\Build.ps1 -Game '路径\Hollow Knight Silksong' -LoaderCore '路径\BepInEx\core'
~~~

构建结果位于 dist。该目录的启动器需要原游戏目录内的 Doorstop。0.4.2 通过全量编译、离线伤害断言和输入及配装路径复核。最近的实机输入与纹章回归使用 0.4.0 和游戏内模拟手柄。
