using System.Collections.Generic;
using UnityEngine;

namespace DGame
{
    [System.Serializable]
    public struct AssetRefInfo
    {
#if UNITY_6000_2_OR_NEWER
        public readonly EntityId instanceID;
#else
        public readonly int instanceID;
#endif
        public readonly Object refAsset;

        public AssetRefInfo(Object asset)
        {
            refAsset = asset;
#if UNITY_6000_2_OR_NEWER
            instanceID = refAsset.GetEntityId();
#else
            instanceID = refAsset.GetInstanceID();
#endif
        }
    }

    [DisallowMultipleComponent]
    public class AssetReference : MonoBehaviour
    {
        // 运行时所有权不随 Instantiate 复制。克隆体不能归还原对象的引用。
        [SerializeField] private GameObject sourceGameObject;
        [SerializeField] private List<AssetRefInfo> refInfos;
        private IResourceModule m_owner;
        private List<MaterialBinding> m_materials;
        internal int OwnerIndex { get; set; } = -1;

        private void Awake()
        {
            if (m_owner == null)
            {
                sourceGameObject = null;
                refInfos?.Clear();
            }
        }

        private void BindOwner(IResourceModule resourceModule)
        {
            if (m_owner != null)
            {
                return;
            }

            // 未激活的实例可能在 Awake 前就取得资源。
            sourceGameObject = null;
            refInfos?.Clear();
            m_owner = resourceModule ?? (ResourceExtComponent.Instance != null
                ? ResourceExtComponent.ResourceModule
                : ModuleSystem.GetModule<IResourceModule>());
            if (m_owner is ResourceModule module)
            {
                module.TrackReference(this);
            }
        }

        internal static AssetReference GetOrAdd(GameObject instance)
        {
            return instance.TryGetComponent<AssetReference>(out var holder)
                ? holder
                : instance.AddComponent<AssetReference>();
        }

        internal MaterialBinding GetMaterialBinding(Component target)
        {
            if (m_materials == null)
            {
                BindOwner(null);
                m_materials = new List<MaterialBinding>(1);
            }
            for (int i = 0; i < m_materials.Count; i++)
            {
                var item = m_materials[i];
                if (ReferenceEquals(item.Target, target))
                {
                    return item;
                }
            }
            var binding = new MaterialBinding(target, m_owner);
            m_materials.Add(binding);
            return binding;
        }

        internal void InvalidateMaterials(string package)
        {
            if (m_materials == null)
            {
                return;
            }
            foreach (var item in m_materials)
            {
                item.Invalidate(package);
            }
        }

        internal void ReleaseUnusedMaterials()
        {
            if (m_materials == null)
            {
                return;
            }
            for (int i = m_materials.Count - 1; i >= 0; --i)
            {
                if (m_materials[i].IsUnused)
                {
                    m_materials[i].Dispose();
                    m_materials.RemoveAt(i);
                }
            }
        }

        private void OnDestroy() => ReleaseReferences();

        internal void ReleaseReferences()
        {
            var owner = m_owner;
            if (owner == null)
            {
                return;
            }
            m_owner = null;
            if (owner is ResourceModule module)
            {
                module.UntrackReference(this);
            }
            if (m_materials != null)
            {
                foreach (var item in m_materials)
                {
                    item.Dispose();
                }
                m_materials.Clear();
                m_materials = null;
            }
            if (!ReferenceEquals(sourceGameObject, null))
            {
                owner.UnloadAsset(sourceGameObject);
                sourceGameObject = null;
            }
            if (refInfos != null)
            {
                foreach (var info in refInfos)
                {
                    owner.UnloadAsset(info.refAsset);
                }
                refInfos.Clear();
            }
        }

        public AssetReference Ref(GameObject source, IResourceModule resourceModule = null)
        {
            if (source == null)
            {
                throw new DGameException("游戏对象是无效的");
            }

            if (source.scene.name != null)
            {
                throw new DGameException("游戏对象已经存在此场景中");
            }

            BindOwner(resourceModule);
            if (!ReferenceEquals(sourceGameObject, null))
            {
                m_owner.UnloadAsset(sourceGameObject);
            }
            sourceGameObject = source;
            return this;
        }

        /// <summary>
        /// 引用一个泛型资源（如Texture、AudioClip等）
        /// </summary>
        /// <param name="source">资源</param>
        /// <param name="resourceModule"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public AssetReference Ref<T>(T source, IResourceModule resourceModule = null) where T : Object
        {
            if (source == null)
            {
                throw new DGameException("资源是无效的");
            }

            BindOwner(resourceModule);
            if (refInfos == null)
            {
                refInfos = new List<AssetRefInfo>();
            }

            refInfos.Add(new AssetRefInfo(source));
            return this;
        }

        internal static AssetReference Instantiate(GameObject source, Transform parent = null,
            IResourceModule resourceModule = null)
        {
            if (source == null)
            {
                throw new DGameException("游戏对象是无效的");
            }

            if (source.scene.name != null)
            {
                throw new DGameException("游戏对象已经存在此场景中");
            }

            var instance = Object.Instantiate(source, parent);
            return instance != null ? GetOrAdd(instance).Ref(source, resourceModule) : null;
        }

        /// <summary>
        /// 为已存在的GameObject引用一个源GameObject
        /// </summary>
        /// <param name="source"></param>
        /// <param name="instance"></param>
        /// <param name="resourceModule"></param>
        /// <returns></returns>
        public static AssetReference Ref(GameObject source, GameObject instance, IResourceModule resourceModule = null)
        {
            if (source == null)
            {
                throw new DGameException("游戏对象是无效的");
            }

            if (source.scene.name != null)
            {
                throw new DGameException("游戏对象已经存在此场景中");
            }

            return GetOrAdd(instance).Ref(source, resourceModule);
        }

        /// <summary>
        /// 为已存在的GameObject引用一个泛型资源
        /// </summary>
        /// <param name="source"></param>
        /// <param name="instance"></param>
        /// <param name="resourceModule"></param>
        /// <typeparam name="T"></typeparam>
        /// <returns></returns>
        public static AssetReference Ref<T>(T source, GameObject instance,
            IResourceModule resourceModule = null) where T : Object
        {
            if (source == null)
            {
                throw new DGameException("资源对象是无效的");
            }

            return GetOrAdd(instance).Ref(source, resourceModule);
        }
    }
}
