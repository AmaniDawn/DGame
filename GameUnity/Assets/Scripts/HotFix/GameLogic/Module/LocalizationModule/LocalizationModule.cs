using DGame;
using GameProto;
using PlayerPrefsUtil = DGame.Utility.PlayerPrefsUtil;

namespace GameLogic
{
    public class LocalizationModule : DGame.Module, ILocalizationModule
    {
        private ILocalizationHelper m_localizationHelper;
        private bool m_savePending;

        public void SetLocalizationHelper(ILocalizationHelper localizationHelper)
        {
            m_localizationHelper = localizationHelper;
            m_savePending = false;
        }

        public override void OnCreate()
        {
        }

        public override void OnDestroy()
        {
            SetLocalizationHelper(null);
        }

        public LocalAreaType CurrentLanguage => m_localizationHelper?.CurrentLanguage ?? LocalAreaType.CN;

        public LocalAreaType SystemLanguage => m_localizationHelper?.SystemLanguage ?? LocalizationUtil.SystemLanguage;

        public void InitializeLanguage(bool editorSimulate)
        {
            if (m_localizationHelper == null) return;
            if (editorSimulate)
            {
                ApplyLanguage(LocalAreaType.CN, false);
                return;
            }

            // SetInt 成功但 Save 失败时，读回的内存值不能证明偏好已写入磁盘。
            if (m_savePending)
            {
                ApplyLanguage(CurrentLanguage, true);
                return;
            }

            bool hasSavedLanguage = PlayerPrefsUtil.HasKey(Constant.Settings.LANGUAGE);
            var language = hasSavedLanguage
                ? (LocalAreaType)PlayerPrefsUtil.GetInt(Constant.Settings.LANGUAGE, -1)
                : SystemLanguage;
            if (!ContainsLanguage(language))
            {
                language = LocalAreaType.EN;
                hasSavedLanguage = false;
            }
            ApplyLanguage(language, !hasSavedLanguage);
        }

        public bool ContainsLanguage(LocalAreaType language) => m_localizationHelper?.ContainsLanguage(language) == true;

        public bool ContainsLanguage(int language) => ContainsLanguage((LocalAreaType)language);

        public bool SetLanguage(LocalAreaType language)
            => (language != CurrentLanguage || m_savePending) && ApplyLanguage(language, true);

        public bool SetLanguage(int language) => SetLanguage((LocalAreaType)language);

        private bool ApplyLanguage(LocalAreaType language, bool save)
        {
            bool changed = language != CurrentLanguage;
            if (changed && m_localizationHelper?.SetLanguage(language) != true) return false;

            // 先处理当前选择的保存状态，避免事件回调切换语言后被旧请求覆盖。
            m_savePending = false;
            if (save)
            {
                try
                {
                    SaveLanguagePreference(language);
                }
                catch (System.Exception e)
                {
                    m_savePending = true;
                    DLogger.Warning($"语言偏好保存失败，当前语言仍为 {language}: {e}");
                }
            }
            if (changed) GameEvent.Get<ILocalization>().OnLanguageChanged((int)language);
            return changed;
        }

        protected virtual void SaveLanguagePreference(LocalAreaType language)
            => PlayerPrefsUtil.SetInt(Constant.Settings.LANGUAGE, (int)language);
    }
}
