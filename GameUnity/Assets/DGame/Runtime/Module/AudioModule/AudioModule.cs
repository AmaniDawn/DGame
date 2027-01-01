using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Audio;
using YooAsset;

namespace DGame
{
    internal sealed class AudioModule : Module, IAudioModule, IUpdateModule
    {
        public const string MUSIC_VOLUME_NAME = "MusicVolume";
        public const string SOUND_VOLUME_NAME = "SoundVolume";
        public const string UI_SOUND_VOLUME_NAME = "UISoundVolume";
        public const string VOICE_VOLUME_NAME = "VoiceVolume";

        private AudioMixer m_audioMixer;
        private Transform m_instanceRoot = null;
        private AudioGroupConfig[] m_audioGroupCfgs = null;
        private IResourceModule m_resourceModule;
        private readonly Dictionary<AssetHandle, string> m_pendingPreloads = new();
        // 多个声道可共用同一个缓存句柄。按句柄计数，同地址重新预载不会接管旧声道。
        private readonly Dictionary<AssetHandle, int> m_playbackUsers = new();

        private float m_volume = 1.0f;
        private bool m_enable = true;
        private readonly AudioGroupCategory[] m_audioGroupCategories = new AudioGroupCategory[(int)AudioType.Max];
        private readonly float[] m_categoriesVolume = new float[(int)AudioType.Max];
        private bool m_unityAudioDisabled = false;

        public AudioMixer AudioMixer => m_audioMixer;
        public Transform InstanceRoot => m_instanceRoot;
        public Dictionary<string, AssetHandle> AudioClipPool { get; set; } = new Dictionary<string, AssetHandle>();
        internal uint SoundPoolVersion { get; private set; }


        public float Volume
        {
            get => m_unityAudioDisabled ? 0.0f : m_volume;
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }
                m_volume = value;
                AudioListener.volume = m_volume;
            }
        }

        public bool Enabled
        {
            get => !m_unityAudioDisabled && m_enable;
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }
                m_enable = value;
                AudioListener.volume = m_enable ? m_volume : 0.0f;
            }
        }

        public float MusicVolume
        {
            get => m_unityAudioDisabled ? 0.0f : m_categoriesVolume[(int)AudioType.Music];
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }
                float volume = Mathf.Clamp(value, 0.0001f, 1.0f);
                m_categoriesVolume[(int)AudioType.Music] = volume;
                AudioMixer.SetFloat(MUSIC_VOLUME_NAME, Mathf.Log10(volume) * 20f);
            }
        }

        public float SoundVolume
        {
            get => m_unityAudioDisabled ? 0.0f : m_categoriesVolume[(int)AudioType.Sound];
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }
                float volume = Mathf.Clamp(value, 0.0001f, 1.0f);
                m_categoriesVolume[(int)AudioType.Sound] = volume;
                AudioMixer.SetFloat(SOUND_VOLUME_NAME, Mathf.Log10(volume) * 20f);
            }
        }

        public float UISoundVolume
        {
            get => m_unityAudioDisabled ? 0.0f : m_categoriesVolume[(int)AudioType.UISound];
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }
                float volume = Mathf.Clamp(value, 0.0001f, 1.0f);
                m_categoriesVolume[(int)AudioType.UISound] = volume;
                AudioMixer.SetFloat(UI_SOUND_VOLUME_NAME, Mathf.Log10(volume) * 20f);
            }
        }

        public float VoiceVolume
        {
            get => m_unityAudioDisabled ? 0.0f : m_categoriesVolume[(int)AudioType.Voice];
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }
                float volume = Mathf.Clamp(value, 0.0001f, 1.0f);
                m_categoriesVolume[(int)AudioType.Voice] = volume;
                AudioMixer.SetFloat(VOICE_VOLUME_NAME, Mathf.Log10(volume) * 20f);
            }
        }

        public bool MusicEnable
        {
            get => !m_unityAudioDisabled && AudioMixer.GetFloat(MUSIC_VOLUME_NAME, out var db) && db > -80f;
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }

                if (m_audioGroupCategories[(int)AudioType.Music] != null)
                {
                    m_audioGroupCategories[(int)AudioType.Music].Enable = value;
                }

                AudioMixer.SetFloat(MUSIC_VOLUME_NAME, value ? Mathf.Log10(m_categoriesVolume[(int)AudioType.Music]) * 20f : -80f);
            }
        }

        public bool SoundEnable
        {
            get => !m_unityAudioDisabled && AudioMixer.GetFloat(SOUND_VOLUME_NAME, out var db) && db > -80f;
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }

                if (m_audioGroupCategories[(int)AudioType.Sound] != null)
                {
                    m_audioGroupCategories[(int)AudioType.Sound].Enable = value;
                }
                AudioMixer.SetFloat(SOUND_VOLUME_NAME, value ? Mathf.Log10(m_categoriesVolume[(int)AudioType.Sound]) * 20f : -80f);
            }
        }

        public bool UISoundEnable
        {
            get => !m_unityAudioDisabled && AudioMixer.GetFloat(UI_SOUND_VOLUME_NAME, out var db) && db > -80f;
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }

                if (m_audioGroupCategories[(int)AudioType.UISound] != null)
                {
                    m_audioGroupCategories[(int)AudioType.UISound].Enable = value;
                }
                AudioMixer.SetFloat(UI_SOUND_VOLUME_NAME, value ? Mathf.Log10(m_categoriesVolume[(int)AudioType.UISound]) * 20f : -80f);
            }
        }

        public bool VoiceEnable
        {
            get => !m_unityAudioDisabled && AudioMixer.GetFloat(VOICE_VOLUME_NAME, out var db) && db > -80f;
            set
            {
                if (m_unityAudioDisabled)
                {
                    return;
                }

                if (m_audioGroupCategories[(int)AudioType.Voice] != null)
                {
                    m_audioGroupCategories[(int)AudioType.Voice].Enable = value;
                }
                AudioMixer.SetFloat(VOICE_VOLUME_NAME, value ? Mathf.Log10(m_categoriesVolume[(int)AudioType.Voice]) * 20f : -80f);
            }
        }

        public override void OnCreate()
        {
            m_resourceModule = ModuleSystem.GetModule<IResourceModule>();
            m_resourceModule.DefaultPackageInvalidated += ResetAudioResources;
            Initialize(Settings.AudioSetting.audioGroupConfigs);
        }

        public void Update(float elapseSeconds, float realElapseSeconds)
        {
            for (int i = 0; i < m_audioGroupCategories.Length; i++)
            {
                m_audioGroupCategories[i]?.Update(elapseSeconds);
            }
        }

        public override void OnDestroy()
        {
            m_resourceModule.DefaultPackageInvalidated -= ResetAudioResources;
            ResetAudioResources();
        }

        private void ResetAudioResources()
        {
            StopAll(false);
            ClearSoundPool();
        }

        internal static AssetHandle LoadClipHandle(IResourceModule resources, string path, bool async)
        {
            if (resources is ResourceModule module)
            {
                return module.LoadAssetHandleWithRetry<AudioClip>(path, async);
            }
            return async ? resources.LoadAssetAsyncHandle<AudioClip>(path) : resources.LoadAssetSyncHandle<AudioClip>(path);
        }

        internal static AudioClip GetAudioClip(AssetHandle handle)
        {
            // YooAsset 加载失败后，句柄仍可能持有有效的 Provider。
            return handle?.IsValid == true && handle.Status == EOperationStatus.Succeed
                ? handle.AssetObject as AudioClip
                : null;
        }

        public bool TryGetAssetHandle(string path, out AssetHandle handle)
        {
            if (!AudioClipPool.TryGetValue(path, out handle)) return false;
            if (GetAudioClip(handle) != null) return true;
            AudioClipPool.Remove(path);
            ResourceModule.ReleaseFailedAssetHandle(handle);
            handle = null;
            return false;
        }

        public bool TryAddAssetHandle(string path, AssetHandle handle)
        {
            return GetAudioClip(handle) != null && AudioClipPool?.TryAdd(path, handle) == true;
        }

        internal void RetainPlayback(AssetHandle handle)
        {
            m_playbackUsers.TryGetValue(handle, out int count);
            m_playbackUsers[handle] = count + 1;
        }

        internal bool ReleasePlayback(AssetHandle handle)
        {
            int remaining = m_playbackUsers[handle] - 1;
            if (remaining == 0)
            {
                m_playbackUsers.Remove(handle);
                return true;
            }
            m_playbackUsers[handle] = remaining;
            return false;
        }

        private void ReleaseCachedHandle(AssetHandle handle)
        {
            if (handle?.IsValid == true && !m_playbackUsers.ContainsKey(handle))
            {
                handle.Dispose();
            }
        }

        public void Initialize(AudioGroupConfig[] audioGroupConfigs, Transform instanceRoot = null,
            AudioMixer audioMixer = null)
        {
            if (m_instanceRoot == null)
            {
                m_instanceRoot = instanceRoot;
            }

            if (audioGroupConfigs == null)
            {
                throw new DGameException("音频轨道配置文件数据为空");
            }

            m_audioGroupCfgs = audioGroupConfigs;

            if (m_instanceRoot == null)
            {
                m_instanceRoot = new GameObject("[AudioModule Instance Root]").transform;
                m_instanceRoot.localScale = Vector3.one;
                UnityEngine.Object.DontDestroyOnLoad(m_instanceRoot);
            }

#if UNITY_EDITOR

            try
            {
                TypeInfo typeInfo = typeof(AudioSettings).GetTypeInfo();
                PropertyInfo propertyInfo = typeInfo.GetDeclaredProperty("unityAudioDisabled");
                m_unityAudioDisabled = (bool)propertyInfo.GetValue(null);

                if (m_unityAudioDisabled)
                {
                    return;
                }
            }
            catch (Exception e)
            {
                DLogger.Error(e.ToString());
            }

#endif

            if (audioMixer != null)
            {
                m_audioMixer = audioMixer;
            }

            if (m_audioMixer == null)
            {
                m_audioMixer = Resources.Load<AudioMixer>("AudioMixer");
            }

            for (int i = 0; i < (int)AudioType.Max && i < m_audioGroupCfgs.Length; i++)
            {
                AudioType audioType = (AudioType)i;
                AudioGroupConfig audioGroupConfig = m_audioGroupCfgs[(int)audioType];
                m_audioGroupCategories[i] = new AudioGroupCategory(audioGroupConfig.AgentHelperCount, AudioMixer, audioGroupConfig);

                switch (audioType)
                {
                    case AudioType.Music:
                        MusicVolume = audioGroupConfig.Volume;
                        MusicEnable = !audioGroupConfig.Mute;
                        break;

                    case AudioType.Sound:
                        SoundVolume = audioGroupConfig.Volume;
                        SoundEnable = !audioGroupConfig.Mute;
                        break;

                    case AudioType.UISound:
                        UISoundVolume = audioGroupConfig.Volume;
                        UISoundEnable = !audioGroupConfig.Mute;
                        break;

                    case AudioType.Voice:
                        VoiceVolume = audioGroupConfig.Volume;
                        VoiceEnable = !audioGroupConfig.Mute;
                        break;
                }
            }
        }

        public void Restart()
        {
            if (m_unityAudioDisabled)
            {
                return;
            }
            ClearSoundPool();

            for (int i = 0; i < (int)AudioType.Max && i < m_audioGroupCategories.Length; i++)
            {
                var category = m_audioGroupCategories[i];

                if (category != null)
                {
                    for (int j = 0; j < category.audioAgents.Count; j++)
                    {
                        var agent = category.audioAgents[j];
                        agent?.Destroy();
                    }
                }
            }

            Initialize(Settings.AudioSetting.audioGroupConfigs);
        }

        public AudioSourceAgent Play(AudioType audioType, string path, bool isLoop = false, float volume = 1, bool isAsync = false,
            bool isInPool = false, float pitch = 1.0f, float fadeInTime = 0.0f, float fadeOutTime = 0.2f,
            float endPauseTime = 0.0f, float spatialBlend = 0.0f, float minDistance = 1.0f,
            float maxDistance = 500.0f, int priority = 128)
        {
            var options = AudioPlayOptions.CreateDefault();
            options.IsLoop = isLoop;
            options.Volume = volume;
            options.PitchRange = new Vector2(pitch, pitch);
            options.FadeInTime = fadeInTime;
            options.FadeOutTime = fadeOutTime;
            options.EndPauseTime = endPauseTime;
            options.SpatialBlend = spatialBlend;
            options.MinDistance = minDistance;
            options.MaxDistance = maxDistance;
            options.Priority = priority;
            options.AllowEqualPriority = true;
            return Play(audioType, path, options, isAsync, isInPool);
        }

        public AudioSourceAgent Play(AudioType audioType, string path, AudioPlayOptions options, bool isAsync = false, bool isInPool = false)
        {
            if (m_unityAudioDisabled || m_audioGroupCategories == null || (int)audioType < 0 || (int)audioType >= m_audioGroupCategories.Length)
            {
                return null;
            }
            var group = Settings.AudioSetting.audioGroupConfigs[(int)audioType];
            return m_audioGroupCategories[(int)audioType]?.Play(path, options.Normalize(group), isAsync, isInPool);
        }

        public void Stop(AudioType audioType, bool fadeout)
        {
            if (m_unityAudioDisabled || m_audioGroupCategories == null || (int)audioType >= m_audioGroupCategories.Length)
            {
                return;
            }
            m_audioGroupCategories[(int)audioType]?.Stop(fadeout);
        }

        public void StopAll(bool fadeout)
        {
            if (m_unityAudioDisabled || m_audioGroupCategories == null)
            {
                return;
            }

            for (int i = 0; i < (int)AudioType.Max && i < m_audioGroupCategories.Length; i++)
            {
                m_audioGroupCategories[i]?.Stop(fadeout);
            }
        }

        public void PreLoadPutInAudioPool(List<string> list)
        {
            if (m_unityAudioDisabled || AudioClipPool == null)
            {
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                var path = list[i];
                if (!TryGetAssetHandle(path, out _))
                {
                    var handle = LoadClipHandle(m_resourceModule, path, async: true);
                    if (handle?.IsValid == true)
                    {
                        // 同一 Provider 可对应多个请求地址，且订阅 Completed 时可能同步回调。
                        m_pendingPreloads.Add(handle, path);
                        handle.Completed += OnAssetHandleCompleted;
                    }
                }
            }
        }

        private void OnAssetHandleCompleted(AssetHandle handle)
        {
            FinishPreload(handle, false);
        }

        private void FinishPreload(AssetHandle handle, bool cancelled)
        {
            if (!m_pendingPreloads.Remove(handle, out var path) || !handle.IsValid) return;
            handle.Completed -= OnAssetHandleCompleted;
            if (!cancelled && TryAddAssetHandle(path, handle)) return;
            ReleaseUnusedClipHandle(handle);
        }

        internal static void ReleaseUnusedClipHandle(AssetHandle handle)
        {
            if (handle?.IsValid != true) return;
            // 其他消费者可能在同一轮完成通知中先清池，此时也要回收已失败的 Provider。
            if (handle.IsDone && GetAudioClip(handle) == null)
            {
                ResourceModule.ReleaseFailedAssetHandle(handle);
            }
            else
            {
                handle.Dispose();
            }
        }

        private void CancelPreloads(List<string> paths = null)
        {
            if (m_pendingPreloads.Count == 0) return;
            var targets = paths == null ? null : new HashSet<string>(paths, AudioClipPool?.Comparer);
            var cancelled = new List<AssetHandle>();
            foreach (var entry in m_pendingPreloads)
            {
                if (targets == null || targets.Contains(entry.Value)) cancelled.Add(entry.Key);
            }
            foreach (var handle in cancelled)
            {
                FinishPreload(handle, true);
            }
        }

        public void RemoveClipFromAudioPool(List<string> list)
        {
            if (list == null || list.Count == 0) return;
            CancelPreloads(list);
            if (AudioClipPool == null) return;

            // 公开接口允许同一原生句柄对应多个键，只归还已没有其他缓存键的句柄。
            if (list.Count == 1)
            {
                if (AudioClipPool.Remove(list[0], out var handle) && !AudioClipPool.ContainsValue(handle))
                {
                    ReleaseCachedHandle(handle);
                }
                return;
            }

            var removed = new HashSet<AssetHandle>();
            foreach (var path in list)
            {
                if (AudioClipPool.Remove(path, out var handle)) removed.Add(handle);
            }
            removed.ExceptWith(AudioClipPool.Values);
            foreach (var handle in removed)
            {
                ReleaseCachedHandle(handle);
            }
        }

        public void ClearSoundPool()
        {
            // 即使池为空，也要使清池前提交的播放请求失去写入资格。
            SoundPoolVersion++;
            CancelPreloads();
            if (AudioClipPool == null) return;

            foreach (var handle in AudioClipPool.Values)
            {
                ReleaseCachedHandle(handle);
            }
            AudioClipPool.Clear();
        }
    }
}

