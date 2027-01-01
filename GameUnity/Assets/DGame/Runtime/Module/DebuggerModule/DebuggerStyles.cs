using System.Collections.Generic;
using UnityEngine;

namespace DGame
{
    public partial class DebuggerDriver
    {
        private static class DebuggerStyles
        {
            public static readonly Color PrimaryColor = new Color32(96, 231, 196, 255);
            public static readonly Color SecondaryColor = new Color32(124, 185, 255, 255);
            public static readonly Color TextColor = new Color32(233, 240, 247, 255);
            public static readonly Color TextSecondaryColor = new Color32(157, 173, 194, 255);
            public static readonly Color SecondaryTextColor = TextSecondaryColor;
            public static readonly Color SuccessColor = PrimaryColor;
            public static readonly Color WarningColor = new Color32(255, 194, 103, 255);
            public static readonly Color ErrorColor = new Color32(255, 125, 133, 255);
            public static readonly Color FatalColor = new Color32(236, 153, 255, 255);
            public static readonly Color BackgroundColor = new Color32(15, 20, 29, 255);
            public static readonly Color PanelColor = new Color32(24, 31, 43, 255);
            public static readonly Color BorderColor = new Color32(48, 60, 77, 255);
            public static readonly Color SelectedColor = new Color32(26, 61, 62, 255);
            public static readonly Color HoverColor = new Color32(39, 51, 68, 255);

            public const float ButtonHeight = 32f;
            public const float SmallButtonHeight = 28f;
            public const float LargeButtonHeight = 36f;
            public const float TabHeight = 30f;
            public const float Inset = 14f;

            public static GUISkin Skin { get; private set; }
            public static GUIStyle WindowStyle { get; private set; }
            public static GUIStyle IconStyle { get; private set; }
            public static GUIStyle TitleStyle { get; private set; }
            public static GUIStyle FpsStyle { get; private set; }
            public static GUIStyle SearchStyle { get; private set; }
            public static GUIStyle TabStyle { get; private set; }
            public static GUIStyle ToolbarButtonStyle { get; private set; }
            public static GUIStyle ButtonStyle { get; private set; }
            public static GUIStyle ToggleStyle { get; private set; }
            public static GUIStyle LabelStyle { get; private set; }
            public static GUIStyle ValueStyle { get; private set; }
            public static GUIStyle RichLabelStyle { get; private set; }
            public static GUIStyle CenteredLabelStyle { get; private set; }
            public static GUIStyle TableRowStyle { get; private set; }
            public static GUIStyle TableRowAltStyle { get; private set; }
            public static GUIStyle PrimaryBoxStyle { get; private set; }
            public static GUIStyle WarningBoxStyle { get; private set; }
            public static GUIStyle BoxStyle { get; private set; }
            public static GUIStyle CaptionStyle { get; private set; }
            public static GUIStyle BadgeStyle { get; private set; }
            public static GUIStyle MessageStyle { get; private set; }
            public static GUIStyle DetailsStyle { get; private set; }
            public static GUIStyle SectionHeaderStyle { get; private set; }
            private static GUIStyle s_tableHeaderStyle;
            private static GUIStyle s_tooltipStyle;
            private static readonly List<Texture2D> s_textures = new List<Texture2D>();

            public static void Initialize(GUISkin source)
            {
                if (Skin != null)
                {
                    return;
                }

                // 滚动条由 IMGUI 按名称从当前皮肤查找，仅在运行时副本上修改。
                Skin = Instantiate(source);
                Skin.hideFlags = HideFlags.HideAndDontSave;
                Texture2D frame = Surface(BackgroundColor, 12, new Color32(65, 79, 97, 255));
                Texture2D panel = Surface(PanelColor, 8);
                Texture2D button = Surface(new Color32(31, 41, 56, 255), 6, BorderColor);
                Texture2D hover = Surface(HoverColor, 6, new Color32(73, 93, 116, 255));
                Texture2D selected = Surface(SelectedColor, 6, new Color32(44, 105, 96, 255));

                WindowStyle = Box(frame, (int)Inset, 12);
                IconStyle = Box(frame, 0, 0);
                BoxStyle = Box(panel, 8, 6);
                TitleStyle = Text(18, TextColor, true);
                FpsStyle = Text(18, Color.white, true, TextAnchor.MiddleRight);
                CaptionStyle = Text(11, TextSecondaryColor, true);
                BadgeStyle = Text(10, Color.white, true, TextAnchor.MiddleCenter);
                SectionHeaderStyle = Text(14, TextColor, true);
                LabelStyle = Text(12, TextSecondaryColor, wrap: true);
                RichLabelStyle = Text(12, TextColor, wrap: true);
                ValueStyle = Text(13, TextColor, wrap: true);
                ValueStyle.hover.textColor = PrimaryColor;
                ValueStyle.active.textColor = Color.white;
                CenteredLabelStyle = Text(13, TextSecondaryColor, false, TextAnchor.MiddleCenter, true);
                MessageStyle = Text(13, TextColor);
                MessageStyle.richText = false;
                DetailsStyle = Text(12, TextSecondaryColor, false, TextAnchor.UpperLeft, true);
                DetailsStyle.richText = false;
                s_tooltipStyle = Text(12, TextColor, false, TextAnchor.MiddleLeft, true);
                s_tooltipStyle.normal.background = Surface(PanelColor, 6, BorderColor);
                s_tooltipStyle.border = Border(7);
                s_tooltipStyle.padding = new RectOffset(10, 10, 7, 7);

                ButtonStyle = Text(12, TextColor, true, TextAnchor.MiddleCenter);
                ButtonStyle.padding = new RectOffset(7, 7, 2, 2);
                ButtonStyle.margin = new RectOffset(2, 2, 2, 2);
                ButtonStyle.border = Border(7);
                States(ButtonStyle, button, hover, selected);
                ToolbarButtonStyle = new GUIStyle(ButtonStyle) { padding = new RectOffset(4, 4, 2, 2) };
                ToolbarButtonStyle.normal.textColor = TextSecondaryColor;
                ToolbarButtonStyle.normal.background = null;
                TabStyle = Text(14, TextSecondaryColor, true, TextAnchor.MiddleCenter);
                States(TabStyle, null, null, null);
                ToggleStyle = new GUIStyle(GUI.skin.toggle)
                {
                    fontSize = 12, wordWrap = true, richText = true
                };
                ToggleStyle.normal.textColor = TextSecondaryColor;
                ToggleStyle.onNormal.textColor = PrimaryColor;

                s_tableHeaderStyle = Text(11, TextSecondaryColor, true, wrap: true);
                TableRowStyle = Box(null, 6, 5);
                TableRowAltStyle = Box(Surface(new Color32(29, 38, 52, 255), 4), 6, 5);
                PrimaryBoxStyle = Box(Surface(SelectedColor, 4), 6, 5);
                WarningBoxStyle = Box(Surface(new Color32(62, 49, 36, 255), 4), 6, 5);

                Skin.textField = new GUIStyle(ButtonStyle)
                {
                    alignment = TextAnchor.MiddleLeft, fontStyle = FontStyle.Normal,
                    richText = false, fixedHeight = SmallButtonHeight
                };
                Skin.textField.normal.background = Surface(BackgroundColor, 6, BorderColor);
                Skin.textField.focused.background = Surface(BackgroundColor, 6, PrimaryColor);
                Skin.textField.focused.textColor = TextColor;
                SearchStyle = new GUIStyle(Skin.textField) { padding = new RectOffset(10, 28, 2, 2) };
                Texture2D track = Surface(PanelColor, 3);
                Texture2D thumb = Surface(new Color32(78, 97, 121, 255), 3);
                Texture2D active = Surface(PrimaryColor, 3);
                ConfigureScrollbar(Skin.verticalScrollbar, Skin.verticalScrollbarThumb, track, thumb, active, true);
                ConfigureScrollbar(Skin.horizontalScrollbar, Skin.horizontalScrollbarThumb, track, thumb, active, false);
                Skin.horizontalSlider = Box(Surface(BorderColor, 2), 0, 0);
                Skin.horizontalSlider.fixedHeight = 4;
                Skin.horizontalSlider.margin = new RectOffset(8, 8, 14, 0);
                Skin.horizontalSliderThumb = Box(Surface(PrimaryColor, 6), 0, 0);
                Skin.horizontalSliderThumb.fixedWidth = 14;
                Skin.horizontalSliderThumb.fixedHeight = 14;
                Skin.horizontalSliderThumb.margin = new RectOffset(0, 0, -5, 0);
            }

            private static void ConfigureScrollbar(GUIStyle bar, GUIStyle handle, Texture2D track,
                Texture2D thumb, Texture2D active, bool vertical)
            {
                bar.border = handle.border = Border(4);
                bar.padding = handle.margin = new RectOffset();
                bar.margin = vertical ? new RectOffset(5, 0, 0, 0) : new RectOffset(0, 0, 5, 0);
                bar.fixedWidth = handle.fixedWidth = vertical ? 8 : 0;
                bar.fixedHeight = handle.fixedHeight = vertical ? 0 : 8;
                bar.normal.background = bar.hover.background = bar.active.background = track;
                handle.normal.background = thumb;
                handle.hover.background = handle.active.background = active;
            }

            private static GUIStyle Text(int size, Color color, bool bold = false,
                TextAnchor alignment = TextAnchor.MiddleLeft, bool wrap = false)
            {
                return new GUIStyle
                {
                    fontSize = size, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                    alignment = alignment, richText = true, wordWrap = wrap, stretchWidth = true,
                    clipping = TextClipping.Clip, normal = { textColor = color }
                };
            }

            private static GUIStyle Box(Texture2D background, int x, int y)
            {
                return new GUIStyle
                {
                    normal = { background = background },
                    border = Border(background == null ? 0 : background.width / 2),
                    padding = new RectOffset(x, x, y, y),
                    stretchWidth = true
                };
            }

            private static RectOffset Border(int size) => new RectOffset(size, size, size, size);

            private static void States(GUIStyle style, Texture2D normal, Texture2D hover, Texture2D selected)
            {
                style.normal.background = normal;
                style.hover.background = hover;
                style.hover.textColor = Color.white;
                style.active.background = style.onNormal.background = selected;
                style.active.textColor = style.onNormal.textColor = PrimaryColor;
                style.onHover.background = style.onActive.background = selected;
                style.onHover.textColor = style.onActive.textColor = PrimaryColor;
            }

            // 一次生成九宫格圆角底图，边缘覆盖率用于抗锯齿。窗口放大时只拉伸中段。
            private static Texture2D Surface(Color fill, int radius, Color? stroke = null)
            {
                int size = radius * 2 + 3;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp,
                    name = "DGame Debugger"
                };
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = Mathf.Max(0, Mathf.Abs(x - radius - 1) - 1);
                        float dy = Mathf.Max(0, Mathf.Abs(y - radius - 1) - 1);
                        float depth = radius + 1f - Mathf.Sqrt(dx * dx + dy * dy);
                        Color color = stroke.HasValue ? Color.Lerp(stroke.Value, fill, depth - 1f) : fill;
                        color.a *= Mathf.Clamp01(depth);
                        texture.SetPixel(x, y, color);
                    }
                }
                texture.Apply(false, true);
                s_textures.Add(texture);
                return texture;
            }

            public static void Dispose()
            {
                foreach (Texture2D texture in s_textures)
                {
                    Destroy(texture);
                }
                s_textures.Clear();
                Destroy(Skin);
                Skin = null;
            }

            public static void DrawRect(Rect rect, Color color, float radius = 0f)
            {
                if (Event.current.type == EventType.Repaint && rect.width > 0f && rect.height > 0f)
                {
                    GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, radius);
                }
            }

            public static void DrawSectionHeader(string title)
            {
                GUILayout.BeginHorizontal(GUILayout.Height(26));
                GUILayout.Space(10);
                GUILayout.Label(title, SectionHeaderStyle, GUILayout.ExpandHeight(true));
                GUILayout.EndHorizontal();
                Rect row = GUILayoutUtility.GetLastRect();
                DrawRect(new Rect(row.x, row.center.y - 6, 3, 12), PrimaryColor, 1.5f);
            }

            public static bool DrawPropertyRowAlt(string title, string value, bool isAlt, string tooltip = null)
            {
                GUILayout.BeginHorizontal(isAlt ? TableRowAltStyle : TableRowStyle);
                float width = Mathf.Min(228f, Instance.m_drawRect.width * 0.38f);
                GUILayout.Label(new GUIContent(title, tooltip), LabelStyle, GUILayout.Width(width));
                bool clicked = GUILayout.Button(value, ValueStyle);
                GUILayout.EndHorizontal();
                return clicked;
            }

            public static void BeginPanel() => GUILayout.BeginVertical(BoxStyle);

            public static void EndPanel()
            {
                GUILayout.EndVertical();
                GUILayout.Space(6);
            }

            public static void DrawSeparator()
            {
                GUILayout.Space(4);
                DrawRect(GUILayoutUtility.GetRect(1, 1, GUILayout.ExpandWidth(true)), BorderColor);
                GUILayout.Space(4);
            }

            public static void DrawTableHeader(params (string title, float width)[] columns)
            {
                GUILayout.BeginHorizontal(TableRowStyle);
                foreach (var col in columns)
                {
                    if (col.width > 0)
                    {
                        GUILayout.Label(col.title, s_tableHeaderStyle, GUILayout.Width(col.width));
                    }
                    else
                    {
                        GUILayout.Label(col.title, s_tableHeaderStyle);
                    }
                }
                GUILayout.EndHorizontal();
            }

            public static Color GetFpsColor(float fps)
            {
                if (fps >= 55f) return SuccessColor;
                if (fps >= 30f) return WarningColor;
                return ErrorColor;
            }

            public static string ColorText(string text, Color32 color)
            {
                return $"<color=#{color.r:x2}{color.g:x2}{color.b:x2}{color.a:x2}>{text}</color>";
            }

            public static string ColorBoldText(string text, Color32 color)
            {
                return ColorText($"<b>{text}</b>", color);
            }

            public static void DrawTooltip(Rect window)
            {
                if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(GUI.tooltip))
                {
                    return;
                }

                Vector2 mouse = Event.current.mousePosition;
                GUIContent content = new GUIContent(GUI.tooltip);
                float width = Mathf.Min(Mathf.Ceil(s_tooltipStyle.CalcSize(content).x) + 10f, 300f);
                float height = Mathf.Max(32f, Mathf.Ceil(s_tooltipStyle.CalcHeight(content, width)) + 4f);
                float x = Mathf.Clamp(mouse.x + 14f, 4f, window.width - width - 4f);
                float y = mouse.y + height + 18f > window.height ? mouse.y - height - 8f : mouse.y + 14f;
                GUI.Label(new Rect(x, y, width, height), content, s_tooltipStyle);
            }
        }
    }
}
