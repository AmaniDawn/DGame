using System.Collections.Generic;
using DGame;
using SuperScrollView;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 单一 Item 类型的 LoopGridView 组件。
    /// </summary>
    public class UILoopGridViewWidget<T> : UIWidget where T : UILoopGridItemWidget, new()
    {
        /// <summary>
        /// LoopGridView组件
        /// </summary>
        public LoopGridView LoopRectView { private set; get; }

        private readonly DGameDictionary<int, T> m_itemCache = new DGameDictionary<int, T>();

        protected override void BindMemberProperty()
        {
            base.BindMemberProperty();
            LoopRectView = rectTransform.GetComponent<LoopGridView>();
        }

        protected override void OnDestroy()
        {
            base.OnDestroy();
            m_itemCache.Clear();
        }

        /// <summary>
        /// 统一刷新入口：无论数量是否变化，均保证可见项恰好重新绑定一次，无需先 SetListItemCount(0)。
        /// </summary>
        public void ReloadData(int count, bool resetPos = true)
        {
            LoopRectView?.ReloadData(count, resetPos);
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        public T CreateItem()
        {
            return CreateItem(typeof(T).Name);
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        public T CreateItem(string itemName)
        {
            return CreateItem(LoopRectView.NewListViewItem(itemName));
        }

        /// <summary>
        /// 创建Item
        /// </summary>
        public T CreateItem(GameObject prefab)
        {
            return prefab == null ? null : CreateItem(LoopRectView.NewListViewItem(prefab));
        }

        private T CreateItem(LoopGridViewItem item)
        {
            if (item == null)
            {
                return null;
            }

            if (m_itemCache.TryGetValue(item.GoId, out var cachedItem))
            {
                return cachedItem;
            }

            var widget = CreateWidget<T>(item.gameObject);
            if (widget == null)
            {
                return null;
            }

            widget.LoopItem = item;
            m_itemCache.Add(item.GoId, widget);
            return widget;
        }

        /// <summary>
        /// 获取所有Item列表
        /// </summary>
        public List<T> GetItemList()
        {
            var list = new List<T>();
            FillItemList(list);
            return list;
        }

        /// <summary>
        /// 填充所有Item到已有列表，避免每次刷新分配新列表。
        /// </summary>
        public void FillItemList(List<T> results)
        {
            results.Clear();
            foreach (var item in m_itemCache.Values)
            {
                results.Add(item);
            }
        }

        /// <summary>
        /// 获取Item数量
        /// </summary>
        public int GetItemCount()
        {
            return m_itemCache.Count;
        }

        /// <summary>
        /// 根据GoID获取Item
        /// </summary>
        public T GetItem(int goID)
        {
            return m_itemCache.TryGetValue(goID, out var item) ? item : null;
        }

        /// <summary>
        /// 获取Item。
        /// </summary>
        public T GetItemByIndex(int index)
        {
            return m_itemCache.GetValue(index);
        }
    }
}
