using System.Collections.Generic;

namespace DGame
{
    public class AssetItemObject : BasePoolObject
    {
        private Dictionary<string, AssetItemObject> m_addresses;
        private List<string> m_aliases;
        private IResourceModule m_owner;

        public static AssetItemObject Create(string location, UnityEngine.Object target)
        {
            AssetItemObject assetItemObject = MemoryPool.Spawn<AssetItemObject>();
            assetItemObject.Initialize(location, target);
            return assetItemObject;
        }

        internal void Bind(string location, Dictionary<string, AssetItemObject> addresses, IResourceModule owner)
        {
            m_owner = owner;
            m_addresses = addresses;
            addresses[location] = this;
            if (location != Name)
            {
                m_aliases ??= new List<string>();
                if (!m_aliases.Contains(location))
                {
                    m_aliases.Add(location);
                }
            }
        }

        private void Forget(string location)
        {
            // 清单更新后，同一地址可能已经指向新对象。
            if (m_addresses.TryGetValue(location, out var current) && current == this)
            {
                m_addresses.Remove(location);
            }
        }

        protected internal override void ReleaseObj(bool isDestroy)
        {
            if (m_addresses != null)
            {
                Forget(Name);
                if (m_aliases != null)
                {
                    foreach (var alias in m_aliases)
                    {
                        Forget(alias);
                    }
                }
            }
            (m_owner ?? ResourceExtComponent.ResourceModule)?.UnloadAsset(Target);
        }

        public override void OnRelease()
        {
            m_addresses = null;
            m_owner = null;
            m_aliases?.Clear();
            base.OnRelease();
        }
    }
}
