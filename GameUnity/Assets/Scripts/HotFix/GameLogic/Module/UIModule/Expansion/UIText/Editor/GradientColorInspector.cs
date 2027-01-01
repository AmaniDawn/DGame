#if UNITY_EDITOR

using DGame;
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    public class GradientColorEditor
    {
        private SerializedProperty m_colorTop;
        private SerializedProperty m_colorBottom;
        private SerializedProperty m_colorLeft;
        private SerializedProperty m_colorRight;
        private SerializedProperty m_gradientOffsetVertical;
        private SerializedProperty m_gradientOffsetHorizontal;
        private SerializedProperty m_splitTextGradient;

        private bool m_showVerticalSettings = true;
        private bool m_showHorizontalSettings = true;
        private bool m_showSplitTextGradient = true;
        private Object[] m_targets;

        public void OnEnable(SerializedObject _serializedObject, UIText uiText)
        {
            m_targets = _serializedObject.isEditingMultipleObjects ? _serializedObject.targetObjects : new Object[] { uiText };
            m_colorTop = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_colorTop");
            m_colorBottom = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_colorBottom");
            m_colorLeft = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_colorLeft");
            m_colorRight = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_colorRight");
            m_gradientOffsetVertical = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_gradientOffsetVertical");
            m_gradientOffsetHorizontal = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_gradientOffsetHorizontal");
            m_splitTextGradient = _serializedObject.FindProperty("m_uiTextGradientColorExtend.m_splitTextGradient");
        }

        public void OnDisable()
        {
            m_targets = null;
        }

        public void OnInspectorGUI()
        {
            DGameEditorGUI.Foldout(() => DrawAxis(true), "垂直渐变", ref m_showVerticalSettings);
            DGameEditorGUI.Foldout(() => DrawAxis(false), "水平渐变", ref m_showHorizontalSettings);
            DGameEditorGUI.Feature("逐字渐变", ref m_showSplitTextGradient, m_splitTextGradient, null);
            DrawActionButtons();
        }

        private void DrawAxis(bool vertical)
        {
            var first = vertical ? m_colorTop : m_colorLeft;
            var second = vertical ? m_colorBottom : m_colorRight;
            using (new DGameEditorGUI.LabelWidthScope(38f))
            {
                DrawField(vertical ? "顶部" : "左侧", first);
                DrawField(vertical ? "底部" : "右侧", second);
                DrawField("偏移", vertical ? m_gradientOffsetVertical : m_gradientOffsetHorizontal);
            }

            using var actions = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("交换颜色", DGameEditorGUI.CompactButton))
            {
                CopyColors(first, second, second, first);
            }
            if (GUILayout.Button(vertical ? "复制到水平" : "复制到垂直", DGameEditorGUI.CompactButton))
            {
                if (vertical)
                {
                    CopyColors(m_colorBottom, m_colorTop, m_colorLeft, m_colorRight,
                        m_gradientOffsetVertical, m_gradientOffsetHorizontal);
                }
                else
                {
                    CopyColors(m_colorLeft, m_colorRight, m_colorTop, m_colorBottom,
                        m_gradientOffsetHorizontal, m_gradientOffsetVertical);
                }
            }
        }

        private static void DrawField(string label, SerializedProperty property)
        {
            Rect row = EditorGUILayout.GetControlRect(true, 20f);
            Rect reset = new Rect(row.xMax - 40f, row.y, 40f, row.height);
            row.xMax = reset.x - 4f;
            row.height = EditorGUIUtility.singleLineHeight;
            EditorGUI.PropertyField(row, property, new GUIContent(label));
            if (GUI.Button(reset, "重置", DGameEditorGUI.CompactButton))
            {
                if (property.propertyType == SerializedPropertyType.Color)
                    property.colorValue = Color.white;
                else
                    property.floatValue = 0f;
            }
        }

        // 交换和复制使用每个对象自己的源值。先读完两端，再写入可能重叠的目标。
        private void CopyColors(SerializedProperty first, SerializedProperty second,
            SerializedProperty destinationFirst, SerializedProperty destinationSecond,
            SerializedProperty offset = null, SerializedProperty destinationOffset = null)
        {
            var selection = first.serializedObject;
            selection.ApplyModifiedProperties();
            foreach (var target in m_targets)
            {
                using var current = new SerializedObject(target);
                Color a = current.FindProperty(first.propertyPath).colorValue;
                Color b = current.FindProperty(second.propertyPath).colorValue;
                current.FindProperty(destinationFirst.propertyPath).colorValue = a;
                current.FindProperty(destinationSecond.propertyPath).colorValue = b;
                if (offset != null)
                {
                    current.FindProperty(destinationOffset.propertyPath).floatValue = current.FindProperty(offset.propertyPath).floatValue;
                }
                current.ApplyModifiedProperties();
            }
            selection.SetIsDifferentCacheDirty();
            selection.Update();
        }

        private void DrawActionButtons()
        {
            DGameEditorGUI.Subheading("渐变预设");
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawPreset("蓝天白云", new Color(0.4f, 0.7f, 1f), new Color(0.8f, 0.9f, 1f));
                DrawPreset("火焰效果", Color.yellow, Color.red);
                DrawPreset("霓虹灯", Color.cyan, Color.magenta);
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                DrawPreset("金属质感", new Color(0.8f, 0.8f, 0.9f), new Color(0.3f, 0.3f, 0.4f));
                DrawPreset("自然渐变", new Color(0.2f, 0.8f, 0.3f), new Color(0.1f, 0.4f, 0.2f));
                var blue = new Color(0.2f, 0.5f, 0.8f);
                DrawPreset("单色渐变", blue, blue * 0.6f);
            }

            GUILayout.Space(4f);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("重置所有", DGameEditorGUI.Button))
                {
                    ResetAllSettings();
                }
                if (GUILayout.Button(new GUIContent("应用效果", "立即刷新渐变"), DGameEditorGUI.PrimaryButton))
                {
                    m_colorTop.serializedObject.ApplyModifiedProperties();
                    foreach (UIText text in m_targets)
                    {
                        text.UITextGradientColorExtend?.Refresh();
                    }
                }
            }
        }

        private void ResetAllSettings()
        {
            m_colorTop.colorValue = Color.white;
            m_colorBottom.colorValue = Color.white;
            m_colorLeft.colorValue = Color.white;
            m_colorRight.colorValue = Color.white;
            m_gradientOffsetVertical.floatValue = 0f;
            m_gradientOffsetHorizontal.floatValue = 0f;
            m_splitTextGradient.boolValue = false;
        }

        private void DrawPreset(string name, Color top, Color bottom)
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 20f, DGameEditorGUI.CompactButton, GUILayout.ExpandWidth(true));
            if (GUI.Button(rect, GUIContent.none, DGameEditorGUI.CompactButton))
            {
                m_colorTop.colorValue = top;
                m_colorBottom.colorValue = bottom;
                m_colorLeft.colorValue = Color.white;
                m_colorRight.colorValue = Color.white;
            }

            // 色样直接使用预设的两个端点，不分配临时纹理。
            if (Event.current.type == EventType.Repaint)
            {
                var line = new Rect(rect.x + 6f, rect.center.y - 6f, 10f, 1f);
                for (int y = 0; y < 12; y++, line.y++)
                    EditorGUI.DrawRect(line, Color.Lerp(top, bottom, y / 11f));
            }
            rect.xMin += 20f;
            DGameEditorGUI.Caption(rect, name, EditorStyles.miniLabel);
        }
    }
}

#endif
