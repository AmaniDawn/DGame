#if ENABLE_INPUT_SYSTEM

using System.Collections.Generic;
using UnityEngine.InputSystem;
#else
using UnityEngine;
#endif

namespace GameLogic
{
    internal sealed class InputModule : DGame.Module, IInputModule
    {
#if ENABLE_INPUT_SYSTEM
        public bool WasEscapePressedThisFrame() => Keyboard.current?.escapeKey.wasPressedThisFrame == true;

        public bool WasF1PressedThisFrame() => Keyboard.current?.f1Key.wasPressedThisFrame == true;

        public bool WasAnyPressedThisFrame()
        {
            if (Keyboard.current?.anyKey.wasPressedThisFrame == true) return true;
            var mouse = Mouse.current;
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame ||
                                  mouse.middleButton.wasPressedThisFrame)) return true;

            var screen = Touchscreen.current;
            if (screen == null) return false;
            foreach (var touch in screen.touches)
            {
                if (touch.press.wasPressedThisFrame) return true;
            }
            return false;
        }

        /// <summary>
        /// 输入组件列表
        /// </summary>
        private List<IInputComponent> m_inputComponents; // 输入组件列表

        /// <summary>
        /// 实体ID映射输入上下文解析器
        /// </summary>
        private Dictionary<int, List<IInputContextLayer>> m_inputContextLayerDict; // 实体ID映射的输入上下文层

        /// <summary>
        /// 输入轴值字典
        /// </summary>
        private readonly Dictionary<InputAxisType, float> m_inputAxisDict = new Dictionary<InputAxisType, float>(); // 当前输入轴值缓存

        public override void OnCreate()
        {
            // UI 每帧查询物理按键，首次使用玩法输入时才创建动作表并载入改键。
            m_inputComponents = new List<IInputComponent>(8);
            m_inputContextLayerDict = new Dictionary<int, List<IInputContextLayer>>(8);
        }

        public override void OnDestroy()
        {
            InputDefine.Dispose();
            Clear();
        }

        private void Clear()
        {
            m_inputAxisDict.Clear();

            foreach (var layers in m_inputContextLayerDict.Values)
            {
                foreach (var layer in layers)
                {
                    DGame.MemoryPool.Release(layer);
                }
                layers.Clear();
            }

            foreach (var component in m_inputComponents)
            {
                DGame.MemoryPool.Release(component);
            }
            m_inputComponents.Clear();
            m_inputContextLayerDict.Clear();
        }

        public T AddInputComponent<T>() where T : class, IInputComponent, new()
        {
            InputDefine.Initialize();
            var component = DGame.MemoryPool.Spawn<T>();
            m_inputComponents.Add(component);
            return component;
        }

        public void RemoveInputComponent<T>() where T : class, IInputComponent, new()
        {
            for (int i = 0; i < m_inputComponents.Count; i++)
            {
                var component = m_inputComponents[i];
                if (component is T)
                {
                    m_inputComponents.RemoveAt(i);
                    DGame.MemoryPool.Release(component);
                    break;
                }
            }
        }

        public T AddInputContextLayer<T>(int entityID) where T : class, IInputContextLayer, new()
        {
            InputDefine.Initialize();
            var contextLayer = DGame.MemoryPool.Spawn<T>();
            if (m_inputContextLayerDict.TryGetValue(entityID, out var contextLayers))
            {
                InsertContextLayer(contextLayers, contextLayer);
            }
            else
            {
                m_inputContextLayerDict[entityID] = new List<IInputContextLayer>() { contextLayer };
            }
            return contextLayer;
        }

        private void InsertContextLayer(List<IInputContextLayer> layers, IInputContextLayer contextLayer)
        {
            for (var i = 0; i < layers.Count; i++)
            {
                var layer = layers[i];
                if (layer.Priority < contextLayer.Priority)
                {
                    layers.Insert(i, contextLayer);
                    return;
                }
            }
            layers.Add(contextLayer);
        }

        public void RemoveInputContextLayer<T>(int entityID) where T : class, IInputContextLayer, new()
        {
            if (m_inputContextLayerDict.TryGetValue(entityID, out var contextLayers))
            {
                for (int i = 0; i < contextLayers.Count; i++)
                {
                    var contextLayer = contextLayers[i];

                    if (contextLayer is T)
                    {
                        DGame.MemoryPool.Release(contextLayer);
                        contextLayers.RemoveAt(i);
                        break;
                    }
                }

                if (contextLayers.Count == 0)
                {
                    m_inputContextLayerDict.Remove(entityID);
                }
            }
        }

        public void ReceiveInputAction(InputEventType actionType, InputState inputState, double time)
        {
            foreach (var component in m_inputComponents)
            {
                component.ReceiveInputEvent(actionType, inputState, time);
            }
        }

        public void ReceiveInputAxis(InputAxisType axisType, float value)
        {
            m_inputAxisDict[axisType] = value;

            foreach (var component in m_inputComponents)
            {
                component.ReceiveInputAxis(axisType, value);
            }
        }

        public float GetInputAxis(InputAxisType axisType)
        {
            InputDefine.Initialize();
            return m_inputAxisDict.GetValueOrDefault(axisType, 0f);
        }

        public List<IInputContextLayer> GetInputContextLayers(int entityID)
            => m_inputContextLayerDict.GetValueOrDefault(entityID, null);

        public void Enable() => InputDefine.Enable();

        public void Disable()
        {
            InputDefine.Initialize();
            InputDefine.Disable();
        }

        public bool IsRebinding => InputDefine.IsRebinding;

        public List<InputBindingInfo> GetActionBindings(string actionName, bool includeComposite = false)
            => InputDefine.GetActionBindings(actionName, includeComposite);

        public string GetBindingDisplayString(string actionName, int bindingIndex)
            => InputDefine.GetBindingDisplayString(actionName, bindingIndex);

        public bool StartInteractiveRebind(string actionName, int bindingIndex, System.Action onComplete = null,
            System.Action onCancel = null, bool excludeMouse = true)
            => InputDefine.StartInteractiveRebind(actionName, bindingIndex, onComplete, onCancel, excludeMouse);

        public void CancelInteractiveRebind() => InputDefine.CancelInteractiveRebind();

        public void ResetBindingOverride(string actionName, int bindingIndex)
            => InputDefine.ResetBindingOverride(actionName, bindingIndex);

        public void ResetAllBindingOverrides() => InputDefine.ResetAllBindingOverrides();
#else
        public override void OnCreate() { }
        public override void OnDestroy() { }

        public bool WasEscapePressedThisFrame() => Input.GetKeyDown(KeyCode.Escape);

        public bool WasF1PressedThisFrame() => Input.GetKeyDown(KeyCode.F1);

        public bool WasAnyPressedThisFrame()
        {
            if (Input.anyKeyDown || Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) ||
                Input.GetMouseButtonDown(2)) return true;
            for (int i = 0; i < Input.touchCount; i++)
            {
                if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            }
            return false;
        }
#endif
    }
}
