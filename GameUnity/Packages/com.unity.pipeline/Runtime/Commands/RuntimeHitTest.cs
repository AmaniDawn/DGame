using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
#if PIPELINE_HAS_UGUI
using UnityEngine.EventSystems;
#endif

namespace Unity.Pipeline.Runtime.Commands
{
    /// <summary>What a pointer event at a screen point reaches, front-most first, the way Unity dispatches it.</summary>
    static class RuntimeHitTest
    {
        /// <summary>The objects a pointer event at the point reaches, in dispatch order.</summary>
        /// <param name="screenPoint">Screen pixels, origin bottom-left.</param>
        /// <param name="unreachable">When given, gets the objects at the point that nothing dispatches to.</param>
        internal static List<PointerHit> Pick(Vector2 screenPoint, List<PointerHit> unreachable = null)
        {
            var hosts = RuntimePanels.GatherHosts();
            var hits = PickByPosition(screenPoint, hosts, unreachable);
            var captor = CapturingElement(hosts);
            if (captor != null)
            {
                hits.RemoveAll(h => h.Element == captor);
                hits.Insert(0, Describe(captor, hosts));
            }
            return hits;
        }

        // An element that captured the mouse pointer, as a Button does on pointer-down, gets its events wherever they land.
        private static VisualElement CapturingElement(List<RuntimePanels.Host> hosts)
        {
            foreach (var host in hosts)
            {
                var panel = host.GetRoot()?.panel;
                if (panel?.GetCapturingElement(PointerId.mousePointerId) is VisualElement captor)
                    return captor;
            }
            return null;
        }

        private static List<PointerHit> PickByPosition(Vector2 screenPoint, List<RuntimePanels.Host> hosts, List<PointerHit> unreachable)
        {
            var hits = new List<PointerHit>();
            var panelsDispatchThemselves = UiToolkitDispatchesItself();
#if PIPELINE_HAS_UGUI
            var eventSystem = EventSystem.current;
            if (eventSystem != null)
            {
                if (panelsDispatchThemselves)
                    PickPanels(screenPoint, hosts, hits);
                var reached = HasEnabledInputModule(eventSystem) ? hits : unreachable;
                if (reached != null)
                    PickThroughEventSystem(eventSystem, screenPoint, hosts, reached, includePanels: !panelsDispatchThemselves);
                return hits;
            }
#endif
            PickPanels(screenPoint, hosts, hits);
#if PIPELINE_HAS_UGUI
            if (unreachable != null)
                PickWithoutEventSystem(screenPoint, hosts, unreachable);
#endif
            return hits;
        }

        // An EventSystem registered with UI Toolkit takes over its panels' events, whatever its input modules.
        private static readonly System.Reflection.PropertyInfo s_UseDefaultEventSystem = typeof(VisualElement).Assembly
            .GetType("UnityEngine.UIElements.UIElementsRuntimeUtility")
            ?.GetProperty("useDefaultEventSystem", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        /// <summary>Whether UI Toolkit's dispatcher setting was found; without it, panels count as dispatching themselves.</summary>
        internal static bool ReadsUiToolkitDispatcher => s_UseDefaultEventSystem != null;

        private static bool UiToolkitDispatchesItself() =>
            s_UseDefaultEventSystem == null || (bool)s_UseDefaultEventSystem.GetValue(null);

        private static void PickPanels(Vector2 screenPoint, List<RuntimePanels.Host> hosts, List<PointerHit> hits)
        {
            var onScreen = new List<RuntimePanels.Host>();
            foreach (var host in hosts)
                if (IsOnMainScreen(host.PanelSettings))
                    onScreen.Add(host);
            onScreen.Sort((a, b) => b.PanelSettings.sortingOrder.CompareTo(a.PanelSettings.sortingOrder));

            var picked = new HashSet<IPanel>();
            foreach (var host in onScreen)
            {
                var panel = host.GetRoot()?.panel;
                if (panel == null || !picked.Add(panel))
                    continue;
                var element = PickIn(panel, screenPoint);
                if (element != null)
                    hits.Add(Describe(element, hosts));
            }
        }

        // A panel on another display isn't under a main-screen point, and a world-space panel gets pointer
        // events only through an EventSystem's raycaster. A target-texture panel takes screen points as its own.
        private static bool IsOnMainScreen(PanelSettings settings)
        {
            if (settings == null || settings.targetDisplay != 0)
                return false;
#if UNITY_6000_3_OR_NEWER
            if (settings.renderMode == PanelRenderMode.WorldSpace)
                return false;
#endif
            return true;
        }

        private static VisualElement PickIn(IPanel panel, Vector2 screenPoint)
        {
            var element = panel.Pick(ScreenSpace.ToPanel(panel, screenPoint));
            return element == panel.visualTree ? null : element;
        }

        private static PointerHit Describe(VisualElement element, List<RuntimePanels.Host> hosts)
        {
            string source = null;
            foreach (var host in hosts)
            {
                var root = host.GetRoot();
                if (root != null && (root == element || root.Contains(element)))
                {
                    source = host.DisplayName;
                    break;
                }
            }
            return new PointerHit { Kind = "uitoolkit", Name = element.name, Type = element.GetType().Name, Source = source, Element = element };
        }

#if PIPELINE_HAS_UGUI
        // PointerInputModule reads UnityEngine.Input through BaseInput, which never sees queued Input System events.
        private static bool HasEnabledInputModule(EventSystem eventSystem)
        {
            foreach (var module in eventSystem.GetComponents<BaseInputModule>())
                if (module.isActiveAndEnabled && !(module is PointerInputModule))
                    return true;
            return false;
        }

        // A panel raycaster needs the input module mid-update, so each screen-space panel is picked here and
        // placed among the other hits by the module order the EventSystem sorts by.
        private static void PickThroughEventSystem(EventSystem eventSystem, Vector2 screenPoint, List<RuntimePanels.Host> hosts, List<PointerHit> hits, bool includePanels)
        {
            var results = new List<RaycastResult>();
            eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = screenPoint }, results);
            var ordered = new List<(BaseRaycaster Module, PointerHit Hit)>();
            foreach (var result in results)
            {
                var hit = result.module is PanelRaycaster ? null : Describe(result, hosts);
                if (hit != null)
                    ordered.Add((result.module, hit));
            }
            foreach (var raycaster in includePanels ? PipelineUtils.FindObjectsByType<PanelRaycaster>() : Array.Empty<PanelRaycaster>())
            {
                var panel = raycaster.panel;
                if (!raycaster.isActiveAndEnabled || panel == null || !IsOnMainScreen(SettingsOf(panel, hosts)))
                    continue;
                var element = PickIn(panel, screenPoint);
                if (element == null)
                    continue;
                InsertByModule(ordered, raycaster, Describe(element, hosts));
            }
            foreach (var entry in ordered)
                hits.Add(entry.Hit);
        }

        // After the hits of modules in front of or level with this one, so each module keeps its own order.
        private static void InsertByModule(List<(BaseRaycaster Module, PointerHit Hit)> ordered, BaseRaycaster module, PointerHit hit)
        {
            var at = 0;
            while (at < ordered.Count && CompareModules(ordered[at].Module, module) <= 0)
                at++;
            ordered.Insert(at, (module, hit));
        }

        // The module part of EventSystem.RaycastComparer: negative when a is in front of b.
        private static int CompareModules(BaseRaycaster a, BaseRaycaster b)
        {
            if (a == b)
                return 0;
            var aCamera = a.eventCamera;
            var bCamera = b.eventCamera;
            if (aCamera != null && bCamera != null && aCamera.depth != bCamera.depth)
                return bCamera.depth.CompareTo(aCamera.depth);
            if (a.sortOrderPriority != b.sortOrderPriority)
                return b.sortOrderPriority.CompareTo(a.sortOrderPriority);
            return b.renderOrderPriority.CompareTo(a.renderOrderPriority);
        }

        private static PanelSettings SettingsOf(IPanel panel, List<RuntimePanels.Host> hosts)
        {
            foreach (var host in hosts)
                if (host.GetRoot()?.panel == panel)
                    return host.PanelSettings;
            return null;
        }

        private static PointerHit Describe(RaycastResult result, List<RuntimePanels.Host> hosts)
        {
#if UNITY_6000_2_OR_NEWER
            // A world-space panel's raycaster names its element.
            if (result.element is VisualElement element)
                return Describe(element, hosts);
#endif
            if (result.gameObject == null)
                return null;
            var kind = result.module is PhysicsRaycaster ? "physics" : "ugui";
            return new PointerHit { Kind = kind, Name = result.gameObject.name, Source = result.module.GetType().Name };
        }

        // What an EventSystem would reach here, for a warning: raycasters work without one, but nothing dispatches to them.
        private static void PickWithoutEventSystem(Vector2 screenPoint, List<RuntimePanels.Host> hosts, List<PointerHit> unreachable)
        {
            var results = new List<RaycastResult>();
            var ordered = new List<(BaseRaycaster Module, PointerHit Hit)>();
            var eventData = new PointerEventData(null) { position = screenPoint };
            foreach (var raycaster in PipelineUtils.FindObjectsByType<BaseRaycaster>())
            {
                if (raycaster is PanelRaycaster || !raycaster.isActiveAndEnabled)
                    continue;
                results.Clear();
                raycaster.Raycast(eventData, results);
                foreach (var result in results)
                {
                    var hit = Describe(result, hosts);
                    if (hit != null && hit.Kind != "uitoolkit")
                        InsertByModule(ordered, raycaster, hit);
                }
            }
            foreach (var entry in ordered)
                unreachable.Add(entry.Hit);
        }
#endif
    }

    /// <summary>One object a pointer event reaches.</summary>
    [Serializable]
    class PointerHit
    {
        /// <summary><c>uitoolkit</c>, <c>ugui</c> or <c>physics</c>.</summary>
        public string Kind { get; set; }
        /// <summary>The element's or GameObject's name.</summary>
        public string Name { get; set; }
        /// <summary>The element's type, for a UI Toolkit hit.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string Type { get; set; }
        /// <summary>The panel of a UI Toolkit hit, or the raycaster of a uGUI or physics hit; omitted for a panel no UIDocument hosts.</summary>
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string Source { get; set; }

        // Names can repeat or be empty, so a hit is matched to its element by reference; not serialized.
        internal VisualElement Element;
    }
}
