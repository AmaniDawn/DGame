using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Models;
using UnityEditor;
using UnityEngine;

namespace Unity.Pipeline.Editor.Commands
{
    /// <summary>
    /// Returns the launch arguments the Editor itself passes to the external Unity Bug Reporter,
    /// mirroring the Editor's native BugReporterArgsBuilder (minus <c>--origin</c>).
    /// </summary>
    static class EditorBugReportArgsCommand
    {
        const string Group = "editor";

        [CliGroupCommand(Group, "Get the launch arguments the Unity Editor passes to the Unity Bug Reporter (project, editor mode, analytics id, log, company and product); editorAnalyticsId is a string", Tags = new[] { "editor" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode GetBugReportArgs(CommandContext cmd)
        {
            cmd.Result.Write(GetBugReportArgsResponse());
            return ExitCode.Success;
        }

        internal static BugReportArgsResponse GetBugReportArgsResponse()
        {
            // Only used to test for specific log flags; never copied into the result.
            string[] commandLine;
            try
            {
                commandLine = Environment.GetCommandLineArgs();
            }
            catch (Exception)
            {
                commandLine = Array.Empty<string>();
            }

            var project = Path.GetDirectoryName(Application.dataPath);
            DecideLogOption(commandLine, Environment.GetEnvironmentVariable("UNITY_LOG_FILE"),
                Application.consoleLogPath, project, out var logOption, out var logPath);

            var response = new BugReportArgsResponse
            {
                UnityProject = NullIfBlank(NormalizeSlashes(project)),
                EditorMode = GetEditorMode(),
                EditorAnalyticsId = GetEditorAnalyticsId(),
                EditorLogOption = logOption,
                EditorLogPath = logPath,
                CompanyName = NullIfBlank(PlayerSettings.companyName),
                ProductName = NullIfBlank(PlayerSettings.productName),
            };
            response.Args = BuildArgs(response);
            return response;
        }

        static string GetEditorMode()
        {
            try
            {
                var target = EditorUserBuildSettings.activeBuildTarget;
                // Without the target's build support, GetPlaybackEngineDirectory logs an error.
                if (!BuildPipeline.IsBuildTargetSupported(BuildPipeline.GetBuildTargetGroup(target), target))
                    return null;
                var dir = BuildPipeline.GetPlaybackEngineDirectory(target, BuildOptions.None);
                if (string.IsNullOrEmpty(dir))
                    return null;
                return NullIfBlank(Path.GetFileName(dir.TrimEnd('/', '\\')));
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Native gating: analytics enabled and EditorPrefs "EnableEditorAnalyticsV2" (native default false).
        static string GetEditorAnalyticsId()
        {
            try
            {
                if (!EditorAnalytics.enabled || !EditorPrefs.GetBool("EnableEditorAnalyticsV2", false))
                    return null;
                return FormatAnalyticsId(EditorAnalyticsSessionInfo.id);
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static string FormatAnalyticsId(long id)
        {
            return id == 0 ? null : id.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Mirrors native GetEditorLogOptionAndPath. <paramref name="args"/> is only tested for
        /// <c>-nolog</c> and <c>-logFile</c>; no other argument is read or returned.
        /// </summary>
        internal static void DecideLogOption(string[] args, string logFileEnv, string consoleLogPath, string projectPath,
            out string option, out string path)
        {
            path = null;
            bool hasLogFile = false, logToStdout = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    var arg = args[i];
                    if (string.Equals(arg, "-nolog", StringComparison.OrdinalIgnoreCase))
                    {
                        option = "none";
                        return;
                    }
                    if (string.Equals(arg, "-logFile", StringComparison.OrdinalIgnoreCase))
                    {
                        hasLogFile = true;
                        if (i + 1 < args.Length && args[i + 1] == "-")
                            logToStdout = true;
                    }
                }
            }

            hasLogFile |= !string.IsNullOrEmpty(logFileEnv);
            path = NullIfBlank(NormalizeSlashes(consoleLogPath));

            if (logToStdout || (path == null && !hasLogFile))
            {
                option = "console";
                path = null;
            }
            else if (hasLogFile)
                option = "specified";
            else if (IsProjectLog(path, projectPath))
                option = "project";
            else
                option = "global";
        }

        static bool IsProjectLog(string logPath, string projectPath)
        {
            if (string.IsNullOrEmpty(logPath) || string.IsNullOrEmpty(projectPath))
                return false;
            var expected = NormalizeSlashes(projectPath).TrimEnd('/') + "/Logs/Editor.log";
            return string.Equals(logPath, expected, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>The flattened list in the native builder's order, skipping null values.</summary>
        internal static string[] BuildArgs(BugReportArgsResponse r)
        {
            var args = new List<string>();
            Add(args, "--unity_project", r.UnityProject);
            Add(args, "--editor_mode", r.EditorMode);
            Add(args, "--editor_analytics_id", r.EditorAnalyticsId);
            Add(args, "--editor_log_option", r.EditorLogOption);
            Add(args, "--editor_log_path", r.EditorLogPath);
            Add(args, "--company_name", r.CompanyName);
            Add(args, "--product_name", r.ProductName);
            return args.ToArray();
        }

        static void Add(List<string> args, string key, string value)
        {
            if (value == null)
                return;
            args.Add(key);
            args.Add(value);
        }

        static string NormalizeSlashes(string path) => path?.Replace('\\', '/');

        static string NullIfBlank(string value) => string.IsNullOrWhiteSpace(value) ? null : value;
    }
}
