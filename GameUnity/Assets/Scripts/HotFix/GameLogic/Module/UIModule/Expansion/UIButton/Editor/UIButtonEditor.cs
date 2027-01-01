#if UNITY_EDITOR

using DGame;
using UnityEditor;
using UnityEditor.UI;
using UnityEngine;

namespace GameLogic
{
    [CustomEditor(typeof(UIButton), true)]
    [CanEditMultipleObjects]
    public class UIButtonEditor : ButtonEditor
    {
        // 折叠布局控制字段
        private bool m_clickProtectPanelOpen = false;
        private bool m_clickScalePanelOpen = true;
        private bool m_longPressPanelOpen = false;
        private bool m_doubleClickPanelOpen = false;
        private bool m_clickSoundPanelOpen = true;

        // 连点保护模式
        private SerializedProperty m_isUseClickProtect;
        private SerializedProperty m_protectTime;
        private SerializedProperty m_isShowProtectText;
        private SerializedProperty m_protectText;

        // 点击缩放
        private SerializedProperty m_isUseClickScale;
        private SerializedProperty m_clickScaleTime;
        private SerializedProperty m_clickRecoverTime;
        private SerializedProperty m_normalScale;
        private SerializedProperty m_clickScale;
        private SerializedProperty m_isUseDoTween;
        private SerializedProperty m_reboundEffect;
        private SerializedProperty m_childList;

        // 长按
        private SerializedProperty m_isUseLongPress;
        private SerializedProperty m_pressDuration;
        private SerializedProperty m_isLoopLongPress;
        private SerializedProperty m_interval;
        private SerializedProperty m_onLongPressEvent;

        // 双击
        private SerializedProperty m_isUseDoubleClick;
        private SerializedProperty m_clickInterval;
        private SerializedProperty m_onDoubleClickEvent;

        // 点击音效
        private SerializedProperty m_isUseClickSound;
        private SerializedProperty m_clickSoundID;

        protected override void OnEnable()
        {
            base.OnEnable();
            // 折叠布局控制字段
            m_clickProtectPanelOpen = EditorPrefs.GetBool("UIButton.m_clickProtectPanelOpen", m_clickProtectPanelOpen);
            m_clickScalePanelOpen = EditorPrefs.GetBool("UIButton.m_clickScalePanelOpen", m_clickScalePanelOpen);
            m_longPressPanelOpen = EditorPrefs.GetBool("UIButton.m_longPressPanelOpen", m_longPressPanelOpen);
            m_doubleClickPanelOpen = EditorPrefs.GetBool("UIButton.m_doubleClickPanelOpen", m_doubleClickPanelOpen);
            m_clickSoundPanelOpen = EditorPrefs.GetBool("UIButton.m_clickSoundPanelOpen", m_clickSoundPanelOpen);

            // 连点保护模式
            {
                m_isUseClickProtect = serializedObject.FindProperty("m_uiButtonClickProtect.m_isUseClickProtect");
                m_protectTime = serializedObject.FindProperty("m_uiButtonClickProtect.m_protectTime");
                m_isShowProtectText = serializedObject.FindProperty("m_uiButtonClickProtect.m_isShowProtectText");
                m_protectText = serializedObject.FindProperty("m_uiButtonClickProtect.m_protectText");
            }

            // 点击缩放
            {
                m_isUseClickScale = serializedObject.FindProperty("m_uiButtonClickScale.m_isUseClickScale");
                m_normalScale = serializedObject.FindProperty("m_uiButtonClickScale.m_normalScale");
                m_clickScale = serializedObject.FindProperty("m_uiButtonClickScale.m_clickScale");
                m_clickScaleTime = serializedObject.FindProperty("m_uiButtonClickScale.m_clickScaleTime");
                m_clickRecoverTime = serializedObject.FindProperty("m_uiButtonClickScale.m_clickRecoverTime");
                m_isUseDoTween = serializedObject.FindProperty("m_uiButtonClickScale.m_isUseDoTween");
                m_reboundEffect = serializedObject.FindProperty("m_uiButtonClickScale.m_reboundEffect");
                m_childList = serializedObject.FindProperty("m_uiButtonClickScale.m_childList");
            }

            // 长按
            {
                m_isUseLongPress = serializedObject.FindProperty("m_uiButtonLongPress.m_isUseLongPress");
                m_pressDuration = serializedObject.FindProperty("m_uiButtonLongPress.m_pressDuration");
                m_isLoopLongPress = serializedObject.FindProperty("m_uiButtonLongPress.m_isLoopLongPress");
                m_interval = serializedObject.FindProperty("m_uiButtonLongPress.m_interval");
                m_onLongPressEvent = serializedObject.FindProperty("m_uiButtonLongPress.m_onLongPressEvent");
            }

            // 双击
            {
                m_isUseDoubleClick = serializedObject.FindProperty("m_uiButtonDoubleClick.m_isUseDoubleClick");
                m_clickInterval = serializedObject.FindProperty("m_uiButtonDoubleClick.m_clickInterval");
                m_onDoubleClickEvent = serializedObject.FindProperty("m_uiButtonDoubleClick.m_onDoubleClickEvent");
            }

            // 点击音效
            {
                m_isUseClickSound = serializedObject.FindProperty("m_uiButtonClickSound.m_isUseClickSound");
                m_clickSoundID = serializedObject.FindProperty("m_uiButtonClickSound.m_clickSoundID");
            }
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using var page = DGameEditorGUI.Page(true);
            int count = (m_isUseClickScale.boolValue ? 1 : 0) + (m_isUseClickProtect.boolValue ? 1 : 0)
                        + (m_isUseLongPress.boolValue ? 1 : 0) + (m_isUseDoubleClick.boolValue ? 1 : 0)
                        + (m_isUseClickSound.boolValue ? 1 : 0);
            DGameEditorGUI.Header("扩展按钮", serializedObject.isEditingMultipleObjects ? $"已选 {targets.Length} 项" : $"交互 {count} / 5");
            using (new DGameEditorGUI.LabelWidthScope(EditorGUIUtility.currentViewWidth < 380f ? 94f : EditorGUIUtility.labelWidth))
            {
                UIButtonGUI();
            }
            serializedObject.ApplyModifiedProperties();
            using (DGameEditorGUI.Panel("按钮与事件"))
            using (new DGameEditorGUI.LabelWidthScope(Mathf.Max(EditorGUIUtility.labelWidth, 122f)))
            {
                base.OnInspectorGUI();
            }
        }

        private void UIButtonGUI()
        {
            var previous = (m_clickProtectPanelOpen, m_clickScalePanelOpen, m_longPressPanelOpen,
                m_doubleClickPanelOpen, m_clickSoundPanelOpen);
            UIButtonDrawEditor.DrawClickScaleGUI("点击缩放", ref m_clickScalePanelOpen, m_isUseClickScale, m_normalScale,
                m_clickScale, m_clickScaleTime, m_clickRecoverTime, m_isUseDoTween, m_reboundEffect, m_childList);
            UIButtonDrawEditor.DrawClickProtectGUI("连点保护", ref m_clickProtectPanelOpen, m_isUseClickProtect,
                m_protectTime, m_isShowProtectText, m_protectText);
            UIButtonDrawEditor.DrawLongPressGUI("长按", ref m_longPressPanelOpen, m_isUseLongPress,
                m_pressDuration, m_isLoopLongPress, m_interval, m_onLongPressEvent);
            UIButtonDrawEditor.DrawDoubleClickGUI("双击", ref m_doubleClickPanelOpen, m_isUseDoubleClick,
                m_clickInterval, m_onDoubleClickEvent);
            UIButtonDrawEditor.DrawClickSoundGUI("点击音效", ref m_clickSoundPanelOpen, m_isUseClickSound,
                m_clickSoundID);

            if (previous != (m_clickProtectPanelOpen, m_clickScalePanelOpen, m_longPressPanelOpen,
                m_doubleClickPanelOpen, m_clickSoundPanelOpen))
            {
                EditorPrefs.SetBool("UIButton.m_clickProtectPanelOpen", m_clickProtectPanelOpen);
                EditorPrefs.SetBool("UIButton.m_clickScalePanelOpen", m_clickScalePanelOpen);
                EditorPrefs.SetBool("UIButton.m_longPressPanelOpen", m_longPressPanelOpen);
                EditorPrefs.SetBool("UIButton.m_doubleClickPanelOpen", m_doubleClickPanelOpen);
                EditorPrefs.SetBool("UIButton.m_clickSoundPanelOpen", m_clickSoundPanelOpen);
            }
        }
    }
}

#endif
