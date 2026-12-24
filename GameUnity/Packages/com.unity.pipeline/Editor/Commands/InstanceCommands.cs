using System;
using System.Collections.Generic;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Models;
using UnityEngine;

namespace Unity.Pipeline.Editor.Commands
{
    static class InstanceCommands
    {
        // Grouped under editor.playmode, alongside the scenario commands and the core
        // play/stop/pause controls. The command name is derived from the method name.
        const string Group = "editor.playmode";

        [CliGroupCommand(Group,
            "List running Editor instances reachable over Pipeline (this Editor + its MPPM virtual player clones). Connect to one with 'unity command --project-path <its projectPath>'.",
            MainThreadRequired = false,
            Tags = new[] { "editor/instances" },
            Effect = CommandEffect.ReadOnly)]
        internal static ExitCode ListInstances(CommandContext cmd)
        {
            var live = ReadLiveInstances(ProjectRoot());
            SortMainFirstThenByPort(live);
            foreach (var d in live)
            {
                cmd.Result.WriteRecord(new
                {
                    name = d.InstanceName,
                    role = d.Role,
                    port = d.Port,
                    endpoints = d.Endpoints,
                    pid = d.Pid,
                    vpId = d.VpId,
                    projectPath = d.ProjectPath
                });
            }
            return ExitCode.Success;
        }

        // Insertion sort: stable, so instances of equal rank keep their discovery order.
        private static void SortMainFirstThenByPort(List<EditorInstanceDescriptor> instances)
        {
            for (var i = 1; i < instances.Count; i++)
            {
                var item = instances[i];
                var j = i;
                while (j > 0 && CompareMainFirstThenByPort(instances[j - 1], item) > 0)
                {
                    instances[j] = instances[j - 1];
                    j--;
                }
                instances[j] = item;
            }
        }

        private static int CompareMainFirstThenByPort(EditorInstanceDescriptor a, EditorInstanceDescriptor b)
        {
            var rank = (a.Role == MppmInstanceInfo.RoleMain ? 0 : 1).CompareTo(b.Role == MppmInstanceInfo.RoleMain ? 0 : 1);
            return rank != 0 ? rank : a.Port.CompareTo(b.Port);
        }

        internal static List<EditorInstanceDescriptor> LiveInstances()
        {
            return ReadLiveInstances(ProjectRoot());
        }

        private static string ProjectRoot()
        {
            return System.IO.Path.GetDirectoryName(Application.dataPath);
        }

        private static List<EditorInstanceDescriptor> ReadLiveInstances(string mainProjectPath)
        {
            return EditorInstanceDescriptor.DiscoverAll(mainProjectPath)
                .FindAll(d => d != null && IsReachable(d) && IsWriterAlive(d));
        }

        // An Editor with HTTP turned off publishes port 0 but still advertises its pipeline endpoint.
        // The legacy port covers descriptors written before endpoints existed.
        internal static bool IsReachable(EditorInstanceDescriptor descriptor)
        {
            if (descriptor.Port > 0)
                return true;

            return descriptor.Endpoints != null && descriptor.Endpoints.Exists(e =>
                e != null && e.TryGetValue("type", out var type) && Array.IndexOf(s_SupportedEndpointTypes, type) >= 0);
        }

        static readonly string[] s_SupportedEndpointTypes = { "http", PipelineProtocolTransport.ConnectionType };

        internal static bool IsWriterAlive(EditorInstanceDescriptor descriptor)
        {
            if (descriptor.Pid <= 0)
                return false;

            try
            {
                var process = System.Diagnostics.Process.GetProcessById(descriptor.Pid);
                if (process.HasExited)
                    return false;

                if (descriptor.StartedAt == default)
                    return true;

                // A crashed clone leaves its descriptor behind and the OS can hand its PID to another
                // process, even another Editor. The writer started before it stamped StartedAt, so a
                // process that started after that is a later one reusing the PID.
                var stampedAt = descriptor.StartedAt.Kind == System.DateTimeKind.Local
                    ? descriptor.StartedAt.ToUniversalTime()
                    : System.DateTime.SpecifyKind(descriptor.StartedAt, System.DateTimeKind.Utc);
                return process.StartTime.ToUniversalTime() <= stampedAt.AddSeconds(1);
            }
            catch
            {
                return false;
            }
        }
    }
}
