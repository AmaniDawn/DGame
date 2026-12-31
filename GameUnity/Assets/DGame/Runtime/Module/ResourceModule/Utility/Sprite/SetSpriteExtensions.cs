using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace DGame
{
    public static class SetSpriteExtensions
    {
        /// <summary>
        /// 设置图片。目标已销毁或请求被替换时，不再赋图或执行回调。
        /// </summary>
        /// <param name="image">UI/Image。</param>
        /// <param name="location">资源定位地址。</param>
        /// <param name="setNativeSize">是否使用原始分辨率。</param>
        /// <param name="callback">设置完Sprite的回调</param>
        /// <param name="cancellationToken">可省略。仅在业务需要提前取消或依赖其他对象的生命周期时传入。</param>
        public static void SetSprite(this Image image, string location, bool setNativeSize = false,
            Action<Image> callback = null, CancellationToken cancellationToken = default)
        {
            if (image == null || string.IsNullOrWhiteSpace(location))
            {
                return;
            }
            var resources = ResourceExtComponent.Instance;
            if (resources == null || (!setNativeSize && callback == null && resources.IsSpriteBound(image, location)))
            {
                return;
            }
            resources.SetAssetByResources<Sprite>(SetSpriteObject.Create(image, location, setNativeSize, callback,
                cancellationToken), cancellationToken).Forget();
        }

        /// <summary>
        /// 设置图片。目标已销毁或请求被替换时，不再赋图或执行回调。
        /// </summary>
        /// <param name="spriteRenderer">2D/SpriteRender。</param>
        /// <param name="location">资源定位地址。</param>
        /// <param name="callback">设置完Sprite的回调</param>
        /// <param name="cancellationToken">可省略。仅在业务需要提前取消或依赖其他对象的生命周期时传入。</param>
        public static void SetSprite(this SpriteRenderer spriteRenderer, string location,
            Action<SpriteRenderer> callback = null, CancellationToken cancellationToken = default)
        {
            if (spriteRenderer == null || string.IsNullOrWhiteSpace(location))
            {
                return;
            }
            var resources = ResourceExtComponent.Instance;
            if (resources == null || (callback == null && resources.IsSpriteBound(spriteRenderer, location)))
            {
                return;
            }
            resources.SetAssetByResources<Sprite>(SetSpriteObject.Create(spriteRenderer, location, callback,
                cancellationToken), cancellationToken).Forget();
        }

        /// <summary>
        /// 设置子图片。
        /// </summary>
        /// <param name="image">UI/Image。</param>
        /// <param name="location">资源定位地址。</param>
        /// <param name="spriteName">子图片名称。</param>
        /// <param name="setNativeSize">是否使用原始分辨率。</param>
        /// <param name="cancellationToken">取消设置资源的Token。</param>
        public static void SetSubSprite(this Image image, string location, string spriteName,
            bool setNativeSize = false, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(spriteName))
            {
                return;
            }
            ResourceExtComponent.Instance.SetSubSprite(
                SetSpriteObject.Create(image, location, setNativeSize, ct: cancellationToken), spriteName, cancellationToken)
                .Forget();
        }

        /// <summary>
        /// 设置子图片。
        /// </summary>
        /// <param name="spriteRenderer">2D/SpriteRender。</param>
        /// <param name="location">资源定位地址。</param>
        /// <param name="spriteName">子图片名称。</param>
        /// <param name="cancellationToken">取消设置资源的Token。</param>
        public static void SetSubSprite(this SpriteRenderer spriteRenderer, string location, string spriteName,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(location) || string.IsNullOrEmpty(spriteName))
            {
                return;
            }
            ResourceExtComponent.Instance.SetSubSprite(
                SetSpriteObject.Create(spriteRenderer, location, ct: cancellationToken), spriteName, cancellationToken)
                .Forget();
        }
    }
}
