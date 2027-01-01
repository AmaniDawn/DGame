using GameProto;

namespace GameLogic
{
    public interface ILocalizationModule
    {
        /// <summary>
        /// 获取本地化语言
        /// </summary>
        LocalAreaType CurrentLanguage { get; }

        /// <summary>
        /// 获取系统语言
        /// </summary>
        LocalAreaType SystemLanguage { get; }

        /// <summary>
        /// 设置本地化辅助器
        /// </summary>
        /// <param name="localizationHelper"></param>
        void SetLocalizationHelper(ILocalizationHelper localizationHelper);

        /// <summary>
        /// 安装辅助器后恢复语言。编辑器模拟模式启动时使用中文，保留已保存的选择。
        /// </summary>
        void InitializeLanguage(bool editorSimulate);

        /// <summary>
        /// 检查是否存在语言
        /// </summary>
        /// <param name="language">语言</param>
        /// <returns></returns>
        bool ContainsLanguage(LocalAreaType language);

        /// <summary>
        /// 检查是否存在语言
        /// </summary>
        /// <param name="language">语言</param>
        /// <returns></returns>
        bool ContainsLanguage(int language);

        /// <summary>
        /// 语言切换后通知监听者。保存失败时，再次传入相同语言会重试保存。
        /// </summary>
        /// <param name="language">语言</param>
        /// <returns>仅当当前语言发生变化时返回 true，单独重试保存返回 false。</returns>
        bool SetLanguage(LocalAreaType language);

        /// <summary>
        /// 语言切换后通知监听者。保存失败时，再次传入相同语言会重试保存。
        /// </summary>
        /// <param name="language">语言</param>
        /// <returns>仅当当前语言发生变化时返回 true，单独重试保存返回 false。</returns>
        bool SetLanguage(int language);
    }
}
