using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace DGame
{
    public static class AssetSetUtil
    {
        public static void SetMaterial(this Image image, string location, bool isAsync = false, string packageName = "")
            => Set(image, location, false, isAsync, packageName);

        public static void SetMaterial(this SpriteRenderer spriteRenderer, string location,
            bool isAsync = false, string packageName = "")
            => Set(spriteRenderer, location, false, isAsync, packageName);

        public static void SetSharedMaterial(this MeshRenderer meshRenderer, string location,
            bool isAsync = false, string packageName = "")
            => Set(meshRenderer, location, false, isAsync, packageName);

        public static void SetMaterial(this MeshRenderer meshRenderer, string location,
            bool needInstance = true, bool isAsync = false, string packageName = "")
            => Set(meshRenderer, location, needInstance, isAsync, packageName);

        private static void Set(Component target, string location, bool instance, bool asyncLoad, string packageName)
        {
            if (target == null)
            {
                throw new DGameException("设置资源材质失败，目标组件为空");
            }
            if (asyncLoad && string.IsNullOrEmpty(location))
            {
                DLogger.Error($"资源地址无效: [{location}]");
                return;
            }
            var holder = AssetReference.GetOrAdd(target.gameObject);
            holder.GetMaterialBinding(target).Set(location, instance, asyncLoad, packageName);
        }
    }

    // 每个渲染组件各自拥有一份资源引用，只有显式创建的材质副本需要销毁。
    internal sealed class MaterialBinding
    {
        internal readonly Component Target;
        private readonly IResourceModule m_owner;
        private Material m_source;
        private Material m_instance;
        private string m_location;
        private string m_package;
        private int m_version;
        private string m_pendingLocation;
        private string m_pendingPackage;
        private bool m_pendingInstance;

        internal MaterialBinding(Component target, IResourceModule owner)
        {
            Target = target;
            m_owner = owner;
        }

        private Material Current => Target is Image image ? image.material : ((Renderer)Target).sharedMaterial;

        internal void Set(string location, bool instance, bool asyncLoad, string packageName)
        {
            if (asyncLoad && m_pendingLocation != null && m_pendingLocation == location &&
                m_pendingPackage == packageName && m_pendingInstance == instance)
            {
                return;
            }
            int version = ++m_version;
            m_pendingLocation = null;
            m_pendingPackage = null;
            if (m_location == location && m_package == packageName && m_source != null &&
                (m_instance != null) == instance && Current == (instance ? m_instance : m_source))
            {
                return;
            }

            if (asyncLoad)
            {
                m_pendingLocation = location;
                m_pendingPackage = packageName;
                m_pendingInstance = instance;
                LoadAsync(location, packageName, instance, version).Forget();
            }
            else
            {
                Apply(m_owner.LoadAsset<Material>(location, packageName), location, packageName, instance, version);
            }
        }

        private async UniTaskVoid LoadAsync(string location, string packageName, bool instance, int version)
        {
            try
            {
                var source = await m_owner.LoadAssetAsync<Material>(location, packageName: packageName);
                Apply(source, location, packageName, instance, version);
            }
            finally
            {
                if (version == m_version)
                {
                    m_pendingLocation = null;
                    m_pendingPackage = null;
                }
            }
        }

        private void Apply(Material source, string location, string package, bool instance, int version)
        {
            if (source == null)
            {
                return;
            }
            if (version != m_version || Target == null)
            {
                m_owner.UnloadAsset(source);
                return;
            }

            var oldSource = m_source;
            var oldInstance = m_instance;
            var oldLocation = m_location;
            var oldPackage = m_package;
            Material copy = null;
            try
            {
                if (instance)
                {
                    copy = Object.Instantiate(source);
                }
                // Image 的材质变更通知可以同步发起下一次加载，先发布当前绑定。
                m_source = source;
                m_instance = copy;
                m_location = location;
                m_package = package;
                if (Target is Image image)
                {
                    image.material = source;
                }
                else
                {
                    ((Renderer)Target).sharedMaterial = instance ? copy : source;
                }
            }
            catch
            {
                if (version == m_version)
                {
                    m_source = oldSource;
                    m_instance = oldInstance;
                    m_location = oldLocation;
                    m_package = oldPackage;
                    Release(source, copy);
                }
                else
                {
                    Release(oldSource, oldInstance);
                }
                throw;
            }
            Release(oldSource, oldInstance);
        }

        internal void Invalidate(string package)
        {
            if (m_pendingLocation != null &&
                (string.IsNullOrEmpty(m_pendingPackage) ? m_owner.DefaultPackageName : m_pendingPackage) == package)
            {
                ++m_version;
                m_pendingLocation = null;
                m_pendingPackage = null;
            }
            if ((string.IsNullOrEmpty(m_package) ? m_owner.DefaultPackageName : m_package) == package)
            {
                m_location = null;
            }
        }

        internal bool IsUnused => Target == null || (m_pendingLocation == null &&
            (m_source == null || Current != (m_instance != null ? m_instance : m_source)));

        internal void Dispose()
        {
            ++m_version;
            Release(m_source, m_instance);
            m_source = null;
            m_instance = null;
        }

        private void Release(Material source, Material copy)
        {
            if (copy != null)
            {
#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    Object.DestroyImmediate(copy);
                }
                else
#endif
                {
                    Object.Destroy(copy);
                }
            }
            if (!ReferenceEquals(source, null))
            {
                m_owner.UnloadAsset(source);
            }
        }
    }
}
