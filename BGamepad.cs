using InControl;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace SilkDuel
{
    internal static class BGamepad
    {
        // The original remap page writes GameSettings.controllerMapping. Read that mapping
        // independently of the device restriction on A's HeroActions.
        internal static bool Read(Gamepad pad, InputControlType binding, bool held = false)
        {
            ButtonControl control;
            switch (binding)
            {
                case InputControlType.None: return false;
                case InputControlType.Action1: control = pad.buttonSouth; break;
                case InputControlType.Action2: control = pad.buttonEast; break;
                case InputControlType.Action3: control = pad.buttonWest; break;
                case InputControlType.Action4: control = pad.buttonNorth; break;
                case InputControlType.LeftBumper: control = pad.leftShoulder; break;
                case InputControlType.RightBumper: control = pad.rightShoulder; break;
                case InputControlType.LeftTrigger: control = pad.leftTrigger; break;
                case InputControlType.RightTrigger: control = pad.rightTrigger; break;
                case InputControlType.LeftStickButton: control = pad.leftStickButton; break;
                case InputControlType.RightStickButton: control = pad.rightStickButton; break;
                case InputControlType.DPadLeft: control = pad.dpad.left; break;
                case InputControlType.DPadRight: control = pad.dpad.right; break;
                case InputControlType.DPadUp: control = pad.dpad.up; break;
                case InputControlType.DPadDown: control = pad.dpad.down; break;
                default:
                    var mapped = InputManager.ActiveDevice.GetControl(binding);
                    return held ? mapped.IsPressed : mapped.WasPressed;
            }
            return held ? control.isPressed : control.wasPressedThisFrame;
        }
    }
}
