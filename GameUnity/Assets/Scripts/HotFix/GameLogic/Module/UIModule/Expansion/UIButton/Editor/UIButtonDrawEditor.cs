#if UNITY_EDITOR

using DGame;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    public static class UIButtonDrawEditor
    {
        [MenuItem("GameObject/UI/UIButton", priority = 30)]
        public static void CreateUIButton(MenuCommand command = null)
        {
            var parent = command?.context as GameObject ?? Selection.activeGameObject;
            // 创建 UIButton 物体
            GameObject buttonObject = ObjectFactory.CreateGameObject("UIButton", typeof(RectTransform), typeof(UIImage), typeof(UIButton));
            UIButton uiBtn = buttonObject.GetComponent<UIButton>();
            UnityEditorUtil.ResetInCanvasFor(uiBtn.rectTransform, parent);
            uiBtn.transition = Selectable.Transition.None;
            // Navigation btnNavigation = uiBtn.navigation;
            // btnNavigation.mode = Navigation.Mode.None;
            // uiBtn.navigation = btnNavigation;

            GameObject textObject = ObjectFactory.CreateGameObject("Text", typeof(RectTransform), typeof(UIText));
            UIText uiText = textObject.GetComponent<UIText>();
            Undo.SetTransformParent(uiText.transform, uiBtn.rectTransform, string.Empty);
            uiText.transform.localPosition = Vector3.zero;
            uiText.transform.localRotation = Quaternion.identity;
            uiText.transform.localScale = Vector3.one;
            uiText.color = Color.black;
            uiText.fontSize = 24;
            uiText.alignment = TextAnchor.MiddleCenter;
            uiText.raycastTarget = false;
            uiText.supportRichText = false;
            uiText.text = "UI Button";
            RectTransform textRect = uiText.GetComponent<RectTransform>();
            textRect.anchorMax = Vector2.one;
            textRect.anchorMin = Vector2.zero;
            textRect.sizeDelta = Vector2.zero;
            uiBtn.rectTransform.sizeDelta = new Vector2(163, 50);
            uiBtn.rectTransform.localPosition = Vector3.zero;

            GameObject undoTarget = uiBtn.transform.parent == null ? buttonObject : uiBtn.transform.parent.gameObject;
            Undo.RegisterFullObjectHierarchyUndo(undoTarget, string.Empty);
            Undo.SetCurrentGroupName($"Create {buttonObject.name}");
            Selection.activeGameObject = buttonObject;
        }

        #region 开启连点保护模式

        public static void DrawClickProtectGUI(string title, ref bool isPanelOpen, SerializedProperty isUseClickProtect,
            SerializedProperty protectTime, SerializedProperty isShowProtectText, SerializedProperty protectText)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseClickProtect, () =>
            {
                EditorGUILayout.PropertyField(protectTime, new GUIContent("保护时长（秒）"));
                EditorGUILayout.PropertyField(isShowProtectText, new GUIContent("显示倒计时"));
                if (isShowProtectText.boolValue)
                    EditorGUILayout.PropertyField(protectText, new GUIContent("倒计时文本"));
            }, protectTime.hasMultipleDifferentValues ? null : $"{protectTime.floatValue:0.###} 秒");
        }

        #endregion

        #region 开启点击缩放模式

        public static void DrawClickScaleGUI(string title, ref bool isPanelOpen, SerializedProperty isUseClickScale,
            SerializedProperty normalScale, SerializedProperty clickScale, SerializedProperty clickScaleTime,
            SerializedProperty clickRecoverTime, SerializedProperty isUseDoTween, SerializedProperty reboundEffect,
            SerializedProperty childList)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseClickScale, () =>
            {
                EditorGUILayout.PropertyField(normalScale, new GUIContent("默认缩放"));
                EditorGUILayout.PropertyField(clickScale, new GUIContent("按下缩放"));
                EditorGUILayout.PropertyField(clickScaleTime, new GUIContent("缩放时间（秒）"));
                EditorGUILayout.PropertyField(clickRecoverTime, new GUIContent("恢复时间（秒）"));
                EditorGUILayout.PropertyField(isUseDoTween, new GUIContent("使用 DOTween"));
                EditorGUILayout.PropertyField(reboundEffect, new GUIContent("回弹效果"));
                using var indent = new EditorGUI.IndentLevelScope();
                EditorGUILayout.PropertyField(childList, new GUIContent("同步缩放节点"), true);
            }, clickScaleTime.hasMultipleDifferentValues ? null : $"{clickScaleTime.floatValue:0.###} 秒");
        }

        #endregion

        #region 开启长按模式

        public static void DrawLongPressGUI(string title, ref bool isPanelOpen, SerializedProperty isUseLongPress,
            SerializedProperty pressDuration, SerializedProperty isLoopLongPress, SerializedProperty interval,
            SerializedProperty onLongPressEvent)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseLongPress, () =>
            {
                EditorGUILayout.PropertyField(pressDuration, new GUIContent("触发时间（秒）"));
                EditorGUILayout.PropertyField(isLoopLongPress, new GUIContent("循环触发"));
                if (isLoopLongPress.boolValue)
                    EditorGUILayout.PropertyField(interval, new GUIContent("循环间隔（秒）"));
                EditorGUILayout.PropertyField(onLongPressEvent, new GUIContent("长按回调"), true);
            }, pressDuration.hasMultipleDifferentValues ? null : $"{pressDuration.floatValue:0.###} 秒");
        }

        #endregion

        #region 开启双击模式

        public static void DrawDoubleClickGUI(string title, ref bool isPanelOpen, SerializedProperty isUseDoubleClick,
            SerializedProperty clickInterval, SerializedProperty onDoubleClockEvent)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseDoubleClick, () =>
            {
                EditorGUILayout.PropertyField(clickInterval, new GUIContent("有效间隔（秒）"));
                EditorGUILayout.PropertyField(onDoubleClockEvent, new GUIContent("双击回调"), true);
            }, clickInterval.hasMultipleDifferentValues ? null : $"{clickInterval.floatValue:0.###} 秒");
        }

        #endregion

        #region 开启点击音效

        public static void DrawClickSoundGUI(string title, ref bool isPanelOpen, SerializedProperty isUseClickSound,
            SerializedProperty clickSoundID)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseClickSound, () =>
            {
                EditorGUILayout.PropertyField(clickSoundID, new GUIContent("音效 ID"));
            }, clickSoundID.hasMultipleDifferentValues ? null : $"ID {clickSoundID.intValue}");
        }

        #endregion
    }
}

#endif
