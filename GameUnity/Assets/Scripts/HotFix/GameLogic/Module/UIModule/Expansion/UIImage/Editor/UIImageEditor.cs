#if UNITY_EDITOR

using DGame;
using UnityEditor;
using UnityEditor.UI;
using UnityEngine;

namespace GameLogic
{
    [CustomEditor(typeof(UIImage), true)]
    [CanEditMultipleObjects]
    public class UIImageEditor : ImageEditor
    {
        private bool m_isImageMaskPanelOpen = false;
        private bool m_isImageRoundedCornersPanelOpen = false;
        private bool m_isImageMirrorPanelOpen = false;

        // 不规则图形
        private SerializedProperty m_isUseMaskImage;
        private SerializedProperty m_fillPercent;
        private SerializedProperty m_fill;
        private SerializedProperty m_ringWidth;
        private SerializedProperty m_segements;
        private SerializedProperty m_verticesDistances;
        private SerializedProperty m_isUsePercentVert;
        private SerializedProperty m_rotation;

        // 圆角
        private SerializedProperty m_isUseRoundedCorners;
        private SerializedProperty m_radius;
        private SerializedProperty m_triangleNum;

        // Mirror
        private SerializedProperty m_isUseImageMirror;
        private SerializedProperty m_mirrorType;

        protected override void OnEnable()
        {
            base.OnEnable();

            foreach (UIImage image in targets)
                image.UIImageMirrorExtend.Initialize(image);

            m_isImageMaskPanelOpen = EditorPrefs.GetBool("UIImage.m_isImageMaskPanelOpen", m_isImageMaskPanelOpen);
            m_isImageRoundedCornersPanelOpen = EditorPrefs.GetBool("UIImage.m_isImageRoundedCornersPanelOpen", m_isImageRoundedCornersPanelOpen);
            m_isImageMirrorPanelOpen = EditorPrefs.GetBool("UIImage.m_isImageMirrorPanelOpen", m_isImageMirrorPanelOpen);

            // 不规则图形
            {
                m_segements = serializedObject.FindProperty("m_uiImageMaskExtend.m_segements");
                m_isUseMaskImage = serializedObject.FindProperty("m_uiImageMaskExtend.m_isUseMaskImage");
                m_fillPercent = serializedObject.FindProperty("m_uiImageMaskExtend.m_fillPercent");
                m_fill = serializedObject.FindProperty("m_uiImageMaskExtend.m_fill");
                m_ringWidth = serializedObject.FindProperty("m_uiImageMaskExtend.m_ringWidth");
                m_verticesDistances = serializedObject.FindProperty("m_uiImageMaskExtend.m_verticesDistances");
                m_isUsePercentVert = serializedObject.FindProperty("m_uiImageMaskExtend.m_isUsePercentVert");
                m_rotation = serializedObject.FindProperty("m_uiImageMaskExtend.m_rotation");
            }

            // 圆角
            {
                m_isUseRoundedCorners = serializedObject.FindProperty("m_uiImageRoundedCornersExtend.m_isUseRoundedCorners");
                m_radius = serializedObject.FindProperty("m_uiImageRoundedCornersExtend.m_radius");
                m_triangleNum = serializedObject.FindProperty("m_uiImageRoundedCornersExtend.m_triangleNum");
            }

            // Mirror
            {
                m_isUseImageMirror = serializedObject.FindProperty("m_uiImageMirrorExtend.m_isUseImageMirror");
                m_mirrorType = serializedObject.FindProperty("m_uiImageMirrorExtend.m_mirrorType");
            }
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            using var page = DGameEditorGUI.Page(true);
            int count = (m_isUseMaskImage.boolValue ? 1 : 0) + (m_isUseRoundedCorners.boolValue ? 1 : 0)
                        + (m_isUseImageMirror.boolValue ? 1 : 0);
            DGameEditorGUI.Header("扩展图片", serializedObject.isEditingMultipleObjects ? $"已选 {targets.Length} 项" : $"效果 {count} / 3");
            using (new DGameEditorGUI.LabelWidthScope(EditorGUIUtility.currentViewWidth < 380f ? 86f : EditorGUIUtility.labelWidth))
            {
                UIImageGUI();
            }
            serializedObject.ApplyModifiedProperties();
            using (DGameEditorGUI.Panel("图像与交互"))
            {
                base.OnInspectorGUI();
            }
        }

        private void UIImageGUI()
        {
            var previous = (m_isImageMaskPanelOpen, m_isImageRoundedCornersPanelOpen, m_isImageMirrorPanelOpen);
            UIImageDrawEditor.DrawImageMaskGUI("不规则图形", ref m_isImageMaskPanelOpen, m_isUseMaskImage, m_fillPercent,
                m_fill, m_ringWidth, m_segements, m_isUsePercentVert, m_verticesDistances, m_rotation,
                m_isUseRoundedCorners);
            UIImageDrawEditor.DrawImageRoundedCornersGUI("圆角图形", ref m_isImageRoundedCornersPanelOpen,
                m_isUseRoundedCorners, m_radius, m_triangleNum, m_isUseMaskImage);
            UIImageDrawEditor.DrawImageMirrorGUI("图片镜像", ref m_isImageMirrorPanelOpen, m_isUseImageMirror, m_mirrorType);

            if (previous != (m_isImageMaskPanelOpen, m_isImageRoundedCornersPanelOpen, m_isImageMirrorPanelOpen))
            {
                EditorPrefs.SetBool("UIImage.m_isImageMaskPanelOpen", m_isImageMaskPanelOpen);
                EditorPrefs.SetBool("UIImage.m_isImageRoundedCornersPanelOpen", m_isImageRoundedCornersPanelOpen);
                EditorPrefs.SetBool("UIImage.m_isImageMirrorPanelOpen", m_isImageMirrorPanelOpen);
            }
        }
    }
}

#endif
