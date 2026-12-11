using System;
using System.Collections.Generic;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 使用定点算术表示位置、旋转、缩放及父子关系的逻辑变换。
    /// </summary>
    public class FPTransform : IFastListItem
    {
        internal int indexInList = -1;
        int IFastListItem.index { get => indexInList; set => indexInList = value; }

        private readonly List<FPTransform> m_children = new();

        /// <summary>父级定点变换，根节点没有父级。</summary>
        public FPTransform parent { get; private set; }

        /// <summary>直接子级，不允许绕过 SetParent 修改层级。</summary>
        public IReadOnlyList<FPTransform> children => m_children;

        /// <summary>更换父级并保留局部变换。</summary>
        public void SetParent(FPTransform newParent)
        {
            if (parent == newParent) return;
            for (var ancestor = newParent; ancestor != null; ancestor = ancestor.parent)
            {
                if (ancestor == this) throw new ArgumentException("定点变换层级不能成环。", nameof(newParent));
            }

            parent?.m_children.Remove(this);
            parent = newParent;
            parent?.m_children.Add(this);
            MarkRotationScaleDirty();
        }

        private FixedPointVector3 m_position;

        private FixedPointVector3 m_euler;

        private FixedPointVector3 m_scale = FixedPointVector3.one;

        private FixedPointQuaternion m_localRotation = new(0, 0, 0, 1);

        internal int rotationScaleVersion = 1;

        private FixedPointMatrix m_cachedMatrix = FixedPointMatrix.Identity;
        private int m_cachedMatrixVersion;

        internal FPCollider m_firstCollider;

        internal void AttachCollider(FPCollider collider)
        {
            if (collider == null || ReferenceEquals(collider.boundTransform, this))
            {
                return;
            }

            collider.boundTransform?.DetachCollider(collider);
            collider.nextOnTransform = m_firstCollider;
            m_firstCollider = collider;
            collider.boundTransform = this;
        }

        internal void DetachCollider(FPCollider collider)
        {
            if (collider == null || !ReferenceEquals(collider.boundTransform, this))
            {
                return;
            }

            if (ReferenceEquals(m_firstCollider, collider))
            {
                m_firstCollider = collider.nextOnTransform;
            }
            else
            {
                var prev = m_firstCollider;
                while (prev != null && !ReferenceEquals(prev.nextOnTransform, collider))
                {
                    prev = prev.nextOnTransform;
                }

                if (prev != null)
                {
                    prev.nextOnTransform = collider.nextOnTransform;
                }
            }

            collider.nextOnTransform = null;
            collider.boundTransform = null;
        }

        private void MarkCollidersDirty()
        {
            for (var c = m_firstCollider; c != null; c = c.nextOnTransform)
            {
                c.MarkSpatialDirty();
            }

            for (var i = 0; i < m_children.Count; i++)
            {
                m_children[i].MarkCollidersDirty();
            }
        }

        private void MarkRotationScaleDirty()
        {
            rotationScaleVersion++;
            for (var c = m_firstCollider; c != null; c = c.nextOnTransform)
            {
                c.MarkSpatialDirty();
            }

            for (var i = 0; i < m_children.Count; i++)
            {
                m_children[i].MarkRotationScaleDirty();
            }
        }

        /// <summary>
        /// 获取或设置相对于父级变换的局部缩放。
        /// </summary>
        public FixedPointVector3 localScale
        {
            get => m_scale;
            set
            {
                m_scale = value;
                MarkRotationScaleDirty();
            }
        }

        /// <summary>
        /// 获取或设置相对于父级变换的局部位置。
        /// </summary>
        public FixedPointVector3 localPosition
        {
            get => m_position;
            set
            {
                m_position = value;
                MarkCollidersDirty();
            }
        }

        /// <summary>
        /// 用于计算带偏移量的位置（如碰撞体中心），比分别计算位置与偏移量更快。
        /// </summary>
        /// <param name="offset">叠加到局部位置上的偏移量。</param>
        /// <returns>叠加偏移量后的世界空间位置。</returns>
        internal FixedPointVector3 Position(FixedPointVector3 offset)
        {
            if (parent == null)
            {
                return m_position + offset;
            }

            return parent.position + parent.rotation * (m_position + offset);
        }

        /// <summary>
        /// 获取或设置世界空间下的位置。
        /// </summary>
        public FixedPointVector3 position
        {
            get
            {
                if (parent == null)
                {
                    return m_position;
                }

                return parent.position + parent.rotation * m_position;
            }
            set
            {
                if (parent == null)
                {
                    m_position = value;
                }
                else
                {
                    var p = value - parent.position;
                    m_position = FixedPointQuaternion.Inverse(parent.rotation) * p;
                }

                MarkCollidersDirty();
            }
        }

        /// <summary>
        /// 获取或设置相对于父级变换的局部旋转。
        /// </summary>
        public FixedPointQuaternion localRotation
        {
            get => m_localRotation;
            set
            {
                m_localRotation = value;
                MarkRotationScaleDirty();
            }
        }

        /// <summary>
        /// 获取或设置世界空间下的旋转。
        /// </summary>
        public FixedPointQuaternion rotation
        {
            get
            {
                if (parent == null)
                {
                    return m_localRotation;
                }

                return parent.rotation * m_localRotation;
            }
            set
            {
                if (parent == null)
                {
                    m_localRotation = value;
                }
                else
                {
                    m_localRotation = FixedPointQuaternion.Inverse(parent.rotation) * value;
                }

                MarkRotationScaleDirty();
            }
        }

        /// <summary>
        /// 获取或设置相对于父级变换的局部欧拉角（单位：度）。
        /// </summary>
        public FixedPointVector3 localEulerAngles
        {
            get
            {
                m_euler = m_localRotation.eulerAngles;
                return m_euler;
            }
            set
            {
                m_euler = value;
                m_localRotation = FixedPointQuaternion.Euler(m_euler);
                MarkRotationScaleDirty();
            }
        }

        /// <summary>
        /// 获取或设置世界空间下的欧拉角（单位：度）。
        /// </summary>
        public FixedPointVector3 eulerAngles
        {
            get
            {
                m_euler = m_localRotation.eulerAngles;
                return parent == null ? m_euler : rotation.eulerAngles;
            }
            set
            {
                rotation = FixedPointQuaternion.Euler(value);
                m_euler = m_localRotation.eulerAngles;
            }
        }

        /// <summary>
        /// 将变换按指定欧拉角叠加旋转（作用于局部旋转）。
        /// </summary>
        /// <param name="euler">旋转增量的欧拉角（单位：度）。</param>
        public void Rotate(FixedPointVector3 euler)
        {
            localRotation = m_localRotation * FixedPointQuaternion.Euler(euler);
        }

        /// <summary>
        /// 获取世界空间下的缩放（与父级缩放逐分量相乘）。
        /// </summary>
        public FixedPointVector3 scale =>
            parent == null ? localScale : FixedPointVector3.Scale(localScale, parent.scale);

        /// <summary>
        /// 获取由当前世界旋转构造的定点旋转矩阵（按旋转版本缓存，避免重复转换）。
        /// </summary>
        public FixedPointMatrix fixedPointMatrix
        {
            get
            {
                if (m_cachedMatrixVersion != rotationScaleVersion)
                {
                    m_cachedMatrix = FixedPointMatrix.CreateFromQuaternion(rotation);
                    m_cachedMatrixVersion = rotationScaleVersion;
                }

                return m_cachedMatrix;
            }
        }

        /// <summary>
        /// 获取世界空间下的前方向量（+Z）。
        /// </summary>
        public FixedPointVector3 forward => rotation * FixedPointVector3.forward;

        /// <summary>
        /// 获取世界空间下的后方向量（-Z）。
        /// </summary>
        public FixedPointVector3 back => rotation * FixedPointVector3.back;

        /// <summary>
        /// 获取世界空间下的上方向量（+Y）。
        /// </summary>
        public FixedPointVector3 up => rotation * FixedPointVector3.up;

        /// <summary>
        /// 获取世界空间下的下方向量（-Y）。
        /// </summary>
        public FixedPointVector3 down => rotation * FixedPointVector3.down;

        /// <summary>
        /// 获取世界空间下的右方向量（+X）。
        /// </summary>
        public FixedPointVector3 right => rotation * FixedPointVector3.right;

        /// <summary>
        /// 获取世界空间下的左方向量（-X）。
        /// </summary>
        public FixedPointVector3 left => rotation * FixedPointVector3.left;
    }
}
