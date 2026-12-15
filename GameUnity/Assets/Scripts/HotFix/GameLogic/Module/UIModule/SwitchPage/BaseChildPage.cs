using UnityEngine;

namespace GameLogic
{
    /// <summary>
    /// 子页面共享数据类
    /// </summary>
    public class ChildPageShareData
    {
        private readonly object[] m_shareDatas = new object[3];

        /// <summary>
        /// 获取共享数据1
        /// </summary>
        public object ShareData1 => m_shareDatas[0];

        /// <summary>
        /// 获取共享数据2
        /// </summary>
        public object ShareData2 => m_shareDatas[1];

        /// <summary>
        /// 获取共享数据3
        /// </summary>
        public object ShareData3 => m_shareDatas[2];

        /// <summary>
        /// 设置共享数据
        /// </summary>
        /// <param name="index">数据索引(0-2)</param>
        /// <param name="shareData">共享数据</param>
        public void SetShareData(int index, object shareData)
        {
            if (index < 0 || index >= m_shareDatas.Length)
            {
                return;
            }
            m_shareDatas[index] = shareData;
        }
    }

    /// <summary>
    /// 子页面基类
    /// </summary>
    public class BaseChildPage : UIWidget
    {
        protected ChildPageShareData m_shareData;
        protected SwitchPageMgr m_switchPageMgr;
        private GameObject m_root;

        /// <summary>
        /// 注册页面时注入上下文，早于控件的 OnCreate 和 OnRefresh。
        /// </summary>
        /// <param name="shareData">共享数据</param>
        /// <param name="switchPageMgr">页签切换管理器</param>
        public void Init(ChildPageShareData shareData, SwitchPageMgr switchPageMgr)
        {
            m_shareData = shareData;
            m_switchPageMgr = switchPageMgr;
        }

        // 根节点属于页面类型而非 Tab；一个 Tab 可以同时显示多个不同的页面。
        internal bool BindRoot(GameObject root)
        {
            if (gameObject != null || m_root != null)
            {
                return gameObject == root || m_root == root;
            }
            m_root = root;
            m_root.SetActive(false);
            return true;
        }

        internal bool EnsureCreated(UIBase owner, Transform parent)
        {
            if (IsDestroyed)
            {
                return false;
            }
            if (gameObject != null)
            {
                return true;
            }

            // 先隐藏创建；组合页中途失败时保留已准备的实例，重试只补缺失的页面。
            return m_root != null
                ? Create(owner, m_root, visible: false)
                : CreateByPath(GetType().Name, owner, parent, visible: false);
        }

        /// <summary>切换成功后调用；多个 Tab 共享页面时也会收到新的 Tab ID。</summary>
        /// <param name="oldShowType">原 Tab ID</param>
        /// <param name="newShowType">新 Tab ID</param>
        public virtual void OnPageShowed(int oldShowType, int newShowType)
        { }

        /// <summary>
        /// 刷新当前子页面
        /// </summary>
        public virtual void RefreshCurrentChildPage()
        { }

        /// <summary>
        /// 获取或设置共享数据1
        /// </summary>
        public object ShareData1 {get => m_shareData.ShareData1; set => m_shareData.SetShareData(0, value); }

        /// <summary>
        /// 获取或设置共享数据2
        /// </summary>
        public object ShareData2 {get => m_shareData.ShareData2; set => m_shareData.SetShareData(1, value); }

        /// <summary>
        /// 获取或设置共享数据3
        /// </summary>
        public object ShareData3 {get => m_shareData.ShareData3; set => m_shareData.SetShareData(2, value); }
    }
}
