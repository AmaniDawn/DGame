using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    [CustomEditor(typeof(ProcedureSettings))]
    internal sealed class ProcedureSettingsInspector : DGameInspector
    {
        private const string DEFAULT_START_PROCEDURE_TYPE_NAME = "Procedure.LaunchProcedure";

        private SerializedProperty m_availableProcedureTypeNames;
        private SerializedProperty m_startProcedureTypeName;

        private string[] m_procedureTypeNames;
        private List<string> m_curAvailableProcedureTypeNames;
        private int m_startProcedureIndex = -1;

        private bool m_showAvailableProcedures = true;
        private bool m_showStartProcedure = true;
        private string m_searchFilter = string.Empty;

        public override void OnInspectorGUI()
        {
            base.OnInspectorGUI();
            serializedObject.Update();

            // 撤销、重做或外部修改后，只同步显示用的列表，不触发类型清理。
            if (Event.current.type == EventType.Layout)
            {
                ReadAvailableProcedureTypeNames();
                m_startProcedureIndex = m_curAvailableProcedureTypeNames.IndexOf(m_startProcedureTypeName.stringValue);
            }

            using (DGameEditorGUI.Page(true))
            {
                bool readOnly = EditorApplication.isPlayingOrWillChangePlaymode;
                bool hasEntry = m_startProcedureIndex >= 0;
                DGameEditorGUI.Header("启动流程", !hasEntry ? "缺少入口" : readOnly ? "只读" : "入口已设置",
                    hasEntry ? MessageType.None : MessageType.Warning);
                DrawStatisticsSection((ProcedureSettings)target, readOnly);
                using (new EditorGUI.DisabledScope(readOnly))
                {
                    DGameEditorGUI.Foldout(DrawStartProcedureSection, "起始流程", ref m_showStartProcedure);
                    DGameEditorGUI.Foldout(DrawAvailableProceduresSection, "可用流程", ref m_showAvailableProcedures,
                        $"已启用 {m_curAvailableProcedureTypeNames.Count} / {m_procedureTypeNames.Length}");
                }
            }

            serializedObject.ApplyModifiedProperties();
        }

        public override bool RequiresConstantRepaint()
        {
            return EditorApplication.isPlaying;
        }

        private void DrawStatisticsSection(ProcedureSettings settings, bool readOnly)
        {
            using (DGameEditorGUI.Panel())
            {
                int enabled = m_curAvailableProcedureTypeNames.Count;
                DGameEditorGUI.Metrics(("流程总数", m_procedureTypeNames.Length.ToString()),
                    ("已启用", enabled.ToString()), ("未启用", (m_procedureTypeNames.Length - enabled).ToString()));

                if (!string.IsNullOrEmpty(m_startProcedureTypeName.stringValue))
                {
                    DGameEditorGUI.KeyValue("入口类型", m_startProcedureTypeName.stringValue, true);
                }

                if (EditorApplication.isPlaying)
                {
                    DrawRuntimeInfo(settings);
                }

                using (new EditorGUI.DisabledScope(readOnly))
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("强制刷新", DGameEditorGUI.Button))
                    {
                        RefreshTypeNames();
                    }

                    if (GUILayout.Button("保存配置", DGameEditorGUI.PrimaryButton))
                    {
                        serializedObject.ApplyModifiedProperties();
                        Debug.Log("流程配置已保存");
                    }
                }
            }
        }

        private static void DrawRuntimeInfo(ProcedureSettings settings)
        {
            // StartProcedure 获取模块后若初始化失败，读取状态机会抛出 DGameException。
            ProcedureBase current;
            try
            {
                current = settings.CurrentProcedure;
            }
            catch (DGameException exception)
            {
                DGameEditorGUI.Note(exception.Message, MessageType.Warning);
                return;
            }

            DGameEditorGUI.KeyValue("当前流程", current == null ? "尚未启动" : current.GetType().FullName, current != null);
            if (current != null)
            {
                DGameEditorGUI.KeyValue("已运行", $"{settings.CurrentProcedureTime:0.00} 秒");
            }
        }

        private void DrawStartProcedureSection()
        {
            if (m_curAvailableProcedureTypeNames.Count > 0)
            {
                int selectedIndex = EditorGUILayout.Popup(m_startProcedureIndex, m_curAvailableProcedureTypeNames.ToArray());
                if (selectedIndex != m_startProcedureIndex)
                {
                    m_startProcedureIndex = selectedIndex;
                    m_startProcedureTypeName.stringValue = m_curAvailableProcedureTypeNames[selectedIndex];
                }

                if (m_startProcedureIndex < 0)
                {
                    DGameEditorGUI.Note("从下拉列表选择入口，或在已启用的流程旁点击“设为入口”。", MessageType.Warning);
                }
            }
            else
            {
                DGameEditorGUI.Note("请先启用至少一个流程。", MessageType.Warning);
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button(new GUIContent("重置入口", $"恢复为 {DEFAULT_START_PROCEDURE_TYPE_NAME}"),
                        DGameEditorGUI.Button))
                {
                    ResetStartProcedure();
                }

                if (GUILayout.Button("刷新类型", DGameEditorGUI.Button))
                {
                    RefreshTypeNames();
                }
            }
        }

        private void DrawAvailableProceduresSection()
        {
            if (m_procedureTypeNames.Length == 0)
            {
                DGameEditorGUI.Note("没有找到继承 ProcedureBase 的可用流程类型。", MessageType.Warning);
                return;
            }

            m_searchFilter = DGameEditorGUI.Search(m_searchFilter, "搜索流程类型或命名空间");
            var filtered = GetFilteredProcedures();
            if (!string.IsNullOrEmpty(m_searchFilter))
            {
                GUILayout.Label($"匹配 {filtered.Length} 项 · 批量选择作用于全部流程", DGameEditorGUI.MutedLabel);
            }

            DrawSelectionToolbar();
            if (filtered.Length == 0)
            {
                DGameEditorGUI.Note("未找到匹配的流程。");
                return;
            }

            foreach (string procedureName in filtered)
            {
                DrawProcedureItem(procedureName, m_curAvailableProcedureTypeNames.Contains(procedureName),
                    procedureName == m_startProcedureTypeName.stringValue);
            }
        }

        private void DrawSelectionToolbar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("全选", DGameEditorGUI.Button))
                {
                    SelectAllProcedures();
                }

                if (GUILayout.Button(new GUIContent("全不选", "取消全部流程并清空入口"), DGameEditorGUI.Button))
                {
                    DeselectAllProcedures();
                }

                if (GUILayout.Button(new GUIContent("反选", "反转全部流程的选择，同时清空原入口"), DGameEditorGUI.Button))
                {
                    InvertSelection();
                }
            }
        }

        private void DrawProcedureItem(string procedureName, bool selected, bool isStartProcedure)
        {
            using (new EditorGUILayout.HorizontalScope(GUILayout.MinHeight(24)))
            {
                using (new EditorGUI.DisabledScope(isStartProcedure))
                {
                    bool newSelected = EditorGUILayout.ToggleLeft(GUIContent.none, selected, GUILayout.Width(18));
                    if (newSelected != selected && !isStartProcedure)
                    {
                        if (newSelected)
                        {
                            m_curAvailableProcedureTypeNames.Add(procedureName);
                        }
                        else
                        {
                            m_curAvailableProcedureTypeNames.Remove(procedureName);
                        }
                        WriteAvailableProcedureTypeNames();
                    }
                }

                const string prefix = "Procedure.";
                string displayName = procedureName.StartsWith(prefix, StringComparison.Ordinal)
                    ? procedureName.Substring(prefix.Length) : procedureName;
                GUIStyle style = isStartProcedure ? DGameEditorGUI.Heading :
                    selected ? EditorStyles.label : DGameEditorGUI.MutedLabel;
                GUILayout.Label(new GUIContent(displayName, procedureName), style,
                    GUILayout.MinWidth(0), GUILayout.ExpandWidth(true), GUILayout.Height(22));

                if (isStartProcedure)
                {
                    GUILayout.Label("当前入口", DGameEditorGUI.Heading, GUILayout.Width(68), GUILayout.Height(22));
                }
                else if (selected && GUILayout.Button("设为入口", DGameEditorGUI.Button,
                    GUILayout.Width(68), GUILayout.Height(22)))
                {
                    SetAsStartProcedure(procedureName);
                }
            }
        }

        private string[] GetFilteredProcedures()
        {
            if (string.IsNullOrEmpty(m_searchFilter))
            {
                return m_procedureTypeNames;
            }

            return m_procedureTypeNames.Where(name =>
                name.IndexOf(m_searchFilter, StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
        }

        private void SelectAllProcedures()
        {
            m_curAvailableProcedureTypeNames = m_procedureTypeNames.ToList();
            WriteAvailableProcedureTypeNames();
        }

        private void DeselectAllProcedures()
        {
            m_curAvailableProcedureTypeNames.Clear();
            m_startProcedureTypeName.stringValue = null;
            m_startProcedureIndex = -1;
            WriteAvailableProcedureTypeNames();
        }

        private void InvertSelection()
        {
            var newSelection = new List<string>();
            foreach (string procedureName in m_procedureTypeNames)
            {
                if (!m_curAvailableProcedureTypeNames.Contains(procedureName))
                {
                    newSelection.Add(procedureName);
                }
            }
            m_curAvailableProcedureTypeNames = newSelection;
            WriteAvailableProcedureTypeNames();
        }

        private void SetAsStartProcedure(string procedureName)
        {
            m_startProcedureTypeName.stringValue = procedureName;
            m_startProcedureIndex = m_curAvailableProcedureTypeNames.IndexOf(procedureName);
        }

        private void ResetStartProcedure()
        {
            if (!m_procedureTypeNames.Contains(DEFAULT_START_PROCEDURE_TYPE_NAME))
            {
                Debug.LogError($"未找到默认入口流程: {DEFAULT_START_PROCEDURE_TYPE_NAME}");
                return;
            }

            if (!m_curAvailableProcedureTypeNames.Contains(DEFAULT_START_PROCEDURE_TYPE_NAME))
            {
                m_curAvailableProcedureTypeNames.Add(DEFAULT_START_PROCEDURE_TYPE_NAME);
                WriteAvailableProcedureTypeNames();
            }

            SetAsStartProcedure(DEFAULT_START_PROCEDURE_TYPE_NAME);
        }

        protected override void OnCompileComplete()
        {
            base.OnCompileComplete();
            RefreshTypeNames();
        }

        private void OnEnable()
        {
            m_availableProcedureTypeNames = serializedObject.FindProperty("availableProcedureTypeNames");
            m_startProcedureTypeName = serializedObject.FindProperty("startProcedureTypeName");
            RefreshTypeNames();
        }

        private void RefreshTypeNames()
        {
            m_procedureTypeNames = TypeUtil.GetRuntimeTypeNames(typeof(ProcedureBase));
            ReadAvailableProcedureTypeNames();
            int oldCount = m_curAvailableProcedureTypeNames.Count;
            m_curAvailableProcedureTypeNames = m_curAvailableProcedureTypeNames.Where(x => m_procedureTypeNames.Contains(x)).ToList();

            if (m_curAvailableProcedureTypeNames.Count != oldCount)
            {
                WriteAvailableProcedureTypeNames();
            }
            else if(!string.IsNullOrEmpty(m_startProcedureTypeName.stringValue))
            {
                m_startProcedureIndex = m_curAvailableProcedureTypeNames.IndexOf(m_startProcedureTypeName.stringValue);

                if (m_startProcedureIndex < 0)
                {
                    m_startProcedureTypeName.stringValue = null;
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        private void WriteAvailableProcedureTypeNames()
        {
            m_availableProcedureTypeNames.ClearArray();

            if (m_curAvailableProcedureTypeNames == null)
            {
                return;
            }

            m_curAvailableProcedureTypeNames.Sort();
            int count = m_curAvailableProcedureTypeNames.Count;

            for (int i = 0; i < count; i++)
            {
                m_availableProcedureTypeNames.InsertArrayElementAtIndex(i);
                m_availableProcedureTypeNames.GetArrayElementAtIndex(i).stringValue = m_curAvailableProcedureTypeNames[i];
            }

            if (!string.IsNullOrEmpty(m_startProcedureTypeName.stringValue))
            {
                m_startProcedureIndex = m_curAvailableProcedureTypeNames.IndexOf(m_startProcedureTypeName.stringValue);

                if (m_startProcedureIndex < 0)
                {
                    m_startProcedureTypeName.stringValue = null;
                }
            }
        }

        private void ReadAvailableProcedureTypeNames()
        {
            if (m_curAvailableProcedureTypeNames == null)
            {
                m_curAvailableProcedureTypeNames = new List<string>();
            }
            m_curAvailableProcedureTypeNames.Clear();
            int cnt = m_availableProcedureTypeNames.arraySize;

            for (int i = 0; i < cnt; i++)
            {
                m_curAvailableProcedureTypeNames.Add(m_availableProcedureTypeNames.GetArrayElementAtIndex(i).stringValue);
            }
        }
    }
}
