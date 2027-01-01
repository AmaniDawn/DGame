using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using Clock = UnityEngine.Time;

namespace DGame
{
    /// <summary>渲染帧与每个物理步分别采样，首次采样前及编辑态直接读取 Unity 时间。</summary>
    public static class GameTime
    {
        private struct Snapshot
        {
            public float time;
            public float unscaledTime;
            public float deltaTime;
            public float unscaledDeltaTime;
        }

        private static Snapshot s_frame;
        private static Snapshot s_current;
        private static float s_fixedDeltaTime;
        private static int s_frameCount;
        private static bool s_hasSample;

        /// <summary>当前帧或物理步的游戏时间（秒），受 timeScale 影响。</summary>
        public static float Time
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_hasSample ? s_current.time : Clock.time;
        }

        /// <summary>当前帧或物理步的未缩放时间（秒）。</summary>
        public static float UnscaledTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_hasSample ? s_current.unscaledTime : Clock.unscaledTime;
        }

        /// <summary>当前帧或物理步的间隔（秒），受 timeScale 影响。</summary>
        public static float DeltaTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_hasSample ? s_current.deltaTime : Clock.deltaTime;
        }

        /// <summary>当前帧或物理步的未缩放间隔（秒）。</summary>
        public static float UnscaledDeltaTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_hasSample ? s_current.unscaledDeltaTime : Clock.unscaledDeltaTime;
        }

        /// <summary>最近一次采样时的固定步长（秒）。</summary>
        public static float FixedDeltaTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_hasSample ? s_fixedDeltaTime : Clock.fixedDeltaTime;
        }

        /// <summary>渲染帧号，同帧内的多个物理步共用这一帧号。</summary>
        public static int FrameCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => s_hasSample ? s_frameCount : Clock.frameCount;
        }

        /// <summary>程序启动以来的真实时间（秒），帧内也会变化，始终直接读取。</summary>
        public static float RealtimeSinceStartup => Clock.realtimeSinceStartup;

        private static void SampleFrame()
        {
            s_frameCount = Clock.frameCount;
            SampleTime();
            s_frame = s_current;
            s_hasSample = true;
        }

        private static void SampleTime()
        {
            s_current.time = Clock.time;
            s_current.unscaledTime = Clock.unscaledTime;
            s_current.deltaTime = Clock.deltaTime;
            s_current.unscaledDeltaTime = Clock.unscaledDeltaTime;
            s_fixedDeltaTime = Clock.fixedDeltaTime;
        }

        private static void RestoreFrame() => s_current = s_frame;

#if UNITY_EDITOR
        // Play 中脚本重载不会再次经过 BeforeSceneLoad。
        [UnityEditor.Callbacks.DidReloadScripts]
        private static void OnScriptsReloaded()
        {
            if (Application.isPlaying) Install();
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            ConfigureLoop(true);
            Application.quitting -= Uninstall;
            Application.quitting += Uninstall;
        }

        private static void Uninstall()
        {
            Application.quitting -= Uninstall;
            ConfigureLoop(false);
        }

        private static void ConfigureLoop(bool install)
        {
            s_hasSample = false;
            var loop = PlayerLoop.GetCurrentPlayerLoop();
            var phases = loop.subSystemList;
            int timeIndex = Array.FindIndex(phases, p => p.type == typeof(TimeUpdate));
            int fixedIndex = Array.FindIndex(phases, p => p.type == typeof(FixedUpdate));
            if (timeIndex < 0 || fixedIndex < 0) return;

            // 保留其他系统注入的节点，关闭域重载时重复进入也只安装一组。
            var time = new List<PlayerLoopSystem>(phases[timeIndex].subSystemList);
            var physics = new List<PlayerLoopSystem>(phases[fixedIndex].subSystemList);
            time.RemoveAll(p => p.type == typeof(GameTime));
            physics.RemoveAll(p => p.type == typeof(GameTime));
            int update = time.FindIndex(p => p.type == typeof(TimeUpdate.WaitForLastPresentationAndUpdateTime));
            if (install && update >= 0)
            {
                // Unity 更新时钟后立即采样，先于 UniTask.LastTimeUpdate 和所有 EarlyUpdate 回调。
                time.Insert(update + 1, new PlayerLoopSystem { type = typeof(GameTime), updateDelegate = SampleFrame });
                // 同一渲染帧可能有多个物理步。覆盖整个步骤，包括 UniTask 的头尾回调。
                physics.Insert(0, new PlayerLoopSystem { type = typeof(GameTime), updateDelegate = SampleTime });
                physics.Add(new PlayerLoopSystem { type = typeof(GameTime), updateDelegate = RestoreFrame });
            }
            phases[timeIndex].subSystemList = time.ToArray();
            phases[fixedIndex].subSystemList = physics.ToArray();
            PlayerLoop.SetPlayerLoop(loop);
        }
    }
}
