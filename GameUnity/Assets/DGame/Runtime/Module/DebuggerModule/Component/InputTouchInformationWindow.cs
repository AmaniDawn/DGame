using UnityEngine;
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
using UnityEngine.InputSystem;
#endif

namespace DGame
{
    public partial class DebuggerDriver
    {
        private class InputTouchInformationWindow : ScrollableDebuggerWindowBase
        {
            protected override void OnDrawScrollableWindow()
            {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                var screen = Touchscreen.current;
#endif
                DrawSectionTitle("Touch Support");
                BeginPanel();
                {
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                    DrawItem("Touchscreen", screen == null ? "Not connected" : screen.displayName);
                    DrawItem("Stylus", Pen.current == null ? "Not connected" : Pen.current.displayName);
#else
                    Color32 supportColor = Input.touchSupported ? DebuggerStyles.SuccessColor : DebuggerStyles.SecondaryTextColor;
                    DrawItemColored("Touch Supported", Input.touchSupported.ToString(), supportColor);
                    DrawItem("Touch Pressure Supported", Input.touchPressureSupported.ToString(), "是否支持触摸压力感应");
                    DrawItem("Stylus Touch Supported", Input.stylusTouchSupported.ToString(), "是否支持触控笔输入");
                    DrawItem("Simulate Mouse With Touches", Input.simulateMouseWithTouches.ToString(), "是否用触摸模拟鼠标输入");
                    DrawItem("Multi Touch Enabled", Input.multiTouchEnabled.ToString(), "是否启用多点触控");
#endif
                }
                EndPanel();

                DrawSectionTitle("Active Touches");
                BeginPanel();
                {
                    ResetRowIndex();
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                    // 只显示当前仍在接触的触点，不改变全局 EnhancedTouch 状态。
                    var touches = screen != null ? screen.touches : default;
                    int touchCount = 0;
                    for (int i = 0; i < touches.Count; i++)
                    {
                        if (touches[i].isInProgress)
                        {
                            touchCount++;
                        }
                    }
#else
                    int touchCount = Input.touchCount;
#endif
                    Color32 countColor = touchCount > 0 ? DebuggerStyles.PrimaryColor : DebuggerStyles.TextColor;
                    DrawItemColored("Touch Count", touchCount.ToString(), countColor);

                    if (touchCount > 0)
                    {
                        GUILayout.Space(8);

                        // 表格头
                        DrawTableHeader(
                            ("ID", 40f),
                            ("Position", 120f),
                            ("Delta", 100f),
                            ("Phase", 80f),
                            ("Pressure", 60f)
                        );

                        // 触摸数据行
#if ENABLE_INPUT_SYSTEM && !ENABLE_LEGACY_INPUT_MANAGER
                        int row = 0;
                        for (int i = 0; i < touches.Count; i++)
                        {
                            var touch = touches[i];
                            if (!touch.isInProgress)
                            {
                                continue;
                            }
                            DrawTableRow(row++ % 2 == 1,
                                (touch.touchId.ReadValue().ToString(), 40f),
                                (touch.position.ReadValue().ToString("F0"), 120f),
                                (touch.delta.ReadValue().ToString("F1"), 100f),
                                (touch.phase.ReadValue().ToString(), 80f),
                                (touch.pressure.ReadValue().ToString("F2"), 60f));
                        }
#else
                        Touch[] touches = Input.touches;
                        for (int i = 0; i < touches.Length; i++)
                        {
                            DrawTableRow(i % 2 == 1,
                                (touches[i].fingerId.ToString(), 40f),
                                (Utility.StringUtil.Format("({0:F0}, {1:F0})", touches[i].position.x, touches[i].position.y), 120f),
                                (Utility.StringUtil.Format("({0:F1}, {1:F1})", touches[i].deltaPosition.x, touches[i].deltaPosition.y), 100f),
                                (touches[i].phase.ToString(), 80f),
                                (touches[i].pressure.ToString("F2"), 60f)
                            );
                        }
#endif
                    }
                    else
                    {
                        GUILayout.Space(4);
                        DrawInfoMessage("No active touches detected...");
                    }
                }
                EndPanel();
            }
        }
    }
}
