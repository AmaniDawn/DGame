#if UNITY_EDITOR

using System;
using System.Collections.Generic;
using DGame.FixedPhysics;
using DGame.FixedPoint;
using UnityEditor;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 在 Unity <see cref="SceneView"/> 中绘制全部活跃 <see cref="FPPhysicsWorld"/> 的空间索引与纯逻辑碰撞体。
    /// </summary>
    [InitializeOnLoad]
    public static class PhysicsSceneDrawer
    {
        private const string PrefPrefix = "DGame.Physics.SceneDrawer.";
        private const string KeyEnabled = PrefPrefix + "Enabled";
        private const string KeyDrawColliders = PrefPrefix + "DrawColliders";
        private const string KeyDrawAABB = PrefPrefix + "DrawAABB";
        private const string KeyDrawBroadphase = PrefPrefix + "DrawBroadphase";
        private const string KeyDrawDisabled = PrefPrefix + "DrawDisabled";

        private static readonly Color StaticColliderColor = new Color(0.25f, 0.62f, 1f, 0.9f);
        private static readonly Color DynamicColliderColor = new Color(0.25f, 0.85f, 0.45f, 0.95f);
        private static readonly Color TriggerColliderColor = new Color(0.2f, 0.9f, 0.9f, 0.9f);
        private static readonly Color CharacterColliderColor = new Color(1f, 0.72f, 0.2f, 0.95f);
        private static readonly Color DisabledColliderColor = new Color(0.55f, 0.55f, 0.55f, 0.45f);
        private static readonly Color AabbColor = new Color(1f, 0.92f, 0.2f, 0.65f);
        private static readonly Color DynamicBoundsColor = new Color(1f, 0.3f, 0.3f, 0.65f);
        private static readonly Color StaticBoundsColor = new Color(0.8f, 0.8f, 0.8f, 0.18f);

        private static readonly List<FPPhysicsWorld> ActiveWorlds = new List<FPPhysicsWorld>();
        private static readonly List<FixedPointAABB> StaticDebugBounds = new List<FixedPointAABB>(128);
        private static readonly List<FixedPointAABB> DynamicDebugBounds = new List<FixedPointAABB>(128);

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
        /// 是否绘制空间索引（BVH / 网格）包围盒。
        /// </summary>
        public static bool DrawBroadphase
        {
            get => EditorPrefs.GetBool(KeyDrawBroadphase, false);
            set => SetPref(KeyDrawBroadphase, value);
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
            var drawBroadphase = DrawBroadphase;
            var drawDisabled = DrawDisabled;

            if (!drawColliders && !drawAabb && !drawBroadphase)
            {
                return;
            }

            for (var i = 0; i < ActiveWorlds.Count; i++)
            {
                DrawWorld(ActiveWorlds[i], drawColliders, drawAabb, drawBroadphase, drawDisabled);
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

        private static void DrawWorld(
            FPPhysicsWorld world,
            bool drawColliders,
            bool drawAabb,
            bool drawBroadphase,
            bool drawDisabled)
        {
            if (drawBroadphase)
            {
                StaticDebugBounds.Clear();
                DynamicDebugBounds.Clear();
                world.CollectBroadphaseBounds(StaticDebugBounds, DynamicDebugBounds);

                using (new Handles.DrawingScope(StaticBoundsColor, Matrix4x4.identity))
                {
                    for (var i = 0; i < StaticDebugBounds.Count; i++)
                    {
                        var b = StaticDebugBounds[i];
                        Handles.DrawWireCube(b.Center.ToVector3(), (b.Max - b.Min).ToVector3());
                    }
                }

                using (new Handles.DrawingScope(DynamicBoundsColor, Matrix4x4.identity))
                {
                    for (var i = 0; i < DynamicDebugBounds.Count; i++)
                    {
                        var b = DynamicDebugBounds[i];
                        Handles.DrawWireCube(b.Center.ToVector3(), (b.Max - b.Min).ToVector3());
                    }
                }
            }

            if (!drawColliders && !drawAabb)
            {
                return;
            }

            var colliders = world.Colliders;
            for (var i = 0; i < colliders.Count; i++)
            {
                var collider = colliders[i];
                if (collider == null || (!drawDisabled && !collider.enabled))
                {
                    continue;
                }

                DrawCollider(collider, drawColliders, drawAabb);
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
