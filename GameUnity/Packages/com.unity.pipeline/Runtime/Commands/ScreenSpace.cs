using UnityEngine;
using UnityEngine.UIElements;

namespace Unity.Pipeline.Runtime.Commands
{
    /// <summary>Screen pixels with the origin at the bottom-left: the space pointer commands take and report.</summary>
    static class ScreenSpace
    {
#if UNITY_EDITOR
        // In the Editor, Screen reports whichever GUI view is current, not the Game view.
        private static readonly System.Reflection.MethodInfo s_MainPlayModeViewTargetSize = System.Type.GetType("UnityEditor.PlayModeView,UnityEditor")
            ?.GetMethod("GetMainPlayModeViewTargetSize", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        /// <summary>Whether the Game view's size can be read; without it, Size falls back to Screen.</summary>
        internal static bool ReadsGameViewSize => s_MainPlayModeViewTargetSize != null;
#endif

        /// <summary>The screen size in pixels: the Game view's render target in the Editor, the screen in a player.</summary>
        internal static Vector2Int Size
        {
            get
            {
                var w = Screen.width;
                var h = Screen.height;
#if UNITY_EDITOR
                try
                {
                    if (s_MainPlayModeViewTargetSize?.Invoke(null, null) is Vector2 size && size.x >= 1f && size.y >= 1f)
                    {
                        // Rounded away from zero, as the engine rounds a fractional size when it allocates the target.
                        w = (int)System.Math.Round(size.x, System.MidpointRounding.AwayFromZero);
                        h = (int)System.Math.Round(size.y, System.MidpointRounding.AwayFromZero);
                    }
                }
                catch (System.Exception)
                {
                    // The internal API changed: Screen is still right whenever the Game view is the current view.
                }
#endif
                return new Vector2Int(Mathf.Max(1, w), Mathf.Max(1, h));
            }
        }

        /// <summary>A screen point as a position in a screen-space panel.</summary>
        /// <param name="panel">A panel drawn over the whole screen.</param>
        /// <param name="screenPoint">Screen pixels, origin bottom-left.</param>
        /// <returns>The panel position, origin top-left.</returns>
        internal static Vector2 ToPanel(IPanel panel, Vector2 screenPoint) =>
#if UNITY_6000_0_OR_NEWER
            new Vector2(screenPoint.x, Size.y - screenPoint.y) / panel.scaledPixelsPerPoint;
#else
            RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPoint.x, Size.y - screenPoint.y));
#endif
    }
}
