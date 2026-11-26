using System;
using System.Collections;
using GlobalEnums;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SilkDuel
{
    internal static class DuelBindings
    {
        private static bool inProgress;
        private static readonly System.Reflection.FieldInfo DefaultHighlight = AccessTools.Field(typeof(MenuScreen),"defaultHighlight");

        internal static bool IsNativeEditorOpen
        {
            get
            {
                UIManager ui = UIManager.instance;
                return inProgress || (ui && (ui.menuState == MainMenuState.KEYBOARD_MENU ||
                    ui.menuState == MainMenuState.REMAP_GAMEPAD_MENU));
            }
        }

        internal static bool TryOpen(bool gamepad, Action<string> onReturn, out string error)
        {
            GameManager game = GameManager.SilentInstance;
            UIManager ui = UIManager.instance;
            if (inProgress || !game || !ui || game.IsInSceneTransition || ui.IsFadingMenu ||
                !(gamepad ? ui.remapGamepadMenuScreen : ui.keyboardMenuScreen))
            {
                error = "游戏菜单尚未就绪。";
                return false;
            }

            bool fromTitle = game.IsMenuScene();
            if (fromTitle && ui.menuState != MainMenuState.MAIN_MENU)
            {
                error = "请等场地菜单载入后再打开改键。";
                return false;
            }
            if (!fromTitle && (!game.IsGameplayScene() || (!game.IsGamePaused() &&
                (!game.inputHandler || !game.inputHandler.PauseAllowed))))
            {
                error = "当前场景无法暂停，请稍后再打开按键设置。";
                return false;
            }

            inProgress = true;
            ui.StartCoroutine(Edit(game, ui, gamepad, fromTitle, onReturn));
            error = null;
            return true;
        }

        private static IEnumerator Edit(GameManager game, UIManager ui, bool gamepad, bool fromTitle,
            Action<string> onReturn)
        {
            bool pausedForEditor = !fromTitle && !game.IsGamePaused();
            string error = null;
            try
            {
                // Let the Mod menu close and give the original input module the next frame.
                yield return null;
                if (pausedForEditor)
                    yield return game.PauseGameToggleByMenu();

                if (!ui || (!fromTitle && !game.IsGamePaused()))
                    error = "游戏菜单未能打开。";
                else
                {
                    yield return ui.GoToOptionsMenu();
                    MainMenuState editor = gamepad ? MainMenuState.REMAP_GAMEPAD_MENU : MainMenuState.KEYBOARD_MENU;
                    if (gamepad)
                    {
                        yield return ui.GoToControllerMenu();
                        yield return ui.GoToRemapControllerMenu();
                    }
                    else
                        yield return ui.GoToKeyboardMenu();

                    if (ui.menuState != editor)
                        error = "按键编辑器未能打开。";
                    else
                    {
                        // Native controls handle Escape during key capture. Return only after
                        // the editor really closes and its own fade and input cleanup finish.
                        var screen = gamepad ? ui.remapGamepadMenuScreen : ui.keyboardMenuScreen;
                        while (ui && (ui.menuState == editor || ui.IsFadingMenu))
                        {
                            if (ui.menuState == editor && !ui.IsFadingMenu && Input.GetKeyDown(KeyCode.Escape))
                                SendEditorCancel(screen, onlyIfUnfocused: true);
                            yield return null;
                        }
                    }
                }

                if (ui && game && !game.IsInSceneTransition)
                {
                    if (fromTitle && game.IsMenuScene() && ui.menuState != MainMenuState.MAIN_MENU)
                        yield return ui.GoToMainMenu();
                    else if (!fromTitle && game.IsGameplayScene() && game.IsGamePaused())
                    {
                        if (pausedForEditor)
                            yield return game.PauseGameToggleByMenu();
                        else if (ui.menuState != MainMenuState.PAUSE_MENU)
                            yield return ui.GoToPauseMenu();
                    }
                }
            }
            finally
            {
                inProgress = false;
            }
            onReturn(error);
        }

        internal static bool SendEditorCancel(MenuScreen screen, bool onlyIfUnfocused)
        {
            var events = EventSystem.current;
            if (!events || !screen) return false;
            var selected = events.currentSelectedGameObject;
            if (selected && selected.transform.IsChildOf(screen.transform))
            {
                if (onlyIfUnfocused) return false;
            }
            else
            {
                var highlight = (Selectable)DefaultHighlight.GetValue(screen);
                if (!highlight || !highlight.isActiveAndEnabled) return false;
                selected = highlight.gameObject;
            }
            return ExecuteEvents.Execute(selected, new BaseEventData(events), ExecuteEvents.cancelHandler);
        }
    }
}