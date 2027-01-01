using YooAsset;

namespace DGame
{
    /// <summary>
    /// 音频资源数据
    /// </summary>
    public class AudioData : MemoryObject
    {
        public AssetHandle AssetHandle { get; private set; }

        private IAudioModule m_poolOwner;
        private string m_poolKey;

        public bool InPool
        {
            get
            {
                var pool = m_poolOwner?.AudioClipPool;
                if (pool == null) return false;
                if (pool.TryGetValue(m_poolKey, out var cached) && ReferenceEquals(cached, AssetHandle)) return true;
                // 原键被移除或覆盖后，其他别名仍可能持有同一实例。
                return pool.ContainsValue(AssetHandle);
            }
        }

        public override void OnRelease()
        {
            // 清池只移除缓存所有权，最后一个声道结束后才可释放仍在使用的句柄。
            bool lastUser = m_poolOwner is not AudioModule owner || owner.ReleasePlayback(AssetHandle);
            if (lastUser && !InPool && AssetHandle?.IsValid == true)
            {
                AssetHandle.Dispose();
            }
            m_poolOwner = null;
            m_poolKey = null;
            AssetHandle = null;
        }

        internal static AudioData Spawn(AssetHandle assetHandle, IAudioModule poolOwner, string poolKey)
        {
            AudioData audioData = MemoryObject.Spawn<AudioData>();
            audioData.AssetHandle = assetHandle;
            audioData.m_poolOwner = poolOwner;
            audioData.m_poolKey = poolKey;
            if (poolOwner is AudioModule owner) owner.RetainPlayback(assetHandle);
            return audioData;
        }

        internal static void Release(AudioData audioData) => MemoryObject.Release(audioData);
    }
}
