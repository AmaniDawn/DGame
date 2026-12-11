using SuperScrollView;

namespace GameLogic
{
    public class UILoopGridItemWidget : SelectItemBase
    {
        /// <summary>
        /// Loop GridView Item组件
        /// </summary>
        public LoopGridViewItem LoopItem { set; get; }

        /// <summary>
        /// 索引，与 SelectItemBase.m_itemIndex 保持一致
        /// </summary>
        public int Index => GetItemIndex();

        /// <summary>
        /// 更新Item数据
        /// </summary>
        /// <param name="index">索引</param>
        public virtual void UpdateItem(int index)
        {
            SetItemIndex(index);
        }
    }
}