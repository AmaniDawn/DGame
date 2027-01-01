#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    /// <summary>
    /// DGame 编辑器窗口、项目设置和 Inspector 共用的 IMGUI 外观。
    /// 只绘制界面，由调用者持有折叠、搜索和业务状态。
    /// </summary>
    [InitializeOnLoad]
    public static class DGameEditorGUI
    {
        private static bool Dark => EditorGUIUtility.isProSkin;
        private static Color Gray(byte value) => new Color32(value, value, value, 255);
        public static Color Text => EditorStyles.label.normal.textColor;
        public static Color Muted => Dark ? Gray(177) : Gray(83);
        public static Color Line => Dark ? Gray(83) : Gray(180);
        public static Color Accent => Dark ? new Color32(119, 177, 238, 255) : new Color32(31, 96, 162, 255);
        public static Color Warning => Dark ? new Color32(255, 194, 95, 255) : new Color32(145, 81, 0, 255);
        public static Color Error => Dark ? new Color32(255, 152, 149, 255) : new Color32(154, 42, 40, 255);
        private static Color Surface => Dark ? Gray(63) : Gray(210);
        private static Color Outline => Dark ? Gray(37) : Gray(154);
        private static Color Blue => Dark ? new Color32(62, 95, 132, 255) : new Color32(165, 195, 229, 255);

        public static GUIStyle PrimaryButton => GUI.enabled ? Styles.Primary : Styles.Secondary;
        public static GUIStyle Button => Styles.Secondary;
        public static GUIStyle CompactButton => Styles.Action;
        public static GUIStyle DangerButton => GUI.enabled ? Styles.Danger : Styles.Secondary;
        public static GUIStyle MutedLabel => Styles.MutedText;
        public static GUIStyle Heading => Styles.Section;

        private static Theme s_theme;
        private static string s_lastCopy;
        private static double s_copiedUntil;

        static DGameEditorGUI()
        {
            AssemblyReloadEvents.beforeAssemblyReload += Release;
            EditorApplication.quitting += Release;
        }

        private static Theme Styles
        {
            get
            {
                if (s_theme == null || s_theme.IsDark != Dark || s_theme.Primary.normal.background == null)
                {
                    Release();
                    s_theme = new Theme();
                }
                return s_theme;
            }
        }

        private static void Release()
        {
            s_theme?.Dispose();
            s_theme = null;
        }

        // 背景只在首次绘制及切换明暗主题时创建，按九宫格拉伸。不会修改 EditorStyles 或 GUI.skin。
        private sealed class Theme : IDisposable
        {
            private readonly List<Texture2D> m_textures = new List<Texture2D>();
            public readonly bool IsDark = Dark;
            public readonly GUIStyle Window, Inspector, Panel, Title, Section, Foldout, MutedText, Detail, Value;
            public readonly GUIStyle Primary, Secondary, Danger, Tab, Note, Number, Center, Pill, Action;

            public Theme()
            {
                // 背景沿用当前 EditorWindow 或 Inspector 的底色，绝不改写全局 GUISkin。
                Window = new GUIStyle { padding = new RectOffset(10, 10, 10, 10), stretchHeight = true };
                Inspector = new GUIStyle { padding = new RectOffset(6, 6, 6, 6) };
                Panel = new GUIStyle { padding = new RectOffset(10, 10, 8, 8) };
                Title = Label(15, Text, FontStyle.Bold);
                Section = Label(12, Text, FontStyle.Bold);
                Foldout = new GUIStyle(EditorStyles.foldout) { fontSize = 12, fontStyle = FontStyle.Bold };
                MutedText = Label(11, Muted);
                Detail = Label(11, Muted, FontStyle.Normal, TextAnchor.MiddleRight);
                Value = Label(12, Text);
                Center = Label(11, Muted, FontStyle.Normal, TextAnchor.MiddleCenter);
                Number = Label(15, Text, FontStyle.Bold, TextAnchor.MiddleCenter);
                Pill = Label(11, Text, FontStyle.Bold, TextAnchor.MiddleCenter);
                Note = new GUIStyle(EditorStyles.helpBox)
                {
                    fontSize = 12, wordWrap = true, richText = false, padding = new RectOffset(10, 9, 7, 7),
                    margin = new RectOffset(0, 0, 3, 3)
                };

                Secondary = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 12, fixedHeight = 0, stretchWidth = true,
                    padding = new RectOffset(7, 7, 6, 6), margin = new RectOffset(2, 2, 2, 2)
                };
                Action = new GUIStyle(Secondary) { fixedHeight = 20f, fontSize = 11, padding = new RectOffset(4, 4, 1, 1) };
                // 主操作使用与当前 Unity 选中态相同的蓝色，保留普通 Button 的点击和禁用语义。
                Color selection = Dark ? new Color32(70, 96, 124, 255) : Blue;
                Primary = MakeButton(selection, Color.Lerp(selection, Accent, 0.25f),
                    Dark ? Gray(238) : Gray(38), Outline, true);
                Danger = MakeButton(Color.Lerp(Surface, Error, 0.09f), Color.Lerp(Surface, Error, 0.17f),
                    Error, Color.Lerp(Outline, Error, 0.38f));
                Tab = new GUIStyle(EditorStyles.miniButton)
                {
                    fontSize = 12, fontStyle = FontStyle.Bold, fixedHeight = 0, alignment = TextAnchor.MiddleCenter
                };
            }

            private static RectOffset Border(int size) => new RectOffset(size, size, size, size);

            private static GUIStyle Label(int size, Color color, FontStyle weight = FontStyle.Normal,
                TextAnchor anchor = TextAnchor.MiddleLeft)
            {
                return new GUIStyle(EditorStyles.label)
                {
                    fontSize = size, fontStyle = weight, alignment = anchor, richText = false,
                    padding = new RectOffset(), margin = new RectOffset(), clipping = TextClipping.Clip,
                    fixedHeight = 0, fixedWidth = 0, stretchWidth = true,
                    normal = { textColor = color }, hover = { textColor = color },
                    active = { textColor = color }, focused = { textColor = color }
                };
            }

            private GUIStyle MakeButton(Color normal, Color hover, Color text, Color stroke, bool bold = false)
            {
                var button = new GUIStyle
                {
                    alignment = TextAnchor.MiddleCenter, fontSize = 12, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                    clipping = TextClipping.Clip, imagePosition = ImagePosition.ImageLeft, stretchWidth = true,
                    fixedHeight = 0, padding = new RectOffset(7, 7, 6, 6), border = Border(4),
                    margin = new RectOffset(2, 2, 2, 2)
                };
                button.normal.background = Texture(normal, 3, stroke);
                button.hover.background = Texture(hover, 3, Color.Lerp(stroke, text, 0.22f));
                button.active.background = Texture(Color.Lerp(normal, Outline, 0.18f), 3, stroke);
                button.normal.textColor = button.hover.textColor = button.active.textColor = text;
                button.focused = button.hover;
                button.onNormal = button.onHover = button.active;
                button.onActive = button.onFocused = button.active;
                return button;
            }

            private Texture2D Texture(Color fill, int radius, Color border)
            {
                int size = radius * 2 + 3;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = "DGame Editor UI", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                };
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = Mathf.Max(0, Mathf.Abs(x - radius - 1) - 1);
                        float dy = Mathf.Max(0, Mathf.Abs(y - radius - 1) - 1);
                        float coverage = radius + 1f - Mathf.Sqrt(dx * dx + dy * dy);
                        Color pixel = Color.Lerp(border, fill, coverage - 1f);
                        pixel.a *= Mathf.Clamp01(coverage);
                        texture.SetPixel(x, y, pixel);
                    }
                }
                texture.Apply(false, true);
                m_textures.Add(texture);
                return texture;
            }

            public void Dispose()
            {
                foreach (Texture2D texture in m_textures)
                {
                    if (texture != null)
                    {
                        UnityEngine.Object.DestroyImmediate(texture);
                    }
                }
            }
        }

        public static PageScope Page(bool inspector = false) => new PageScope(inspector);

        public readonly struct PageScope : IDisposable
        {
            private readonly float m_labelWidth;
            private readonly int m_indent;

            internal PageScope(bool inspector)
            {
                m_labelWidth = EditorGUIUtility.labelWidth;
                m_indent = EditorGUI.indentLevel;
                EditorGUI.indentLevel = 0;
                EditorGUIUtility.labelWidth = Mathf.Clamp(EditorGUIUtility.currentViewWidth * 0.35f, 100f, 166f);
                EditorGUILayout.BeginVertical(inspector ? Styles.Inspector : Styles.Window);
            }

            public void Dispose()
            {
                EditorGUILayout.EndVertical();
                EditorGUIUtility.labelWidth = m_labelWidth;
                EditorGUI.indentLevel = m_indent;
            }
        }

        // 仅在文字较短的分组中压缩标签列，给类型名和资源引用留出空间。
        public readonly struct LabelWidthScope : IDisposable
        {
            private readonly float m_previousWidth;

            public LabelWidthScope(float width)
            {
                m_previousWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.labelWidth = width;
            }

            public void Dispose() => EditorGUIUtility.labelWidth = m_previousWidth;
        }

        public static PanelScope Panel(string title = null, string detail = null) => new PanelScope(title, detail);

        public readonly struct PanelScope : IDisposable
        {
            internal PanelScope(string title, string detail)
            {
                Rect panel = EditorGUILayout.BeginVertical(Styles.Panel);
                Fill(panel, Outline, 6);
                Fill(new Rect(panel.x + 1, panel.y + 1, panel.width - 2, panel.height - 2), Surface, 5);
                if (!string.IsNullOrEmpty(title))
                {
                    SectionTitle(title, detail, false, false);
                    GUILayout.Space(5f);
                }
            }

            public void Dispose()
            {
                EditorGUILayout.EndVertical();
                GUILayout.Space(7f);
            }
        }

        public static void Header(string title, string status = null, MessageType tone = MessageType.None, string icon = null)
        {
            Rect row = Row(38);
            Rect mark = new Rect(row.x + 2, row.center.y - 13, 26, 26);
            Texture image = string.IsNullOrEmpty(icon) ? null :
                (Dark ? EditorGUIUtility.FindTexture("d_" + icon) : null) ?? EditorGUIUtility.FindTexture(icon);
            Fill(mark, Blue, 7);
            if (image != null)
            {
                GUI.DrawTexture(new Rect(mark.x + 5, mark.y + 5, 16, 16), image, ScaleMode.ScaleToFit);
            }
            else
            {
                for (int i = 0; i < 4; i++)
                {
                    Fill(new Rect(mark.x + 6 + (i % 2) * 8, mark.y + 6 + (i / 2) * 8, 6, 6),
                        i == 1 ? Color.white : Accent, i == 1 ? 3 : 1.5f);
                }
            }

            row.xMin += 37;
            if (!string.IsNullOrEmpty(status))
            {
                float right = Mathf.Min(row.width * 0.46f, Measure(status, Styles.Pill) + 28);
                Rect pill = new Rect(row.xMax - right, row.center.y - 10, right, 20);
                Color color = Tone(tone);
                Fill(pill, Color.Lerp(Surface, color, 0.17f), 10);
                Fill(new Rect(pill.x + 8, pill.center.y - 2.5f, 5, 5), color, 2.5f);
                pill.xMin += 15;
                pill.xMax -= 6;
                Caption(pill, status, Styles.Pill);
                row.xMax -= right + 8;
            }
            Caption(row, title, Styles.Title);
            GUILayout.Space(6);
        }

        public static void Foldout(Action draw, string title, ref bool open, string detail = null)
        {
            using var panel = Panel();
            open = SectionTitle(title, detail, true, open);
            if (open)
            {
                GUILayout.Space(5);
                draw();
            }
        }

        /// <summary>扩展开关保持可见，展开状态只影响参数区。互斥项仅在用户主动启用时关闭。</summary>
        public static void Feature(string title, ref bool open, SerializedProperty enabled,
            Action draw, string detail = null, SerializedProperty exclusive = null)
        {
            using var panel = Panel();
            Rect row = Row(21);
            Rect toggle = new Rect(row.xMax - 17, row.y + 2, 17, EditorGUIUtility.singleLineHeight);
            row.xMax = toggle.x - 7;
            EditorGUI.BeginChangeCheck();
            EditorGUI.PropertyField(toggle, enabled, GUIContent.none);
            if (EditorGUI.EndChangeCheck() && enabled.boolValue)
            {
                open = true;
                if (exclusive != null)
                    exclusive.boolValue = false;
            }

            bool active = enabled.boolValue && !enabled.hasMultipleDifferentValues;
            if (!active || draw == null)
            {
                row.xMin += 13;
                Caption(row, title, Styles.Section);
                return;
            }

            open = SectionTitle(row, title, detail, true, open);
            if (open)
            {
                GUILayout.Space(5);
                draw();
            }
        }

        private static bool SectionTitle(string title, string detail, bool foldout, bool open)
            => SectionTitle(Row(21), title, detail, foldout, open);

        private static bool SectionTitle(Rect row, string title, string detail, bool foldout, bool open)
        {
            if (!string.IsNullOrEmpty(detail))
            {
                float width = Mathf.Min(row.width * 0.48f, Measure(detail, Styles.Detail) + 4);
                Caption(new Rect(row.xMax - width, row.y, width, row.height), detail, Styles.Detail);
                row.xMax -= width + 6;
            }

            if (foldout)
            {
                // 展开只改变本地视图，不能让外围的 BeginChangeCheck 把它当作配置修改。
                bool wasChanged = GUI.changed;
                row.xMin += 13;
                bool result = EditorGUI.Foldout(row, open, Fit(row, title, Styles.Foldout), true, Styles.Foldout);
                GUI.changed = wasChanged;
                return result;
            }

            Fill(new Rect(row.x, row.center.y - 6, 3, 12), Accent, 1.5f);
            row.xMin += 10;
            Caption(row, title, Styles.Section);
            return open;
        }

        public static void Subheading(string title)
        {
            GUILayout.Space(4);
            GUILayout.Label(title, Heading, GUILayout.MinHeight(21));
            GUILayout.Space(2);
        }

        public static void Note(string message, MessageType type = MessageType.Info)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            GUILayout.Label(message, Styles.Note, GUILayout.ExpandWidth(true));
            Rect rect = GUILayoutUtility.GetLastRect();
            Fill(new Rect(rect.x + 1, rect.y + 4, 3, rect.height - 8), type == MessageType.None ? Muted : Tone(type), 1.5f);
        }

        public static void KeyValue(string label, string value, bool copy = false)
        {
            Rect row = Row(24f);
            float labelWidth = Mathf.Clamp(row.width * 0.30f, 70f, 116f);
            Caption(new Rect(row.x, row.y, labelWidth - 5, row.height), label, MutedLabel);
            row.xMin += labelWidth;
            if (copy && !string.IsNullOrEmpty(value))
            {
                Rect button = new Rect(row.xMax - 49, row.y + 2, 49, 20);
                row.xMax = button.xMin - 6;
                bool copied = s_lastCopy == value && EditorApplication.timeSinceStartup < s_copiedUntil;
                if (GUI.Button(button, copied ? "已复制" : "复制", Styles.Action))
                {
                    EditorGUIUtility.systemCopyBuffer = value;
                    s_lastCopy = value;
                    s_copiedUntil = EditorApplication.timeSinceStartup + 1.5;
                }
            }
            // 表格一行只占一行高度。窄面板通过悬停和复制保留完整的原始值。
            Caption(row, string.IsNullOrEmpty(value) ? "—" : value, Styles.Value);
        }

        public static void Metrics(params (string label, string value)[] items)
        {
            if (items.Length == 0)
            {
                return;
            }
            Rect area = Row(52);
            Fill(area, Surface, 6);
            float width = area.width / items.Length;
            for (int i = 0; i < items.Length; i++)
            {
                float x = area.x + i * width;
                if (i > 0)
                {
                    Fill(new Rect(x, area.y + 10, 1, 32), Line);
                }
                Caption(new Rect(x + 3, area.y + 4, width - 6, 24), items[i].value, Styles.Number);
                Caption(new Rect(x + 3, area.y + 27, width - 6, 19), items[i].label, Styles.Center);
            }
            GUILayout.Space(7);
        }

        public static int Tabs(int selected, params string[] titles)
        {
            if (titles.Length == 0)
            {
                return selected;
            }
            Rect area = Row(30);
            float width = area.width / titles.Length;
            for (int i = 0; i < titles.Length; i++)
            {
                Rect tab = new Rect(area.x + i * width + 1, area.y, width - 2, area.height - 2);
                bool current = i == selected;
                bool changed = GUI.changed;
                bool active = GUI.Toggle(tab, current, Fit(tab, titles[i], Styles.Tab), Styles.Tab);
                GUI.changed = changed || (active && !current);
                if (active)
                    selected = i;
            }
            GUILayout.Space(4);
            return selected;
        }

        public static string Search(string value, string placeholder = "搜索")
        {
            Rect row = Row(24);
            row.y += 2;
            row.height = 20;
            bool hasText = !string.IsNullOrEmpty(value);
            Rect field = row;
            if (hasText)
            {
                field.xMax -= 24;
            }
            string next = EditorGUI.TextField(field, value ?? string.Empty, EditorStyles.toolbarSearchField);
            if (string.IsNullOrEmpty(next))
            {
                Caption(new Rect(row.x + 18, row.y, row.width - 32, 18), placeholder, MutedLabel);
            }
            else if (hasText && GUI.Button(new Rect(row.xMax - 21, row.y, 21, 19), "×", Styles.Action))
            {
                GUI.FocusControl(null);
                next = string.Empty;
            }
            return next;
        }

        private static Color Tone(MessageType type)
        {
            switch (type)
            {
                case MessageType.Error: return Error;
                case MessageType.Warning: return Warning;
                default: return Accent;
            }
        }

        private static Rect Row(float height) => GUILayoutUtility.GetRect(1f, height, GUILayout.ExpandWidth(true));

        private static void Fill(Rect rect, Color color, float radius = 0f)
        {
            if (Event.current.type == EventType.Repaint && rect.width > 0 && rect.height > 0)
            {
                GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, radius);
            }
        }

        private static float Measure(string value, GUIStyle style) => Mathf.Ceil(style.CalcSize(new GUIContent(value)).x);

        private static GUIContent Fit(Rect rect, string text, GUIStyle style)
        {
            var content = new GUIContent(text);
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text))
            {
                return content;
            }

            Vector2 size = style.CalcSize(content);
            if (size.x > rect.width)
            {
                int end = style.GetCursorStringIndex(new Rect(Vector2.zero, size), content,
                    new Vector2(Mathf.Max(0, rect.width - 16), size.y * 0.5f));
                if (end > 0 && char.IsHighSurrogate(text[end - 1]))
                {
                    end--;
                }
                content.text = text.Substring(0, end) + "…";
                content.tooltip = text;
            }
            return content;
        }

        public static void Caption(Rect rect, string text, GUIStyle style)
        {
            GUI.Label(rect, Fit(rect, text, style), style);
        }
    }
}

#endif
