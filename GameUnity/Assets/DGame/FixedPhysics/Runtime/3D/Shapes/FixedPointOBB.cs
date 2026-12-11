/*
 * 创建日期：2022/11/1
 * 作者：応彧剛（yingyugang@gmail.com）
 * 用途：定义定点数有向包围盒。
 */
using System;
using DGame.FixedPoint;


namespace DGame.FixedPhysics
{
    /// <summary>
    /// 使用中心点、半尺寸和旋转描述的定点数有向包围盒。
    /// </summary>
    public class FixedPointOBB : FixedPointShape
    {
        /// <summary>包围盒中心点。</summary>
        public FixedPointVector3 position;

        /// <summary>包围盒沿三个局部坐标轴方向的半尺寸。</summary>
        public FixedPointVector3 size;

        bool isMatrixDirty;
        bool isQuaternionDirty;
        FixedPointMatrix m_orientation;

        /// <summary>
        /// 获取或设置包围盒的旋转矩阵。
        /// </summary>
        /// <remarks>设置矩阵后，四元数会在下次访问时按需更新。</remarks>
        public FixedPointMatrix orientation
        {
            get
            {
                if (isMatrixDirty)
                {
                    m_orientation = FixedPointMatrix.CreateFromQuaternion(m_quaternion);
                    isMatrixDirty = false;
                }

                return m_orientation;
            }
            set
            {
                m_orientation = value;
                isMatrixDirty = false;
                isQuaternionDirty = true;
            }
        }

        FixedPointQuaternion m_quaternion;

        /// <summary>
        /// 获取或设置包围盒的旋转四元数。
        /// </summary>
        /// <remarks>设置四元数后，旋转矩阵会在下次访问时按需更新。</remarks>
        public FixedPointQuaternion quaternion
        {
            get
            {
                if (isQuaternionDirty)
                {
                    m_quaternion = FixedPointQuaternion.CreateFromMatrix(m_orientation);
                    isQuaternionDirty = false;
                }

                return m_quaternion;
            }
            set
            {
                m_quaternion = value;
                isQuaternionDirty = false;
                isMatrixDirty = true;
            }
        }

        /// <summary>
        /// 可选的轴对齐包围盒缓存；当前类不会自动维护该字段。
        /// </summary>
        public FixedPointAABB aabb;

        /// <summary>
        /// 创建位于原点、半尺寸为零且无旋转的有向包围盒。
        /// </summary>
        public FixedPointOBB()
        {
            m_orientation = FixedPointMatrix.Identity;
            m_quaternion = FixedPointQuaternion.identity;
            shape = ShapeType.OBB;
        }

        /// <summary>
        /// 使用旋转矩阵创建有向包围盒。
        /// </summary>
        /// <param name="position">包围盒中心点。</param>
        /// <param name="size">沿三个局部坐标轴方向的半尺寸。</param>
        /// <param name="orientation">包围盒旋转矩阵。</param>
        /// <exception cref="ArgumentOutOfRangeException">任意半尺寸分量小于零。</exception>
        public FixedPointOBB(FixedPointVector3 position, FixedPointVector3 size, FixedPointMatrix orientation)
        {
            ValidateSize(size);
            this.position = position;
            this.size = size;
            m_orientation = orientation;
            m_quaternion = FixedPointQuaternion.CreateFromMatrix(orientation);
            shape = ShapeType.OBB;
        }

        /// <summary>
        /// 使用旋转四元数创建有向包围盒。
        /// </summary>
        /// <param name="position">包围盒中心点。</param>
        /// <param name="size">沿三个局部坐标轴方向的半尺寸。</param>
        /// <param name="orientation">包围盒旋转四元数。</param>
        /// <exception cref="ArgumentOutOfRangeException">任意半尺寸分量小于零。</exception>
        public FixedPointOBB(FixedPointVector3 position, FixedPointVector3 size, FixedPointQuaternion orientation)
        {
            ValidateSize(size);
            this.position = position;
            this.size = size;
            m_quaternion = orientation;
            m_orientation = FixedPointMatrix.CreateFromQuaternion(orientation);
            shape = ShapeType.OBB;
        }

        /// <summary>
        /// 使用欧拉角创建有向包围盒。
        /// </summary>
        /// <param name="position">包围盒中心点。</param>
        /// <param name="size">沿三个局部坐标轴方向的半尺寸。</param>
        /// <param name="orientation">以度为单位的欧拉角。</param>
        /// <exception cref="ArgumentOutOfRangeException">任意半尺寸分量小于零。</exception>
        public FixedPointOBB(FixedPointVector3 position, FixedPointVector3 size, FixedPointVector3 orientation)
        {
            ValidateSize(size);
            this.position = position;
            this.size = size;
            m_quaternion = FixedPointQuaternion.Euler(orientation);
            m_orientation = FixedPointMatrix.CreateFromQuaternion(m_quaternion);
            shape = ShapeType.OBB;
        }


        /// <summary>
        /// 判断指定点是否位于有向包围盒内部或边界上。
        /// </summary>
        /// <param name="point">待检测的世界坐标点。</param>
        /// <returns>点位于包围盒内部或边界上时返回 <see langword="true"/>。</returns>
        public bool PointInOBB(FixedPointVector3 point)
        {
            return FixedPointIntersection.PointInOBB(point, position, size, orientation);
        }

        /// <summary>
        /// 验证有向包围盒的半尺寸是否合法。
        /// </summary>
        /// <param name="size">待验证的半尺寸。</param>
        /// <exception cref="ArgumentOutOfRangeException">任意半尺寸分量小于零。</exception>
        private static void ValidateSize(FixedPointVector3 size)
        {
            if (size.x < FixedPoint64.Zero || size.y < FixedPoint64.Zero || size.z < FixedPoint64.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(size), "有向包围盒的半尺寸不能小于零。");
            }
        }
    }
}
