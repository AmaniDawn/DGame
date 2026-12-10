using System;
using System.Collections.Generic;
using GameBattle.FixedPoint;

namespace GameBattle
{
    /// <summary>
    /// 纯逻辑 Scene 驱动器，管理所有活跃 <see cref="Scene"/> 的 Update、LateUpdate 和 FixedUpdate。
    /// 不依赖 MonoBehaviour，由外部实例化并按需手动调用对应驱动方法与 <see cref="Dispose"/>。
    /// </summary>
    public sealed class EntityRuntime : IDisposable
    {
        /// <summary>
        /// 当前登记的所有活跃 Scene 列表（遍历期间被销毁的位置可能暂时为 null）。
        /// </summary>
        internal static readonly List<Scene> Scenes = new List<Scene>();

        private static bool m_running;
        private static bool m_hasRemoved;

        /// <summary>
        /// 当前登记的全部 Scene（遍历期间刚销毁的槽位可能为 null）。
        /// </summary>
        public static IReadOnlyList<Scene> ActiveScenes => Scenes;

        /// <summary>
        /// 将新建的 Scene 登记到驱动列表中。
        /// </summary>
        /// <param name="scene">要登记的 Scene</param>
        internal static void Add(Scene scene)
        {
            Scenes.Add(scene);
        }

        /// <summary>
        /// 将已销毁的 Scene 从驱动列表中移除；若正在遍历则延迟清理。
        /// </summary>
        /// <param name="scene">要移除的 Scene</param>
        internal static void Remove(Scene scene)
        {
            if (!m_running)
            {
                Scenes.Remove(scene);
                return;
            }

            var index = Scenes.IndexOf(scene);

            if (index >= 0)
            {
                Scenes[index] = null;
                m_hasRemoved = true;
            }
        }

        /// <summary>
        /// 驱动全部 Scene 执行 Update。
        /// </summary>
        public void Update()
        {
            Run(static scene => scene.Update());
        }

        /// <summary>
        /// 驱动全部 Scene 执行 LateUpdate。
        /// </summary>
        public void LateUpdate()
        {
            Run(static scene => scene.LateUpdate());
        }

        /// <summary>
        /// 以固定步长驱动全部 Scene 执行 FixedUpdate，步长由调用方决定。
        /// </summary>
        /// <param name="step">本次推进的固定逻辑步长（秒）。</param>
        public void FixedUpdate(FixedPoint64 step)
        {
            Run(step, static (scene, fixedStep) => scene.FixedUpdate(fixedStep));
        }

        private static void Run(Action<Scene> update)
        {
            Run(update, static (scene, action) => action(scene));
        }

        private static void Run<TArg>(TArg arg, Action<Scene, TArg> update)
        {
            // 系统里可以创建、销毁 Scene：新建的排在后面，下一次才开始执行；销毁的位置被置空，这里跳过。
            var count = Scenes.Count;
            m_running = true;

            try
            {
                for (var index = 0; index < count; index++)
                {
                    var scene = Scenes[index];

                    if (scene != null)
                    {
                        update(scene, arg);
                    }
                }
            }
            finally
            {
                m_running = false;

                if (m_hasRemoved)
                {
                    m_hasRemoved = false;
                    Scenes.RemoveAll(static scene => scene == null);
                }
            }
        }

        /// <summary>
        /// 销毁全部活跃 Scene 并清空登记列表。
        /// </summary>
        public void Dispose()
        {
            foreach (var scene in Scenes.ToArray())
            {
                scene?.Dispose();
            }

            Scenes.Clear();
        }
    }
}
