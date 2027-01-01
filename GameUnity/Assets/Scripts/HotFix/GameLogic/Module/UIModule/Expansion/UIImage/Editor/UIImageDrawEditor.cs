#if UNITY_EDITOR

using DGame;
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    public class UIImageDrawEditor
    {
        [MenuItem("GameObject/UI/UIImage", priority = 32)]
        public static void CreateUIImage(MenuCommand command = null)
        {
            var parent = command?.context as GameObject ?? Selection.activeGameObject;
            GameObject imageObject = ObjectFactory.CreateGameObject("UIImage", typeof(RectTransform), typeof(UIImage));
            UIImage uiImage = imageObject.GetComponent<UIImage>();
            UnityEditorUtil.ResetInCanvasFor(uiImage.rectTransform, parent);
            uiImage.rectTransform.localPosition = Vector3.zero;
            uiImage.raycastTarget = false;

            GameObject undoTarget = uiImage.transform.parent == null ? imageObject : uiImage.transform.parent.gameObject;
            Undo.RegisterFullObjectHierarchyUndo(undoTarget, string.Empty);
            Undo.SetCurrentGroupName($"Create {imageObject.name}");
            Selection.activeGameObject = imageObject;
        }

        #region 图片不规则形状

        public static void DrawImageMaskGUI(string title, ref bool isPanelOpen, SerializedProperty isUseImageMask,
            SerializedProperty fillPercent, SerializedProperty fill, SerializedProperty ringWidth,
            SerializedProperty segement, SerializedProperty isUsePercentVert, SerializedProperty verticesDistances, SerializedProperty rotation, SerializedProperty isUseRoundedCorner)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseImageMask, () =>
            {
                EditorGUILayout.PropertyField(rotation, new GUIContent("旋转角度"));
                EditorGUILayout.PropertyField(fillPercent, new GUIContent("填充比例"));
                EditorGUILayout.PropertyField(fill, new GUIContent("填满图形"));
                if (!fill.boolValue)
                    EditorGUILayout.PropertyField(ringWidth, new GUIContent("圆环宽度"));

                EditorGUILayout.PropertyField(segement, new GUIContent("顶点数量"));
                EditorGUILayout.PropertyField(isUsePercentVert, new GUIContent("按比例调整"));
                if (isUsePercentVert.boolValue)
                {
                    using var indent = new EditorGUI.IndentLevelScope();
                    EditorGUILayout.PropertyField(verticesDistances, new GUIContent("顶点距离"), true);
                }
            }, segement.hasMultipleDifferentValues ? null : $"{segement.intValue} 个顶点", isUseRoundedCorner);
        }

        #endregion

        #region 圆角

        public static void DrawImageRoundedCornersGUI(string title, ref bool isPanelOpen, SerializedProperty isUseRoundedCorner,
            SerializedProperty radius, SerializedProperty triangleNum, SerializedProperty isUseImageMask)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseRoundedCorner, () =>
            {
                EditorGUILayout.PropertyField(radius, new GUIContent("圆角半径"));
                EditorGUILayout.PropertyField(triangleNum, new GUIContent("三角形数", "每个圆角使用的三角形数量"));
            }, radius.hasMultipleDifferentValues ? null : $"半径 {radius.floatValue:0.##}", isUseImageMask);
        }

        #endregion

        #region 多边形

        public static void DrawImagePolygonGUI(string title, ref bool isPanelOpen, SerializedProperty isUsePolygon,
            SerializedProperty texture, SerializedProperty fill, SerializedProperty sides, SerializedProperty rotation,
            SerializedProperty verticesDistances, SerializedProperty size, SerializedProperty fillPercent, SerializedProperty ringWidth,
            SerializedProperty segement,SerializedProperty isUseImageMask, SerializedProperty isUseRoundedCorner)
        {
            UnityEditorUtil.LayoutFrameBox(() =>
            {
                EditorGUILayout.PropertyField(isUsePolygon, new GUIContent("开启多边形图形"));
                if (isUsePolygon.boolValue)
                {
                    EditorGUI.indentLevel++;
                    EditorGUILayout.PropertyField(texture, new GUIContent("贴图"));
                    EditorGUILayout.PropertyField(fill, new GUIContent("是否填充"));
                    EditorGUILayout.PropertyField(rotation, new GUIContent("旋转"));
                    EditorGUILayout.PropertyField(size, new GUIContent("大小"));
                    EditorGUILayout.PropertyField(sides, new GUIContent("边数"));
                    EditorGUILayout.PropertyField(verticesDistances, new GUIContent("顶点数量"));
                    EditorGUILayout.PropertyField(fillPercent, new GUIContent("填充比例"));
                    if (!fill.boolValue)
                    {
                        EditorGUILayout.PropertyField(ringWidth, new GUIContent("圆环的宽度"));
                    }
                    EditorGUILayout.PropertyField(segement, new GUIContent("图形角的个数"));
                    EditorGUI.indentLevel--;

                    if (isUseImageMask.boolValue)
                    {
                        isUseImageMask.boolValue = false;
                    }
                    if (isUseRoundedCorner.boolValue)
                    {
                        isUseRoundedCorner.boolValue = false;
                    }
                }
            }, title, ref isPanelOpen, true);
        }

        #endregion

        #region Mirror

        public static void DrawImageMirrorGUI(string title, ref bool isPanelOpen, SerializedProperty isUseMirror,
            SerializedProperty mirrorType)
        {
            DGameEditorGUI.Feature(title, ref isPanelOpen, isUseMirror, () =>
            {
                EditorGUILayout.PropertyField(mirrorType, new GUIContent("镜像方向"));
            });
        }

        #endregion
    }
}

#endif
