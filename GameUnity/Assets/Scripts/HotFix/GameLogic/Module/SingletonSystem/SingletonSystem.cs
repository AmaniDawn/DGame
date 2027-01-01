using System.Collections.Generic;
using DGame;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace GameLogic
{
    /// <summary>
    /// 统一管理全局的Singleton和MonoSingleton
    /// </summary>
    public static class SingletonSystem
    {
        private static IMonoDriver m_monoDriver;
        private static readonly List<ISingleton> m_singletons = new List<ISingleton>();
        private static readonly List<IUpdate> m_updates = new List<IUpdate>();
        private static readonly List<IFixedUpdate> m_fixedUpdates = new List<IFixedUpdate>();
        private static readonly List<ILateUpdate> m_lateUpdates = new List<ILateUpdate>();

        #if UNITY_EDITOR

        private static readonly List<IDrawGizmos> m_drawGizmos = new List<IDrawGizmos>();
        private static readonly List<IDrawGizmosSelected> m_drawGizmosSelecteds = new List<IDrawGizmosSelected>();

        #endif

        private static readonly Dictionary<string, GameObject> m_gameObjects = new Dictionary<string, GameObject>();

        /// <summary>
        /// 注册单例
        /// </summary>
        /// <param name="singleton">单例对象</param>
        public static void Register(ISingleton singleton)
        {
            CheckInit();
            m_singletons.Add(singleton);
            RegisterLifeCycle(singleton);
        }

        /// <summary>
        /// 注册Mono单例
        /// </summary>
        /// <param name="go">GameObject对象</param>
        /// <param name="singleton">单例对象</param>
        public static void Register(GameObject go, object singleton)
        {
            CheckInit();

            if (m_gameObjects.TryAdd(go.name, go))
            {
                if (Application.isPlaying)
                {
                    Object.DontDestroyOnLoad(go);
                }
                RegisterLifeCycle(singleton);
            }
        }

        private static void RegisterLifeCycle(object singleton)
        {
            // Type iUpdate = typeof(IUpdate);
            //bool needUpdate = iUpdate.IsInstanceOfType(singleton);
            if (singleton is IUpdate update && !m_updates.Contains(update))
            {
                m_updates?.Add(update);
            }
            if (singleton is IFixedUpdate fixedUpdate && !m_fixedUpdates.Contains(fixedUpdate))
            {
                m_fixedUpdates?.Add(fixedUpdate);
            }
            if (singleton is ILateUpdate lateUpdate && !m_lateUpdates.Contains(lateUpdate))
            {
                m_lateUpdates?.Add(lateUpdate);
            }

#if UNITY_EDITOR

            if (singleton is IDrawGizmos drawGizmos && !m_drawGizmos.Contains(drawGizmos))
            {
                m_drawGizmos?.Add(drawGizmos);
            }

            if (singleton is IDrawGizmosSelected drawGizmosSelected && !m_drawGizmosSelecteds.Contains(drawGizmosSelected))
            {
                m_drawGizmosSelecteds?.Add(drawGizmosSelected);
            }

#endif
        }

        /// <summary>
        /// 销毁单例
        /// </summary>
        /// <param name="singleton">单例对象</param>
        public static void DestroySingleton(ISingleton singleton)
        {
            if (m_singletons != null && m_singletons.Contains(singleton))
            {
                m_singletons?.Remove(singleton);
                DestroyLifeCycle(singleton);
            }
        }

        /// <summary>
        /// 销毁Mono单例
        /// </summary>
        /// <param name="go">GameObject对象</param>
        /// <param name="singleton">单例对象</param>
        public static void DestroySingleton(GameObject go, object singleton)
        {
            if (go != null)
            {
                m_gameObjects?.Remove(go.name);
                Object.Destroy(go);
            }

            DestroyLifeCycle(singleton);
        }

        private static void DestroyLifeCycle(object singleton)
        {
            if (singleton is IUpdate update && m_updates.Contains(update))
            {
                m_updates?.Remove(update);
            }
            if (singleton is IFixedUpdate fixedUpdate && m_fixedUpdates.Contains(fixedUpdate))
            {
                m_fixedUpdates?.Remove(fixedUpdate);
            }
            if (singleton is ILateUpdate lateUpdate && m_lateUpdates.Contains(lateUpdate))
            {
                m_lateUpdates?.Remove(lateUpdate);
            }

#if UNITY_EDITOR

            if (singleton is IDrawGizmos drawGizmos && m_drawGizmos.Contains(drawGizmos))
            {
                m_drawGizmos?.Remove(drawGizmos);
            }

            if (singleton is IDrawGizmosSelected drawGizmosSelected && m_drawGizmosSelecteds.Contains(drawGizmosSelected))
            {
                m_drawGizmosSelecteds?.Remove(drawGizmosSelected);
            }

#endif
        }

        /// <summary>
        /// 销毁所有单例
        /// </summary>
        public static void Destroy()
        {
            DeInit();

            m_updates.Clear();
            m_fixedUpdates.Clear();
            m_lateUpdates.Clear();

#if UNITY_EDITOR

            m_drawGizmos.Clear();
            m_drawGizmosSelecteds.Clear();

#endif

            if (m_gameObjects != null)
            {
                foreach (var go in m_gameObjects.Values)
                {
                    if (go != null)
                    {
                        Object.Destroy(go);
                    }
                }
                m_gameObjects.Clear();
            }

            if (m_singletons != null)
            {
                while (m_singletons.Count > 0)
                {
                    ISingleton singleton = m_singletons[^1];
                    singleton.Destroy();
                }
                m_singletons.Clear();
            }
            UIImageEffect.ClearCache();
            OutlineMaterialCache.ClearCache();
            GameModule.ResourceModule.UnloadUnusedUnityAssets();
        }

        /// <summary>
        /// 根据名称获取GameObject
        /// </summary>
        /// <param name="name">GameObject名称</param>
        /// <returns>GameObject对象</returns>
        public static GameObject GetGameObject(string name)
        {
            if (m_gameObjects != null && m_gameObjects.TryGetValue(name, out GameObject go))
            {
                return go;
            }

            return null;
        }

        internal static bool ContainsKey(string goName)
        {
            if (m_gameObjects != null)
            {
                return m_gameObjects.ContainsKey(goName);
            }
            return false;
        }

        /// <summary>
        /// 重启游戏
        /// </summary>
        public static void Restart()
        {
            if (Camera.main != null)
            {
                Camera.main.gameObject.SetActive(false);
            }

            Destroy();
            SceneManager.LoadScene(0);
        }

        internal static ISingleton GetSingleton(string name)
        {
            for (int i = 0; i < m_singletons.Count; i++)
            {
                if (m_singletons[i].ToString() == name)
                {
                    return m_singletons[i];
                }
            }
            return null;
        }

        #region 生命周期

        private static bool m_initialized = false;

        private static void CheckInit()
        {
            if (m_initialized || !Application.isPlaying)
            {
                return;
            }

            m_initialized = true;

            m_monoDriver = GameModule.MonoDriver;
            m_monoDriver?.AddUpdateListener(OnUpdate);
            m_monoDriver?.AddFixedUpdateListener(OnFixedUpdate);
            m_monoDriver?.AddLateUpdateListener(OnLateUpdate);

#if UNITY_EDITOR

            m_monoDriver?.AddOnDrawGizmosListener(OnDrawGizmos);
            m_monoDriver?.AddOnDrawGizmosSelectedListener(OnDrawGizmosSelected);

#endif
        }

        private static void DeInit()
        {
            if (!m_initialized)
            {
                return;
            }

            m_initialized = false;

            if (m_monoDriver == null)
            {
                return;
            }

            m_monoDriver.RemoveUpdateListener(OnUpdate);
            m_monoDriver.RemoveFixedUpdateListener(OnFixedUpdate);
            m_monoDriver.RemoveLateUpdateListener(OnLateUpdate);

#if UNITY_EDITOR

            m_monoDriver.RemoveOnDrawGizmosListener(OnDrawGizmos);
            m_monoDriver.RemoveOnDrawGizmosSelectedListener(OnDrawGizmosSelected);

#endif
            m_monoDriver = null;
        }

        private static void OnUpdate()
        {
            foreach (var update in m_updates)
            {
                update?.OnUpdate();
            }
        }

        private static void OnFixedUpdate()
        {
            foreach (var fixedUpdate in m_fixedUpdates)
            {
                fixedUpdate?.OnFixedUpdate();
            }
        }

        private static void OnLateUpdate()
        {
            foreach (var lateUpdate in m_lateUpdates)
            {
                lateUpdate?.OnLateUpdate();
            }
        }

        private static void OnDrawGizmos()
        {
#if UNITY_EDITOR

            foreach (var drawGizmo in m_drawGizmos)
            {
                drawGizmo?.OnDrawGizmos();
            }

#endif
        }

        private static void OnDrawGizmosSelected()
        {
#if UNITY_EDITOR

            foreach (var drawGizmosSelected in m_drawGizmosSelecteds)
            {
                drawGizmosSelected?.OnDrawGizmosSelected();
            }

#endif
        }
        #endregion
    }
}
