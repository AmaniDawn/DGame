#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using GameBattle.FixedPoint;
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 在 Unity <see cref="SceneView"/> 中绘制全部活跃 <see cref="FPPhysicsWorld"/> 的八叉树与纯逻辑碰撞体。
    /// </summary>
    [InitializeOnLoad]
    public static class PhysicsSceneDrawer
    {
        private const string PrefPrefix = "DGame.Physics.SceneDrawer.";
        private const string KeyEnabled = PrefPrefix + "Enabled";
        private const string KeyDrawColliders = PrefPrefix + "DrawColliders";
        private const string KeyDrawAABB = PrefPrefix + "DrawAABB";
        private const string KeyDrawOctree = PrefPrefix + "DrawOctree";
        private const string KeyDrawEmptyOctree = PrefPrefix + "DrawEmptyOctree";
        private const string KeyDrawDisabled = PrefPrefix + "DrawDisabled";

        private static readonly Color StaticColliderColor = new Color(0.25f, 0.62f, 1f, 0.9f);
        private static readonly Color DynamicColliderColor = new Color(0.25f, 0.85f, 0.45f, 0.95f);
        private static readonly Color TriggerColliderColor = new Color(0.2f, 0.9f, 0.9f, 0.9f);
        private static readonly Color CharacterColliderColor = new Color(1f, 0.72f, 0.2f, 0.95f);
        private static readonly Color DisabledColliderColor = new Color(0.55f, 0.55f, 0.55f, 0.45f);
        private static readonly Color AabbColor = new Color(1f, 0.92f, 0.2f, 0.65f);
        private static readonly Color OccupiedOctreeColor = new Color(1f, 0.3f, 0.3f, 0.65f);
        private static readonly Color EmptyOctreeColor = new Color(0.8f, 0.8f, 0.8f, 0.12f);

        private static readonly List<FPPhysicsWorld> ActiveWorlds = new List<FPPhysicsWorld>();

        static PhysicsSceneDrawer()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
        }

        /// <summary>
        /// 是否启用 SceneView 定点物理调试绘制总开关。
        /// </summary>
        public static bool Enabled
        {
            get => EditorPrefs.GetBool(KeyEnabled, true);
            set => SetPref(KeyEnabled, value);
        }

        /// <summary>
        /// 是否绘制各纯逻辑碰撞体形状。
        /// </summary>
        public static bool DrawColliders
        {
            get => EditorPrefs.GetBool(KeyDrawColliders, true);
            set => SetPref(KeyDrawColliders, value);
        }

        /// <summary>
        /// 是否绘制碰撞体的世界轴对齐包围盒（AABB）。
        /// </summary>
        public static bool DrawAABB
        {
            get => EditorPrefs.GetBool(KeyDrawAABB, false);
            set => SetPref(KeyDrawAABB, value);
        }

        /// <summary>
        /// 是否绘制包含碰撞体的八叉树节点。
        /// </summary>
        public static bool DrawOctree
        {
            get => EditorPrefs.GetBool(KeyDrawOctree, false);
            set => SetPref(KeyDrawOctree, value);
        }

        /// <summary>
        /// 是否绘制不含碰撞体的空八叉树节点。
        /// </summary>
        public static bool DrawEmptyOctree
        {
            get => EditorPrefs.GetBool(KeyDrawEmptyOctree, false);
            set => SetPref(KeyDrawEmptyOctree, value);
        }

        /// <summary>
        /// 是否绘制已禁用的碰撞体。
        /// </summary>
        public static bool DrawDisabled
        {
            get => EditorPrefs.GetBool(KeyDrawDisabled, false);
            set => SetPref(KeyDrawDisabled, value);
        }

        private static void SetPref(string key, bool value)
        {
            EditorPrefs.SetBool(key, value);
            SceneView.RepaintAll();
        }

        private static void OnSceneGUI(SceneView sceneView)
        {
            if (!Enabled || !Application.isPlaying)
            {
                return;
            }

            if (Event.current.type != EventType.Repaint)
            {
                return;
            }

            FPPhysicsWorld.GetActiveWorlds(ActiveWorlds);

            if (ActiveWorlds.Count == 0)
            {
                return;
            }

            var drawColliders = DrawColliders;
            var drawAabb = DrawAABB;
            var drawOctree = DrawOctree;
            var drawEmptyOctree = DrawEmptyOctree;
            var drawDisabled = DrawDisabled;

            if (!drawColliders && !drawAabb && !drawOctree)
            {
                return;
            }

            for (var i = 0; i < ActiveWorlds.Count; i++)
            {
                var root = ActiveWorlds[i].OctreeRoot;

                if (root != null)
                {
                    DrawNode(root, drawColliders, drawAabb, drawOctree, drawEmptyOctree, drawDisabled);
                }
            }
        }

        /// <summary>
        /// 使用 <see cref="Handles"/> 绘制单个几何图元，相交时以红色显示。
        /// </summary>
        /// <param name="shape">要绘制的定点几何图元。</param>
        /// <param name="intersected">是否处于相交高亮状态。</param>
        public static void DrawShape(FixedPointShape shape, bool intersected)
        {
            var color = intersected ? Color.red : Color.white;

            using (new Handles.DrawingScope(color, Matrix4x4.identity))
            {
                switch (shape)
                {
                    case FixedPointLineSegment line:
                    {
                        Handles.DrawLine(line.Start.ToVector3(), line.End.ToVector3());
                        break;
                    }
                    case FixedPointRay ray:
                    {
                        var origin = ray.Point.ToVector3();
                        DrawWireSphere(origin, 0.1f);
                        Handles.DrawLine(origin, origin + ray.Dir.ToVector3() * 1000f);
                        break;
                    }
                    case FixedPointPlane plane:
                    {
                        var normal = plane.normal.ToVector3();

                        if (normal.sqrMagnitude > Mathf.Epsilon)
                        {
                            DrawOrientedBox((plane.normal * plane.distance).ToVector3(),
                                Quaternion.FromToRotation(Vector3.up, normal.normalized),
                                new Vector3(10f, 0f, 10f));
                        }

                        break;
                    }
                    case FixedPointSphere sphere:
                    {
                        DrawWireSphere(sphere.Point.ToVector3(), sphere.Radius.AsFloat());
                        break;
                    }
                    case FixedPointAABB box:
                    {
                        Handles.DrawWireCube(box.Center.ToVector3(), (box.Max - box.Min).ToVector3());
                        break;
                    }
                    case FixedPointOBB obb:
                    {
                        DrawOrientedBox(obb.position.ToVector3(), obb.quaternion.ToQuaternion(), (obb.size * 2).ToVector3());
                        break;
                    }
                }
            }
        }

        /// <summary>
        /// 使用 <see cref="Handles"/> 绘制单个纯逻辑碰撞体及其可选 AABB。
        /// </summary>
        /// <param name="collider">要绘制的碰撞体。</param>
        /// <param name="drawShape">是否绘制碰撞体原始形状。</param>
        /// <param name="drawAabb">是否绘制轴对齐包围盒。</param>
        public static void DrawCollider(FPCollider collider, bool drawShape, bool drawAabb)
        {
            if (collider == null || collider.fpTransform == null)
            {
                return;
            }

            if (drawShape)
            {
                using (new Handles.DrawingScope(GetColliderColor(collider), Matrix4x4.identity))
                {
                    switch (collider)
                    {
                        case FPBoxCollider box:
                        {
                            DrawOrientedBox(box.position.ToVector3(), box.fpTransform.rotation.ToQuaternion(), box.size.ToVector3());
                            break;
                        }
                        case FPAABBCollider aabb:
                        {
                            Handles.DrawWireCube(aabb.position.ToVector3(), aabb.size.ToVector3());
                            break;
                        }
                        case FPSphereCollider sphere:
                        {
                            DrawWireSphere(sphere.position.ToVector3(), sphere.scaledRadius.AsFloat());
                            break;
                        }
                        case FPCharacterController character when character.characterColliderType == CharacterCollider.Sphere:
                        {
                            DrawWireSphere(character.position.ToVector3(), character.scaledRadius.AsFloat());
                            break;
                        }
                        case FPAACapsuleCollider capsule:
                        {
                            DrawWireCapsule(capsule.startPos.ToVector3(), capsule.endPos.ToVector3(), capsule.scaledRadius.AsFloat());
                            break;
                        }
                        case FPCylinderCollider cylinder:
                        {
                            DrawWireCylinder(cylinder.startPos.ToVector3(), cylinder.endPos.ToVector3(), cylinder.scaledRadius.AsFloat());
                            break;
                        }
                        case FPMeshCollider mesh:
                        {
                            for (var i = 0; i < mesh.TriangleCount; i++)
                            {
                                mesh.GetWorldTriangle(i, out var a, out var b, out var c);
                                var va = a.ToVector3();
                                var vb = b.ToVector3();
                                var vc = c.ToVector3();
                                Handles.DrawLine(va, vb);
                                Handles.DrawLine(vb, vc);
                                Handles.DrawLine(vc, va);
                            }

                            break;
                        }
                    }
                }
            }

            if (drawAabb)
            {
                using (new Handles.DrawingScope(AabbColor, Matrix4x4.identity))
                {
                    var center = ((collider.max + collider.min) * FixedPoint64.Half).ToVector3();
                    var size = (collider.max - collider.min).ToVector3();
                    Handles.DrawWireCube(center, size);
                }
            }
        }

        private static void DrawNode(
            FPOctreeNode node,
            bool drawColliders,
            bool drawAabb,
            bool drawOctree,
            bool drawEmptyOctree,
            bool drawDisabled)
        {
            if (node.colliderCount == 0 && !(drawOctree && drawEmptyOctree))
            {
                return;
            }

            var hasDirectColliders =
                node.FpSphereColliders is { Count: > 0 } ||
                node.FpAABBColliders is { Count: > 0 } ||
                node.FpObbColliders is { Count: > 0 } ||
                node.FpAACapsuleColliders is { Count: > 0 } ||
                node.FpCapsuleColliders is { Count: > 0 } ||
                node.FpCylinderColliders is { Count: > 0 } ||
                node.FpMeshColliders is { Count: > 0 } ||
                node.FpCharacterColliders is { Count: > 0 };

            if (drawOctree && (hasDirectColliders || drawEmptyOctree))
            {
                using (new Handles.DrawingScope(hasDirectColliders ? OccupiedOctreeColor : EmptyOctreeColor, Matrix4x4.identity))
                {
                    Handles.DrawWireCube(node.pos.ToVector3(), Vector3.one * (node.halfSize * 2));
                }
            }

            if ((drawColliders || drawAabb) && hasDirectColliders)
            {
                DrawColliderSet(node.FpSphereColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpAABBColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpObbColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpAACapsuleColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpCapsuleColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpCylinderColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpMeshColliders, drawColliders, drawAabb, drawDisabled);
                DrawColliderSet(node.FpCharacterColliders, drawColliders, drawAabb, drawDisabled);
            }

            if (node.nodes != null)
            {
                for (var i = 0; i < node.nodes.Length; i++)
                {
                    var child = node.nodes[i];

                    if (child != null)
                    {
                        DrawNode(child, drawColliders, drawAabb, drawOctree, drawEmptyOctree, drawDisabled);
                    }
                }
            }
        }

        private static void DrawColliderSet<T>(
            FPOctreeColliderSet<T> set,
            bool drawShape,
            bool drawAabb,
            bool drawDisabled) where T : FPCollider
        {
            if (set == null || set.Count == 0)
            {
                return;
            }

            for (var i = 0; i < set.Count; i++)
            {
                var collider = set[i];

                if (collider == null || (!drawDisabled && !collider.enabled))
                {
                    continue;
                }

                DrawCollider(collider, drawShape, drawAabb);
            }
        }

        private static Color GetColliderColor(FPCollider collider)
        {
            if (!collider.enabled)
            {
                return DisabledColliderColor;
            }

            if (collider is FPCharacterController)
            {
                return CharacterColliderColor;
            }

            if (collider.isTrigger)
            {
                return TriggerColliderColor;
            }

            if (collider.isDynamic)
            {
                return DynamicColliderColor;
            }

            return StaticColliderColor;
        }

        private static void DrawOrientedBox(Vector3 center, Quaternion rotation, Vector3 size)
        {
            using (new Handles.DrawingScope(Handles.color, Matrix4x4.TRS(center, rotation, Vector3.one)))
            {
                Handles.DrawWireCube(Vector3.zero, size);
            }
        }

        private static void DrawWireSphere(Vector3 center, float radius)
        {
            Handles.DrawWireDisc(center, Vector3.up, radius);
            Handles.DrawWireDisc(center, Vector3.right, radius);
            Handles.DrawWireDisc(center, Vector3.forward, radius);
        }

        private static void DrawWireCapsule(Vector3 p1, Vector3 p2, float radius)
        {
            if (p1 == p2)
            {
                DrawWireSphere(p1, radius);
                return;
            }

            var p1Rotation = Quaternion.LookRotation(p1 - p2);
            var p2Rotation = Quaternion.LookRotation(p2 - p1);
            var dot = Vector3.Dot((p1 - p2).normalized, Vector3.up);

            if (Math.Abs(dot - 1f) < 0.00001f || Math.Abs(dot + 1f) < 0.00001f)
            {
                p2Rotation = Quaternion.Euler(p2Rotation.eulerAngles.x, p2Rotation.eulerAngles.y + 180f, p2Rotation.eulerAngles.z);
            }

            Handles.DrawWireArc(p1, p1Rotation * Vector3.left, p1Rotation * Vector3.down, 180f, radius);
            Handles.DrawWireArc(p1, p1Rotation * Vector3.up, p1Rotation * Vector3.left, 180f, radius);
            Handles.DrawWireDisc(p1, (p2 - p1).normalized, radius);

            Handles.DrawWireArc(p2, p2Rotation * Vector3.left, p2Rotation * Vector3.down, 180f, radius);
            Handles.DrawWireArc(p2, p2Rotation * Vector3.up, p2Rotation * Vector3.left, 180f, radius);
            Handles.DrawWireDisc(p2, (p1 - p2).normalized, radius);

            Handles.DrawLine(p1 + p1Rotation * Vector3.down * radius, p2 + p2Rotation * Vector3.down * radius);
            Handles.DrawLine(p1 + p1Rotation * Vector3.left * radius, p2 + p2Rotation * Vector3.right * radius);
            Handles.DrawLine(p1 + p1Rotation * Vector3.up * radius, p2 + p2Rotation * Vector3.up * radius);
            Handles.DrawLine(p1 + p1Rotation * Vector3.right * radius, p2 + p2Rotation * Vector3.left * radius);
        }

        private static void DrawWireCylinder(Vector3 p1, Vector3 p2, float radius)
        {
            if (p1 == p2)
            {
                DrawWireSphere(p1, radius);
                return;
            }

            var p1Rotation = Quaternion.LookRotation(p1 - p2);
            var p2Rotation = Quaternion.LookRotation(p2 - p1);
            var dot = Vector3.Dot((p1 - p2).normalized, Vector3.up);

            if (Math.Abs(dot - 1f) < 0.000001f || Math.Abs(dot + 1f) < 0.000001f)
            {
                p2Rotation = Quaternion.Euler(p2Rotation.eulerAngles.x, p2Rotation.eulerAngles.y + 180f, p2Rotation.eulerAngles.z);
            }

            Handles.DrawWireDisc(p1, (p2 - p1).normalized, radius);
            Handles.DrawWireDisc(p2, (p1 - p2).normalized, radius);

            Handles.DrawLine(p1 + p1Rotation * Vector3.down * radius, p2 + p2Rotation * Vector3.down * radius);
            Handles.DrawLine(p1 + p1Rotation * Vector3.left * radius, p2 + p2Rotation * Vector3.right * radius);
            Handles.DrawLine(p1 + p1Rotation * Vector3.up * radius, p2 + p2Rotation * Vector3.up * radius);
            Handles.DrawLine(p1 + p1Rotation * Vector3.right * radius, p2 + p2Rotation * Vector3.left * radius);
        }
    }
}

#endif
