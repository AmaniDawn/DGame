using System;
using System.Collections.Generic;
using YooAsset;

namespace DGame
{
    internal partial class ResourceModule
    {
        private readonly struct AssetKey : IEquatable<AssetKey>
        {
            public readonly string Package;
            public readonly string Location;
            public readonly Type Type;

            public AssetKey(string package, string location, Type type)
            {
                Package = package;
                Location = location;
                Type = type;
            }

            public bool Equals(AssetKey other) =>
                Type == other.Type && Package == other.Package && Location == other.Location;

            public override bool Equals(object obj) => obj is AssetKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = Location.GetHashCode() * 397 ^ (Type?.GetHashCode() ?? 0);
                    return hash * 397 ^ Package.GetHashCode();
                }
            }
        }

        // 多个键可以指向同一对象。只保留一份底层句柄，按实际获取次数归还。
        private sealed class AssetObject : BasePoolObject
        {
            private AssetHandle m_handle;
            private ResourceModule m_owner;
            private readonly List<AssetKey> m_keys = new List<AssetKey>(1);

            public static AssetObject Create(AssetKey key, AssetHandle handle, ResourceModule owner)
            {
                var item = MemoryPool.Spawn<AssetObject>();
                item.Initialize(key.Location, handle.AssetObject);
                item.m_handle = handle;
                item.m_owner = owner;
                return item;
            }

            public void AddKey(AssetKey key)
            {
                if (m_owner.m_cachedAssets.TryAdd(key, this))
                {
                    m_keys.Add(key);
                }
            }

            public void RemoveKey(AssetKey key) => m_keys.Remove(key);

            public bool HasValidHandle => m_handle != null && m_handle.IsValid;

            public void RestoreHandle(AssetHandle handle) => m_handle = handle;

            protected internal override void ReleaseObj(bool isDestroy)
            {
                foreach (var key in m_keys)
                {
                    m_owner.m_cachedAssets.Remove(key);
                }
                if (HasValidHandle)
                {
                    m_handle.Dispose();
                }
            }

            public override void OnRelease()
            {
                m_keys.Clear();
                m_handle = null;
                m_owner = null;
                base.OnRelease();
            }
        }
    }
}
