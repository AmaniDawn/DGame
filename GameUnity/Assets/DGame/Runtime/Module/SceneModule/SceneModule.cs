using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine.SceneManagement;
using YooAsset;
using SceneHandle = YooAsset.SceneHandle;

namespace DGame
{
    internal sealed class SceneModule : Module, ISceneModule
    {
        private enum ESceneOperation
        {
            LoadMain,
            LoadSub,
            Unload
        }

        private IResourceModule m_resourceModule;
        private SceneHandle m_currentMainScene;

        private readonly Dictionary<string, SceneHandle> m_subScenes = new Dictionary<string, SceneHandle>(8);

        // 每次创建使用独立的操作表，旧请求完成时不能影响重建后的模块。
        private Dictionary<string, ESceneOperation> m_operations;

        /// <summary>
        /// 当前主场景名称。
        /// </summary>
        public string CurrentMainSceneName { get; private set; } = string.Empty;

        public override void OnCreate()
        {
            m_resourceModule = ModuleSystem.GetModule<IResourceModule>();
            m_operations = new Dictionary<string, ESceneOperation>(4);
            m_currentMainScene = null;
            CurrentMainSceneName = SceneManager.GetSceneByBuildIndex(0).name;
        }

        public override void OnDestroy()
        {
            var operations = m_operations;
            if (operations == null)
            {
                return;
            }
            m_operations = null;
            m_resourceModule = null;
            DetachScene(m_currentMainScene, false);
            m_currentMainScene = null;
            CurrentMainSceneName = string.Empty;

            foreach (var pair in m_subScenes)
            {
                if (operations.TryGetValue(pair.Key, out var op) && op == ESceneOperation.Unload)
                {
                    continue;
                }
                DetachScene(pair.Value, true);
            }
            m_subScenes.Clear();
        }

        private static void DetachScene(SceneHandle handle, bool additive)
        {
            if (handle == null || !handle.IsValid)
            {
                return;
            }
            if (handle.Status == EOperationStatus.Failed)
            {
                handle.Release();
            }
            else if (additive)
            {
                // YooAsset 会自行解除挂起，等加载完成后卸载并释放。
                handle.UnloadAsync();
            }
            else if (!handle.IsDone)
            {
                // 主场景由 Unity 切换时卸载，不能让挂起操作阻塞后续场景。
                handle.UnSuspend();
            }
        }

        public async UniTask<Scene> LoadSceneAsync(string location, LoadSceneMode sceneMode = LoadSceneMode.Single,
            bool suspendLoad = false, uint priority = 100, bool gcCollect = true,
            Action<float> progressCallBack = null)
        {
            var operations = m_operations;
            if (operations == null)
            {
                return default;
            }
            if (string.IsNullOrEmpty(location))
            {
                throw new DGameException("场景资源地址为空");
            }
            if (operations.ContainsKey(location))
            {
                DLogger.Error($"场景正在加载或卸载中... Scene: {location}");
                return default;
            }

            bool additive = sceneMode == LoadSceneMode.Additive;
            if (additive && GetSubScene(location) != null)
            {
                throw new DGameException($"子场景已经加载过了 Scene: {location}");
            }
            if (!additive && operations.ContainsValue(ESceneOperation.LoadMain))
            {
                throw new DGameException($"当前场景正在加载中... CurrentMainScene: {CurrentMainSceneName}.");
            }

            operations.Add(location, additive ? ESceneOperation.LoadSub : ESceneOperation.LoadMain);
            try
            {
                var previous = m_currentMainScene;
                var previousName = CurrentMainSceneName;
                var handle = m_resourceModule.LoadSceneAsyncHandle(location, sceneMode, suspendLoad, priority);
                if (handle == null || !handle.IsValid)
                {
                    throw new DGameException($"场景加载句柄无效: {location}");
                }

                // 加载入口可能同步触发销毁，旧请求仍需等到结束以释放失败句柄。
                if (operations != m_operations)
                {
                    DetachScene(handle, additive);
                }
                else if (additive)
                {
                    m_subScenes.Add(location, handle);
                }
                else
                {
                    m_currentMainScene = handle;
                    CurrentMainSceneName = location;
                }

                try
                {
                    while (progressCallBack != null && operations == m_operations && handle.IsValid && !handle.IsDone)
                    {
                        float progress = handle.Progress;
                        if (progress < 1f && !TryReportProgress(progressCallBack, location, progress))
                        {
                            break;
                        }
                        await UniTask.Yield();
                    }
                    if (handle.IsValid && !handle.IsDone)
                    {
                        await handle.ToUniTask();
                    }
                    if (!handle.IsValid || handle.Status != EOperationStatus.Succeed || !handle.SceneObject.IsValid())
                    {
                        throw new DGameException($"场景加载失败: {location}");
                    }
                }
                catch
                {
                    if (handle.IsValid)
                    {
                        handle.Release();
                    }
                    if (operations != m_operations)
                    {
                        return default;
                    }
                    if (additive)
                    {
                        m_subScenes.Remove(location);
                    }
                    else if (m_currentMainScene == handle)
                    {
                        m_currentMainScene = previous;
                        CurrentMainSceneName = previousName;
                    }
                    throw;
                }

                if (operations != m_operations)
                {
                    return default;
                }
                if (!additive)
                {
                    RemoveUnloadedSubScenes();
                }
                TryReportProgress(progressCallBack, location, 1f);
                if (!additive && operations == m_operations && handle.IsValid)
                {
                    m_resourceModule.ForceUnloadUnusedAssets(gcCollect);
                }
                return operations == m_operations && handle.IsValid ? handle.SceneObject : default;
            }
            finally
            {
                operations.Remove(location);
            }
        }

        // 回调异常时停止逐帧通知，成功后仍单独报告一次终值。
        private static bool TryReportProgress(Action<float> callback, string location, float progress)
        {
            try
            {
                callback?.Invoke(progress);
                return true;
            }
            catch (Exception e)
            {
                DLogger.Error($"场景进度回调异常: {location}, {e}");
                return false;
            }
        }

        private SceneHandle GetSubScene(string location)
        {
            if (string.IsNullOrEmpty(location) || !m_subScenes.TryGetValue(location, out var handle))
            {
                return null;
            }
            if (handle.IsValid)
            {
                return handle;
            }
            m_subScenes.Remove(location);
            return null;
        }

        private void RemoveUnloadedSubScenes()
        {
            // Single 切换时 YooAsset 已通过 sceneUnloaded 释放旧句柄，保留并发加载的有效子场景。
            List<string> unloaded = null;
            foreach (var pair in m_subScenes)
            {
                if (!pair.Value.IsValid)
                {
                    (unloaded ??= new List<string>()).Add(pair.Key);
                }
            }
            if (unloaded != null)
            {
                foreach (var location in unloaded)
                {
                    m_subScenes.Remove(location);
                }
            }
        }

        public void LoadScene(string location, LoadSceneMode sceneMode = LoadSceneMode.Single,
            bool suspendLoad = false, uint priority = 100, Action<Scene> callBack = null,
            bool gcCollect = true, Action<float> progressCallBack = null)
        {
            LoadWithCallback().Forget();

            async UniTask LoadWithCallback()
            {
                var operations = m_operations;
                try
                {
                    var scene = await LoadSceneAsync(location, sceneMode, suspendLoad, priority, gcCollect, progressCallBack);
                    if (operations == m_operations && scene.IsValid())
                    {
                        callBack?.Invoke(scene);
                    }
                }
                catch (DGameException e)
                {
                    DLogger.Warning(e.Message);
                }
                catch (Exception e)
                {
                    DLogger.Error($"加载场景或执行回调异常: {location}, {e}");
                }
            }
        }

        public bool ActivateScene(string location)
        {
            if (CurrentMainSceneName.Equals(location) && m_currentMainScene?.IsValid == true)
            {
                return m_currentMainScene.ActivateScene();
            }

            var subScene = GetSubScene(location);
            if (subScene != null)
            {
                return subScene.ActivateScene();
            }

            DLogger.Warning($"场景无效资源路径:{location}");
            return false;
        }

        public bool UnSuspend(string location)
        {
            // 同名主场景可能已经加载完成，优先恢复仍在加载的子场景。
            var subScene = GetSubScene(location);
            if (subScene != null && !subScene.IsDone)
            {
                return subScene.UnSuspend();
            }
            if (CurrentMainSceneName.Equals(location) && m_currentMainScene?.IsValid == true)
            {
                return m_currentMainScene.UnSuspend();
            }

            if (subScene != null)
            {
                return subScene.UnSuspend();
            }

            DLogger.Warning($"场景无效资源路径:{location}");
            return false;
        }

        public bool IsMainScene(string location)
        {
            if (m_currentMainScene == null || !m_currentMainScene.IsValid)
            {
                DLogger.Warning($"主场景未设置: {location}");
                return false;
            }

            if (!CurrentMainSceneName.Equals(location))
            {
                return false;
            }

            return SceneManager.GetActiveScene() == m_currentMainScene.SceneObject;
        }

        public async UniTask<bool> UnloadAsync(string location, Action<float> progressCallBack = null)
        {
            var operations = m_operations;
            if (operations == null)
            {
                return false;
            }

            var subScene = GetSubScene(location);
            if (subScene == null || !subScene.SceneObject.IsValid())
            {
                DLogger.Warning($"无效的资源地址，卸载场景失败:{location}");
                return false;
            }
            if (!operations.TryAdd(location, ESceneOperation.Unload))
            {
                DLogger.Warning($"场景正在加载或卸载中... Scene: {location}");
                return false;
            }

            try
            {
                var operation = subScene.UnloadAsync();
                while (progressCallBack != null && operations == m_operations && !operation.IsDone)
                {
                    float progress = operation.Progress;
                    if (progress < 1f && !TryReportProgress(progressCallBack, location, progress))
                    {
                        break;
                    }
                    await UniTask.Yield();
                }
                if (operations == m_operations && !operation.IsDone)
                {
                    await operation.ToUniTask();
                }
                if (operations != m_operations)
                {
                    return false;
                }
                if (operation.Status != EOperationStatus.Succeed)
                {
                    DLogger.Error($"卸载场景失败: {location}, {operation.Error}");
                    return false;
                }
                m_subScenes.Remove(location);
                TryReportProgress(progressCallBack, location, operation.Progress);
                return operations == m_operations;
            }
            finally
            {
                operations.Remove(location);
            }
        }

        public void Unload(string location, Action callBack = null, Action<float> progressCallBack = null)
        {
            UnloadWithCallback().Forget();

            async UniTask UnloadWithCallback()
            {
                var operations = m_operations;
                try
                {
                    if (await UnloadAsync(location, progressCallBack) && operations == m_operations)
                    {
                        callBack?.Invoke();
                    }
                }
                catch (Exception e)
                {
                    DLogger.Error($"卸载场景或执行回调异常: {location}, {e}");
                }
            }
        }

        public bool ContainsScene(string location)
        {
            if (m_operations == null)
            {
                return false;
            }
            if (CurrentMainSceneName.Equals(location) && (m_currentMainScene == null || m_currentMainScene.IsValid))
            {
                return true;
            }

            return GetSubScene(location) != null;
        }
    }
}
