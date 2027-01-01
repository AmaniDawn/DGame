using GameProto;

namespace GameLogic
{
    public class DGameLocalizationHelper : ILocalizationHelper
    {
        public LocalAreaType CurrentLanguage { get; set; }

        public LocalAreaType SystemLanguage => LocalizationUtil.SystemLanguage;

        public bool ContainsLanguage(LocalAreaType language) => ContainsLanguage((int)language);

        public bool ContainsLanguage(int language) => language >= 0 && language < (int)LocalAreaType.MAX;

        public bool SetLanguage(LocalAreaType language)
        {
            if (!ContainsLanguage(language) || language == CurrentLanguage) return false;
            CurrentLanguage = language;
            return true;
        }

        public bool SetLanguage(int language) => SetLanguage((LocalAreaType)language);
    }
}
