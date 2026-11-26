using System;
using InControl;
using UnityEngine;
using UnityEngine.UI;

namespace SilkDuel
{
    internal sealed class DuelMenu
    {
        internal enum MainAction { Start, Loadout, Bindings, Opponent, Exit }

        private const int MainRows = (int)MainAction.Exit + 1;
        private const float RowStep = 35f;
        private const float ArenaRowStep = 52f;
        private readonly BSettings opponent;
        private bool editingOpponent;
        internal bool ShowingOpponent { get { return IsOpen && editingOpponent; } }
        private static readonly Color Frame = new Color(.69f, .60f, .46f, .80f);
        private static readonly Color Paper = new Color(.94f, .89f, .81f);
        private static readonly Color Muted = new Color(.75f, .70f, .63f);
        private readonly Action<DuelArena> beginPractice;
        private readonly Action openLoadout;
        private HeroController blockedHero;
        private readonly Func<bool> isLauncherTitle;
        private int arena;
        private int focus;
        private bool bindings;
        private int openedOnFrame;
        private GUIStyle titleStyle;
        private GUIStyle rowStyle;
        private GUIStyle selectedStyle;
        private GUIStyle detailStyle;
        private GUIStyle arenaNameStyle;
        private GUIStyle arenaTerrainStyle;
        private GUIStyle arenaDescriptionStyle;

        internal DuelMenu(Action<DuelArena> beginPractice, Action openLoadout,
            Func<bool> isLauncherTitle, BSettings opponent)
        {
            this.opponent = opponent;
            this.beginPractice = beginPractice;
            this.openLoadout = openLoadout;
            this.isLauncherTitle = isLauncherTitle;
        }

        internal bool IsOpen { get; private set; }
        internal bool ShowingBindings { get { return IsOpen && bindings; } }
        internal bool BlocksNativeInput { get { return IsOpen || Time.frameCount == closedOnFrame; } }
        private int closedOnFrame = -1;
        internal string Status { get; set; }

        internal void Toggle()
        {
            if (IsOpen)
                Close();
            else if (!DuelBindings.IsNativeEditorOpen)
                Open();
        }

        internal void Open()
        {
            if (IsOpen) return;
            IsOpen = true;
            editingOpponent = false;
            bindings = false;
            focus = arena;
            openedOnFrame = Time.frameCount;
            blockedHero = HeroController.SilentInstance;
            if (blockedHero) blockedHero.AddInputBlocker(this);
        }

        internal void Close()
        {
            if (IsOpen) closedOnFrame = Time.frameCount;
            if (blockedHero) blockedHero.RemoveInputBlocker(this);
            blockedHero = null;
            IsOpen = false;
        }

        internal void Update()
        {
            if (!IsOpen || Time.frameCount == openedOnFrame) return;
            InputDevice pad = InputManager.IsSetup ? InputManager.ActiveDevice : null;
            bool up = Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W) ||
                (pad != null && (pad.DPadUp.WasPressed || pad.LeftStickUp.WasPressed));
            bool down = Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S) ||
                (pad != null && (pad.DPadDown.WasPressed || pad.LeftStickDown.WasPressed));
            bool confirm = Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter) ||
                Input.GetKeyDown(KeyCode.Space) || (pad != null && pad.Action1.WasPressed);
            bool cancel = Input.GetKeyDown(KeyCode.Escape) || (pad != null && pad.Action2.WasPressed);

            int mapCount = DuelArena.Catalog.Count;
            int count = editingOpponent ? OpponentRows : bindings ? 3 : mapCount + MainRows;
            focus = Mathf.Clamp(focus, 0, count - 1);
            if (cancel)
            {
                if (bindings || editingOpponent) ReturnToArenas();
                else if (!isLauncherTitle()) Close();
            }
            else if (editingOpponent && (Input.GetKeyDown(KeyCode.LeftArrow) || (pad != null && pad.DPadLeft.WasPressed)))
                ChangeOpponent(focus, -1);
            else if (editingOpponent && (Input.GetKeyDown(KeyCode.RightArrow) || (pad != null && pad.DPadRight.WasPressed)))
                ChangeOpponent(focus, 1);
            else if (confirm)
                Activate(focus, false);
            else if (up || down)
            {
                focus = (focus + count + (up ? -1 : 1)) % count;
                if (!bindings && !editingOpponent && focus < mapCount) arena = focus;
            }
        }

        internal void ActivateArena(DuelArena map, bool pointer)
        {
            Activate(DuelArena.Catalog.IndexOf(map), pointer);
        }

        internal void ActivateMain(MainAction action)
        {
            Activate(DuelArena.Catalog.Count + (int)action, false);
        }

        internal void Activate(int index, bool pointer)
        {
            focus = index;
            if (editingOpponent)
            {
                if (index == OpponentRows - 1) ReturnToArenas();
                else ChangeOpponent(index, 1);
                return;
            }
            if (bindings)
            {
                if (index == 2)
                    ReturnToArenas();
                else
                {
                    string reason;
                    if (DuelBindings.TryOpen(index == 1, RestoreBindings, out reason))
                    {
                        Status = null;
                        Close();
                    }
                    else
                        Status = reason;
                }
                return;
            }

            int mapCount = DuelArena.Catalog.Count;
            if (index < mapCount)
            {
                arena = index;
                if (!pointer) StartPractice();
                return;
            }

            switch ((MainAction)(index - mapCount))
            {
                case MainAction.Start:
                    StartPractice();
                    break;
                case MainAction.Loadout:
                    Close();
                    openLoadout();
                    break;
                case MainAction.Bindings:
                    bindings = true;
                    focus = 0;
                    Status = null;
                    break;
                case MainAction.Opponent:
                    editingOpponent = true;
                    focus = 0;
                    Status = null;
                    break;
                case MainAction.Exit:
                    if (isLauncherTitle()) Application.Quit();
                    else Close();
                    break;
            }
        }

        private int OpponentRows { get { return 4 + opponent.ToolSlotCount + (opponent.AllowsSkill ? 1 : 0); } }
        private static string ModeName(BControlMode mode)
        {
            if (mode == BControlMode.SimpleAI) return "主动攻击";
            if (mode == BControlMode.Gamepad) return "手柄玩家";
            return "原地木桩";
        }
        private static BLoadoutOption Pick(BLoadoutOption[] options, string current, int step)
        {
            int index = Array.FindIndex(options, option => option.Id == current);
            if (index < 0) index = 0;
            return options[(index + step + options.Length) % options.Length];
        }
        private string OpponentLabel(int row)
        {
            if (row == 0) return "控制方式    " + ModeName(opponent.Mode);
            if (row == 1) return "纹章    " + Pick(opponent.AvailableCrests,opponent.CrestId,0).Label;
            int slot=row-2;
            if(slot < opponent.ToolSlotCount){
                var binding=opponent.GetToolBinding(slot);
                string direction=binding==AttackToolBinding.Up?"上":binding==AttackToolBinding.Down?"下":"中";
                return "工具（"+direction+"）    "+Pick(opponent.AvailableTools,opponent.GetToolId(binding),0).Label;
            }
            if(slot==opponent.ToolSlotCount && opponent.AllowsSkill)
                return "丝技    "+Pick(opponent.AvailableSkills,opponent.SkillId,0).Label;
            return  "丝轴延展器    "+(opponent.SpoolExtender?"装备":"卸下");
        }
        internal void ChangeOpponent(int row, int step)
        {
            if (!editingOpponent || step == 0 || row < 0 || row >= OpponentRows-1) return;
            if (row == 0)
            {
                var modes = new[]{ BControlMode.Standing, BControlMode.SimpleAI, BControlMode.Gamepad };
                opponent.Mode=modes[(Array.IndexOf(modes,opponent.Mode)+step+modes.Length)%modes.Length];
            }
            else if(row==1) opponent.CrestId=Pick(opponent.AvailableCrests,opponent.CrestId,step).Id;
            else if(row-2<opponent.ToolSlotCount){
                var binding=opponent.GetToolBinding(row-2);
                opponent.SetToolId(binding,Pick(opponent.AvailableTools,opponent.GetToolId(binding),step).Id);
            }
            else if(row-2==opponent.ToolSlotCount && opponent.AllowsSkill)
                opponent.SkillId=Pick(opponent.AvailableSkills,opponent.SkillId,step).Id;
            else opponent.SpoolExtender=!opponent.SpoolExtender;
            focus=Mathf.Clamp(row,0,OpponentRows-1);
        }

        private void StartPractice()
        {
            var maps = DuelArena.Catalog;
            if (maps.Count == 0)
            {
                Status = "没有可用的场地。";
                return;
            }
            arena = Mathf.Clamp(arena, 0, maps.Count - 1);
            Close();
            beginPractice(maps[arena]);
        }

        private void ReturnToArenas()
        {
            bindings = false;
            editingOpponent = false;
            focus = arena;
            Status = null;
        }

        private void RestoreBindings(string text)
        {
            if (!IsOpen) Open();
            bindings = true;
            focus = 0;
            Status = text;
        }

        internal void DrawLoading(string message)
        {
            if (detailStyle == null) CreateStyles();
            Paint(new Rect(0f, Screen.height - 84f, Screen.width, 84f), new Color(.015f, .015f, .022f, .9f));
            GUI.Label(new Rect(0f, Screen.height - 72f, Screen.width, 48f), message, detailStyle);
        }

        internal void Draw()
        {
            if (!IsOpen) return;
            if (titleStyle == null) CreateStyles();

            var maps = DuelArena.Catalog;
            int mapRows = editingOpponent || bindings ? 0 : maps.Count;
            int count = editingOpponent ? OpponentRows : bindings ? 3 : mapRows + MainRows;
            const float width = 490f;
            float height = 157f + mapRows * ArenaRowStep + (count - mapRows) * RowStep;
            float scale = Mathf.Min(1.6f, Mathf.Min(Screen.width / (width + 42f), Screen.height / (height + 40f)));
            Matrix4x4 matrix = GUI.matrix;
            try
            {
                Paint(new Rect(0f, 0f, Screen.width, Screen.height), new Color(.015f, .015f, .022f, .64f));
                GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - width * scale) * .5f,
                    (Screen.height - height * scale) * .5f, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));
                Paint(new Rect(0f, 0f, width, height), new Color(.045f, .044f, .06f, .98f));
                Paint(new Rect(24f, 66f, width - 48f, 1f), Frame);
                GUI.Label(new Rect(0f, 12f, width, 45f), editingOpponent ? "B 玩家设置" : bindings ? "改键" : "丝刃对决", titleStyle);
                GUI.Label(new Rect(16f, 71f, width - 32f, 24f),
                    editingOpponent ? (opponent.Mode==BControlMode.Gamepad ? "按键跟随原版改键　·　快用键配合方向选择工具" : "选择 B 的控制方式和出战装备") : bindings ? "在游戏的设置页修改并保存" : "A 玩家  ·  B " + ModeName(opponent.Mode), detailStyle);
                float y = 99f;
                for (int i = 0; i < count; i++)
                {
                    bool mapRow = i < mapRows;
                    float rowStep = mapRow ? ArenaRowStep : RowStep;
                    Rect rect = new Rect(30f, y, width - 60f, rowStep - 4f);
                    y += rowStep;
                    bool selected = i == focus;
                    if (selected)
                    {
                        Paint(rect, new Color(.38f, .30f, .20f, .47f));
                        Paint(new Rect(rect.x, rect.y, 3f, rect.height), Frame);
                    }
                    if (mapRow)
                    {
                        var map = maps[i];
                        if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
                            Activate(i, true);
                        GUI.Label(new Rect(rect.x + 6f, rect.y, 26f, 25f), i == arena ? "◆" : "", rowStyle);
                        GUI.Label(new Rect(rect.x + 36f, rect.y, rect.width - 140f, 25f), map.Name, arenaNameStyle);
                        GUI.Label(new Rect(rect.xMax - 134f, rect.y, 118f, 25f), map.Terrain, arenaTerrainStyle);
                        GUI.Label(new Rect(rect.x + 36f, rect.y + 24f, rect.width - 52f, 22f),
                            map.Description, arenaDescriptionStyle);
                        continue;
                    }
                    if (editingOpponent && i < count - 1)
                    {
                        GUI.Label(rect, OpponentLabel(i), selected ? selectedStyle : rowStyle);
                        if (GUI.Button(new Rect(rect.x, rect.y, 55f, rect.height), "◀", rowStyle)) {focus=i;ChangeOpponent(i,-1);break;}
                        if (GUI.Button(new Rect(rect.xMax-55f, rect.y,55f,rect.height), "▶", rowStyle)) {focus=i;ChangeOpponent(i,1);break;}
                        continue;
                    }
                    string label = editingOpponent ? "完成" : GetLabel(i, mapRows);
                    if (GUI.Button(rect, label, selected ? selectedStyle : rowStyle))
                    {
                        Activate(i, true);
                        break;
                    }
                }

                GUI.Label(new Rect(15f, height - 53f, width - 30f, 24f),
                    string.IsNullOrEmpty(Status) ? (editingOpponent ? "↑ / ↓ 选项    ← / → 更改    Esc 返回并保存" : "↑ / ↓ 选择    Enter / A 确认    Esc / B 返回") : Status, detailStyle);
            }
            finally
            {
                GUI.matrix = matrix;
            }
        }

        private string GetLabel(int index, int mapRows)
        {
            if (bindings)
            {
                if (index == 0) return "键盘和鼠标";
                if (index == 1) return "手柄";
                return "返回";
            }
            switch ((MainAction)(index - mapRows))
            {
                case MainAction.Start: return "开始对练";
                case MainAction.Loadout: return "纹章与工具";
                case MainAction.Bindings: return "改键";
                case MainAction.Opponent: return "B 玩家设置";
                default: return isLauncherTitle() ? "退出试玩" : "继续试玩";
            }
        }

        private void CreateStyles()
        {
            Font font = FindMenuFont();
            titleStyle = Label(font, 27, Paper);
            detailStyle = Label(font, 14, Muted);
            rowStyle = Label(font, 18, Paper);
            rowStyle.hover.textColor = Color.white;
            rowStyle.active.textColor = Color.white;
            selectedStyle = new GUIStyle(rowStyle);
            selectedStyle.normal.textColor = Color.white;
            arenaNameStyle = Label(font, 18, Paper);
            arenaNameStyle.alignment = TextAnchor.MiddleLeft;
            arenaTerrainStyle = Label(font, 15, Paper);
            arenaTerrainStyle.alignment = TextAnchor.MiddleRight;
            arenaDescriptionStyle = Label(font, 14, Muted);
            arenaDescriptionStyle.alignment = TextAnchor.MiddleLeft;
        }

        private static GUIStyle Label(Font font, int size, Color color)
        {
            var style = new GUIStyle(GUI.skin.label);
            if (font) style.font = font;
            style.fontSize = size;
            style.alignment = TextAnchor.MiddleCenter;
            style.normal.textColor = color;
            return style;
        }

        private static Font FindMenuFont()
        {
            UIManager ui = UIManager.instance;
            if (ui && ui.keyboardMenuScreen)
            {
                foreach (Text label in ui.keyboardMenuScreen.GetComponentsInChildren<Text>(true))
                    if (label.font && label.font.HasCharacter('站') && label.font.HasCharacter('刃'))
                        return label.font;
            }
            return Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei" }, 20);
        }

        private static void Paint(Rect rect, Color tint)
        {
            Color old = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
