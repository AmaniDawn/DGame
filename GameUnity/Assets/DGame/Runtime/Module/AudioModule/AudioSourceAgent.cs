using UnityEngine;
using UnityEngine.Audio;
using YooAsset;

namespace DGame
{
    /// <summary>
    /// 音频代理
    /// </summary>
    public class AudioSourceAgent
    {
        /// <summary>
        /// 音频加载请求
        /// </summary>
        sealed class LoadRequest : MemoryObject
        {
            /// <summary>
            /// 音频代理加载路径
            /// </summary>
            public string path;

            /// <summary>
            /// 是否异步
            /// </summary>
            public bool async;

            /// <summary>
            /// 提交播放时的缓存版本。非缓存请求为空。
            /// </summary>
            public uint? poolVersion;
            public AudioPlayOptions options;
            public bool hasOptions;

            public override void OnRelease()
            {
                path = null;
                async = false;
                poolVersion = null;
                options = default;
                hasOptions = false;
            }

            public static LoadRequest Spawn(string path, bool async, uint? poolVersion, AudioPlayOptions options, bool hasOptions)
            {
                var request = MemoryObject.Spawn<LoadRequest>();
                request.path = path;
                request.async = async;
                request.poolVersion = poolVersion;
                request.options = options;
                request.hasOptions = hasOptions;
                return request;
            }
        }


#if UNITY_6000_1_OR_NEWER
        private EntityId m_instanceID;
#else
        private int m_instanceID;
#endif
        private AudioSource m_audioSource;
        private AudioData m_audioData;
        private IAudioModule m_audioModule;
        private IResourceModule m_resourceModule;
        private Transform m_transform;
        private float m_volume = 1.0f;
        private float m_duration;
        private float m_fadeOutTime;
        private float m_fadeOutStartVolume;
        private float m_fadeInTime;
        private float m_fadeInDuration;
        private float m_fadeOutDuration = 0.2f;
        private float m_endPauseTime;
        private float m_endPauseRemaining;
        private bool m_isPaused;
        private bool m_isLoop;
        private AssetHandle m_loadingHandle;
        private uint m_loadVersion;
        private bool m_destroyed;
        private AudioPlayOptions m_activeOptions;
        private bool m_requestAsync;
        private uint? m_requestPoolVersion;
        private AudioGroupCategory m_audioGroupCategory;

        private AudioAgentRuntimeState m_audioAgentRuntimeState = AudioAgentRuntimeState.None;

        private LoadRequest m_preLoadRequest = null;
        private string m_path;

        /// <summary>
        /// 实例化ID
        /// </summary>
#if UNITY_6000_1_OR_NEWER
        private EntityId InstanceID => m_instanceID;
#else
        private int InstanceID => m_instanceID;
#endif

        /// <summary>
        /// 资源操作句柄
        /// </summary>
        public AudioData AudioData => m_audioData;

        /// <summary>
        /// 音量
        /// </summary>
        public float Volume
        {
            get => m_volume;
            set
            {
                if (m_audioSource != null)
                {
                    m_volume = value;
                    m_audioSource.volume = value;
                }
            }
        }

        /// <summary>
        /// 音频代理是否空闲
        /// </summary>
        public bool IsFree => !HasAudioSource ||
            m_audioAgentRuntimeState == AudioAgentRuntimeState.None ||
            m_audioAgentRuntimeState == AudioAgentRuntimeState.End;

        /// <summary>
        /// 音频代理播放存在的时间
        /// </summary>
        public float Duration => m_duration;

        /// <summary>
        /// 音频代理当前音频长度
        /// </summary>
        public float Length => m_audioSource != null && m_audioSource.clip != null ? m_audioSource.clip.length : 0;

        /// <summary>
        /// 音频代理实例化位置
        /// </summary>
        public Vector3 Position
        {
            get => m_transform == null ? Vector3.zero : m_transform.position;
            set => m_transform.position = value;
        }

        /// <summary>
        /// 是否循环播放
        /// </summary>
        public bool IsLoop
        {
            get => m_isLoop;
            set
            {
                if (m_audioSource != null)
                {
                    m_isLoop = value;
                    m_audioSource.loop = value && m_endPauseTime <= 0f;
                }
            }
        }

        internal bool IsPlaying => m_audioSource != null && m_audioSource.isPlaying;

        /// <summary>
        /// 音频代理当前音源组件
        /// </summary>
        public AudioSource AudioSource => m_audioSource;
        internal bool HasAudioSource => !m_destroyed && m_audioSource != null;
        internal string Path => m_path;
        internal int SoundId => m_activeOptions.SoundId;
        internal int PendingSoundId => m_preLoadRequest != null && m_preLoadRequest.hasOptions ? m_preLoadRequest.options.SoundId : SoundId;
        internal AudioPlayOptions ActiveOptions => m_activeOptions;
        internal bool RequestAsync => m_requestAsync;
        private uint CurrentPoolVersion => m_audioModule is AudioModule module ? module.SoundPoolVersion : 0;
        internal bool RequestInPool => m_requestPoolVersion == CurrentPoolVersion;
        internal bool HasPendingPath(string path) => m_preLoadRequest != null && m_preLoadRequest.path == path;
        internal int EffectivePriority => m_preLoadRequest != null && m_preLoadRequest.hasOptions ? m_preLoadRequest.options.Priority : Priority;

        /// <summary>
        /// 创建音频代理辅助器
        /// </summary>
        /// <param name="path">生效路径</param>
        /// <param name="async">是否异步</param>
        /// <param name="audioGroupCategory">音频轨道（类别。</param>
        /// <param name="inPool">是否池化。</param>
        /// <returns>音频代理辅助器。</returns>
        public static AudioSourceAgent Create(string path, bool async, AudioGroupCategory audioGroupCategory, bool inPool = false)
        {
            var sourceAgent = CreateEmpty(audioGroupCategory, 0);
            sourceAgent.Load(path, async, inPool);
            return sourceAgent;
        }

        internal static AudioSourceAgent CreateEmpty(AudioGroupCategory audioGroupCategory, int index)
        {
            var sourceAgent = new AudioSourceAgent();
            sourceAgent.Init(audioGroupCategory, index);
            return sourceAgent;
        }

        /// <summary>
        /// 初始化音频代理器
        /// </summary>
        /// <param name="audioGroupCategory">音频轨道</param>
        /// <param name="index">音频代理辅助器编号</param>
        public void Init(AudioGroupCategory audioGroupCategory, int index = 0)
        {
            m_audioGroupCategory = audioGroupCategory;
            m_audioModule = ModuleSystem.GetModule<IAudioModule>();
            m_resourceModule = ModuleSystem.GetModule<IResourceModule>();
            GameObject host = new GameObject(Utility.StringUtil.Format("Audio Agent Helper - {0} - {1}",
                audioGroupCategory.AudioMixerGroup.name, index));
            host.transform.SetParent(audioGroupCategory.InstanceRoot);
            host.transform.localPosition = Vector3.zero;
            m_transform = host.transform;
            m_audioSource = host.AddComponent<AudioSource>();
            m_audioSource.playOnAwake = false;
            AudioMixerGroup[] audioMixerGroups = audioGroupCategory.AudioMixer.FindMatchingGroups(
                Utility.StringUtil.Format("Master/{0}/{1}", audioGroupCategory.AudioMixerGroup.name,
                    $"{audioGroupCategory.AudioMixerGroup.name} - {index}"));
            m_audioSource.outputAudioMixerGroup = audioMixerGroups.Length > 0 ? audioMixerGroups[0] : audioGroupCategory.AudioMixerGroup;
            m_audioSource.rolloffMode = audioGroupCategory.AudioGroupConfig.audioRolloffMode;
            m_audioSource.minDistance = audioGroupCategory.AudioGroupConfig.minDistance;
            m_audioSource.maxDistance = audioGroupCategory.AudioGroupConfig.maxDistance;
#if UNITY_6000_1_OR_NEWER
            m_instanceID = m_audioSource.GetEntityId();
#else
            m_instanceID = m_audioSource.GetInstanceID();
#endif
        }

        public float Pitch { get => m_audioSource == null ? 1f : m_audioSource.pitch; set { if (m_audioSource != null) m_audioSource.pitch = value; } }
        public float FadeInTime { get => m_fadeInDuration; set => m_fadeInDuration = Mathf.Max(0f, value); }
        public float FadeOutTime { get => m_fadeOutDuration; set => m_fadeOutDuration = Mathf.Max(0f, value); }
        public float EndPauseTime
        {
            get => m_endPauseTime;
            set
            {
                m_endPauseTime = Mathf.Max(0f, value);
                if (m_audioSource != null) m_audioSource.loop = m_isLoop && m_endPauseTime <= 0f;
            }
        }
        public float SpatialBlend { get => m_audioSource == null ? 0f : m_audioSource.spatialBlend; set { if (m_audioSource != null) m_audioSource.spatialBlend = Mathf.Clamp01(value); } }
        public float MinDistance { get => m_audioSource == null ? 1f : m_audioSource.minDistance; set { if (m_audioSource != null) m_audioSource.minDistance = Mathf.Max(0f, value); } }
        public float MaxDistance { get => m_audioSource == null ? 500f : m_audioSource.maxDistance; set { if (m_audioSource != null) m_audioSource.maxDistance = Mathf.Max(MinDistance, value); } }
        public int Priority { get => m_audioSource == null ? 128 : m_audioSource.priority; set { if (m_audioSource != null) m_audioSource.priority = Mathf.Clamp(value, 0, 256); } }
        public AudioRolloffMode RolloffMode { get => m_audioSource == null ? AudioRolloffMode.Logarithmic : m_audioSource.rolloffMode; set { if (m_audioSource != null) m_audioSource.rolloffMode = value; } }

        internal void ApplyFadeInAfterPlay()
        {
            if (m_audioSource != null && m_audioSource.isPlaying && m_fadeInDuration > 0f)
            {
                m_fadeInTime = 0f;
                m_audioSource.volume = 0f;
                m_audioAgentRuntimeState = AudioAgentRuntimeState.FadingIn;
            }
        }

        public void Load(string path, bool async, bool inPool = false)
        {
            Load(path, default, async, inPool ? CurrentPoolVersion : null, false);
        }

        internal void Load(string path, AudioPlayOptions options, bool async, bool inPool = false)
        {
            Load(path, options, async, inPool ? CurrentPoolVersion : null, true);
        }

        private void Load(string path, AudioPlayOptions options, bool async, uint? poolVersion, bool hasOptions)
        {
            if (!HasAudioSource)
            {
                Stop();
                return;
            }
            if (m_audioAgentRuntimeState != AudioAgentRuntimeState.None && m_audioAgentRuntimeState != AudioAgentRuntimeState.End)
            {
                ReleasePendingRequest();
                m_preLoadRequest = LoadRequest.Spawn(path, async, poolVersion, options, hasOptions);
                if (m_audioAgentRuntimeState == AudioAgentRuntimeState.Playing || m_audioAgentRuntimeState == AudioAgentRuntimeState.FadingIn) BeginFadeOut();
                return;
            }

            m_activeOptions = options;
            m_requestAsync = async;
            m_requestPoolVersion = poolVersion;
            if (hasOptions) ApplyLoadOptions(options);
            LoadResource(path, async);
        }

        private void LoadResource(string path, bool async)
        {
            m_path = path;
            m_isPaused = false;
            m_duration = 0;
            if (string.IsNullOrEmpty(path)) return;

            if (RequestInPool && m_audioModule.TryGetAssetHandle(path, out var handle))
            {
                m_loadingHandle = handle;
                OnAssetLoadComplete(handle);
                return;
            }

            // 同步等待也会执行其他消费者的回调，期间声道可能已停止或换播。
            m_audioAgentRuntimeState = AudioAgentRuntimeState.Loading;
            uint version = ++m_loadVersion;
            handle = AudioModule.LoadClipHandle(m_resourceModule, path, async);
            if (version != m_loadVersion)
            {
                AudioModule.ReleaseUnusedClipHandle(handle);
                return;
            }
            if (handle?.IsValid != true)
            {
                CompleteAndPlayPending();
                return;
            }
            m_loadingHandle = handle;
            if (async)
            {
                handle.Completed += OnAssetLoadComplete;
            }
            else
            {
                OnAssetLoadComplete(handle);
            }
        }

        private void ApplyLoadOptions(AudioPlayOptions options)
        {
            m_volume = options.Volume * UnityEngine.Random.Range(options.VolumeRange.x, options.VolumeRange.y);
            Pitch = UnityEngine.Random.Range(options.PitchRange.x, options.PitchRange.y);
            m_fadeInDuration = options.FadeInTime;
            m_fadeOutDuration = options.FadeOutTime;
            m_endPauseTime = options.EndPauseTime;
            m_isLoop = options.IsLoop;
            m_audioSource.loop = m_isLoop && m_endPauseTime <= 0f && !options.UseRandomSelection;
            SpatialBlend = options.SpatialBlend;
            MinDistance = options.MinDistance;
            MaxDistance = options.MaxDistance;
            RolloffMode = options.RolloffMode;
            Priority = options.Priority;
            Position = options.Position;
        }

        /// <summary>
        /// 停止播放音频代理辅助器
        /// </summary>
        /// <param name="fadeOut">是否渐出</param>
        public void Stop(bool fadeOut = false)
        {
            m_loadVersion++;
            ReleasePendingRequest();
            m_isPaused = false;
            if (m_loadingHandle?.IsValid == true)
            {
                m_loadingHandle.Completed -= OnAssetLoadComplete;
                AudioModule.ReleaseUnusedClipHandle(m_loadingHandle);
            }
            m_loadingHandle = null;
            if (fadeOut)
            {
                BeginFadeOut();
            }
            else
            {
                ResetPlayback();
                m_activeOptions = default;
            }
        }

        private void BeginFadeOut()
        {
            if (m_audioSource == null || !m_audioSource.isPlaying || m_fadeOutDuration <= 0f)
            {
                CompleteAndPlayPending();
                return;
            }

            m_fadeOutTime = m_fadeOutDuration;
            m_fadeOutStartVolume = m_audioSource.volume;
            m_audioAgentRuntimeState = AudioAgentRuntimeState.FadingOut;
        }

        /// <summary>
        /// 暂停播放
        /// </summary>
        public void Pause()
        {
            if (m_audioSource != null) { m_isPaused = true; m_audioSource.Pause(); }
        }

        /// <summary>
        /// 取消暂停播放
        /// </summary>
        public void UnPause()
        {
            if (m_audioSource != null) { m_isPaused = false; m_audioSource.UnPause(); }
        }

        /// <summary>
        /// 资源加载完成回调
        /// </summary>
        /// <param name="handle">资源句柄</param>
        private void OnAssetLoadComplete(AssetHandle handle)
        {
            if (handle == null || !ReferenceEquals(handle, m_loadingHandle)) return;
            if (!HasAudioSource)
            {
                Stop();
                return;
            }
            m_loadingHandle = null;
            var clip = AudioModule.GetAudioClip(handle);
            if (clip == null)
            {
                ResourceModule.ReleaseFailedAssetHandle(handle);
                CompleteAndPlayPending();
                return;
            }

            bool pooled = false;
            if (RequestInPool)
            {
                pooled = m_audioModule.TryGetAssetHandle(m_path, out var cachedHandle)
                    ? ReferenceEquals(cachedHandle, handle)
                    : m_audioModule.TryAddAssetHandle(m_path, handle);
            }

            if (m_preLoadRequest != null)
            {
                if (!pooled && handle.IsValid)
                {
                    handle.Dispose();
                }
                CompleteAndPlayPending();
                return;
            }

            AudioData.Release(m_audioData);
            m_audioData = AudioData.Spawn(handle, pooled ? m_audioModule : null, m_path);
            m_audioSource.clip = clip;
            m_audioSource.volume = m_fadeInDuration > 0f ? 0f : m_volume;
            m_audioSource.Play();
            if (m_isPaused) m_audioSource.Pause();
            m_fadeInTime = 0f;
            m_audioAgentRuntimeState = m_fadeInDuration > 0f ? AudioAgentRuntimeState.FadingIn : AudioAgentRuntimeState.Playing;
        }

        /// <summary>
        /// 轮询音频代理器
        /// </summary>
        /// <param name="elapseSeconds">逻辑时间（秒）</param>
        public void Update(float elapseSeconds)
        {
            if (m_audioSource == null)
            {
                if (m_audioData != null || m_loadingHandle != null) Stop();
                return;
            }
            if (m_isPaused) return;
            switch (m_audioAgentRuntimeState)
            {
                case AudioAgentRuntimeState.Playing:
                    if (!m_audioSource.isPlaying)
                    {
                        if (m_isLoop && m_activeOptions.UseRandomSelection && m_endPauseTime <= 0f)
                        {
                            RestartRandomClip();
                            break;
                        }
                        if (m_endPauseTime > 0f)
                        {
                            m_endPauseRemaining = m_endPauseTime;
                            m_audioAgentRuntimeState = AudioAgentRuntimeState.EndPause;
                        }
                        else
                        {
                            CompleteAndPlayPending();
                        }
                    }
                    break;

                case AudioAgentRuntimeState.FadingOut:
                    m_fadeOutTime = Mathf.Max(0f, m_fadeOutTime - elapseSeconds);
                    if (m_fadeOutTime <= 0f || !m_audioSource.isPlaying)
                    {
                        CompleteAndPlayPending();
                    }
                    else
                    {
                        m_audioSource.volume = m_fadeOutStartVolume * m_fadeOutTime / m_fadeOutDuration;
                    }
                    break;
                case AudioAgentRuntimeState.FadingIn:
                    if (!m_audioSource.isPlaying)
                    {
                        goto case AudioAgentRuntimeState.Playing;
                    }
                    m_fadeInTime = Mathf.Min(m_fadeInDuration, m_fadeInTime + elapseSeconds);
                    m_audioSource.volume = m_fadeInDuration > 0f ? m_volume * m_fadeInTime / m_fadeInDuration : m_volume;
                    if (m_fadeInTime >= m_fadeInDuration)
                    {
                        m_audioAgentRuntimeState = AudioAgentRuntimeState.Playing;
                        m_audioSource.volume = m_volume;
                        PlayPending(TakePendingRequest());
                    }
                    break;
                case AudioAgentRuntimeState.EndPause:
                    m_endPauseRemaining -= elapseSeconds;
                    if (m_endPauseRemaining <= 0f)
                    {
                        if (m_preLoadRequest != null || !m_isLoop)
                        {
                            CompleteAndPlayPending();
                        }
                        else if (m_activeOptions.UseRandomSelection)
                        {
                            RestartRandomClip();
                        }
                        else if (m_audioSource.clip != null)
                        {
                            m_audioSource.loop = false;
                            // 短音频可能在淡入结束前进入间隔，复播不能沿用上次的中间音量。
                            m_audioSource.volume = m_volume;
                            m_audioSource.Play();
                            m_audioAgentRuntimeState = AudioAgentRuntimeState.Playing;
                        }
                        else
                        {
                            CompleteAndPlayPending();
                        }
                    }
                    break;
            }

            m_duration += elapseSeconds;
        }

        private void ResetPlayback()
        {
            if (m_audioSource != null)
            {
                m_audioSource.Stop();
                m_audioSource.clip = null;
            }
            AudioData.Release(m_audioData);
            m_audioData = null;
            m_audioAgentRuntimeState = AudioAgentRuntimeState.End;
            m_isPaused = false;
            m_fadeInTime = 0f;
            m_fadeOutTime = 0f;
        }

        private LoadRequest TakePendingRequest()
        {
            var request = m_preLoadRequest;
            m_preLoadRequest = null;
            return request;
        }

        private void ReleasePendingRequest()
        {
            if (m_preLoadRequest != null)
            {
                MemoryObject.Release(m_preLoadRequest);
                m_preLoadRequest = null;
            }
        }

        private void CompleteAndPlayPending()
        {
            var request = TakePendingRequest();
            ResetPlayback();
            m_activeOptions = default;
            PlayPending(request);
        }

        private void PlayPending(LoadRequest request)
        {
            if (request == null) return;
            // 排队期间可能已清池，沿用发起请求时的版本。
            Load(request.path, request.options, request.async, request.poolVersion, request.hasOptions);
            MemoryObject.Release(request);
        }

        private void RestartRandomClip()
        {
            var options = m_activeOptions;
            ResetPlayback();
            m_activeOptions = options;
            m_audioGroupCategory?.TryReplayRandom(this);
        }

        /// <summary>
        /// 销毁音频代理器
        /// </summary>
        public void Destroy()
        {
            if (m_destroyed) return;
            m_destroyed = true;
            Stop();
            if (m_transform != null)
            {
                Object.Destroy(m_transform.gameObject);
            }
        }
    }
}
