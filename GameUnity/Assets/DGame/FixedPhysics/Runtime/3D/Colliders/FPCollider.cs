using System;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 定点数碰撞器类型。
    /// </summary>
    public enum ColliderType
    {
        /// <summary>球形碰撞器。</summary>
        Sphere,

        /// <summary>轴对齐包围盒碰撞器。</summary>
        AABB,

        /// <summary>有向包围盒碰撞器。</summary>
        OBB,

        /// <summary>可旋转胶囊碰撞器。</summary>
        Capsule,

        /// <summary>圆柱碰撞器。</summary>
        Cylinder,

        /// <summary>轴对齐胶囊碰撞器。</summary>
        AACapsule,

        /// <summary>网格碰撞器。</summary>
        Mesh,

        /// <summary>角色控制器碰撞器。</summary>
        CharacterController
    }

    /// <summary>
    /// 为定点碰撞器提供形状边界与空间索引的公共逻辑。
    /// 通过 <see cref="world"/> 引用其所属的物理世界（构造或注入时传入），不依赖静态单例。
    /// </summary>
    public abstract class FPCollider
    {
        private FPTransform m_fpTransform;

        /// <summary>碰撞器使用的定点数变换。</summary>
        public FPTransform fpTransform
        {
            get => m_fpTransform;
            set
            {
                if (!ReferenceEquals(m_fpTransform, value))
                {
                    m_fpTransform = value;
                    if (worldListIndex >= 0)
                    {
                        boundTransform?.DetachCollider(this);
                        m_fpTransform?.AttachCollider(this);
                        MarkSpatialDirty();
                    }
                }
            }
        }

        /// <summary>
        /// 注册时注入的物理世界。
        /// </summary>
        public FPPhysicsWorld world { get; internal set; }

        /// <summary>轴对齐包围盒的最小点。</summary>
        protected internal FixedPointVector3 m_min;

        /// <summary>轴对齐包围盒的最大点。</summary>
        protected internal FixedPointVector3 m_max;

        /// <summary>
        /// 获取碰撞器的最小边界向量。
        /// </summary>
        public FixedPointVector3 min => m_min;

        /// <summary>
        /// 获取碰撞器的最大边界向量。
        /// </summary>
        public FixedPointVector3 max => m_max;

        private FixedPointVector3 m_center;

        /// <summary>碰撞器相对于定点数变换的位置偏移。</summary>
        public FixedPointVector3 center
        {
            get => m_center;
            set
            {
                if (m_center != value)
                {
                    m_center = value;
                    MarkSpatialDirty();
                }
            }
        }

        /// <summary>
        /// 使用其中心和当前位置计算碰撞器的位置。
        /// </summary>
        public FixedPointVector3 position => fpTransform.Position(m_center);

        private bool m_isDynamic;
        private int m_layer;
        private bool m_isTrigger;
        private bool m_enabled = true;

        /// <summary>碰撞器是否会在模拟过程中移动。</summary>
        public bool isDynamic
        {
            get => m_isDynamic;
            set
            {
                if (m_isDynamic != value)
                {
                    m_isDynamic = value;
                    MarkSpatialDirty();
                }
            }
        }

        /// <summary>碰撞器所属的物理层编号。</summary>
        public int layer
        {
            get => m_layer;
            set
            {
                if (m_layer != value)
                {
                    m_layer = value;
                    MarkSpatialDirty();
                }
            }
        }

        /// <summary>碰撞器是否仅产生触发结果而不参与实体阻挡。</summary>
        public bool isTrigger
        {
            get => m_isTrigger;
            set
            {
                if (m_isTrigger != value)
                {
                    m_isTrigger = value;
                    MarkSpatialDirty();
                }
            }
        }

        /// <summary>角色控制器与该碰撞器发生接触时触发的回调。</summary>
        public Action<FPCollision> onCharacterCollide;

        /// <summary>碰撞器的反弹系数。</summary>
        public FixedPoint64 rebound;

        /// <summary>所属物理世界分配的确定性唯一编号。</summary>
        internal int colliderId;

        /// <summary>在全局碰撞器列表中的索引（O(1) 增删去重）。</summary>
        internal int worldListIndex = -1;

        /// <summary>在静态或动态碰撞器子列表中的索引。</summary>
        internal int layerListIndex = -1;

        /// <summary>在空间索引（BVH）中的叶子节点句柄。</summary>
        internal int spatialHandle = FPBvhTree.NullNode;

        /// <summary>当前是否登记在静态索引层中。</summary>
        internal bool spatialInStatic;

        /// <summary>是否已加入空间索引待刷新脏队列。</summary>
        internal bool isQueuedDirty;

        /// <summary>挂载在同一变换上的下一个碰撞器节点。</summary>
        internal FPCollider nextOnTransform;

        /// <summary>当前已绑定监听脏事件的变换引用。</summary>
        internal FPTransform boundTransform;

        /// <summary>上次同步到空间索引时的世界位置（用于 Fat AABB 位移预测）。</summary>
        internal FixedPointVector3 lastIndexedPosition;

        /// <summary>若该碰撞器绑定了刚体，直接保存其引用以实现 O(1) 查找。</summary>
        internal FPRigidbody attachedRigidbody;

        /// <summary>
        /// 获取当前碰撞器类型。
        /// </summary>
        public abstract ColliderType colliderType { get; }

        /// <summary>碰撞器是否参与物理模拟和查询。</summary>
        public bool enabled
        {
            get => m_enabled;
            set
            {
                if (m_enabled != value)
                {
                    m_enabled = value;
                    MarkSpatialDirty();
                }
            }
        }

        /// <summary>
        /// 将当前碰撞器登记到物理世界的脏队列，确保下次空间查询或更新前自动刷新。
        /// </summary>
        internal void MarkSpatialDirty()
        {
            if (!isQueuedDirty && worldListIndex >= 0 && world?.spatialIndex != null)
            {
                isQueuedDirty = true;
                world.spatialIndex.EnqueueDirty(this);
            }
        }

        /// <summary>
        /// 注入碰撞器所属的物理世界。
        /// </summary>
        /// <param name="physicsWorld">物理世界；传入 <see langword="null"/> 可解除关联。</param>
        public void SetPhysicsWorld(FPPhysicsWorld physicsWorld)
        {
            this.world = physicsWorld;
        }

        /// <summary>
        /// 根据当前形状和变换更新轴对齐包围盒。
        /// </summary>
        public abstract void UpdateAABB();

        /// <summary>
        /// 判断当前变换是否处于无父级且单位缩放（1,1,1）的快路径状态。
        /// </summary>
        protected bool HasUnitScale
        {
            get
            {
                if (fpTransform == null)
                {
                    return true;
                }

                if (fpTransform.parent != null)
                {
                    return false;
                }

                var s = fpTransform.localScale;
                return s.x.RawValue == FixedPoint64.ONE &&
                       s.y.RawValue == FixedPoint64.ONE &&
                       s.z.RawValue == FixedPoint64.ONE;
            }
        }

        /// <summary>
        /// 获取定点数变换各缩放分量的绝对值。
        /// </summary>
        protected FixedPointVector3 absoluteScale => new FixedPointVector3(
            FixedPointMath.Abs(fpTransform.scale.x),
            FixedPointMath.Abs(fpTransform.scale.y),
            FixedPointMath.Abs(fpTransform.scale.z));

        /// <summary>
        /// 验证尺寸值不小于零。
        /// </summary>
        /// <param name="value">待验证的尺寸。</param>
        /// <param name="parameterName">异常中使用的参数名称。</param>
        /// <returns>原始尺寸值。</returns>
        /// <exception cref="ArgumentOutOfRangeException">尺寸值小于零。</exception>
        protected static FixedPoint64 ValidateNonNegative(FixedPoint64 value, string parameterName)
        {
            if (value < FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(parameterName, "碰撞器尺寸不能小于零。");
            }

            return value;
        }

        /// <summary>
        /// 验证向量的每个尺寸分量均不小于零。
        /// </summary>
        /// <param name="value">待验证的尺寸向量。</param>
        /// <param name="parameterName">异常中使用的参数名称。</param>
        /// <returns>原始尺寸向量。</returns>
        /// <exception cref="ArgumentOutOfRangeException">任意尺寸分量小于零。</exception>
        protected static FixedPointVector3 ValidateNonNegative(FixedPointVector3 value, string parameterName)
        {
            if (value.x < FixedPoint64.Zero || value.y < FixedPoint64.Zero || value.z < FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(parameterName, "碰撞器尺寸分量不能小于零。");
            }

            return value;
        }
    }
}
