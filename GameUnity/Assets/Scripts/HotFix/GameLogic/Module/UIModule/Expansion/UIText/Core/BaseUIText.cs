using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GameLogic
{
    [System.Serializable]
    public class BaseUIText : Text, IMeshModifier
    {
        [SerializeField] private UITextSpacingExtend m_uiTextSpacingExtend = new UITextSpacingExtend();
        [SerializeField] private UITextVertexColorExtend m_uiTextVertexColorExtend = new UITextVertexColorExtend();
        [SerializeField] private UITextShadowExtend m_uiTextShadowExtend = new UITextShadowExtend();
        [SerializeField] private UITextOutlineExtend m_uiTextOutlineExtend = new UITextOutlineExtend();
        [SerializeField] private UITextGradientColorExtend m_uiTextGradientColorExtend = new UITextGradientColorExtend();
        [SerializeField] private UITextCircleExtend m_uiTextCircleExtend = new UITextCircleExtend();

        [SerializeField] private bool m_isUseBestFitFont;

        public UITextOutlineExtend UITextOutlineExtend => m_uiTextOutlineExtend;
        public UITextGradientColorExtend UITextGradientColorExtend => m_uiTextGradientColorExtend;
        public UITextShadowExtend UITextShadowExtend => m_uiTextShadowExtend;
        public UITextSpacingExtend UITextSpacingExtend => m_uiTextSpacingExtend;

        /// <summary>
        /// 当前可见的文字行数
        /// </summary>
        public int VisibleLines { get; private set; }
        private readonly UIVertex[] m_tmpVerts = new UIVertex[4];
        private TextGenerationSettings m_lastFitSettings;
        private string m_lastFitText;
        private int m_fitFontSize;

        protected override void Awake()
        {
            base.Awake();
            UITextOutlineExtend?.Initialize(this);
            UITextShadowExtend?.Initialize(this);
            UITextGradientColorExtend?.Initialize(this);
        }

        protected override void OnPopulateMesh(VertexHelper toFill)
        {
            if (font == null)
            {
                toFill.Clear();
                VisibleLines = 0;
                return;
            }

            try
            {
                if (m_isUseBestFitFont && resizeTextForBestFit && font.dynamic && !string.IsNullOrEmpty(text))
                {
                    m_DisableFontTextureRebuiltCallback = true;
                    PopulateBestFitMesh(toFill);
                }
                else
                {
                    base.OnPopulateMesh(toFill);
                }

                VisibleLines = toFill.currentVertCount > 0 ? cachedTextGenerator.lineCount : 0;
            }
            finally
            {
                m_DisableFontTextureRebuiltCallback = false;
            }
        }

        private void PopulateBestFitMesh(VertexHelper toFill)
        {
            UseFitSettings();
            IList<UIVertex> verts = cachedTextGenerator.verts;
            float unitsPerPixel = 1 / pixelsPerUnit;
            int vertCount = verts.Count;
            // 没有要处理的对象时，直接return。
            if (vertCount <= 0)
            {
                toFill.Clear();
                return;
            }
            Vector2 roundingOffset = new Vector2(verts[0].position.x, verts[0].position.y) * unitsPerPixel;
            roundingOffset = PixelAdjustPoint(roundingOffset) - roundingOffset;
            toFill.Clear();

            for (int i = 0; i < vertCount; ++i)
            {
                int tempVertsIndex = i & 3;
                m_tmpVerts[tempVertsIndex] = verts[i];
                m_tmpVerts[tempVertsIndex].position *= unitsPerPixel;
                if (roundingOffset != Vector2.zero)
                {
                    m_tmpVerts[tempVertsIndex].position.x += roundingOffset.x;
                    m_tmpVerts[tempVertsIndex].position.y += roundingOffset.y;
                }

                if (tempVertsIndex == 3)
                {
                    toFill.AddUIVertexQuad(m_tmpVerts);
                }
            }
        }

        private void UseFitSettings()
        {
            TextGenerationSettings settings = GetGenerationSettings(rectTransform.rect.size);
            settings.resizeTextForBestFit = false;

            // 字体图集重建只需重新生成最终字号的网格，不必再次请求所有试探字号。
            var fitSettings = settings;
            fitSettings.color = Color.clear;
            if (m_fitFontSize <= 0 || m_lastFitText != text || !m_lastFitSettings.Equals(fitSettings))
            {
                int minSize = Mathf.Max(1, resizeTextMinSize);
                int maxSize = Mathf.Max(minSize, resizeTextMaxSize);
                int bestSize = minSize;
                int textLength = text.Length;

                // 二分查找能完整显示文本的最大字号，减少动态字体图集中的中间字号。
                while (minSize <= maxSize)
                {
                    int size = minSize + (maxSize - minSize) / 2;
                    settings.fontSize = size;
                    if (cachedTextGenerator.PopulateWithErrors(text, settings, gameObject) &&
                        cachedTextGenerator.characterCountVisible >= textLength)
                    {
                        bestSize = size;
                        minSize = size + 1;
                    }
                    else
                    {
                        maxSize = size - 1;
                    }
                }

                m_fitFontSize = bestSize;
                m_lastFitText = text;
                m_lastFitSettings = fitSettings;
            }

            settings.fontSize = m_fitFontSize;
            cachedTextGenerator.PopulateWithErrors(text, settings, gameObject);
        }

        public void ModifyMesh(Mesh mesh)
        {
        }

        public void ModifyMesh(VertexHelper verts)
        {
            if(!IsActive() || verts.currentVertCount == 0) return;

            // 快速检查：如果没有任何扩展启用，直接返回
            bool hasAnyExtend = m_uiTextSpacingExtend.IsUseTextSpacing ||
                                m_uiTextCircleExtend.UseTextCircle ||
                                m_uiTextOutlineExtend.UseTextOutline ||
                                m_uiTextVertexColorExtend.UseVertexColor ||
                                m_uiTextGradientColorExtend.isUseGradientColor ||
                                m_uiTextShadowExtend.UseShadow;
            if (!hasAnyExtend) return;

            if (!m_isUseBestFitFont)
            {
                m_uiTextSpacingExtend?.PopulateMesh(verts);
            }

            m_uiTextCircleExtend.ModifyMesh(verts);
            UITextOutlineExtend.ModifyMesh(verts);
            m_uiTextVertexColorExtend?.PopulateMesh(verts, rectTransform, color);
            UITextGradientColorExtend?.ModifyMesh(verts);
            m_uiTextShadowExtend?.PopulateMesh(verts, rectTransform, color);
        }

        public void SetUseOutLine(bool useOutLine)
        {
            m_uiTextOutlineExtend.SetUseTextOutline(useOutLine);
        }

        public void SetOutLineAlpha(float alpha)
        {
            m_uiTextOutlineExtend.SetAlpha(alpha);
        }

        public void SetOutLineColor(Color32 color32)
        {
            SetOutLineColor(color32, 1);
        }

        public void SetOutLineColor(Color32 color32, int outlineWidth)
        {
            if (m_uiTextOutlineExtend == null)
            {
                return;
            }
            m_uiTextOutlineExtend.SetOutLineColor(color32);
            m_uiTextOutlineExtend.SetOutLineWidth(outlineWidth);
        }

        public void SetGradientColor(Color32 topColor, Color32 bottomColor, Color32 leftColor = default, Color32 rightColor = default, float verticalOffset = 0f, float horizontalOffset = 0f, bool splitTextGradient = false)
        {
            m_uiTextGradientColorExtend.SetGradientColor(topColor, bottomColor, leftColor, rightColor, verticalOffset, horizontalOffset, splitTextGradient);
        }

        public void SetGradientTop2BottomColor(Color32 topColor, Color32 bottomColor, float verticalOffset = 0f, bool splitTextGradient = false)
        {
            m_uiTextGradientColorExtend.SetGradientColor(topColor, bottomColor, Color.white, Color.white, verticalOffset, 0, splitTextGradient);
        }

        public void SetGradientLeft2RightColor(Color32 leftColor, Color32 rightColor, float horizontalOffset, bool splitTextGradient = false)
        {
            m_uiTextGradientColorExtend.SetGradientColor(Color.white, Color.white, leftColor, rightColor, 0, horizontalOffset, splitTextGradient);
        }

#if UNITY_EDITOR
        public override void OnRebuildRequested()
        {
            m_fitFontSize = 0;
            base.OnRebuildRequested();
        }

        protected override void OnValidate()
        {
            m_fitFontSize = 0;
            base.OnValidate();
            UITextGradientColorExtend?.EditorInitialize(this);
            UITextOutlineExtend?.EditorInitialize(this);
            UITextOutlineExtend?.OnValidate();
            this.SetAllDirty();
        }
#endif

        protected override void OnDestroy()
        {
            UITextOutlineExtend?.OnDestroy();
            base.OnDestroy();
        }
    }
}
