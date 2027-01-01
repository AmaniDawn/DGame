using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    /// <summary>从正上方起算，沿圆周或扇形排列参与布局的子项。</summary>
    [AddComponentMenu("Layout/环形与扇形布局组", 150)]
    public class CircleLayoutGroup : LayoutGroup
    {
        public enum LayoutMode
        {
            [InspectorName("圆形平均分布")]
            Circle = 0,

            [InspectorName("扇形分布")]
            Sector = 1,
        }

        public LayoutMode mode = LayoutMode.Circle;
        public float radius = 100f;
        public float initAngle;
        public bool keepRadLen;
        public float keepRadLenVal = 50f;
        public float sectorAngle = 90f;
        public bool sectorAlignCenter;
        public bool sectorClockwise = true;
        public Vector2 circleCenter;
        public bool controlChildSize;
        public Vector2 childSize = new Vector2(100f, 100f);

        /// <summary>最近一次布局实际参与的子项数，不含未激活和忽略布局的子项。</summary>
        public int LayoutChildCount => rectChildren.Count;

        public override void CalculateLayoutInputHorizontal()
        {
            // 基类每轮重新筛选、排序子项并释放上一轮驱动。数量相同也可能已换序或替换。
            base.CalculateLayoutInputHorizontal();
            CalculateRadial();
        }

        // 两轴位置和尺寸在同一次遍历中完成。
        public override void CalculateLayoutInputVertical() { }
        public override void SetLayoutHorizontal() { }
        public override void SetLayoutVertical() { }

        /// <summary>返回首项角度和相邻项间隔，单位为弧度，顺时针为正。供布局和编辑器预览共用。</summary>
        public (float start, float step) GetLayoutAngles()
        {
            int count = rectChildren.Count;
            float start = initAngle * Mathf.Deg2Rad;
            if (count == 0)
                return (start, 0f);
            if (mode == LayoutMode.Circle)
                return (start, 2f * Mathf.PI / count);

            float span = sectorAngle * Mathf.Deg2Rad;
            float step;
            if (keepRadLen)
                step = radius == 0f ? 0f : keepRadLenVal / radius;
            else if (sectorAlignCenter)
                step = span / (count + 1);
            else
                step = count > 1 ? span / (count - 1) : 0f;

            float direction = sectorClockwise ? 1f : -1f;
            if (sectorAlignCenter)
                start += direction * (span - step * (count - 1)) * 0.5f;
            return (start, direction * step);
        }

        protected void CalculateRadial()
        {
            int count = rectChildren.Count;
            if (count == 0)
            {
                SetLayoutSize(0f, Vector2.zero);
                return;
            }

            var (start, step) = GetLayoutAngles();
            var direction = new Vector2(Mathf.Sin(start), Mathf.Cos(start));
            float sin = Mathf.Sin(step);
            float cos = Mathf.Cos(step);
            var center = new Vector2(0.5f, 0.5f);
            var driven = DrivenTransformProperties.Anchors | DrivenTransformProperties.AnchoredPosition |
                         DrivenTransformProperties.Pivot;
            if (controlChildSize)
                driven |= DrivenTransformProperties.SizeDelta;

            Vector2 min = Vector2.positiveInfinity;
            Vector2 max = Vector2.negativeInfinity;
            for (int i = 0; i < count; i++)
            {
                RectTransform child = rectChildren[i];
                m_Tracker.Add(this, child, driven);
                if (child.pivot != center) child.pivot = center;
                if (child.anchorMin != center) child.anchorMin = center;
                if (child.anchorMax != center) child.anchorMax = center;
                if (controlChildSize && child.sizeDelta != childSize) child.sizeDelta = childSize;

                Vector2 offset = radius * direction;
                Vector2 position = circleCenter + offset;
                if (child.anchoredPosition != position) child.anchoredPosition = position;

                // 子项锚点已重合，sizeDelta 即实际尺寸。平移圆心不影响包围盒大小。
                Vector2 half = child.sizeDelta * 0.5f;
                min = Vector2.Min(min, offset - half);
                max = Vector2.Max(max, offset + half);
                direction = new Vector2(direction.x * cos + direction.y * sin, direction.y * cos - direction.x * sin);
            }

            SetLayoutSize(radius, max - min);
        }

        private void SetLayoutSize(float minimum, Vector2 preferred)
        {
#if UNITY_6000_6_OR_NEWER
            // uGUI 2.6 在最小尺寸之后增加最大尺寸，环形布局不设上限。
            SetLayoutInputForAxis(minimum, LayoutUtility.DefaultMaxSize, preferred.x, 0, 0);
            SetLayoutInputForAxis(minimum, LayoutUtility.DefaultMaxSize, preferred.y, 0, 1);
#else
            SetLayoutInputForAxis(minimum, preferred.x, 0, 0);
            SetLayoutInputForAxis(minimum, preferred.y, 0, 1);
#endif
        }
    }
}
