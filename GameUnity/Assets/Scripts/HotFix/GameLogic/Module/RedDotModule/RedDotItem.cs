using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
	/// <summary>
	/// 红点UI控件（差量刷新零多余 Rebuild + 数字字符串缓存零 GC）
	/// </summary>
	public class RedDotItem : UIWidget
	{
		private const int MAX_DISPLAY_NUMBER = 99;
		private const string OVERFLOW_TEXT = "99+";
		private static readonly string[] s_numberTexts = CreateNumberTexts();

		private static string[] CreateNumberTexts()
		{
			var texts = new string[MAX_DISPLAY_NUMBER + 1];
			for (int i = 0; i <= MAX_DISPLAY_NUMBER; i++)
			{
				texts[i] = i.ToString();
			}
			return texts;
		}

		#region 脚本工具生成的代码

		private Image m_imgRed;
		private Image m_imgTextRed;
		private Text m_textRed;
		private GameObject m_goNewRed;

		protected override void ScriptGenerator()
		{
			m_imgRed = FindChildComponent<Image>("m_imgRed");
			m_imgTextRed = FindChildComponent<Image>("m_imgTextRed");
			m_textRed = FindChildComponent<Text>("m_imgTextRed/m_textRed");
			m_goNewRed = FindChild("m_goNewRed").gameObject;
		}

		#endregion

		#region 字段

		private RedDotNode m_redDotNode;

		/// <summary>
		/// 关联的红点节点
		/// </summary>
		public RedDotNode RedDotNode => m_redDotNode;

		private bool m_isInit;
		private bool m_imgRedActive = true;
		private bool m_imgTextRedActive = true;
		private bool m_goNewRedActive = true;
		private int m_lastDisplayCount = -1;

		#endregion

		#region override

		protected override void BindMemberProperty()
		{
			m_imgRedActive = m_imgRed.gameObject.activeSelf;
			m_imgTextRedActive = m_imgTextRed.gameObject.activeSelf;
			m_goNewRedActive = m_goNewRed.activeSelf;
			m_lastDisplayCount = -1;

			SetImgRedActive(false);
			SetImgTextRedActive(false);
			SetImgNewRedActive(false);
		}

		protected override void OnDestroy()
		{
			if (!m_isInit)
			{
				return;
			}
			m_redDotNode?.RemoveListener(OnRedDotValueChanged);
			m_isInit = false;
			m_redDotNode = null;
			m_lastDisplayCount = -1;
		}

		#endregion

		#region 函数

		/// <summary>
		/// 初始化红点控件
		/// </summary>
		/// <param name="redDotNodeID">红点节点ID</param>
		public void Init(int redDotNodeID)
		{
			if (m_redDotNode != null)
			{
				if (m_redDotNode.Id == redDotNodeID)
				{
					if (!m_isInit)
					{
						m_redDotNode.AddListener(OnRedDotValueChanged);
						m_isInit = true;
						OnRedDotValueChanged(m_redDotNode);
					}
					return;
				}
				m_redDotNode.RemoveListener(OnRedDotValueChanged);
				m_isInit = false;
			}

			m_redDotNode = GameModule.RedDotModule.GetNode(redDotNodeID);
			if (m_redDotNode == null)
			{
				SetImgRedActive(false);
				SetImgTextRedActive(false);
				SetImgNewRedActive(false);
				return;
			}

			if (!m_isInit)
			{
				m_redDotNode.AddListener(OnRedDotValueChanged);
				m_isInit = true;
			}

			// 立即同步当前状态
			OnRedDotValueChanged(m_redDotNode);
		}

		/// <summary>
		/// 设置普通红点图片的显示状态（状态未变时跳过 SetActive）
		/// </summary>
		/// <param name="isActive">是否显示</param>
		public void SetImgRedActive(bool isActive)
		{
			if (m_imgRedActive == isActive)
			{
				return;
			}
			m_imgRedActive = isActive;
			m_imgRed.gameObject.SetActive(isActive);
		}

		/// <summary>
		/// 设置数字红点图片的显示状态（状态未变时跳过 SetActive）
		/// </summary>
		/// <param name="isActive">是否显示</param>
		public void SetImgTextRedActive(bool isActive)
		{
			if (m_imgTextRedActive == isActive)
			{
				return;
			}
			m_imgTextRedActive = isActive;
			m_imgTextRed.gameObject.SetActive(isActive);
		}

		/// <summary>
		/// 设置数字红点显示的数量（零 GC，99+ 饱和跳过重复赋值）
		/// </summary>
		/// <param name="count">红点数量</param>
		public void SetImgTextRedCount(int count)
		{
			int displayKey = count > MAX_DISPLAY_NUMBER ? MAX_DISPLAY_NUMBER + 1 : (count < 0 ? 0 : count);
			if (m_lastDisplayCount == displayKey)
			{
				return;
			}

			m_lastDisplayCount = displayKey;
			m_textRed.text = displayKey > MAX_DISPLAY_NUMBER ? OVERFLOW_TEXT : s_numberTexts[displayKey];
		}

		/// <summary>
		/// 设置NEW标签红点的显示状态（状态未变时跳过 SetActive）
		/// </summary>
		/// <param name="isActive">是否显示</param>
		public void SetImgNewRedActive(bool isActive)
		{
			if (m_goNewRedActive == isActive)
			{
				return;
			}
			m_goNewRedActive = isActive;
			m_goNewRed.SetActive(isActive);
		}

		#endregion

		#region 事件

		private void OnRedDotValueChanged(RedDotNode redDotNode)
		{
			if (redDotNode == null)
			{
				return;
			}

			int value = redDotNode.Value;
			bool isShow = value > 0;
			RedDotType type = redDotNode.Type;

			bool showDot = isShow && type != RedDotType.Number && type != RedDotType.New;
			bool showNumber = isShow && type == RedDotType.Number;
			bool showNew = isShow && type == RedDotType.New;

			SetImgRedActive(showDot);
			SetImgTextRedActive(showNumber);
			SetImgNewRedActive(showNew);

			if (showNumber)
			{
				SetImgTextRedCount(value);
			}
		}

		#endregion
	}
}
