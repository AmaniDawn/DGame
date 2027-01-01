#if UNITY_EDITOR

using DGame;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    [CustomEditor(typeof(CircleLayoutGroup))]
    [CanEditMultipleObjects]
    public class CircleLayoutGroupEditor : Editor
    {
        private SerializedProperty mode;
        private SerializedProperty radius;
        private SerializedProperty initAngle;
        private SerializedProperty keepRadLen;
        private SerializedProperty keepRadLenVal;
        private SerializedProperty sectorAngle;
        private SerializedProperty sectorAlignCenter;
        private SerializedProperty sectorClockwise;
        private SerializedProperty circleCenter;
        private SerializedProperty controlChildSize;
        private SerializedProperty childSize;

        private bool showBasicSettings = true;
        private bool showSectorSettings = true;
        private bool showSize = true;

        private void OnEnable()
        {
            mode = serializedObject.FindProperty("mode");
            radius = serializedObject.FindProperty("radius");
            initAngle = serializedObject.FindProperty("initAngle");
            keepRadLen = serializedObject.FindProperty("keepRadLen");
            keepRadLenVal = serializedObject.FindProperty("keepRadLenVal");
            sectorAngle = serializedObject.FindProperty("sectorAngle");
            sectorAlignCenter = serializedObject.FindProperty("sectorAlignCenter");
            sectorClockwise = serializedObject.FindProperty("sectorClockwise");
            circleCenter = serializedObject.FindProperty("circleCenter");
            controlChildSize = serializedObject.FindProperty("controlChildSize");
            childSize = serializedObject.FindProperty("childSize");
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var layout = (CircleLayoutGroup)target;
            bool multiple = serializedObject.isEditingMultipleObjects;
            using var page = DGameEditorGUI.Page(true);
            using var labels = new DGameEditorGUI.LabelWidthScope(EditorGUIUtility.currentViewWidth < 380f ? 72f : 90f);
            string status = multiple ? $"已选 {targets.Length} 项" : !layout.isActiveAndEnabled ? "已停用" :
                $"参与 {layout.LayoutChildCount} / {layout.transform.childCount}";
            DGameEditorGUI.Header("环形与扇形布局", status);
            int current = mode.hasMultipleDifferentValues ? -1 : mode.enumValueIndex;
            int selected = DrawTabs(mode, current, "环形等分", "扇形分布");
            if (selected != current)
                mode.enumValueIndex = selected;

            if (!multiple && layout.isActiveAndEnabled && layout.LayoutChildCount > 0)
                DrawPreview(layout);

            DGameEditorGUI.Foldout(DrawBasicSettings, "布局参数", ref showBasicSettings);
            if (selected == (int)CircleLayoutGroup.LayoutMode.Sector)
                DGameEditorGUI.Foldout(DrawSectorSettings, "扇形设置", ref showSectorSettings);

            DGameEditorGUI.Feature("统一子项尺寸", ref showSize, controlChildSize,
                () => EditorGUILayout.PropertyField(childSize, new GUIContent("宽高")),
                childSize.hasMultipleDifferentValues ? null : $"{childSize.vector2Value.x:0.##} × {childSize.vector2Value.y:0.##}");

            using var buttons = new EditorGUILayout.HorizontalScope();
            bool refresh = GUILayout.Button("立即刷新", DGameEditorGUI.PrimaryButton, GUILayout.Height(27));
            if (GUILayout.Button("重置参数", DGameEditorGUI.Button, GUILayout.Height(27)))
                ResetParameters();

            if (serializedObject.ApplyModifiedProperties() || refresh)
            {
                foreach (CircleLayoutGroup group in targets)
                {
                    if (group.isActiveAndEnabled)
                        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)group.transform);
                }
                EditorApplication.QueuePlayerLoopUpdate();
                SceneView.RepaintAll();
                Repaint();
            }
        }

        private static int DrawTabs(SerializedProperty property, int current, string first, string second)
        {
            using var row = new EditorGUILayout.VerticalScope();
            using var scope = new EditorGUI.PropertyScope(row.rect, GUIContent.none, property);
            return DGameEditorGUI.Tabs(current, first, second);
        }

        private void DrawBasicSettings()
        {
            DrawRange(radius, "半径", 0f, 500f, 100f);
            DrawRange(initAngle, "起始角度", -360f, 360f, 0f);
            using var row = new EditorGUILayout.HorizontalScope();
            EditorGUILayout.PropertyField(circleCenter, new GUIContent("圆心偏移"));
            if (GUILayout.Button("重置", DGameEditorGUI.CompactButton, GUILayout.Width(40f)))
                circleCenter.vector2Value = Vector2.zero;
        }

        private static void DrawRange(SerializedProperty property, string title, float min, float max, float reset)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            Rect rect = EditorGUILayout.GetControlRect();
            var label = new GUIContent(title);
            using (new EditorGUI.PropertyScope(rect, label, property))
            {
                rect = EditorGUI.PrefixLabel(rect, label);
                Rect value = new Rect(rect.xMax - 52f, rect.y, 52f, rect.height);
                rect.xMax = value.x - 5f;
                // 滑条提供常用范围，直接输入仍可设置更大的半径或起始角。
                EditorGUI.BeginChangeCheck();
                float next = GUI.HorizontalSlider(rect, property.floatValue, min, max);
                if (EditorGUI.EndChangeCheck()) property.floatValue = next;
                EditorGUI.BeginChangeCheck();
                next = EditorGUI.FloatField(value, property.floatValue);
                if (EditorGUI.EndChangeCheck()) property.floatValue = next;
            }
            if (GUILayout.Button("重置", DGameEditorGUI.CompactButton, GUILayout.Width(40f)))
                property.floatValue = reset;
        }

        private void DrawSectorSettings()
        {
            int current = sectorClockwise.hasMultipleDifferentValues ? -1 : sectorClockwise.boolValue ? 0 : 1;
            int selected = DrawTabs(sectorClockwise, current, "顺时针", "逆时针");
            if (selected != current)
                sectorClockwise.boolValue = selected == 0;

            EditorGUILayout.Slider(sectorAngle, 0f, 360f, new GUIContent("扇形角度"));
            EditorGUILayout.PropertyField(keepRadLen, new GUIContent("固定弧长"));
            if (!keepRadLen.hasMultipleDifferentValues && keepRadLen.boolValue)
                EditorGUILayout.PropertyField(keepRadLenVal, new GUIContent("相邻弧长"));
            EditorGUILayout.PropertyField(sectorAlignCenter, new GUIContent("居中对齐", "以扇形中线为中心左右等距排列"));
        }

        private void ResetParameters()
        {
            radius.floatValue = 100f;
            initAngle.floatValue = 0f;
            circleCenter.vector2Value = Vector2.zero;
            sectorAngle.floatValue = 90f;
            keepRadLen.boolValue = false;
            keepRadLenVal.floatValue = 50f;
            sectorAlignCenter.boolValue = false;
            sectorClockwise.boolValue = true;
            controlChildSize.boolValue = false;
            childSize.vector2Value = Vector2.one * 100f;
        }

        private static void DrawPreview(CircleLayoutGroup layout)
        {
            using var panel = DGameEditorGUI.Panel();
            using var row = new EditorGUILayout.HorizontalScope();
            Rect diagram = GUILayoutUtility.GetRect(86f, 80f, GUILayout.Width(86f));
            int count = layout.LayoutChildCount;
            var (start, step) = layout.GetLayoutAngles();
            if (Event.current.type == EventType.Repaint)
            {
                // GUI 的 Y 轴向下，翻转后与 RectTransform 共用同一套圆弧和方向。
                var matrix = Matrix4x4.TRS(diagram.center, Quaternion.identity, new Vector3(1f, -1f, 1f));
                using var scope = new Handles.DrawingScope(matrix);
                float r = layout.radius == 0f ? 0f : 32f * Mathf.Sign(layout.radius);
                DrawGuide(layout, Vector3.zero, r);
                Handles.color = DGameEditorGUI.Accent;
                Handles.DrawLine(Vector3.zero, Direction(start) * r);
                // 密集布局只抽样画点，首项始终在最上层。
                int stride = Mathf.CeilToInt(count / 96f);
                for (int i = (count - 1) / stride * stride; i >= 0; i -= stride)
                {
                    Handles.color = i == 0 ? DGameEditorGUI.Accent : DGameEditorGUI.Text;
                    Handles.DrawSolidDisc(Direction(start + i * step) * r, Vector3.forward, i == 0 ? 4.5f : 2.5f);
                }
            }

            GUILayout.Space(10f);
            using var values = new EditorGUILayout.VerticalScope();
            GUILayout.Space(4f);
            DGameEditorGUI.KeyValue("首项角度", $"{start * Mathf.Rad2Deg:0.##}°");
            DGameEditorGUI.KeyValue("角度间隔", count > 1 ? $"{Mathf.Abs(step * Mathf.Rad2Deg):0.##}°" : null);
            DGameEditorGUI.KeyValue("相邻弧长", count > 1 ? $"{Mathf.Abs(layout.radius * step):0.##}" : null);
        }

        private static Vector3 Direction(float radians) => new Vector3(Mathf.Sin(radians), Mathf.Cos(radians));

        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        private static void DrawGizmos(CircleLayoutGroup layout, GizmoType gizmoType)
        {
            if (!layout.isActiveAndEnabled || layout.radius == 0f) return;
            var rect = (RectTransform)layout.transform;
            using var scope = new Handles.DrawingScope(rect.localToWorldMatrix);
            DrawGuide(layout, rect.rect.center + layout.circleCenter, layout.radius);
        }

        private static void DrawGuide(CircleLayoutGroup layout, Vector3 center, float radius)
        {
            if (radius == 0f) return;
            Color blue = DGameEditorGUI.Accent;
            bool sector = layout.mode == CircleLayoutGroup.LayoutMode.Sector;
            Handles.color = new Color(blue.r, blue.g, blue.b, sector ? 0.3f : 0.8f);
            Handles.DrawWireDisc(center, Vector3.forward, Mathf.Abs(radius));
            if (!sector) return;

            float angle = layout.sectorClockwise ? layout.sectorAngle : -layout.sectorAngle;
            Vector3 start = Direction(layout.initAngle * Mathf.Deg2Rad) * Mathf.Sign(radius);
            Handles.color = new Color(blue.r, blue.g, blue.b, 0.15f);
            Handles.DrawSolidArc(center, Vector3.forward, start, -angle, Mathf.Abs(radius));
            Handles.color = blue;
            Handles.DrawWireArc(center, Vector3.forward, start, -angle, Mathf.Abs(radius));
            Handles.DrawLine(center, center + start * Mathf.Abs(radius));
            Handles.DrawLine(center, center + Direction((layout.initAngle + angle) * Mathf.Deg2Rad) * radius);
        }
    }
}

#endif
