#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using GameBattle;
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// Entity 运行时调试窗口：播放模式下查看全部活跃 Scene 与各实体类型数量分布。
    /// </summary>
    public sealed class EntityRuntimeEditor : EditorWindow
    {
        private const int MaxRows = 20;
        private const double RefreshInterval = 0.5;
        private const float RowHeight = 18f;

        private static readonly Color RunningColor = new Color(0.24f, 0.72f, 0.42f, 1f);
        private static readonly Color StoppedColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        private static readonly Color BarColor = new Color(0.28f, 0.62f, 0.92f, 0.24f);

        private GUIStyle _section;
        private GUIStyle _name;
        private GUIStyle _count;
        private GUIStyle _badge;

        private string _filter = string.Empty;
        private Vector2 _scrollPosition;
        private bool _initialized;
        private double _lastRefresh;

        private readonly HashSet<long> _expanded = new HashSet<long>();
        private readonly HashSet<long> _showAll = new HashSet<long>();
        private readonly Dictionary<long, List<KeyValuePair<Type, int>>> _types = new Dictionary<long, List<KeyValuePair<Type, int>>>();
        private readonly Dictionary<Type, int> _counter = new Dictionary<Type, int>();
        private readonly List<Scene> _scenes = new List<Scene>();

        /// <summary>
        /// 打开 Entity 运行时监视器窗口。
        /// </summary>
        [MenuItem("DGame Tools/Entity 运行时监视器")]
        public static void ShowWindow()
        {
            var window = GetWindow<EntityRuntimeEditor>();
            window.titleContent = new GUIContent("Entity 运行时监视器");
            window.minSize = new Vector2(420f, 320f);
            window.Show();
        }

        private void OnInspectorUpdate()
        {
            if (Application.isPlaying)
            {
                Repaint();
            }
        }

        private void OnGUI()
        {
            CreateStyles();
            var running = Application.isPlaying;
            DrawHeader(running);

            if (!running)
            {
                EditorGUILayout.HelpBox("进入播放模式后显示运行状态。", MessageType.Info);
                return;
            }

            if (Event.current.type == EventType.Layout)
            {
                Refresh();
            }

            var total = 0;

            foreach (var scene in _scenes)
            {
                total += scene.Entities.Count;
            }

            Section("运行时");

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("Scene", _scenes.Count.ToString("N0"));
                EditorGUILayout.LabelField("实体（含组件）", total.ToString("N0"));
            }

            Section($"Scene（{_scenes.Count}）");

            if (_scenes.Count == 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("当前没有活跃 Scene。", EditorStyles.miniLabel);
                }

                return;
            }

            _filter = EditorGUILayout.TextField("筛选类型", _filter) ?? string.Empty;

            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);

            foreach (var scene in _scenes)
            {
                DrawScene(scene);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawHeader(bool running)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("DGame.Entity", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                var prevColor = GUI.color;
                GUI.color = running ? RunningColor : StoppedColor;
                GUILayout.Label(running ? "RUNNING" : "STOPPED", _badge);
                GUI.color = prevColor;
            }
        }

        private void Refresh()
        {
            _scenes.Clear();

            var activeScenes = EntityRuntime.ActiveScenes;

            for (var index = 0; index < activeScenes.Count; index++)
            {
                var scene = activeScenes[index];

                if (scene != null && !scene.IsDisposed)
                {
                    _scenes.Add(scene);
                }
            }

            if (!_initialized && _scenes.Count > 0)
            {
                _initialized = true;

                if (_scenes.Count == 1)
                {
                    _expanded.Add(_scenes[0].RuntimeId);
                }
            }

            var now = EditorApplication.timeSinceStartup;

            if (now - _lastRefresh < RefreshInterval)
            {
                return;
            }

            _lastRefresh = now;
            _types.Clear();

            foreach (var scene in _scenes)
            {
                if (!_expanded.Contains(scene.RuntimeId))
                {
                    continue;
                }

                _counter.Clear();

                foreach (var entity in scene.Entities)
                {
                    var type = entity.GetType();
                    _counter.TryGetValue(type, out var count);
                    _counter[type] = count + 1;
                }

                var types = new List<KeyValuePair<Type, int>>(_counter);
                types.Sort(static (x, y) => x.Value != y.Value
                    ? y.Value.CompareTo(x.Value)
                    : string.CompareOrdinal(x.Key.FullName, y.Key.FullName));
                _types[scene.RuntimeId] = types;
            }
        }

        private void DrawScene(Scene scene)
        {
            var id = scene.RuntimeId;

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var wasExpanded = _expanded.Contains(id);
                var expanded = EditorGUILayout.Foldout(wasExpanded, $"Scene #{id}   ·   {scene.Entities.Count:N0} 个实体", true);

                if (expanded != wasExpanded)
                {
                    if (expanded)
                    {
                        _expanded.Add(id);
                        _lastRefresh = 0;
                    }
                    else
                    {
                        _expanded.Remove(id);
                    }
                }

                if (expanded && _types.TryGetValue(id, out var types))
                {
                    DrawTypes(id, types);
                }
            }
        }

        private void DrawTypes(long id, List<KeyValuePair<Type, int>> types)
        {
            if (types.Count == 0)
            {
                EditorGUILayout.LabelField("没有实体。", EditorStyles.miniLabel);
                return;
            }

            var showAll = _showAll.Contains(id);
            var max = types[0].Value;
            var matched = 0;
            var hiddenTypes = 0;
            var hiddenEntities = 0;

            foreach (var pair in types)
            {
                if (_filter.Length > 0 && pair.Key.FullName.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                if (!showAll && matched >= MaxRows)
                {
                    hiddenTypes++;
                    hiddenEntities += pair.Value;
                    continue;
                }

                matched++;
                DrawRow(pair.Key, pair.Value, max);
            }

            if (matched == 0)
            {
                EditorGUILayout.LabelField($"没有类型名包含「{_filter}」的实体。", EditorStyles.miniLabel);
                return;
            }

            if (hiddenTypes > 0)
            {
                if (GUILayout.Button($"还有 {hiddenTypes:N0} 种类型、{hiddenEntities:N0} 个实体未列出，点击显示全部", EditorStyles.miniButton))
                {
                    _showAll.Add(id);
                }
            }
            else if (showAll && matched > MaxRows)
            {
                if (GUILayout.Button($"只显示数量最多的 {MaxRows} 种", EditorStyles.miniButton))
                {
                    _showAll.Remove(id);
                }
            }
        }

        private void DrawRow(Type type, int count, int max)
        {
            var rect = EditorGUILayout.GetControlRect(false, RowHeight);
            var bar = new Rect(rect.x, rect.y + 1f, Mathf.Max(2f, rect.width * count / max), rect.height - 2f);
            EditorGUI.DrawRect(bar, BarColor);

            const float countWidth = 80f;
            GUI.Label(new Rect(rect.x + 4f, rect.y, rect.width - countWidth - 8f, rect.height), new GUIContent(type.Name, type.FullName), _name);
            GUI.Label(new Rect(rect.xMax - countWidth - 4f, rect.y, countWidth, rect.height), count.ToString("N0"), _count);
        }

        private void Section(string title)
        {
            EditorGUILayout.Space(6f);
            EditorGUILayout.LabelField(title, _section);
        }

        private void CreateStyles()
        {
            if (_section != null)
            {
                return;
            }

            _section = new GUIStyle(EditorStyles.boldLabel) { fontSize = 12 };
            _name = new GUIStyle(EditorStyles.label) { clipping = TextClipping.Clip };
            _count = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleRight };
            _badge = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleRight };
        }
    }
}

#endif
