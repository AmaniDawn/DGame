using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace DGame
{
    public partial class DebuggerDriver
    {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
        // Input System 的各传感器独立开关，打开调试页不应改变游戏的设备状态。
        private static bool DrawSensorSwitch(Sensor sensor, string name)
        {
            if (sensor == null)
            {
                return false;
            }

            bool enabled = sensor.enabled;
            if (GUILayout.Button((enabled ? "Disable " : "Enable ") + name, DebuggerStyles.ButtonStyle,
                    GUILayout.Height(DebuggerStyles.ButtonHeight)))
            {
                if (enabled)
                    InputSystem.DisableDevice(sensor);
                else
                    InputSystem.EnableDevice(sensor);
            }
            return enabled;
        }
#endif

        private class InputSummaryInformationWindow : ScrollableDebuggerWindowBase
        {
            protected override void OnDrawScrollableWindow()
            {
                DrawSectionTitle("Device Input");
                BeginPanel();
                {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                    DrawItem("Screen Orientation", Screen.orientation.ToString(), "当前屏幕方向");
                    DrawItem("Compensate Sensors", InputSystem.settings.compensateForScreenOrientation.ToString(), "是否补偿传感器数据");
#else
#if UNITY_6000_7_OR_NEWER
                    bool backButtonLeavesApp = Application.backButtonLeavesApp;
#else
                    bool backButtonLeavesApp = Input.backButtonLeavesApp;
#endif
                    DrawItem("Back Button Leaves App", backButtonLeavesApp.ToString(), "返回按钮是否退出应用");
                    DrawItem("Device Orientation", Input.deviceOrientation.ToString(), "设备物理方向");
                    DrawItem("Compensate Sensors", Input.compensateSensors.ToString(), "是否补偿传感器数据");
#endif
                }
                EndPanel();

                DrawSectionTitle("Mouse Input");
                BeginPanel();
                {
                    ResetRowIndex();
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                    var mouse = Mouse.current;
                    if (mouse == null)
                    {
                        DrawInfoMessage("No mouse connected.");
                    }
                    else
                    {
                        DrawItem("Mouse", mouse.displayName);
                        DrawItem("Mouse Position", mouse.position.ReadValue().ToString(), "当前鼠标位置（屏幕坐标）");
                        DrawItem("Mouse Scroll Delta", mouse.scroll.ReadValue().ToString(), "鼠标滚轮滚动增量");
                    }
#else
                    DrawItem("Mouse Present", Input.mousePresent.ToString(), "是否存在鼠标设备");
                    DrawItem("Mouse Position", Input.mousePosition.ToString(), "当前鼠标位置（屏幕坐标）");
                    DrawItem("Mouse Scroll Delta", Input.mouseScrollDelta.ToString(), "鼠标滚轮滚动增量");
#endif
                }
                EndPanel();

                DrawSectionTitle("Keyboard Input");
                BeginPanel();
                {
                    ResetRowIndex();
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                    var keyboard = Keyboard.current;
                    if (keyboard == null)
                    {
                        DrawInfoMessage("No keyboard connected.");
                    }
                    else
                    {
                        DrawItem("Keyboard", keyboard.displayName);
                        bool pressed = keyboard.anyKey.isPressed;
                        bool down = keyboard.anyKey.wasPressedThisFrame;
                        DrawItemColored("Any Key", pressed.ToString(), pressed ? DebuggerStyles.SuccessColor : DebuggerStyles.TextColor);
                        DrawItemColored("Any Key Down", down.ToString(), down ? DebuggerStyles.PrimaryColor : DebuggerStyles.TextColor);
                        DrawItem("IME Is Selected", keyboard.imeSelected.isPressed.ToString());
                    }
#else
                    Color32 keyColor = Input.anyKey ? DebuggerStyles.SuccessColor : DebuggerStyles.TextColor;
                    DrawItemColored("Any Key", Input.anyKey.ToString(), keyColor);

                    Color32 keyDownColor = Input.anyKeyDown ? DebuggerStyles.PrimaryColor : DebuggerStyles.TextColor;
                    DrawItemColored("Any Key Down", Input.anyKeyDown.ToString(), keyDownColor);

                    DrawItem("Input String", string.IsNullOrEmpty(Input.inputString) ? "(none)" : Input.inputString, "当前输入的字符序列");
#endif
                }
                EndPanel();

#if !ENABLE_INPUT_SYSTEM || ENABLE_LEGACY_INPUT_MANAGER
                DrawSectionTitle("IME (Input Method)");
                BeginPanel();
                {
                    ResetRowIndex();
                    Color32 imeColor = Input.imeIsSelected ? DebuggerStyles.PrimaryColor : DebuggerStyles.TextColor;
                    DrawItemColored("IME Is Selected", Input.imeIsSelected.ToString(), imeColor);
                    DrawItem("IME Composition Mode", Input.imeCompositionMode.ToString(), "输入法组合模式");
                    DrawItem("Composition Cursor Position", Input.compositionCursorPos.ToString(), "输入法组合光标位置");
                    DrawItem("Composition String", string.IsNullOrEmpty(Input.compositionString) ? "(none)" : Input.compositionString, "输入法组合字符串");
                }
                EndPanel();
#endif
            }
        }
    }
}
