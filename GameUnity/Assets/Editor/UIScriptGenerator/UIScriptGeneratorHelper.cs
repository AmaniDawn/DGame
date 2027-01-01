using System;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    public class UIScriptGeneratorHelper : EditorWindow
    {
        private string m_searchText = string.Empty;
        private Vector2 m_scrollPosition;

        [MenuItem("GameObject/ScriptGenerator/About", priority = 88)]
        public static void ShowAboutWindow()
        {
            var window = GetWindow<UIScriptGeneratorHelper>();
            window.titleContent = new GUIContent("UI 节点前缀", EditorGUIUtility.IconContent("_Help").image);
            window.minSize = new Vector2(320, 240);
        }

        private void OnGUI()
        {
            using var page = DGameEditorGUI.Page();
            var rules = UIScriptGeneratorSettings.GetScriptGenerateRulers();
            DGameEditorGUI.Header("UI 节点前缀", $"{rules?.Count ?? 0} 条规则");
            using var panel = DGameEditorGUI.Panel("匹配顺序", "点击前缀或类型复制");
            if (rules == null || rules.Count == 0)
            {
                DGameEditorGUI.Note("尚未配置 UI 生成规则。", MessageType.Warning);
                return;
            }

            string search = DGameEditorGUI.Search(m_searchText, "搜索节点前缀或组件类型");
            if (search != m_searchText)
            {
                m_searchText = search;
                m_scrollPosition = Vector2.zero;
            }

            using var scroll = new EditorGUILayout.ScrollViewScope(m_scrollPosition);
            m_scrollPosition = scroll.scrollPosition;
            DrawRow("序号", "节点前缀", "组件类型", true);
            bool found = false;
            for (int i = 0; i < rules.Count; i++)
            {
                var rule = rules[i];
                string prefix = rule?.uiElementRegex ?? string.Empty;
                string component = rule?.componentName.ToString() ?? string.Empty;
                if (prefix.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                    component.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                // 保留生成器的首次匹配顺序和配置中的原始序号。
                DrawRow((i + 1).ToString(), prefix, component);
                found = true;
            }
            if (!found)
            {
                DGameEditorGUI.Note("没有匹配的前缀或组件类型。");
            }
        }

        private void DrawRow(string order, string prefix, string component, bool header = false)
        {
            const float gap = 3f;
            Rect row = GUILayoutUtility.GetRect(1f, 23f, GUILayout.ExpandWidth(true));
            var number = new Rect(row.x, row.y, 25f, row.height);
            float prefixWidth = Mathf.Round(Mathf.Max(0f, row.width - number.width - gap) * 0.41f);
            var prefixRect = new Rect(number.xMax, row.y, prefixWidth, row.height);
            DGameEditorGUI.Caption(number, order, DGameEditorGUI.MutedLabel);
            DrawCell(prefixRect, prefix, header);
            DrawCell(new Rect(prefixRect.xMax + gap, row.y, row.xMax - prefixRect.xMax - gap, row.height), component, header);
            if (header)
            {
                EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), DGameEditorGUI.Line);
            }
        }

        private void DrawCell(Rect rect, string value, bool header)
        {
            if (header || string.IsNullOrEmpty(value))
            {
                DGameEditorGUI.Caption(rect, header ? value : "—", DGameEditorGUI.MutedLabel);
                return;
            }

            DGameEditorGUI.Caption(rect, value, EditorStyles.label);
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                EditorGUIUtility.systemCopyBuffer = value;
                ShowNotification(new GUIContent($"已复制 {value}"), 0.5);
            }
        }
    }
}
