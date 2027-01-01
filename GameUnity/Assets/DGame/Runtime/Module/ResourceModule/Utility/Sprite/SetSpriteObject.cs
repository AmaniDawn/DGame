#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR

using Sirenix.OdinInspector;

#endif

using System;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

namespace DGame
{
    [System.Serializable]
    public class SetSpriteObject : ISetAssetObject
    {
        enum SetType
        {
            None,
            Image,
            SpriteRender,
        }

#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [ShowInInspector]
#endif
        private SetType m_setType;

#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [ShowInInspector]
#endif
        private Image m_image;

#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [ShowInInspector]
#endif
        private SpriteRenderer m_spriteRenderer;

#if ODIN_INSPECTOR && ENABLE_ODIN_INSPECTOR && UNITY_EDITOR
        [ShowInInspector]
#endif
        private UnityEngine.Sprite m_sprite;

        public string Location { get; private set; }
        internal string SubSpriteName { get; set; }
        internal ResourceExtComponent.Atlas Atlas { get; set; }
        internal int PendingIndex { get; set; } = -1;
        internal bool IsCancelled => m_cancellationToken.IsCancellationRequested;
        internal bool IsStale { get; set; }
        public UnityEngine.Object TargetObject { get; set; }

        private bool m_setNativeSize = false;
        Action<Image> m_imageCallback;
        Action<SpriteRenderer> m_spriteRendererCallback;
        private CancellationToken m_cancellationToken;
        private int m_version;

        public void OnRelease()
        {
            ++m_version;
            m_spriteRenderer = null;
            m_image = null;
            TargetObject = null;
            Location = null;
            SubSpriteName = null;
            Atlas = null;
            PendingIndex = -1;
            IsStale = false;
            m_setType = SetType.None;
            m_setNativeSize = false;
            m_sprite = null;
            ClearRequest();
        }

        internal void ClearRequest()
        {
            m_imageCallback = null;
            m_spriteRendererCallback = null;
            m_cancellationToken = default;
        }

        public void SetAsset(UnityEngine.Object asset)
        {
            m_sprite = asset as UnityEngine.Sprite;

            if (m_cancellationToken.IsCancellationRequested)
            {
                return;
            }

            // 赋图和 SetNativeSize 都能同步触发换图，当前请求可能已经回池并被其他目标复用。
            int version = m_version;
            if (m_image != null)
            {
                m_image.sprite = m_sprite;

                if (m_setNativeSize && IsCurrent(version))
                {
                    m_image.SetNativeSize();
                }
                if (m_imageCallback != null && IsCurrent(version))
                {
                    m_imageCallback(m_image);
                }
            }
            else if (m_spriteRenderer != null)
            {
                m_spriteRenderer.sprite = m_sprite;
                if (m_spriteRendererCallback != null && IsCurrent(version))
                {
                    m_spriteRendererCallback(m_spriteRenderer);
                }
            }
        }

        private bool IsCurrent(int version) => m_version == version && !m_cancellationToken.IsCancellationRequested &&
            TargetObject != null && IsDisplayingSprite;

        // 调用处已检查目标存活。外部直接设置 sprite 时，旧绑定不能命中。
        internal bool IsDisplayingSprite => m_sprite != null &&
            (m_setType == SetType.Image ? m_image.sprite == m_sprite : m_spriteRenderer.sprite == m_sprite);

        public bool IsCanRelease() => TargetObject == null || !IsDisplayingSprite;

        public static SetSpriteObject Create(Image image, string location,
            bool isNativeSize, Action<Image> imageCallback = null, CancellationToken ct = default)
        {
            SetSpriteObject setSpriteObject = MemoryPool.Spawn<SetSpriteObject>();
            setSpriteObject.Location = location;
            setSpriteObject.m_setNativeSize = isNativeSize;
            setSpriteObject.m_imageCallback = imageCallback;
            setSpriteObject.m_setType = SetType.Image;
            setSpriteObject.m_image = image;
            setSpriteObject.m_cancellationToken = ct;
            setSpriteObject.TargetObject = image;
            return setSpriteObject;
        }

        public static SetSpriteObject Create(SpriteRenderer spriteRenderer, string location,
            Action<SpriteRenderer> imageCallback = null, CancellationToken ct = default)
        {
            SetSpriteObject setSpriteObject = MemoryPool.Spawn<SetSpriteObject>();
            setSpriteObject.Location = location;
            setSpriteObject.m_spriteRendererCallback = imageCallback;
            setSpriteObject.m_setType = SetType.SpriteRender;
            setSpriteObject.m_spriteRenderer = spriteRenderer;
            setSpriteObject.m_cancellationToken = ct;
            setSpriteObject.TargetObject = spriteRenderer;
            return setSpriteObject;
        }
    }
}
