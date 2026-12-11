#if UNITY_EDITOR

using System.Collections.Generic;
using DGame.FixedPhysics;
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 定点物理运行时调试窗口：控制 <see cref="PhysicsSceneDrawer"/> 绘制开关，并查看全部活跃 <see cref="FPPhysicsWorld"/> 的状态与碰撞体分布。
    /// </summary>
    public sealed class PhysicsRuntimeEditor : EditorWindow
    {
        private const double RefreshInterval = 0.5;
        private const float RowHeight = 18f;

        private static readonly Color RunningColor = new Color(0.24f, 0.72f, 0.42f, 1f);
        private static readonly Color StoppedColor = new Color(0.55f, 0.55f, 0.55f, 1f);
        private static readonly Color BarColor = new Color(0.28f, 0.62f, 0.92f, 0.24f);

        private struct WorldSnapshot
        {
            /// <summary>物理世界中的碰撞体总数。</summary>
            public int TotalColliders;

            /// <summary>静态碰撞体数量。</summary>
            public int StaticColliders;

            /// <summary>动态碰撞体数量。</summary>
            public int DynamicColliders;

            /// <summary>物理世界逻辑边界尺寸。</summary>
            public int WorldSize;

            /// <summary>动态广相空间索引模式。</summary>
            public FPBroadphaseMode BroadphaseMode;

            /// <summary>固定物理时间步长（秒）。</summary>
            public float DeltaTime;

            /// <summary>累计模拟时间（秒）。</summary>
            public float TimeSinceStart;

            /// <summary>球形碰撞体数量。</summary>
            public int SphereCount;

            /// <summary>轴对齐包围盒碰撞体数量。</summary>
            public int AabbCount;

            /// <summary>有向包围盒碰撞体数量。</summary>
            public int ObbCount;

            /// <summary>可旋转胶囊碰撞体数量。</summary>
            public int CapsuleCount;

            /// <summary>轴对齐胶囊碰撞体数量。</summary>
            public int AaCapsuleCount;

            /// <summary>圆柱碰撞体数量。</summary>
            public int CylinderCount;

            /// <summary>网格碰撞体数量。</summary>
            public int MeshCount;

            /// <summary>角色控制器碰撞体数量。</summary>
            public int CharacterCount;
        }

        private GUIStyle _section;
        private GUIStyle _name;
        private GUIStyle _count;
        private GUIStyle _badge;

        private Vector2 _scrollPosition;
        private bool _initialized;
        private double _lastRefresh;

        private readonly HashSet<int> _expanded = new HashSet<int>();
        private readonly List<FPPhysicsWorld> _worlds = new List<FPPhysicsWorld>();
        private readonly List<WorldSnapshot> _snapshots = new List<WorldSnapshot>();

        /// <summary>
        /// 打开 Physics 运行时监视器窗口。
        /// </summary>
        [MenuItem("DGame Tools/Physics 运行时监视器")]
        public static void ShowWindow()
        {
            var window = GetWindow<PhysicsRuntimeEditor>();
            window.titleContent = new GUIContent("Physics 运行时监视器");
            window.minSize = new Vector2(420f, 340f);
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
            DrawSceneViewOptions();

            if (!running)
            {
                EditorGUILayout.HelpBox("进入播放模式后显示运行状态并在 SceneView 中绘制活跃物理世界。", MessageType.Info);
                return;
            }

            if (Event.current.type == EventType.Layout)
            {
                Refresh();
            }

            var totalColliders = 0;

            for (var i = 0; i < _snapshots.Count; i++)
            {
                totalColliders += _snapshots[i].TotalColliders;
            }

            Section("运行时");

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("FPPhysicsWorld", _worlds.Count.ToString("N0"));
                EditorGUILayout.LabelField("碰撞体总数", totalColliders.ToString("N0"));
            }

            Section($"物理世界（{_worlds.Count}）");

            if (_worlds.Count == 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("当前没有活跃 FPPhysicsWorld。", EditorStyles.miniLabel);
                }

                return;
            }

            _scrollPosition = EditorGUILayout.BeginScrollView(_scrollPosition);

            for (var i = 0; i < _worlds.Count && i < _snapshots.Count; i++)
            {
                DrawWorld(i, _snapshots[i]);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawHeader(bool running)
        {
            using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
            {
                EditorGUILayout.LabelField("DGame.FixedPhysics", EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();

                var prevColor = GUI.color;
                GUI.color = running ? RunningColor : StoppedColor;
                GUILayout.Label(running ? "RUNNING" : "STOPPED", _badge);
                GUI.color = prevColor;
            }
        }

        private void DrawSceneViewOptions()
        {
            Section("SceneView 绘制");

            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var enabled = EditorGUILayout.Toggle("启用绘制", PhysicsSceneDrawer.Enabled);

                if (enabled != PhysicsSceneDrawer.Enabled)
                {
                    PhysicsSceneDrawer.Enabled = enabled;
                }

                using (new EditorGUI.DisabledScope(!enabled))
                {
                    var drawColliders = EditorGUILayout.Toggle("碰撞体形状", PhysicsSceneDrawer.DrawColliders);

                    if (drawColliders != PhysicsSceneDrawer.DrawColliders)
                    {
                        PhysicsSceneDrawer.DrawColliders = drawColliders;
                    }

                    var drawAabb = EditorGUILayout.Toggle("碰撞体 AABB", PhysicsSceneDrawer.DrawAABB);

                    if (drawAabb != PhysicsSceneDrawer.DrawAABB)
                    {
                        PhysicsSceneDrawer.DrawAABB = drawAabb;
                    }

                    var drawBroadphase = EditorGUILayout.Toggle("空间索引节点（BVH/网格）", PhysicsSceneDrawer.DrawBroadphase);

                    if (drawBroadphase != PhysicsSceneDrawer.DrawBroadphase)
                    {
                        PhysicsSceneDrawer.DrawBroadphase = drawBroadphase;
                    }

                    var drawDisabled = EditorGUILayout.Toggle("已禁用碰撞体", PhysicsSceneDrawer.DrawDisabled);

                    if (drawDisabled != PhysicsSceneDrawer.DrawDisabled)
                    {
                        PhysicsSceneDrawer.DrawDisabled = drawDisabled;
                    }
                }
            }
        }

        private void Refresh()
        {
            FPPhysicsWorld.GetActiveWorlds(_worlds);

            if (!_initialized && _worlds.Count > 0)
            {
                _initialized = true;

                if (_worlds.Count == 1)
                {
                    _expanded.Add(0);
                }
            }

            var now = EditorApplication.timeSinceStartup;

            if (now - _lastRefresh < RefreshInterval && _snapshots.Count == _worlds.Count)
            {
                return;
            }

            _lastRefresh = now;
            _snapshots.Clear();

            for (var i = 0; i < _worlds.Count; i++)
            {
                var world = _worlds[i];
                var snapshot = new WorldSnapshot
                {
                    TotalColliders = world.ColliderCount,
                    StaticColliders = world.StaticColliderCount,
                    DynamicColliders = world.DynamicColliderCount,
                    WorldSize = world.WorldSize,
                    BroadphaseMode = world.BroadphaseMode,
                    DeltaTime = world.DeltaTime.AsFloat(),
                    TimeSinceStart = world.TimeSinceStart.AsFloat()
                };

                if (_expanded.Contains(i))
                {
                    CollectCounts(world.Colliders, ref snapshot);
                }

                _snapshots.Add(snapshot);
            }
        }

        private static void CollectCounts(IReadOnlyList<FPCollider> colliders, ref WorldSnapshot snapshot)
        {
            for (var i = 0; i < colliders.Count; i++)
            {
                var col = colliders[i];
                if (col == null)
                {
                    continue;
                }

                switch (col.colliderType)
                {
                    case ColliderType.Sphere:
                        snapshot.SphereCount++;
                        break;
                    case ColliderType.AABB:
                        snapshot.AabbCount++;
                        break;
                    case ColliderType.OBB:
                        snapshot.ObbCount++;
                        break;
                    case ColliderType.Capsule:
                        snapshot.CapsuleCount++;
                        break;
                    case ColliderType.AACapsule:
                        snapshot.AaCapsuleCount++;
                        break;
                    case ColliderType.Cylinder:
                        snapshot.CylinderCount++;
                        break;
                    case ColliderType.Mesh:
                        snapshot.MeshCount++;
                        break;
                    case ColliderType.CharacterController:
                        snapshot.CharacterCount++;
                        break;
                }
            }
        }

        private void DrawWorld(int index, WorldSnapshot snapshot)
        {
            using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
            {
                var wasExpanded = _expanded.Contains(index);
                var title = $"World #{index + 1}   ·   {snapshot.TotalColliders:N0} 个碰撞体   ·   {snapshot.TimeSinceStart:F2}s";
                var expanded = EditorGUILayout.Foldout(wasExpanded, title, true);

                if (expanded != wasExpanded)
                {
                    if (expanded)
                    {
                        _expanded.Add(index);
                        _lastRefresh = 0;
                    }
                    else
                    {
                        _expanded.Remove(index);
                    }
                }

                if (!expanded)
                {
                    return;
                }

                EditorGUILayout.LabelField("广相模式", snapshot.BroadphaseMode.ToString());
                EditorGUILayout.LabelField("世界尺寸", $"{snapshot.WorldSize:N0}（静态 {snapshot.StaticColliders:N0} / 动态 {snapshot.DynamicColliders:N0}）");
                EditorGUILayout.LabelField("固定步长", $"{snapshot.DeltaTime:F4}s");

                var max = Mathf.Max(
                    1,
                    snapshot.SphereCount,
                    snapshot.AabbCount,
                    snapshot.ObbCount,
                    snapshot.CapsuleCount,
                    snapshot.AaCapsuleCount,
                    snapshot.CylinderCount,
                    snapshot.MeshCount,
                    snapshot.CharacterCount);

                DrawRowIfNonZero("FPSphereCollider", snapshot.SphereCount, max);
                DrawRowIfNonZero("FPAABBCollider", snapshot.AabbCount, max);
                DrawRowIfNonZero("FPBoxCollider (OBB)", snapshot.ObbCount, max);
                DrawRowIfNonZero("FPCapsuleCollider", snapshot.CapsuleCount, max);
                DrawRowIfNonZero("FPAACapsuleCollider", snapshot.AaCapsuleCount, max);
                DrawRowIfNonZero("FPCylinderCollider", snapshot.CylinderCount, max);
                DrawRowIfNonZero("FPMeshCollider", snapshot.MeshCount, max);
                DrawRowIfNonZero("FPCharacterController", snapshot.CharacterCount, max);

                if (snapshot.TotalColliders == 0)
                {
                    EditorGUILayout.LabelField("没有碰撞体。", EditorStyles.miniLabel);
                }
            }
        }

        private void DrawRowIfNonZero(string label, int count, int max)
        {
            if (count <= 0)
            {
                return;
            }

            var rect = EditorGUILayout.GetControlRect(false, RowHeight);
            var bar = new Rect(rect.x, rect.y + 1f, Mathf.Max(2f, rect.width * count / max), rect.height - 2f);
            EditorGUI.DrawRect(bar, BarColor);

            const float countWidth = 80f;
            GUI.Label(new Rect(rect.x + 4f, rect.y, rect.width - countWidth - 8f, rect.height), label, _name);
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
