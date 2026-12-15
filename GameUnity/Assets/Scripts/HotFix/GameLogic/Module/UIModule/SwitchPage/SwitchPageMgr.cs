using System;
using System.Collections.Generic;
using DGame;
using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 页签切换管理器，用于管理 Tab 按钮和对应子页面的切换逻辑。
    /// </summary>
    public sealed class SwitchPageMgr
    {
        private sealed class TabPageInfo
        {
            public readonly int ID;
            public readonly List<BaseChildPage> Pages = new List<BaseChildPage>(1);
            public SwitchTabItem TabItem;
            public string TabName;
            public bool AutoSize;

            public TabPageInfo(int id) => ID = id;

            public void ApplyName()
            {
                if (AutoSize)
                {
                    TabItem?.UpdateTabNameChangeSize(TabName);
                }
                else
                {
                    TabItem?.UpdateTabName(TabName);
                }
            }
        }

        /// <summary>
        /// oldTabIndex newTabIndex
        /// </summary>
        private event Action<int, int> m_switchTabAction;

        // tab按钮父节点
        private readonly Transform m_tfTabParent;

        /// <summary>
        /// 获取子页面父节点 Transform。
        /// </summary>
        public Transform TfChildPageParent { get; private set; }

        private readonly Dictionary<int, TabPageInfo> m_tabPageInfoDict = new Dictionary<int, TabPageInfo>(8);
        private readonly Dictionary<Type, BaseChildPage> m_childPageDict = new Dictionary<Type, BaseChildPage>(8);
        private readonly List<TabPageInfo> m_tabs = new List<TabPageInfo>(8);
        private readonly UIBase m_owner;
        private TabPageInfo m_currentTab;
        private TabPageInfo m_pendingTab;
        private readonly HashSet<int> m_switchChain = new HashSet<int>();
        private readonly ChildPageShareData m_shareData = new ChildPageShareData();

        /// <summary>
        /// 获取共享数据 1。
        /// </summary>
        public object ShareData1 => m_shareData.ShareData1;

        /// <summary>
        /// 获取共享数据 2。
        /// </summary>
        public object ShareData2 => m_shareData.ShareData2;

        /// <summary>
        /// 获取共享数据 3。
        /// </summary>
        public object ShareData3 => m_shareData.ShareData3;

        /// <summary>
        /// 获取 Tab 总数。
        /// </summary>
        public int TabCount => m_tabPageInfoDict.Count;

        /// <summary>
        /// 初始化页签切换管理器。
        /// </summary>
        /// <param name="tfTabParent">Tab 按钮的父节点</param>
        /// <param name="tfChildPageParent">子页面的父节点</param>
        /// <param name="parentWindow">父窗口</param>
        public SwitchPageMgr(Transform tfTabParent, Transform tfChildPageParent, UIWindow parentWindow)
            : this(tfTabParent, tfChildPageParent, (UIBase)parentWindow)
        {
        }

        /// <summary>
        /// 嵌套页签传入所属 Widget，按钮和页面随该 Widget 一起销毁。
        /// </summary>
        public SwitchPageMgr(Transform tfTabParent, Transform tfChildPageParent, UIBase owner)
        {
            m_tfTabParent = tfTabParent;
            m_owner = owner;
            TfChildPageParent = tfChildPageParent;
        }

        /// <summary>
        /// 添加 Tab 切换事件监听。
        /// </summary>
        /// <param name="switchTabAction">切换事件回调，参数为 (旧 Tab ID, 新 Tab ID)</param>
        public void AddSwitchAction(Action<int, int> switchTabAction)
        {
            m_switchTabAction += switchTabAction;
        }

        /// <summary>
        /// 移除 Tab 切换事件监听。
        /// </summary>
        /// <param name="switchTabAction">要移除的切换事件回调</param>
        public void RemoveSwitchAction(Action<int, int> switchTabAction)
        {
            m_switchTabAction -= switchTabAction;
        }

        /// <summary>
        /// 绑定子页面类型到指定 Tab ID。
        /// </summary>
        /// <typeparam name="T">子页面类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        public void BindChildPage<T>(int tabID) where T : BaseChildPage, new()
        {
            BindChildPage<T>(tabID, string.Empty);
        }

        /// <summary>
        /// 绑定子页面类型到指定 Tab ID。
        /// </summary>
        /// <typeparam name="T">子页面类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        /// <param name="tabName">Tab 名称</param>
        /// <param name="goPage">已有页面根节点。同一管理器内，同类型的页面由多个 Tab 共享。</param>
        public void BindChildPage<T>(int tabID, string tabName, GameObject goPage = null) where T : BaseChildPage, new()
        {
            if (!m_childPageDict.TryGetValue(typeof(T), out var page))
            {
                page = new T();
                page.Init(m_shareData, this);
                m_childPageDict.Add(typeof(T), page);
            }

            if (goPage != null && !page.BindRoot(goPage))
            {
                DLogger.Error($"{typeof(T).Name} 已绑定其他页面节点，无法重复绑定 Tab {tabID}。");
                return;
            }

            if (!m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo = new TabPageInfo(tabID);
                m_tabPageInfoDict.Add(tabID, tabInfo);
                m_tabs.Add(tabInfo);
            }

            if (!tabInfo.Pages.Contains(page))
            {
                tabInfo.Pages.Add(page);
            }
            SetTabName(tabID, tabName);
        }

        /// <summary>
        /// 创建所有已绑定页面的 Tab。
        /// </summary>
        /// <typeparam name="T">Tab 类型</typeparam>
        /// <param name="tabID">默认选中的 Tab ID</param>
        /// <param name="tabTemp">Tab 预制体（可选）</param>
        /// <param name="needSwitch">是否切换到指定 Tab</param>
        public void CreateTab<T>(int tabID, GameObject tabTemp = null, bool needSwitch = true) where T : SwitchTabItem, new()
        {
            InternalCreateTab<T>(tabID, tabTemp, needSwitch, false);
        }

        /// <summary>
        /// 创建单个 Tab。
        /// </summary>
        /// <typeparam name="T">Tab 类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        /// <param name="tabTemp">Tab 预制体（可选）</param>
        /// <param name="needSwitch">是否切换到指定 Tab</param>
        public void CreateSingleTab<T>(int tabID, GameObject tabTemp = null, bool needSwitch = true) where T : SwitchTabItem, new()
        {
            if (!m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                return;
            }

            if (EnsureTab<T>(tabInfo, tabTemp, false) != null && needSwitch)
            {
                SwitchPage(tabID);
            }
        }

        /// <summary>
        /// 通过预制体创建 Tab。
        /// </summary>
        /// <typeparam name="T">Tab 类型</typeparam>
        /// <param name="tabID">默认选中的 Tab ID</param>
        /// <param name="tabTemp">Tab 预制体</param>
        /// <param name="needSwitch">是否切换到指定 Tab</param>
        /// <param name="setSizeDelta">是否自动调整大小</param>
        public void CreateTabByPrefab<T>(int tabID, GameObject tabTemp, bool needSwitch = true, bool setSizeDelta = true) where T : SwitchTabItem, new()
        {
            if (tabTemp == null)
            {
                DLogger.Fatal("CreateTabByPrefab failed, prefab is null: {0}", typeof(T).Name);
                return;
            }

            InternalCreateTab<T>(tabID, tabTemp, needSwitch, setSizeDelta);
        }

        /// <summary>
        /// 通过类型创建 Tab。
        /// </summary>
        /// <typeparam name="T">Tab 类型</typeparam>
        /// <param name="tabID">默认选中的 Tab ID</param>
        /// <param name="needSwitch">是否切换到指定 Tab</param>
        /// <param name="setSizeDelta">是否自动调整大小</param>
        public void CreateTabByType<T>(int tabID, bool needSwitch = true, bool setSizeDelta = true) where T : SwitchTabItem, new()
        {
            InternalCreateTab<T>(tabID, null, needSwitch, setSizeDelta);
        }

        /// <summary>
        /// 通过类型创建 Tab 并执行回调。
        /// </summary>
        /// <typeparam name="T">Tab 类型</typeparam>
        /// <param name="tabID">默认选中的 Tab ID</param>
        /// <param name="action">对类型匹配的页签调用，参数是注册顺序索引和页签实例。</param>
        /// <param name="needSwitch">是否切换到指定 Tab</param>
        /// <param name="setSizeDelta">是否自动调整大小</param>
        public void CreateTabByType<T>(int tabID, Action<int, T> action, bool needSwitch = true, bool setSizeDelta = true) where T : SwitchTabItem, new()
        {
            InternalCreateTab(tabID, null, needSwitch, setSizeDelta, action);
        }

        private SwitchTabItem EnsureTab<T>(TabPageInfo info, GameObject tabTemp, bool autoSize) where T : SwitchTabItem, new()
        {
            if (m_owner.IsDestroyed)
            {
                return null;
            }

            if (info.TabItem == null || info.TabItem.IsDestroyed)
            {
                var tab = tabTemp != null
                    ? m_owner.CreateWidgetByPrefab<T>(tabTemp, m_tfTabParent)
                    : m_owner.CreateWidgetByType<T>(m_tfTabParent);
                if (tab == null)
                {
                    return null;
                }

                info.TabItem = tab;
                info.AutoSize = autoSize;
                tab.TabID = info.ID;
                tab.BindClickEvent(OnTabClick);
                info.ApplyName();
                tab.SetSelectedState(info == m_currentTab);
            }
            else if (info.TabItem is T && info.AutoSize != autoSize)
            {
                info.AutoSize = autoSize;
                info.ApplyName();
            }

            return info.TabItem;
        }

        private void InternalCreateTab<T>(int tabID, GameObject tabTemp, bool needSwitch, bool setSizeDelta,
            Action<int, T> callback = null) where T : SwitchTabItem, new()
        {
            for (int i = 0; i < m_tabs.Count; i++)
            {
                var tab = EnsureTab<T>(m_tabs[i], tabTemp, setSizeDelta);
                if (tab == null)
                {
                    return;
                }
                if (tab is T typedTab)
                {
                    callback?.Invoke(i, typedTab);
                }
            }

            if (needSwitch)
            {
                SwitchPage(tabID);
            }
        }

        /// <summary>
        /// 设置自定义 Tab 点击事件。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="clickAction">点击事件回调</param>
        /// <param name="shareData1">共享数据 1（可选）</param>
        /// <param name="shareData2">共享数据 2（可选）</param>
        /// <param name="shareData3">共享数据 3（可选）</param>
        public void SetCustomTabClickAction(int tabID, Action<SwitchTabItem> clickAction, object shareData1 = null,
            object shareData2 = null, object shareData3 = null)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.BindClickEvent(clickAction, shareData1, shareData2, shareData3);
            }
        }

        /// <summary>恢复已创建页签的默认切页行为。传 null 给自定义绑定则只清空点击。</summary>
        public void ResetTabClickAction(int tabID) => GetTabByID(tabID)?.BindClickEvent(OnTabClick);

        private void OnTabClick(SwitchTabItem tabItem) => SwitchPage(tabItem.TabID);

        /// <summary>同一页只刷新内容，不重置选中状态、不发切换通知。</summary>
        public void SwitchOrRefreshPage(int tabID)
        {
            if (m_currentTab?.ID == tabID)
            {
                RefreshCurrentChildPage();
                return;
            }
            SwitchPage(tabID);
        }

        /// <summary>
        /// 仅在目标页全部准备成功后切换。回调里的切页延后处理，保留最后一个有效请求；
        /// 同一轮不反复进入同一 ID，避免页面相互跳转形成死循环。
        /// </summary>
        public void SwitchPage(int tabID)
        {
            if (!m_tabPageInfoDict.TryGetValue(tabID, out var target) || target == m_currentTab || m_owner.IsDestroyed)
            {
                return;
            }

            if (m_switchChain.Count > 0)
            {
                m_pendingTab = target;
                return;
            }

            try
            {
                while (target != null && !m_owner.IsDestroyed && m_switchChain.Add(target.ID))
                {
                    m_pendingTab = null;
                    foreach (var page in target.Pages)
                    {
                        if (!page.EnsureCreated(m_owner, TfChildPageParent))
                        {
                            return;
                        }
                    }

                    ShowTab(target);
                    target = m_pendingTab;
                }
            }
            finally
            {
                m_pendingTab = null;
                m_switchChain.Clear();
            }
        }

        private void ShowTab(TabPageInfo target)
        {
            var previous = m_currentTab;
            int oldID = GetCurrentShowTabID();
            m_currentTab = target;

            if (previous != null)
            {
                previous.TabItem?.SetSelectedState(false);
                foreach (var page in previous.Pages)
                {
                    if (!target.Pages.Contains(page))
                    {
                        page.Show(false);
                    }
                }
            }
            target.TabItem?.SetSelectedState(true);
            foreach (var page in target.Pages)
            {
                page.Show(true);
            }

            // 共享页面不重复显隐，但仍需用新 ID 切换数据（如多个排行榜）。
            foreach (var page in target.Pages)
            {
                page.OnPageShowed(oldID, target.ID);
            }
            m_switchTabAction?.Invoke(oldID, target.ID);
        }

        /// <summary>
        /// 根据类型获取子页面。
        /// </summary>
        /// <param name="pageType">页面类型</param>
        /// <returns>子页面实例</returns>
        public BaseChildPage GetChildPageByType(Type pageType)
            => m_childPageDict.GetValueOrDefault(pageType);

        /// <summary>
        /// 刷新当前显示的子页面。
        /// </summary>
        public void RefreshCurrentChildPage()
        {
            if (m_currentTab != null)
            {
                RefreshChildPage(m_currentTab.ID);
            }
        }

        /// <summary>
        /// 刷新指定 Tab ID 对应的子页面。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        public void RefreshChildPage(int tabID)
        {
            if (!m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                return;
            }
            foreach (var page in tabInfo.Pages)
            {
                if (page.gameObject != null)
                {
                    page.RefreshCurrentChildPage();
                }
            }
        }

        /// <summary>
        /// 尝试获取指定类型的子页面。
        /// </summary>
        /// <typeparam name="T">子页面类型</typeparam>
        /// <param name="page">输出子页面实例</param>
        /// <returns>是否成功获取</returns>
        public bool TryGetChildPage<T>(out T page) where T : BaseChildPage
        {
            page = GetChildPage<T>();
            return page != null;
        }

        /// <summary>
        /// 获取指定类型的子页面。
        /// </summary>
        /// <typeparam name="T">子页面类型</typeparam>
        /// <returns>子页面实例</returns>
        public T GetChildPage<T>() where T : BaseChildPage
        {
            return m_childPageDict.TryGetValue(typeof(T), out var page) ? page as T : null;
        }

        /// <summary>
        /// 判断是否包含指定 Tab ID 的子页面。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <returns>是否包含</returns>
        public bool ContainsChildPage(int tabID) => ContainsTab(tabID);

        /// <summary>
        /// 判断是否包含指定 Tab ID。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <returns>是否包含</returns>
        public bool ContainsTab(int tabID) => m_tabPageInfoDict.ContainsKey(tabID);

        /// <summary>
        /// 获取当前显示的 Tab ID。
        /// </summary>
        /// <returns>当前 Tab ID，未选中时返回 -100。</returns>
        public int GetCurrentShowTabID() => m_currentTab?.ID ?? -100;

        /// <summary>
        /// 设置共享数据。
        /// </summary>
        /// <param name="shareDataIndex">共享数据索引 (0-2)，对应 ShareData1 至 ShareData3</param>
        /// <param name="shareData">共享数据</param>
        public void SetShareData(int shareDataIndex, object shareData)
            => m_shareData.SetShareData(shareDataIndex, shareData);

        /// <summary>
        /// 根据 Tab ID 获取对应的子页面。
        /// </summary>
        /// <typeparam name="T">子页面类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        /// <returns>子页面实例</returns>
        public T GetChildPageByTabID<T>(int tabID) where T : BaseChildPage
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                foreach (var page in tabInfo.Pages)
                {
                    if (page is T result)
                    {
                        return result;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// 绑定多个子页面类型到指定 Tab ID（2个）。
        /// </summary>
        /// <typeparam name="T">第一个子页面类型</typeparam>
        /// <typeparam name="U">第二个子页面类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        /// <param name="tabName">Tab 名称</param>
        public void BindChildPage<T, U>(int tabID, string tabName)
            where T : BaseChildPage, new()
            where U : BaseChildPage, new()
        {
            BindChildPage<T>(tabID, tabName);
            BindChildPage<U>(tabID, tabName);
        }


        /// <summary>
        /// 绑定多个子页面类型到指定 Tab ID（3个）。
        /// </summary>
        /// <typeparam name="T">第一个子页面类型</typeparam>
        /// <typeparam name="U">第二个子页面类型</typeparam>
        /// <typeparam name="V">第三个子页面类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        /// <param name="tabName">Tab 名称</param>
        public void BindChildPage<T, U, V>(int tabID, string tabName)
            where T : BaseChildPage, new()
            where U : BaseChildPage, new()
            where V : BaseChildPage, new()
        {
            BindChildPage<T>(tabID, tabName);
            BindChildPage<U>(tabID, tabName);
            BindChildPage<V>(tabID, tabName);
        }

        /// <summary>
        /// 绑定多个子页面类型到指定 Tab ID（4个）。
        /// </summary>
        /// <typeparam name="T">第一个子页面类型</typeparam>
        /// <typeparam name="U">第二个子页面类型</typeparam>
        /// <typeparam name="V">第三个子页面类型</typeparam>
        /// <typeparam name="W">第四个子页面类型</typeparam>
        /// <param name="tabID">Tab ID</param>
        /// <param name="tabName">Tab 名称</param>
        public void BindChildPage<T, U, V, W>(int tabID, string tabName)
            where T : BaseChildPage, new()
            where U : BaseChildPage, new()
            where V : BaseChildPage, new()
            where W : BaseChildPage, new()
        {
            BindChildPage<T>(tabID, tabName);
            BindChildPage<U>(tabID, tabName);
            BindChildPage<V>(tabID, tabName);
            BindChildPage<W>(tabID, tabName);
        }

        /// <summary>
        /// 获取父窗口。
        /// </summary>
        /// <returns>父窗口实例</returns>
        public UIWindow GetParentWindow() => m_owner as UIWindow ?? (m_owner as UIWidget)?.ParentWindow;

        /// <summary>
        /// 设置 Tab 红点显示状态。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="isShow">是否显示红点</param>
        public void SetTabRedNode(int tabID, bool isShow)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.SetRedNodeActive(isShow);
            }
        }

        /// <summary>
        /// 将已创建的 Tab 绑定到红点树节点，应在创建 Tab 完成后调用。
        /// </summary>
        /// <param name="tabID">Tab ID。</param>
        /// <param name="redDotNodeId">已注册的红点节点 ID。</param>
        public void BindTabRedDot(int tabID, int redDotNodeId)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.BindRedDot(redDotNodeId);
            }
        }

        /// <summary>
        /// 设置 Tab 图标。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="selectIconPath">选中状态图标路径</param>
        /// <param name="noSelectIconPath">未选中状态图标路径</param>
        public void SetTabIcon(int tabID, string selectIconPath, string noSelectIconPath)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.SetTabIcon(selectIconPath, noSelectIconPath);
            }
        }

        /// <summary>
        /// 设置 Tab 图标位置。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="selectedIconPos">选中状态图标位置</param>
        /// <param name="noSelectIconPos">未选中状态图标位置</param>
        public void SetTabIconPos(int tabID, Vector2 selectedIconPos, Vector2 noSelectIconPos)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.SetTabIconPos(selectedIconPos, noSelectIconPos);
            }
        }

        /// <summary>
        /// 设置 Tab 文本字体大小。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="fontSize">字体大小</param>
        public void SetTabTextFontSize(int tabID, int fontSize)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.SetTabTextFontSize(fontSize);
            }
        }

        /// <summary>
        /// 设置 Tab 背景图。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="selectBgPath">选中状态背景路径</param>
        /// <param name="noSelectBgPath">未选中状态背景路径</param>
        public void SetTabBg(int tabID, string selectBgPath, string noSelectBgPath)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.SetTabBg(selectBgPath, noSelectBgPath);
            }
        }

        /// <summary>
        /// 设置所有 Tab 的背景图。
        /// </summary>
        /// <param name="selectBgPath">选中状态背景路径</param>
        /// <param name="noSelectBgPath">未选中状态背景路径</param>
        public void SetAllTabBg(string selectBgPath, string noSelectBgPath)
        {
            foreach (var tabInfo in m_tabPageInfoDict.Values)
            {
                tabInfo.TabItem?.SetTabBg(selectBgPath, noSelectBgPath);
            }
        }

        /// <summary>
        /// 设置 Tab 名称。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="tabName">Tab 名称</param>
        public void SetTabName(int tabID, string tabName)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo) && tabInfo.TabName != tabName)
            {
                tabInfo.TabName = tabName;
                tabInfo.ApplyName();
            }
        }

        /// <summary>
        /// 设置 Tab 文本颜色。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <param name="selectedColor">选中状态颜色（十六进制）</param>
        /// <param name="noSelectColor">未选中状态颜色（十六进制）</param>
        public void SetTabTextColor(int tabID, string selectedColor, string noSelectColor)
        {
            if (m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo))
            {
                tabInfo.TabItem?.SetTabTextColor(selectedColor, noSelectColor);
            }
        }

        /// <summary>
        /// 设置所有 Tab 的文本颜色。
        /// </summary>
        /// <param name="selectedColor">选中状态颜色（十六进制）</param>
        /// <param name="noSelectColor">未选中状态颜色（十六进制）</param>
        public void SetAllTabTextColor(string selectedColor, string noSelectColor)
        {
            foreach (var tabInfo in m_tabPageInfoDict.Values)
            {
                tabInfo.TabItem?.SetTabTextColor(selectedColor, noSelectColor);
            }
        }

        /// <summary>
        /// 根据 Tab ID 获取 Tab 项。
        /// </summary>
        /// <param name="tabID">Tab ID</param>
        /// <returns>Tab 项实例</returns>
        public SwitchTabItem GetTabByID(int tabID)
        {
            return m_tabPageInfoDict.TryGetValue(tabID, out var tabInfo) ? tabInfo.TabItem : null;
        }

        #region 页签从前到后排序

        private readonly List<int> m_idListTemp = new List<int>();

        /// <summary>仅调整已创建按钮的显示顺序，不改变注册顺序或创建回调索引。</summary>
        public void SortTab()
        {
            m_idListTemp.Clear();
            foreach (var tab in m_tabs)
            {
                if (tab.TabItem?.gameObject != null)
                {
                    m_idListTemp.Add(tab.ID);
                }
            }
            m_idListTemp.Sort();
            for (int i = 0; i < m_idListTemp.Count; i++)
            {
                GetTabByID(m_idListTemp[i]).transform.SetSiblingIndex(i);
            }
        }

        #endregion
    }
}
