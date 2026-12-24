#if UNITY_6000_7_OR_NEWER
using System.Collections.Generic;
using Unity.Pipeline.Commands;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace Unity.Pipeline.Runtime.Commands
{
    /// <summary>
    /// Captures a UI Toolkit <see cref="VisualElement"/> from a live runtime panel to a PNG and
    /// returns it base64-encoded (and writes it to disk). Runtime-only so it is available in a
    /// development Player as well as the editor's Play mode.
    ///
    /// A runtime panel is hosted by either a <see cref="UIDocument"/> or a <see cref="PanelRenderer"/>.
    /// The panel is identified by name (the <see cref="PanelSettings"/> asset name or the host
    /// GameObject name) rather than an asset path, because a Player has no AssetDatabase.
    /// </summary>
    static class CaptureRuntimeElementCommand
    {
        const string Group = "capture";

        [CliGroupCommand(Group,
            "Capture a UI Toolkit VisualElement (by selector) from a live runtime panel (UIDocument or PanelRenderer) to a PNG; returns path + base64.",
            MainThreadRequired = true,
            Tags = new[] { "capture", "ui", "runtime" },
            Effect = CommandEffect.Destructive)]
        internal static ExitCode RuntimeElement(CommandContext cmd,
            [CliArg("panel", "Name of the target panel: matches the PanelSettings asset name or the host GameObject name (UIDocument or PanelRenderer). Optional when exactly one panel exists.")] string panel = "",
            [CliArg("selector", "Element selector: '#name', '.class', a type name (e.g. Button), descendant (space) / child ('>') chains, optional pseudo-states (:checked,:hover,:focus,:active,:enabled,:disabled,:not(...)).", Required = true)] string selector = "",
            [CliArg("output-path", "Output PNG path (absolute, or relative to Application.persistentDataPath). Defaults to a timestamped file under Application.persistentDataPath.")] string output = "")
        {
            if (string.IsNullOrWhiteSpace(selector))
            {
                cmd.Log.Error("A 'selector' is required.");
                return ExitCode.InvalidUsage;
            }

            var hosts = RuntimePanels.GatherHosts();
            if (hosts.Count == 0)
            {
                cmd.Log.Error("No live runtime UI panels found (UIDocument or PanelRenderer). Show the UI first.");
                return ExitCode.NotFound;
            }

            List<RuntimePanels.Host> matched;
            string resolvedName;
            if (string.IsNullOrWhiteSpace(panel))
            {
                if (hosts.Count > 1)
                {
                    var names = string.Join(", ", DistinctDisplayNames(hosts));
                    cmd.Log.Error($"Multiple runtime panels exist; specify --panel as one of: {names}.");
                    return ExitCode.InvalidUsage;
                }

                matched = hosts;
                resolvedName = hosts[0].DisplayName;
            }
            else
            {
                matched = hosts.FindAll(h => h.PanelSettingsName == panel || h.GameObjectName == panel);
                if (matched.Count == 0)
                {
                    var names = string.Join(", ", DistinctDisplayNames(hosts));
                    cmd.Log.Error($"No live runtime panel named '{panel}'. Available: {names}.");
                    return ExitCode.NotFound;
                }

                resolvedName = panel;
            }

            // Lower sorting order is drawn first (further back); query in that order so the topmost
            // match is found last only if earlier panels miss. Roots that can't be resolved are skipped.
            var ordered = new List<RuntimePanels.Host>(matched);
            for (int i = 1; i < ordered.Count; i++)
            {
                var host = ordered[i];
                int j = i - 1;
                while (j >= 0 && ordered[j].SortingOrder.CompareTo(host.SortingOrder) > 0)
                {
                    ordered[j + 1] = ordered[j];
                    j--;
                }
                ordered[j + 1] = host;
            }

            var roots = new List<VisualElement>(ordered.Count);
            foreach (var host in ordered)
            {
                var root = host.GetRoot();
                if (root != null)
                    roots.Add(root);
            }

            if (roots.Count == 0)
            {
                cmd.Log.Error($"Panel '{resolvedName}' has no initialized root VisualElement yet. Show the UI first.");
                return ExitCode.Failed;
            }

            var element = VisualElementCaptureSupport.ResolveElement(roots, selector, out _);
            if (element == null)
            {
                cmd.Log.Error($"No element matched selector '{selector}' in panel '{resolvedName}'.");
                return ExitCode.NotFound;
            }

            var dir = Application.persistentDataPath;
            var captured = VisualElementCaptureSupport.CaptureAndRespond(
                element, selector, $"panel:{resolvedName}", output,
                relativeBaseDir: dir, defaultDir: dir, prefix: "element");
            if (!captured.Success)
            {
                cmd.Log.Error(captured.Message);
                return ExitCode.Failed;
            }

            cmd.Log.Info(captured.Message);
            cmd.Result.Write(new
            {
                selector = captured.Selector,
                source = captured.Source,
                path = captured.Path,
                width = captured.Width,
                height = captured.Height,
                encoding = captured.Encoding,
                base64 = captured.Base64,
                bytes = captured.Bytes
            });
            return ExitCode.Success;
        }

        static List<string> DistinctDisplayNames(List<RuntimePanels.Host> hosts)
        {
            var seen = new HashSet<string>();
            var names = new List<string>();
            foreach (var h in hosts)
            {
                if (seen.Add(h.DisplayName))
                    names.Add(h.DisplayName);
            }
            return names;
        }
    }
}
#endif
