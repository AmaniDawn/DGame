using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace DGame
{
    internal sealed partial class MonoDriver : Module, IMonoDriver
    {
        private static bool s_isQuitting;

        private GameObject m_monoDriver;
        private MainMonoBehaviour m_monoBehaviour;
        private bool m_isDestroyed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            s_isQuitting = false;
            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;
        }

        private static void OnApplicationQuitting()
        {
            s_isQuitting = true;
        }

        private bool _MakeDriver()
        {
            if (m_isDestroyed || s_isQuitting || !Application.isPlaying)
            {
                return false;
            }

            if (m_monoDriver != null && m_monoBehaviour != null)
            {
                return true;
            }

            m_monoDriver = new GameObject("[MonoDriver]");
            m_monoDriver.SetActive(true);
            GameObject.DontDestroyOnLoad(m_monoDriver);
            m_monoBehaviour = m_monoDriver.AddComponent<MainMonoBehaviour>();
            m_monoBehaviour.BindOwner(this);
            return true;
        }

        internal void NotifyDriverDestroyed()
        {
            m_isDestroyed = true;
        }

        public override void OnCreate()
        {
            m_isDestroyed = false;
            _MakeDriver();
        }

        public override void OnDestroy()
        {
            m_isDestroyed = true;
            m_monoBehaviour?.Destroy();
            if (m_monoDriver != null)
            {
                UnityEngine.Object.Destroy(m_monoDriver);
            }
            m_monoDriver = null;
            m_monoBehaviour = null;
        }

        #region 协程控制相关

        public Coroutine StartCoroutine(string methodName)
        {
            if (string.IsNullOrEmpty(methodName) || !_MakeDriver())
            {
                return null;
            }

            return m_monoBehaviour.StartCoroutine(methodName);
        }

        public Coroutine StartCoroutine(IEnumerator routine)
        {
            if (routine == null || !_MakeDriver())
            {
                return null;
            }

            return m_monoBehaviour.StartCoroutine(routine);
        }

        public Coroutine StartCoroutine(string methodName, object value)
        {
            if (string.IsNullOrEmpty(methodName) || !_MakeDriver())
            {
                return null;
            }

            return m_monoBehaviour.StartCoroutine(methodName, value);
        }

        public void StopCoroutine(string methodName)
        {
            if (string.IsNullOrEmpty(methodName))
            {
                return;
            }

            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.StopCoroutine(methodName);
            }
        }

        public void StopCoroutine(IEnumerator routine)
        {
            if (routine == null)
            {
                return;
            }

            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.StopCoroutine(routine);
            }
        }

        public void StopCoroutine(Coroutine routine)
        {
            if (routine == null)
            {
                return;
            }

            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.StopCoroutine(routine);
            }
        }

        public void StopAllCoroutines()
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.StopAllCoroutines();
            }
        }

        #endregion

        #region 注入 Unity Update/FixedUpdate/LateUpdate 事件

        public void AddUpdateListener(Action action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            AddUpdateListenerAsync(action).Forget();
        }

        private async UniTaskVoid AddUpdateListenerAsync(Action action)
        {
            await UniTask.Yield();
            if (!m_isDestroyed && !s_isQuitting && m_monoBehaviour != null)
            {
                m_monoBehaviour.AddUpdateListener(action);
            }
        }

        public void RemoveUpdateListener(Action action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveUpdateListener(action);
            }
        }

        public void AddFixedUpdateListener(Action action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            AddFixedUpdateListenerAsync(action).Forget();
        }

        private async UniTaskVoid AddFixedUpdateListenerAsync(Action action)
        {
            // 即将进入 FixedUpdate 之前
            await UniTask.Yield(PlayerLoopTiming.LastEarlyUpdate);
            if (!m_isDestroyed && !s_isQuitting && m_monoBehaviour != null)
            {
                m_monoBehaviour.AddFixedUpdateListener(action);
            }
        }

        public void RemoveFixedUpdateListener(Action action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveFixedUpdateListener(action);
            }
        }

        public void AddLateUpdateListener(Action action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            AddLateUpdateListenerAsync(action).Forget();
        }

        private async UniTaskVoid AddLateUpdateListenerAsync(Action action)
        {
            await UniTask.Yield();
            if (!m_isDestroyed && !s_isQuitting && m_monoBehaviour != null)
            {
                m_monoBehaviour.AddLateUpdateListener(action);
            }
        }

        public void RemoveLateUpdateListener(Action action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveLateUpdateListener(action);
            }
        }

        #endregion

        #region Unity 生命周期事件注入

        public void AddDestroyListener(Action action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            m_monoBehaviour.AddDestroyListener(action);
        }

        public void RemoveDestroyListener(Action action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveDestroyListener(action);
            }
        }

        public void AddOnDrawGizmosListener(Action action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            m_monoBehaviour.AddOnDrawGizmosListener(action);
        }

        public void RemoveOnDrawGizmosListener(Action action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveOnDrawGizmosListener(action);
            }
        }

        public void AddOnDrawGizmosSelectedListener(Action action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            m_monoBehaviour.AddOnDrawGizmosSelectedListener(action);
        }

        public void RemoveOnDrawGizmosSelectedListener(Action action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveOnDrawGizmosSelectedListener(action);
            }
        }

        public void AddOnApplicationPauseListener(Action<bool> action)
        {
            if (!_MakeDriver())
            {
                return;
            }

            m_monoBehaviour.AddOnApplicationPauseListener(action);
        }

        public void RemoveOnApplicationPauseListener(Action<bool> action)
        {
            if (m_monoBehaviour != null)
            {
                m_monoBehaviour.RemoveOnApplicationPauseListener(action);
            }
        }

        #endregion
    }
}