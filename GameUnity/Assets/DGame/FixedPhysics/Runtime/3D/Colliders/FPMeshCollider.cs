using System;
using System.Collections.Generic;
using DGame.FixedPoint;

namespace DGame.FixedPhysics
{
    /// <summary>
    /// 使用定点数三角形数据表示的网格碰撞器。
    /// </summary>
    public class FPMeshCollider : FPCollider
    {
        /// <summary>相对于碰撞器中心、已应用旋转和缩放的顶点。</summary>
        internal FixedPointVector3[] vertices = Array.Empty<FixedPointVector3>();

        /// <summary>网格三角形索引，每三个元素定义一个三角形。</summary>
        internal int[] triangles = Array.Empty<int>();

        /// <summary>每个三角形在世界坐标中的单位法线。</summary>
        internal FixedPointVector3[] normals = Array.Empty<FixedPointVector3>();

        /// <summary>每个三角形平面沿世界法线到世界原点的有符号距离。</summary>
        internal FixedPoint64[] distances = Array.Empty<FixedPoint64>();

        /// <summary>每个三角形相对于碰撞器中心的最小边界。</summary>
        internal FixedPointVector3[] minimals = Array.Empty<FixedPointVector3>();

        /// <summary>每个三角形相对于碰撞器中心的最大边界。</summary>
        internal FixedPointVector3[] maximals = Array.Empty<FixedPointVector3>();

        private FixedPointVector3[] localVertices = Array.Empty<FixedPointVector3>();
        private FixedPoint64[] m_localDistances = Array.Empty<FixedPoint64>();
        private FixedPointVector3 m_localMin;
        private FixedPointVector3 m_localMax;
        private int m_cachedRotScaleVersion = -1;
        private bool m_geometryDirty = true;

        private const int BvhLeafTriangleCount = 4;
        private MeshBvhNode[] m_bvhNodes = Array.Empty<MeshBvhNode>();
        private int[] m_bvhTriangleIndices = Array.Empty<int>();
        private int m_bvhNodeCount;

        /// <summary>使用碰撞器本地空间的顶点与三角形索引初始化网格。</summary>
        public void InitColliderSize(FixedPointVector3[] localPoints, int[] indices)
        {
            localVertices = localPoints;
            triangles = indices;
            m_geometryDirty = true;
            MarkSpatialDirty();
        }

        /// <summary>网格包含的三角形数。</summary>
        public int TriangleCount => triangles.Length / 3;

        /// <summary>获取网格碰撞器类型。</summary>
        public override ColliderType colliderType => ColliderType.Mesh;

        /// <summary>
        /// 重建变换后的三角形数据并更新轴对齐包围盒。
        /// </summary>
        public override void UpdateAABB()
        {
            if (localVertices.Length == 0)
            {
                vertices = Array.Empty<FixedPointVector3>();
                triangles = Array.Empty<int>();
                normals = Array.Empty<FixedPointVector3>();
                distances = Array.Empty<FixedPoint64>();
                m_localDistances = Array.Empty<FixedPoint64>();
                minimals = Array.Empty<FixedPointVector3>();
                maximals = Array.Empty<FixedPointVector3>();
                m_bvhNodeCount = 0;
                m_localMin = FixedPointVector3.zero;
                m_localMax = FixedPointVector3.zero;
                m_min = position;
                m_max = position;
                m_geometryDirty = false;
                m_cachedRotScaleVersion = fpTransform != null ? fpTransform.rotationScaleVersion : -1;
                return;
            }

            var pos = position;
            var currentVersion = fpTransform.rotationScaleVersion;
            if (!m_geometryDirty && m_cachedRotScaleVersion == currentVersion && m_bvhNodeCount > 0)
            {
                // 纯平移快路径：复用旋转后的顶点、法线与局部 BVH，仅更新包围盒与平面距离。
                var triangleCount = normals.Length;
                for (var i = 0; i < triangleCount; i++)
                {
                    distances[i] = m_localDistances[i] + FixedPointVector3.Dot(normals[i], pos);
                }

                m_min = m_localMin + pos;
                m_max = m_localMax + pos;
                return;
            }

            if (vertices.Length != localVertices.Length)
            {
                vertices = new FixedPointVector3[localVertices.Length];
            }

            var scale = fpTransform.scale;
            var rotation = fpTransform.rotation;
            m_localMin = FixedPointVector3.one * FixedPoint64.MaxValue;
            m_localMax = FixedPointVector3.one * FixedPoint64.MinValue;

            for (var i = 0; i < localVertices.Length; i++)
            {
                var transformedVertex = rotation * FixedPointVector3.Scale(localVertices[i], scale);
                vertices[i] = transformedVertex;
                m_localMin = FixedPointVector3.Min(m_localMin, transformedVertex);
                m_localMax = FixedPointVector3.Max(m_localMax, transformedVertex);
            }

            RebuildTriangles(pos);
            m_geometryDirty = false;
            m_cachedRotScaleVersion = currentVersion;
            m_min = m_localMin + pos;
            m_max = m_localMax + pos;
        }

        /// <summary>
        /// 根据三个顶点计算三角形所在平面的单位法线和世界距离。
        /// </summary>
        private static void FromTriangle(FixedPointVector3 point, FixedPointVector3 point1,
            FixedPointVector3 point2, FixedPointVector3 worldPosition, out FixedPointVector3 normal,
            out FixedPoint64 distance)
        {
            var cross = FixedPointVector3.Cross(point1 - point, point2 - point);

            if (cross.IsZero())
            {
                normal = FixedPointVector3.zero;
                distance = FixedPoint64.Zero;
                return;
            }

            normal = cross.normalized;
            distance = FixedPointVector3.Dot(normal, point + worldPosition);
        }


        /// <summary>
        /// 确保三角形包围盒在每个坐标轴上具有最小厚度。
        /// </summary>
        private static void AdjustForMinimumThickness(ref FixedPointVector3 min, ref FixedPointVector3 max)
        {
            if (max.x - min.x < FixedPoint64.EN2)
            {
                min.x -= 0.01;
                max.x += 0.01;
            }

            if (max.y - min.y < FixedPoint64.EN2)
            {
                min.y -= 0.01;
                max.y += 0.01;
            }

            if (max.z - min.z < FixedPoint64.EN2)
            {
                min.z -= 0.01;
                max.z += 0.01;
            }
        }

        /// <summary>
        /// 根据当前变换后的顶点重建三角形法线、平面距离和局部边界。
        /// </summary>
        private void RebuildTriangles(FixedPointVector3 worldPos)
        {
            var triangleCount = triangles.Length / 3;

            if (normals.Length != triangleCount || distances.Length != triangleCount ||
                m_localDistances.Length != triangleCount ||
                minimals.Length != triangleCount || maximals.Length != triangleCount)
            {
                normals = new FixedPointVector3[triangleCount];
                distances = new FixedPoint64[triangleCount];
                m_localDistances = new FixedPoint64[triangleCount];
                minimals = new FixedPointVector3[triangleCount];
                maximals = new FixedPointVector3[triangleCount];
            }

            for (var i = 0; i < triangleCount; i++)
            {
                var triangleOffset = i * 3;
                var point = vertices[triangles[triangleOffset]];
                var point1 = vertices[triangles[triangleOffset + 1]];
                var point2 = vertices[triangles[triangleOffset + 2]];

                FromTriangle(point, point1, point2, FixedPointVector3.zero, out normals[i], out m_localDistances[i]);
                distances[i] = m_localDistances[i] + FixedPointVector3.Dot(normals[i], worldPos);
                var triangleMin = FixedPointVector3.Min(point, FixedPointVector3.Min(point1, point2));
                var triangleMax = FixedPointVector3.Max(point, FixedPointVector3.Max(point1, point2));
                AdjustForMinimumThickness(ref triangleMin, ref triangleMax);
                minimals[i] = triangleMin;
                maximals[i] = triangleMax;
            }

            RebuildBvh(triangleCount);
        }

        /// <summary>收集世界 AABB 与查询范围重叠的三角形索引。</summary>
        internal void CollectTriangleCandidates(
            FixedPointVector3 queryMin,
            FixedPointVector3 queryMax,
            List<int> results)
        {
            results.Clear();
            if (m_bvhNodeCount == 0)
            {
                return;
            }

            var meshPosition = position;
            CollectBvhCandidates(0, queryMin - meshPosition, queryMax - meshPosition, results);
        }

        /// <summary>读取指定三角形的三个世界空间顶点。</summary>
        public void GetWorldTriangle(int triangleIndex, out FixedPointVector3 a,
            out FixedPointVector3 b, out FixedPointVector3 c)
        {
            var offset = triangleIndex * 3;
            var meshPosition = position;
            a = vertices[triangles[offset]] + meshPosition;
            b = vertices[triangles[offset + 1]] + meshPosition;
            c = vertices[triangles[offset + 2]] + meshPosition;
        }

        private void RebuildBvh(int triangleCount)
        {
            if (triangleCount == 0)
            {
                m_bvhNodeCount = 0;
                return;
            }

            if (m_bvhTriangleIndices.Length != triangleCount)
            {
                m_bvhTriangleIndices = new int[triangleCount];
            }

            var requiredNodeCount = triangleCount * 2 - 1;
            if (m_bvhNodes.Length < requiredNodeCount)
            {
                m_bvhNodes = new MeshBvhNode[requiredNodeCount];
            }

            for (var i = 0; i < triangleCount; i++)
            {
                m_bvhTriangleIndices[i] = i;
            }

            m_bvhNodeCount = 0;
            BuildBvhNode(0, triangleCount);
        }

        private int BuildBvhNode(int start, int count)
        {
            var nodeIndex = m_bvhNodeCount++;
            var min = FixedPointVector3.one * FixedPoint64.MaxValue;
            var max = FixedPointVector3.one * FixedPoint64.MinValue;
            var centroidMin = min;
            var centroidMax = max;

            for (var i = start; i < start + count; i++)
            {
                var triangleIndex = m_bvhTriangleIndices[i];
                min = FixedPointVector3.Min(min, minimals[triangleIndex]);
                max = FixedPointVector3.Max(max, maximals[triangleIndex]);
                var centroid = (minimals[triangleIndex] + maximals[triangleIndex]) * FixedPoint64.Half;
                centroidMin = FixedPointVector3.Min(centroidMin, centroid);
                centroidMax = FixedPointVector3.Max(centroidMax, centroid);
            }

            if (count <= BvhLeafTriangleCount)
            {
                m_bvhNodes[nodeIndex] = new MeshBvhNode
                {
                    min = min,
                    max = max,
                    start = start,
                    count = count,
                    left = -1,
                    right = -1
                };
                return nodeIndex;
            }

            var centroidExtent = centroidMax - centroidMin;
            var splitAxis = centroidExtent.x >= centroidExtent.y && centroidExtent.x >= centroidExtent.z
                ? 0
                : centroidExtent.y >= centroidExtent.z ? 1 : 2;
            SortTriangleRangeByAxis(start, start + count - 1, splitAxis);
            var leftCount = count / 2;
            var left = BuildBvhNode(start, leftCount);
            var right = BuildBvhNode(start + leftCount, count - leftCount);
            m_bvhNodes[nodeIndex] = new MeshBvhNode
            {
                min = min,
                max = max,
                start = 0,
                count = 0,
                left = left,
                right = right
            };
            return nodeIndex;
        }

        private void SortTriangleRangeByAxis(int left, int right, int axis)
        {
            while (left < right)
            {
                var i = left;
                var j = right;
                var pivot = GetTriangleCentroidAxis(m_bvhTriangleIndices[(left + right) / 2], axis);
                while (i <= j)
                {
                    while (GetTriangleCentroidAxis(m_bvhTriangleIndices[i], axis) < pivot) i++;
                    while (GetTriangleCentroidAxis(m_bvhTriangleIndices[j], axis) > pivot) j--;
                    if (i > j) continue;
                    (m_bvhTriangleIndices[i], m_bvhTriangleIndices[j]) =
                        (m_bvhTriangleIndices[j], m_bvhTriangleIndices[i]);
                    i++;
                    j--;
                }

                if (j - left < right - i)
                {
                    if (left < j) SortTriangleRangeByAxis(left, j, axis);
                    left = i;
                }
                else
                {
                    if (i < right) SortTriangleRangeByAxis(i, right, axis);
                    right = j;
                }
            }
        }

        private FixedPoint64 GetTriangleCentroidAxis(int triangleIndex, int axis)
        {
            var centroid = (minimals[triangleIndex] + maximals[triangleIndex]) * FixedPoint64.Half;
            return axis == 0 ? centroid.x : axis == 1 ? centroid.y : centroid.z;
        }

        private void CollectBvhCandidates(
            int nodeIndex,
            FixedPointVector3 queryMin,
            FixedPointVector3 queryMax,
            List<int> results)
        {
            var node = m_bvhNodes[nodeIndex];
            if (!FixedPointIntersection.IntersectWithAABBAndAABBFixedPoint(
                    queryMin, queryMax, node.min, node.max))
            {
                return;
            }

            if (node.count > 0)
            {
                for (var i = node.start; i < node.start + node.count; i++)
                {
                    var triangleIndex = m_bvhTriangleIndices[i];
                    if (FixedPointIntersection.IntersectWithAABBAndAABBFixedPoint(
                            queryMin, queryMax, minimals[triangleIndex], maximals[triangleIndex]))
                    {
                        results.Add(triangleIndex);
                    }
                }

                return;
            }

            CollectBvhCandidates(node.left, queryMin, queryMax, results);
            CollectBvhCandidates(node.right, queryMin, queryMax, results);
        }

        private struct MeshBvhNode
        {
            internal FixedPointVector3 min;
            internal FixedPointVector3 max;
            internal int left;
            internal int right;
            internal int start;
            internal int count;
        }
    }
}
