using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DGame;
using GameProto;

namespace GameLogic
{
	public partial class MainWindow
	{
		protected override void BindMemberProperty()
		{
			GuideMgr.Instance.TryStartGuide(9000);
			// DLogger.Warning(Utility.TimeUtil.CalcDiffDay(1769745600, 1769839200));

			var optionsList = new List<Dropdown.OptionData>();

			for (int i = 0; i < (int)LocalAreaType.MAX; i++)
			{
				Dropdown.OptionData optionData = new Dropdown.OptionData();
				optionData.text = GetLanguageStr((LocalAreaType)i);
				optionsList.Add(optionData);
			}

			m_dropDownLanguage.ClearOptions();
			m_dropDownLanguage.AddOptions(optionsList);
			m_dropDownLanguage.onValueChanged.AddListener(OnDropdownSelect);
			// Dropdown 重选当前项不会触发 onValueChanged，重新打开时让模块补存未写入的选择。
			m_dropDownLanguage.AddCustomEventListener(EventTriggerType.PointerClick, RetryLanguageSave);
			m_dropDownLanguage.AddCustomEventListener(EventTriggerType.Submit, RetryLanguageSave);
			RefreshUI();
		}

		public string GetLanguageStr(LocalAreaType lang)
			=> lang == LocalAreaType.INDO ? "印尼" : LocalizationUtil.GetLanguage(lang);

		protected override void RegisterEvent()
		{
			AddUIEvent<int>(ILocalization_Event.OnLanguageChanged, _ =>
			{
				RefreshUI();
			});
		}

		void OnDropdownSelect(int val)
		{
			GameModule.LocalizationModule.SetLanguage(val);
		}

		private static void RetryLanguageSave(BaseEventData _)
		{
			var module = GameModule.LocalizationModule;
			module.SetLanguage(module.CurrentLanguage);
		}

		public void RefreshUI()
		{
			m_dropDownLanguage.SetValueWithoutNotify((int)GameModule.LocalizationModule.CurrentLanguage);
			m_btnStartGame.GetComponentInChildren<Text>().text = G.R(TextDefine.ID_LABEL_START_GAME);
		}

		#region 事件

		private partial void OnClickStartGameBtn()
		{
		}

		private partial void OnClickQuitGameBtn()
		{
		}

		#endregion
	}
}
