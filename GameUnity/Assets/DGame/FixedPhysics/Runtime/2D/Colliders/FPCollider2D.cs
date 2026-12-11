using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 所有 2D 定点碰撞器的抽象基类，负责维护世界包围盒、动静分类、单向平台标记与自动脏同步。
    /// </summary>
    public abstract class FPCollider2D
    {
        private FPTransform2D m_transform;
        private FixedPointVector2 m_offset;
        private int m_layer;
        private bool m_isDynamic;
        private bool m_enabled = true;

        internal FPTransform2D boundTransform;
        internal FPCollider2D nextOnTransform;
        internal int colliderId = -1;
        internal int worldListIndex = -1;
        internal int gridItemId = -1;
        internal bool registeredInDynamicGrid;
        internal bool spatialDirty = true;
        internal bool inDirtyList;

        /// <summary>当前所属的 2D 物理世界。</summary>
        public FPWorld2D world { get; internal set; }

        /// <summary>与当前碰撞器绑定的 2D 刚体（静态或纯查询碰撞器为 null）。</summary>
        public FPRigidbody2D attachedRigidbody { get; internal set; }

        /// <summary>碰撞器形状类型。</summary>
        public abstract ColliderType2D colliderType { get; }

        /// <summary>用户自定义关联数据（例如实体 ID 或逻辑对象引用）。</summary>
        public object userData { get; set; }

        /// <summary>是否为触发器（仅参与查询与触发回调，不产生阻挡或物理推离）。</summary>
        public bool isTrigger { get; set; }

        /// <summary>
        /// 是否为单向平台（常用于横版 2D 平台跳跃）。
        /// 为 true 时，角色或刚体从下方向上穿过或主动下落时不会被阻挡，仅从上方落下时站立在顶部。
        /// </summary>
        public bool isOneWayPlatform { get; set; }

        /// <summary>碰撞弹性恢复系数（0 表示完全非弹性，1 表示完全弹性）。</summary>
        public FixedPoint64 restitution { get; set; } = FixedPoint64.Zero;

        /// <summary>表面摩擦系数（0~1）。</summary>
        public FixedPoint64 friction { get; set; } = FixedPoint64.Zero;

        /// <summary>碰撞发生时触发的回调。</summary>
        public Action<FPCollision2D> onCollide { get; set; }

        /// <summary>触发器重叠时触发的回调。</summary>
        public Action<FPCollider2D> onTrigger { get; set; }

        /// <summary>当前缓存的世界坐标 AABB 包围盒。</summary>
        protected FixedPointAABB2D m_bounds;

        /// <summary>获取当前最新的世界坐标 AABB 包围盒。</summary>
        public FixedPointAABB2D bounds
        {
            get
            {
                if (spatialDirty)
                {
                    UpdateBounds();
                    spatialDirty = false;
                }

                return m_bounds;
            }
        }

        /// <summary>获取或设置关联的 2D 变换组件。</summary>
        public FPTransform2D fpTransform
        {
            get => m_transform;
            set
            {
                if (ReferenceEquals(m_transform, value))
                {
                    return;
                }

                m_transform?.DetachCollider(this);
                m_transform = value;
                m_transform?.AttachCollider(this);
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置局部空间偏移量。</summary>
        public FixedPointVector2 offset
        {
            get => m_offset;
            set
            {
                if (m_offset.x.RawValue == value.x.RawValue && m_offset.y.RawValue == value.y.RawValue)
                {
                    return;
                }

                m_offset = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取碰撞器中心在世界空间中的位置。</summary>
        public FixedPointVector2 position
        {
            get
            {
                if (m_transform == null)
                {
                    return m_offset;
                }

                if (m_offset.x.RawValue == 0 && m_offset.y.RawValue == 0)
                {
                    return m_transform.position;
                }

                return m_transform.TransformPoint(m_offset);
            }
        }

        /// <summary>获取或设置物理层索引（0~31）。</summary>
        public int layer
        {
            get => m_layer;
            set
            {
                if (m_layer == value)
                {
                    return;
                }

                m_layer = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>获取或设置是否为动态碰撞器（静态地形/墙体请保持 false）。</summary>
        public bool isDynamic
        {
            get => m_isDynamic;
            set
            {
                if (m_isDynamic == value)
                {
                    return;
                }

                m_isDynamic = value;
                world?.OnColliderDynamicChanged(this);
            }
        }

        /// <summary>获取或设置碰撞器启用状态。</summary>
        public bool enabled
        {
            get => m_enabled;
            set
            {
                if (m_enabled == value)
                {
                    return;
                }

                m_enabled = value;
                MarkSpatialDirty();
            }
        }

        /// <summary>标记空间索引缓存为脏，在下次查询或物理步进前自动刷新。</summary>
        public void MarkSpatialDirty()
        {
            spatialDirty = true;
            world?.MarkColliderDirty(this);
        }

        /// <summary>根据当前变换和尺寸重算世界坐标 AABB 包围盒。</summary>
        public abstract void UpdateBounds();
    }
}
