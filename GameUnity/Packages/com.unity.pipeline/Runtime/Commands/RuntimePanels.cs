using System.Collections.Generic;
using UnityEngine.UIElements;

namespace Unity.Pipeline.Runtime.Commands
{
    /// <summary>The live runtime UI Toolkit panels: hosted by a <see cref="UIDocument"/> or a <see cref="PanelRenderer"/>.</summary>
    static class RuntimePanels
    {
        /// <summary>A live runtime UI host and how to reach its root.</summary>
        internal class Host
        {
            public string PanelSettingsName;
            public string GameObjectName;
            public float SortingOrder;
            public PanelSettings PanelSettings;
            public System.Func<VisualElement> GetRoot;

            public string DisplayName => PanelSettingsName ?? GameObjectName;
        }

        internal static List<Host> GatherHosts()
        {
            var hosts = new List<Host>();

            foreach (var doc in PipelineUtils.FindObjectsByType<UIDocument>())
            {
                var d = doc;
                hosts.Add(new Host
                {
                    PanelSettingsName = d.panelSettings != null ? d.panelSettings.name : null,
                    PanelSettings = d.panelSettings,
                    GameObjectName = d.gameObject.name,
                    SortingOrder = d.sortingOrder,
                    GetRoot = () => d.rootVisualElement
                });
            }

#if UNITY_6000_7_OR_NEWER
            foreach (var renderer in PipelineUtils.FindObjectsByType<PanelRenderer>())
            {
                var r = renderer;
                hosts.Add(new Host
                {
                    PanelSettingsName = r.panelSettings != null ? r.panelSettings.name : null,
                    PanelSettings = r.panelSettings,
                    GameObjectName = r.gameObject.name,
                    SortingOrder = r.sortingOrder,
                    GetRoot = () => GetPanelRendererRoot(r)
                });
            }
#endif

            return hosts;
        }

        /// <summary>The first host whose panel has a focused element, or null.</summary>
        internal static Host FindFocused()
        {
            foreach (var host in GatherHosts())
            {
                if (host.GetRoot()?.panel?.focusController?.focusedElement != null)
                    return host;
            }
            return null;
        }

#if UNITY_6000_7_OR_NEWER
        // PanelRenderer.rootVisualElement is internal; the public route to its root is a UI-reload
        // callback, which fires synchronously when the panel is already initialized. Register, capture
        // the root, and immediately unregister.
        static VisualElement GetPanelRendererRoot(PanelRenderer renderer)
        {
            VisualElement captured = null;
            PanelRenderer.VersionedUIReloadCallback callback = (pr, root, version) => captured = root;
            renderer.RegisterUIReloadCallback(callback);
            renderer.UnregisterUIReloadCallback(callback);
            return captured;
        }
#endif
    }
}
