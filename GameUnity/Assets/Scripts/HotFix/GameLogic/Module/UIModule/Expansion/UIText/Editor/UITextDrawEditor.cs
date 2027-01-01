#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using DGame;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    public static class UITextDrawEditor
    {
        [MenuItem("GameObject/UI/UIText", priority = 31)]
        public static void CreateUIText(MenuCommand command = null)
        {
            var parent = command?.context as GameObject ?? Selection.activeGameObject;
            GameObject textObject = ObjectFactory.CreateGameObject("UIText", typeof(RectTransform), typeof(UIText));
            UIText uiText = textObject.GetComponent<UIText>();
            UnityEditorUtil.ResetInCanvasFor(uiText.rectTransform, parent);
            uiText.text = "UIText";
            uiText.color = Color.black;
            uiText.fontSize = 24;
            uiText.raycastTarget = false;
            uiText.rectTransform.sizeDelta = new Vector2(200, 50);
            uiText.alignment = TextAnchor.MiddleCenter;
            uiText.rectTransform.localPosition = Vector3.zero;

            GameObject undoTarget = uiText.transform.parent == null ? textObject : uiText.transform.parent.gameObject;
            Undo.RegisterFullObjectHierarchyUndo(undoTarget, string.Empty);
            Undo.SetCurrentGroupName($"Create {textObject.name}");
            Selection.activeGameObject = textObject;
        }

        public static void DrawTextSpacingGUI(string title, ref bool isPanelOpen, SerializedProperty isUseTextSpacing,
            SerializedProperty textSpacing)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseTextSpacing,
                () => EditorGUILayout.PropertyField(textSpacing, new GUIContent("间距")));
        }

        private static readonly GUIContent[] s_colorFilterTypes = { new GUIContent("相加"), new GUIContent("叠加") };

        public static void DrawTextVertexColorGUI(string title, ref bool isPanelOpen, SerializedProperty isUseVertexColor,
            SerializedProperty colorFilterType, SerializedProperty vertexTopLeftColor, SerializedProperty vertexTopRightColor,
            SerializedProperty vertexBottomLeftColor, SerializedProperty vertexBottomRightColor, SerializedProperty vertexColorOffset)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseVertexColor, () =>
            {
                DrawCornerColors(vertexTopLeftColor, vertexTopRightColor, vertexBottomLeftColor, vertexBottomRightColor);
                Rect row = EditorGUILayout.GetControlRect();
                var label = new GUIContent("混合模式");
                using (new EditorGUI.PropertyScope(row, label, colorFilterType))
                {
                    EditorGUI.BeginChangeCheck();
                    int index = EditorGUI.Popup(row, label, colorFilterType.enumValueIndex, s_colorFilterTypes);
                    if (EditorGUI.EndChangeCheck())
                    {
                        colorFilterType.enumValueIndex = index;
                    }
                }

                // 分轴编辑，避免多选时用首个对象的另一轴覆盖其余对象。
                EditorGUILayout.Slider(vertexColorOffset.FindPropertyRelative("x"), -1f, 1f, new GUIContent("水平偏移"));
                EditorGUILayout.Slider(vertexColorOffset.FindPropertyRelative("y"), -1f, 1f, new GUIContent("垂直偏移"));
            });
        }

        public static void DrawTextShadowGUI(string title, ref bool isPanelOpen, SerializedProperty isUseTextShadow,
            SerializedProperty topLeftColor, SerializedProperty topRightColor, SerializedProperty bottomLeftColor,
            SerializedProperty bottomRightColor, SerializedProperty effectDistance)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseTextShadow, () =>
            {
                DrawCornerColors(topLeftColor, topRightColor, bottomLeftColor, bottomRightColor);
                EditorGUILayout.PropertyField(effectDistance, new GUIContent("阴影偏移"));
            });
        }

        private static void DrawCornerColors(SerializedProperty topLeft, SerializedProperty topRight,
            SerializedProperty bottomLeft, SerializedProperty bottomRight)
        {
            using var labels = new DGameEditorGUI.LabelWidthScope(32f);
            DrawColorRow("左上", topLeft, "右上", topRight);
            DrawColorRow("左下", bottomLeft, "右下", bottomRight);
        }

        private static void DrawColorRow(string leftLabel, SerializedProperty left, string rightLabel, SerializedProperty right)
        {
            Rect cell = EditorGUILayout.GetControlRect();
            cell.width = (cell.width - 8f) * 0.5f;
            EditorGUI.PropertyField(cell, left, new GUIContent(leftLabel));
            cell.x += cell.width + 8f;
            EditorGUI.PropertyField(cell, right, new GUIContent(rightLabel));
        }

        public static void DrawTextOutLineGUI(string title, ref bool isPanelOpen, SerializedProperty isUseTextOutLine,
            SerializedProperty outLineColor, SerializedProperty outLineWidth, SerializedProperty alpha)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseTextOutLine, () =>
            {
                EditorGUILayout.PropertyField(alpha, new GUIContent("透明度"));
                EditorGUILayout.PropertyField(outLineWidth, new GUIContent("宽度"));
                EditorGUILayout.PropertyField(outLineColor, new GUIContent("颜色"));
            });
        }

        public static void DrawTextBestFitGUI(string title, ref bool isPanelOpen, SerializedProperty isUseTextBestFit,
            SerializedProperty resizeTextForBestFit)
        {
            if (resizeTextForBestFit.boolValue && !resizeTextForBestFit.hasMultipleDifferentValues)
            {
                DGameEditorGUI.Feature(title, ref isPanelOpen, isUseTextBestFit, null);
            }
        }

        public static void DrawTextGradientColorGUI(string title, ref bool isPanelOpen,
            SerializedProperty isUseGradientColor, GradientColorEditor gradientColorEditor)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseGradientColor, () => gradientColorEditor?.OnInspectorGUI());
        }

        public static void DrawTextCircleGUI(string title, ref bool isPanelOpen, SerializedProperty useTextCircle,
            SerializedProperty radius, SerializedProperty spaceCoff, SerializedProperty angleOffset)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, useTextCircle, () =>
            {
                EditorGUILayout.PropertyField(radius, new GUIContent("半径"));
                EditorGUILayout.PropertyField(spaceCoff, new GUIContent("间距系数"));
                EditorGUILayout.PropertyField(angleOffset, new GUIContent("起始角度"));
            });
        }

        private static Vector2 s_fontScrollPosition;
        private static GUIStyle s_fontPreview;

        public static void DrawTextFontsGUI(string title, ref bool isPanelOpen, Text text, List<Font> fonts, Action<Font> onClick)
        {
            if (fonts == null || fonts.Count == 0)
            {
                return;
            }

            Font selected = text != null ? text.font : null;
            string detail = text == null ? "多种字体" : selected != null ? selected.name : "未设置";
            DGameEditorGUI.Foldout(() => DrawFontGrid(fonts, onClick, selected), title, ref isPanelOpen, detail);
        }

        private static void DrawFontGrid(List<Font> fonts, Action<Font> onClick, Font selected)
        {
            const int maxRows = 4;
            const float gap = 4f;
            const float height = 26f;
            int columns = Mathf.Clamp(Mathf.FloorToInt((EditorGUIUtility.currentViewWidth - 68f) / 120f), 1, fonts.Count);
            int rows = (fonts.Count + columns - 1) / columns;
            if (rows > maxRows)
            {
                s_fontScrollPosition = EditorGUILayout.BeginScrollView(s_fontScrollPosition, GUILayout.Height(maxRows * (height + gap)));
            }

            s_fontPreview ??= new GUIStyle { fontSize = 13, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip };
            for (int start = 0; start < fonts.Count; start += columns)
            {
                Rect row = EditorGUILayout.GetControlRect(false, height);
                float width = (row.width - (columns - 1) * gap) / columns;
                for (int column = 0; column < columns && start + column < fonts.Count; column++)
                {
                    Font font = fonts[start + column];
                    if (font == null)
                    {
                        continue;
                    }

                    Rect cell = new Rect(row.x + column * (width + gap), row.y, width, height);
                    GUIStyle button = font == selected ? DGameEditorGUI.PrimaryButton : DGameEditorGUI.Button;
                    if (GUI.Button(cell, new GUIContent(string.Empty, font.name), button))
                    {
                        onClick?.Invoke(font);
                    }

                    // 只替换字体预览，不修改共用按钮样式。长名称可悬停查看。
                    s_fontPreview.font = font;
                    s_fontPreview.normal.textColor = button.normal.textColor;
                    cell.xMin += 5f;
                    cell.xMax -= 5f;
                    DGameEditorGUI.Caption(cell, font.name, s_fontPreview);
                }
            }
            s_fontPreview.font = null;

            if (rows > maxRows)
            {
                EditorGUILayout.EndScrollView();
            }
        }
    }
}

#endif
