using System;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Models;
using Unity.Pipeline.Security;
using UnityEngine;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

namespace Unity.Pipeline
{
    /// <summary>
    /// Publishes this instance's descriptor file (Editor or Player) from the endpoints registered in
    /// <see cref="PipelineEndpoints"/>. Self-contained: nothing calls it. The file itself is a
    /// <see cref="LiveDescriptorFile"/>.
    /// </summary>
    /// <remarks>
    /// <b>Lifespan.</b> Publishes from code initialization to code unload; never in a secondary Editor process
    /// (e.g. an asset import worker) or a device Player. A leftover file is replaced when publishing
    /// starts, or deleted if the process it names is gone. In the Editor the file outlives a domain reload, so clients can
    /// tell a reloading Editor from none, and is deleted on quit; a Player deletes it on code unload.
    ///
    /// <b>Location.</b> <see cref="EditorInstanceDescriptor.GetDescriptorFilePath"/> in the Editor,
    /// <see cref="RuntimeInstanceDescriptor.GetDescriptorFilePath"/> in a Player.
    /// </remarks>
#if UNITY_6000_5_OR_NEWER
    // Stopped explicitly on code unload; an automatic reset would leave the timer running.
    [NoAutoStaticsCleanup]
#endif
    static partial class PipelineDescriptorPublisher
    {
#if UNITY_6000_5_OR_NEWER && (UNITY_EDITOR || UNITY_STANDALONE)
        [OnCodeUnloading]
#if UNITY_EDITOR
        static void OnCodeUnloading() => Release();
#else
        static void OnCodeUnloading() => Stop();
#endif
#endif

#if UNITY_EDITOR
        // Not a lifecycle attribute in the Editor: Start asks AssetDatabase whether this is an
        // import worker, and 6000.5 refuses that call during code reload.
        [UnityEditor.InitializeOnLoadMethod]
        static void OnEditorLoaded()
        {
#if !UNITY_6000_5_OR_NEWER
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Release;
#endif
            // Deleting the file on quit relies on quitting firing before code unload: Release clears
            // s_File, so a Stop after it does nothing and the file would outlive the Editor. True on
            // 6000.3 and 6000.5; EditorQuitTests checks the file is gone after quit.
            UnityEditor.EditorApplication.quitting += Stop;
            Start();
        }
// A device player publishes no descriptor: nothing local could connect, and its bundle may be read-only.
#elif UNITY_STANDALONE && UNITY_6000_5_OR_NEWER
        [OnCodeInitializing]
        static void OnCodeInitializing() => Start();
#elif UNITY_STANDALONE
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void OnPlayerLoaded()
        {
            Application.quitting += Stop;
            Start();
        }
#endif

        static readonly object s_Lock = new object();

        static LiveDescriptorFile s_File;

        static void Start()
        {
            try
            {
#if UNITY_EDITOR
                if (!EditorProcessInfo.IsMainProcess())
                    return;
#endif
                // CreateCurrent warms the eval token on the main thread; the heartbeat reads it off it.
#if UNITY_EDITOR
                var descriptor = EditorInstanceDescriptor.CreateCurrent(port: 0, automated: EditorProcessInfo.IsAutomated(Environment.GetCommandLineArgs()));
                var filePath = EditorInstanceDescriptor.GetDescriptorFilePath(descriptor.ProjectPath);
#else
                var descriptor = RuntimeInstanceDescriptor.CreateCurrent(port: 0, config: null);
                var filePath = RuntimeInstanceDescriptor.GetDescriptorFilePath();
#endif
                var identity = JObject.FromObject(descriptor);

                lock (s_Lock)
                {
                    // Dispose first: the new one writes the same file as soon as it's constructed.
                    s_File?.Dispose();
                    s_File = null;
                    s_File = new LiveDescriptorFile(
                        filePath,
                        identity,
                        PipelineEndpoints.GetRegistrationService(),
                        SecurityTokenManager.GetOrCreateToken,
                        LiveDescriptorFile.DefaultHeartbeatInterval);
                }
            }
            catch (Exception ex)
            {
                PipelineLog.Error($"Failed to start publishing the descriptor, so clients cannot discover this instance: {ex}");
            }
        }

        static void Stop()
        {
            lock (s_Lock)
            {
                s_File?.Dispose();
                s_File = null;
            }
        }

        /// <summary>
        /// Stops publishing but keeps the descriptor, so clients see the Editor through a domain reload
        /// and retry until its server is back. The next domain's publisher replaces it.
        /// The Editor server calls this before it stops for the reload: stopping withdraws its
        /// endpoints, which would otherwise delete the file.
        /// </summary>
        internal static void Release()
        {
            lock (s_Lock)
            {
                s_File?.Release();
                s_File = null;
            }
        }
    }
}
