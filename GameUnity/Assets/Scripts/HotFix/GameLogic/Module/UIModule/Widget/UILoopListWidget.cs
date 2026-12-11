using System;
using System.Collections.Generic;
using DGame;
using SuperScrollView;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// UI列表。
    /// </summary>
    public class UILoopListWidget<TItem, TData> : UIListBase<TItem, TData> where TItem : UILoopItemWidget, new()
    {
        /// <summary>
        /// LoopRectView
        /// </summary>
        public LoopListView2 LoopRectView { private set; get; }

        /// <summary>
        /// Item字典
        /// </summary>
        private DGameDictionary<int, TItem> m_itemCache = new DGameDictionary<int, TItem>();

        /// <summary>
        /// 计算偏差后的ItemList
        /// </summary>
        private List<TItem> m_items = new List<TItem>();

        /// <summary>
        /// 计算偏差后的ItemList
        /// </summary>
        public List<TItem> items => m_items;

        protected override void BindMemberProperty()
        {
            base.BindMemberProperty();
            LoopRectView = rectTransform.GetComponent<LoopListView2>();
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            LoopRectView.InitListView(0, OnGetItemByIndex);
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            m_tpFuncItem = null;
            m_items.Clear();
            m_itemCache.Clear();
        }

        /// <summary>
        /// Item回调函数
        /// </summary>
        protected Action<TItem, int> m_tpFuncItem;

        /// <summary>
        /// 统一刷新入口：无论数量是否变化，均保证可见项恰好重新绑定一次。
        /// </summary>
        public void ReloadData(int count, bool resetPos = true)
        {
            m_num = Mathf.Max(0, count);
            LoopRectView.ReloadData(m_num, resetPos);
        }

        /// <summary>
        /// 设置显示数据
        /// </summary>
        /// <param name="n"></param>
        /// <param name="datas"></param>
        /// <param name="funcItem"></param>
        protected override void AdjustItemNum(int n, List<TData> datas = null, Action<TItem, int> funcItem = null)
        {
            // 与原 SetListItemCount 行为一致：数量变化才回到顶部，同数量刷新保留当前滚动位置。
            var resetPos = n != LoopRectView.ItemTotalCount;
            base.AdjustItemNum(n, datas, funcItem);
            m_tpFuncItem = funcItem;
            LoopRectView.ReloadData(n, resetPos);
        }

        /// <summary>
        /// 获取Item
        /// </summary>
        /// <param name="listView"></param>
        /// <param name="index"></param>
        /// <returns></returns>
        protected LoopListViewItem2 OnGetItemByIndex(LoopListView2 listView, int index)
        {
            if (index < 0 || index >= Num) return null;
            var item = BaseItemPrefab == null ? CreateItem() : CreateItem(BaseItemPrefab);
            if (item == null) return null;
            item.SetItemIndex(index);
            UpdateListItem(item, index, m_tpFuncItem);
            item.SetSelected(index == m_selectIndex);
            return item.LoopItem;
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        /// <returns></returns>
        public TItem CreateItem()
        {
            return CreateItem(typeof(TItem).Name);
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        /// <param name="itemName"></param>
        /// <returns></returns>
        public TItem CreateItem(string itemName)
        {
            TItem widget = null;
            LoopListViewItem2 item = LoopRectView.NewListViewItem(itemName);

            if (item != null)
            {
                widget = CreateItem(item);
            }

            return widget;
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        /// <param name="prefab"></param>
        /// <returns></returns>
        public TItem CreateItem(GameObject prefab)
        {
            TItem widget = null;
            LoopListViewItem2 item = LoopRectView.NewListViewItem(prefab);

            if (item != null)
            {
                widget = CreateItem(item);
            }

            return widget;
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        /// <param name="item"></param>
        /// <returns></returns>
        private TItem CreateItem(LoopListViewItem2 item)
        {
            if (!m_itemCache.TryGetValue(item.GoId, out var widget))
            {
                widget = CreateWidget<TItem>(item.gameObject);
                widget.LoopItem = item;
                m_itemCache.Add(item.GoId, widget);
            }

            return widget;
        }

        /// <summary>
        /// 获取当前可见索引对应的item
        /// </summary>
        /// <param name="i"></param>
        /// <returns></returns>
        public override TItem GetItem(int i)
        {
            if (LoopRectView == null || i < 0 || i >= Num)
            {
                return null;
            }

            var loopItem = LoopRectView.GetShownItemByItemIndex(i);
            if (loopItem == null)
            {
                return null;
            }

            return m_itemCache.TryGetValue(loopItem.GoId, out var widget) ? widget : null;
        }

        /// <summary>
        /// 获取itemList
        /// </summary>
        /// <returns></returns>
        public List<TItem> GetItemList()
        {
            m_items.Clear();

            for (int i = 0; i < m_itemCache.Count; i++)
            {
                m_items.Add(m_itemCache.GetValue(i));
            }

            return m_items;
        }

        /// <summary>
        /// 获取当前起始索引
        /// </summary>
        /// <returns></returns>
        public int GetItemStartIndex()
        {
            return LoopRectView.ShownItemCount > 0 ? LoopRectView.GetFirstShownItemIndexAndOffset().mItemIndex : -1;
        }
    }
}