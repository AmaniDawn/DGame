using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace DGame
{
    internal sealed class GameObjectPoolModuleDebuggerWindow : EditorWindow
    {
        private const double AUTO_REFRESH_INTERVAL = 0.5d;
        private const int MAX_OBJECT_ROWS = 200;

        private readonly List<GameObjectPoolDebugInfo> m_poolInfos = new List<GameObjectPoolDebugInfo>();
        private readonly List<GameObjectPoolDebugInfo> m_visiblePools = new List<GameObjectPoolDebugInfo>();
        private readonly Dictionary<string, bool> m_poolFoldouts = new Dictionary<string, bool>();
        private readonly Dictionary<string, bool> m_objectFoldouts = new Dictionary<string, bool>();

        private Vector2 m_scrollPosition;
        private bool m_autoRefresh = true;
        private bool m_playing;
        private string m_searchText = string.Empty;
        private int m_filter;
        private double m_nextRefreshTime;
        private string m_sampleTime;
        private string m_errorMessage;
        private int m_totalObjects;
        private int m_spawnedObjects;
        private int m_idleObjects;
        private int m_markedPools;

        [MenuItem("DGame Tools/Debugger/GameObject Pool")]
        internal static void Open()
        {
            var window = GetWindow<GameObjectPoolModuleDebuggerWindow>();
            window.titleContent = new GUIContent("GameObject Pool");
            window.minSize = new Vector2(480f, 400f);
            window.Refresh();
            window.Show();
        }

        private void OnEnable()
        {
            EditorApplication.update += OnEditorUpdate;
            Refresh();
        }

        private void OnDisable()
        {
            EditorApplication.update -= OnEditorUpdate;
        }

        private void OnEditorUpdate()
        {
            if (m_playing == Application.isPlaying &&
                (!m_playing || !m_autoRefresh || EditorApplication.timeSinceStartup < m_nextRefreshTime))
            {
                return;
            }

            Refresh();
            Repaint();
        }

        private void OnGUI()
        {
            using (DGameEditorGUI.Page())
            {
                var status = !Application.isPlaying ? "编辑模式" : m_errorMessage != null ? "读取失败"
                    : m_autoRefresh ? "自动刷新 · 0.5 秒" : "手动刷新";
                DGameEditorGUI.Header("GameObject 对象池", status,
                    m_errorMessage == null ? MessageType.None : MessageType.Warning, "Prefab Icon");

                using (new EditorGUILayout.HorizontalScope())
                {
                    m_autoRefresh = GUILayout.Toggle(m_autoRefresh, "自动刷新", GUILayout.Width(82f));
                    GUILayout.FlexibleSpace();
                    if (m_sampleTime != null)
                    {
                        GUILayout.Label($"采样于 {m_sampleTime}", DGameEditorGUI.MutedLabel, GUILayout.ExpandWidth(false));
                    }
                    if (GUILayout.Button("刷新", DGameEditorGUI.PrimaryButton, GUILayout.Width(68f)))
                    {
                        Refresh();
                    }
                }

                bool canDestroy = Application.isPlaying && GetModule() != null;
                DGameEditorGUI.Metrics(("对象池", m_poolInfos.Count.ToString()), ("对象总数", m_totalObjects.ToString()),
                    ("使用中", m_spawnedObjects.ToString()), ("空闲", m_idleObjects.ToString()));
                DrawFilters();
                using (var scroll = new EditorGUILayout.ScrollViewScope(m_scrollPosition))
                {
                    m_scrollPosition = scroll.scrollPosition;
                    if (!Application.isPlaying)
                    {
                        DGameEditorGUI.Note("进入播放模式后可查看对象池和场景实例。");
                    }
                    else if (m_errorMessage != null)
                    {
                        DGameEditorGUI.Note(m_errorMessage, MessageType.Warning);
                    }
                    else if (m_visiblePools.Count == 0)
                    {
                        DGameEditorGUI.Note(m_poolInfos.Count == 0 ? "当前没有对象池。" : "没有符合筛选条件的对象池。");
                    }
                    else
                    {
                        for (var i = 0; i < m_visiblePools.Count; i++)
                        {
                            DrawPoolInfo(m_visiblePools[i], canDestroy);
                        }
                    }
                }
                DrawBatchActions(canDestroy);
            }
        }

        private void DrawFilters()
        {
            var filter = DGameEditorGUI.Tabs(m_filter, "全部", "使用中", "全空闲", "常驻", $"待销毁 {m_markedPools}");
            using (new EditorGUILayout.HorizontalScope())
            {
                var search = DGameEditorGUI.Search(m_searchText, "按资源地址搜索");
                if (m_searchText != search || m_filter != filter)
                {
                    m_searchText = search;
                    m_filter = filter;
                    m_scrollPosition = Vector2.zero;
                    FilterPools();
                }

                GUILayout.Label($"{m_visiblePools.Count} / {m_poolInfos.Count} 池", DGameEditorGUI.MutedLabel,
                    GUILayout.ExpandWidth(false), GUILayout.Height(24f));
                using (new EditorGUI.DisabledScope(m_visiblePools.Count == 0))
                {
                    if (GUILayout.Button(new GUIContent("复制列表", "复制当前筛选结果，按制表符分列"),
                            DGameEditorGUI.Button, GUILayout.Width(80f)))
                    {
                        CopyVisiblePools();
                    }
                }
            }
        }

        private void DrawBatchActions(bool canDestroy)
        {
            using (new EditorGUILayout.HorizontalScope())
            using (new EditorGUI.DisabledScope(!canDestroy))
            {
                GUILayout.Label("不受筛选影响", DGameEditorGUI.MutedLabel);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("销毁非常驻池", DGameEditorGUI.DangerButton, GUILayout.Width(110f))
                    && EditorUtility.DisplayDialog("销毁非常驻对象池", "确认销毁所有非 DontDestroy 对象池？包含筛选外的对象池。", "确认", "取消"))
                {
                    GetModule()?.DestroyAllPool(false);
                    Refresh();
                }

                if (GUILayout.Button("销毁全部", DGameEditorGUI.DangerButton, GUILayout.Width(88f))
                    && EditorUtility.DisplayDialog("销毁全部对象池", "确认销毁全部 GameObjectPoolModule 对象池？包含常驻和筛选外的对象池。", "确认", "取消"))
                {
                    GetModule()?.DestroyAllPool(true);
                    Refresh();
                }
            }
        }

        private void DrawPoolInfo(GameObjectPoolDebugInfo info, bool canDestroy)
        {
            var key = string.IsNullOrEmpty(info.Location) ? "<empty>" : info.Location;
            var open = !m_poolFoldouts.TryGetValue(key, out var expanded) || expanded;
            using (DGameEditorGUI.Panel())
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    var rect = GUILayoutUtility.GetRect(80f, 24f, GUILayout.ExpandWidth(true));
                    rect.xMin += 14f;
                    m_poolFoldouts[key] = EditorGUI.Foldout(rect, open, new GUIContent(key, key), true);
                    var bar = GUILayoutUtility.GetRect(1f, 20f, GUILayout.Width(Mathf.Clamp(position.width * 0.23f, 120f, 240f)));
                    var usage = info.Count > 0 ? Mathf.Clamp01((float)info.SpawnedCount / info.Count) : 0f;
                    EditorGUI.ProgressBar(bar, usage, $"使用中 {info.SpawnedCount}/{info.Count}");
                    GUILayout.Label($"空闲 {info.NoSpawnCount}", DGameEditorGUI.MutedLabel,
                        GUILayout.ExpandWidth(false), GUILayout.Height(22f));
                    if (info.IsDestroyed || info.MarkedForDestroy)
                    {
                        var state = GUILayoutUtility.GetRect(56f, 22f, GUILayout.Width(56f));
                        if (Event.current.type == EventType.Repaint)
                            EditorGUI.DrawRect(new Rect(state.x, state.y + 5f, 3f, 12f), info.IsDestroyed ? DGameEditorGUI.Error : DGameEditorGUI.Warning);
                        state.xMin += 8f;
                        GUI.Label(state, info.IsDestroyed ? "已销毁" : "待销毁", DGameEditorGUI.Heading);
                    }
                    using (new EditorGUI.DisabledScope(!canDestroy || info.IsDestroyed))
                    {
                        if (GUILayout.Button("销毁", DGameEditorGUI.DangerButton, GUILayout.Width(58f))
                            && EditorUtility.DisplayDialog("销毁对象池", $"确认销毁对象池：{info.Location}？", "确认", "取消"))
                        {
                            GetModule()?.DestroyPool(info.Location);
                            Refresh();
                            GUIUtility.ExitGUI();
                        }
                    }
                }

                if (!m_poolFoldouts[key])
                {
                    return;
                }

                using (new EditorGUILayout.HorizontalScope())
                {
                    GUILayout.Label(info.DontDestroy ? "常驻" : "非常驻");
                    GUILayout.Label($"最大容量 {GetCapacityText(info.MaxCapacity)}");
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("复制地址", DGameEditorGUI.Button, GUILayout.Width(80f)))
                    {
                        EditorGUIUtility.systemCopyBuffer = key;
                    }
                }

                var delay = info.AutoDestroyTime > 0f ? $"{info.AutoDestroyTime:F1} s" : "关闭";
                GUILayout.Label($"自动销毁 {delay}      已空闲 {info.IdleTime:F1} s      可自动销毁 {(info.CanAutoDestroy ? "是" : "否")}",
                    DGameEditorGUI.MutedLabel);
                m_objectFoldouts.TryGetValue(key, out var showObjects);
                DGameEditorGUI.Foldout(() => DrawObjectInfos(info), "对象详情", ref showObjects, $"{info.Objects.Count} 个实例");
                m_objectFoldouts[key] = showObjects;
            }
        }

        private static void DrawObjectInfos(GameObjectPoolDebugInfo info)
        {
            var count = Mathf.Min(info.Objects.Count, MAX_OBJECT_ROWS);
            if (count == 0)
            {
                GUILayout.Label("当前没有实例。", DGameEditorGUI.MutedLabel);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("对象", DGameEditorGUI.MutedLabel, GUILayout.MinWidth(45f), GUILayout.ExpandWidth(true));
                GUILayout.Label("父节点", DGameEditorGUI.MutedLabel, GUILayout.MinWidth(45f), GUILayout.ExpandWidth(true));
                GUILayout.Label("分配", DGameEditorGUI.MutedLabel, GUILayout.Width(52f));
                GUILayout.Label("激活", DGameEditorGUI.MutedLabel, GUILayout.Width(38f));
                GUILayout.Space(54f);
            }

            for (var i = 0; i < count; i++)
            {
                var item = info.Objects[i];
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.ObjectField(item.GameObject, typeof(GameObject), true, GUILayout.MinWidth(45f));
                    EditorGUILayout.ObjectField(item.Parent, typeof(Transform), true, GUILayout.MinWidth(45f));
                    GUILayout.Label(item.Spawned ? "使用中" : "空闲", GUILayout.Width(52f));
                    GUILayout.Label(item.ActiveSelf ? "是" : "否", GUILayout.Width(38f));
                    using (new EditorGUI.DisabledScope(item.GameObject == null))
                    {
                        if (GUILayout.Button("定位", DGameEditorGUI.Button, GUILayout.Width(50f), GUILayout.Height(21f)))
                        {
                            Selection.activeGameObject = item.GameObject;
                            EditorGUIUtility.PingObject(item.GameObject);
                        }
                    }
                }
            }

            if (info.Objects.Count > MAX_OBJECT_ROWS)
            {
                DGameEditorGUI.Note($"共 {info.Objects.Count} 个实例，显示前 {MAX_OBJECT_ROWS} 个。");
            }
        }

        private void Refresh()
        {
            m_nextRefreshTime = EditorApplication.timeSinceStartup + AUTO_REFRESH_INTERVAL;
            m_playing = Application.isPlaying;
            m_poolInfos.Clear();
            m_totalObjects = m_spawnedObjects = m_idleObjects = m_markedPools = 0;
            m_visiblePools.Clear();
            m_sampleTime = null;
            m_errorMessage = null;
            if (!m_playing)
            {
                return;
            }

            var module = GetModule();
            if (module == null)
            {
                m_errorMessage = "未找到 IGameObjectPoolModule。";
                return;
            }

            try
            {
                module.GetDebugInfos(m_poolInfos);
            }
            catch (Exception e)
            {
                m_poolInfos.Clear();
                m_errorMessage = e.Message;
                return;
            }

            m_sampleTime = DateTime.Now.ToString("HH:mm:ss");
            foreach (var info in m_poolInfos)
            {
                m_totalObjects += info.Count;
                m_spawnedObjects += info.SpawnedCount;
                m_idleObjects += info.NoSpawnCount;
                if (info.MarkedForDestroy)
                {
                    m_markedPools++;
                }
            }
            FilterPools();
        }

        private void FilterPools()
        {
            m_visiblePools.Clear();
            foreach (var info in m_poolInfos)
            {
                if (!string.IsNullOrEmpty(m_searchText)
                    && (string.IsNullOrEmpty(info.Location) || info.Location.IndexOf(m_searchText, StringComparison.OrdinalIgnoreCase) < 0))
                {
                    continue;
                }

                var match = m_filter switch
                {
                    1 => info.SpawnedCount > 0,
                    2 => info.SpawnedCount == 0 && info.NoSpawnCount > 0,
                    3 => info.DontDestroy,
                    4 => info.MarkedForDestroy,
                    _ => true
                };
                if (match)
                {
                    m_visiblePools.Add(info);
                }
            }
        }

        private void CopyVisiblePools()
        {
            var text = new StringBuilder("资源地址\t总数\t使用中\t空闲\t最大容量\t常驻\t待销毁\t已销毁\t可自动销毁\t自动销毁(秒)\t已空闲(秒)\n");
            foreach (var pool in m_visiblePools)
            {
                text.AppendLine($"{pool.Location}\t{pool.Count}\t{pool.SpawnedCount}\t{pool.NoSpawnCount}\t{GetCapacityText(pool.MaxCapacity)}" +
                                $"\t{pool.DontDestroy}\t{pool.MarkedForDestroy}\t{pool.IsDestroyed}\t{pool.CanAutoDestroy}\t{pool.AutoDestroyTime:F1}\t{pool.IdleTime:F1}");
            }

            EditorGUIUtility.systemCopyBuffer = text.ToString();
            ShowNotification(new GUIContent($"已复制 {m_visiblePools.Count} 个对象池"));
        }

        private static IGameObjectPoolModule GetModule()
        {
            return ModuleSystem.GetModule<IGameObjectPoolModule>();
        }

        private static string GetCapacityText(int capacity)
        {
            return capacity == int.MaxValue ? "未限制" : capacity.ToString();
        }
    }
}
