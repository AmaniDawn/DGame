using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;
#if UNITY_6000_5_OR_NEWER
using Unity.Scripting.LifecycleManagement;
#endif

[assembly: InternalsVisibleTo("Unity.Pipeline.Tests.Editor")]
[assembly: InternalsVisibleTo("Unity.Pipeline.Samples.Tests.Editor")]

namespace Unity.Pipeline.Editor
{
    /// <summary>
    /// One command in the command log: what was asked, by whom, and how it ended. Null values are
    /// left out of the line.
    /// </summary>
    internal sealed class CommandLogEntry
    {
        public string Time { get; set; }
        public string Command { get; set; }
        public IReadOnlyList<string> Args { get; set; }
        public JToken Parameters { get; set; }
        public long? CommandId { get; set; }
        public string ClientSource { get; set; }
        public string ClientName { get; set; }
        public string Caller { get; set; }
        public string Skill { get; set; }
        public string ExitCode { get; set; }
        public bool? Success { get; set; }
        public string FailureKind { get; set; }
        public long? DurationMs { get; set; }
        public bool? Refused { get; set; }
        public string Output { get; set; }
        public bool? OutputTruncated { get; set; }
        public string Error { get; set; }
        public bool? ErrorTruncated { get; set; }
    }

    /// <summary>
    /// Appends one JSON line per command to &lt;project&gt;/Logs/pipeline.log.
    /// <see cref="RotateForNewSession"/> moves any existing log to pipeline_old.log on the first server
    /// start of a Unity session: SessionState survives domain reloads but resets on editor restart, so
    /// the log accumulates across a session's server start/stop cycles and starts fresh each session.
    ///
    /// Rotation and the logs directory are resolved on the main thread; <see cref="Append(CommandLogEntry)"/>
    /// runs on whichever thread a command ended on and only does thread-safe file I/O.
    /// </summary>
#if UNITY_6000_5_OR_NEWER
    [NoAutoStaticsCleanup]
#endif
    internal static class PipelineTransactionLog
    {
        private const string SessionRotatedKey = "Unity.Pipeline.TransactionLog.SessionRotated";
        private const string LogFileName = "pipeline.log";
        private const string OldLogFileName = "pipeline_old.log";

        internal const string TruncatedMarker = "…[truncated]";
        internal const int MaxArgumentChars = 4 * 1024;
        internal const int MaxParametersChars = 16 * 1024;

        private static readonly JsonSerializerSettings s_LineSettings = new JsonSerializerSettings
        {
            ContractResolver = new CamelCasePropertyNamesContractResolver(),
            NullValueHandling = NullValueHandling.Ignore,
            Formatting = Formatting.None,
        };

        private static readonly UTF8Encoding s_Utf8NoBom = new UTF8Encoding(false);

        /// <summary>Serializes appends; commands end concurrently on several threads.</summary>
        private static readonly object s_AppendGate = new object();

        /// <summary>Directories whose log was checked for the older JSON-array format, in this domain.</summary>
        private static readonly HashSet<string> s_CheckedDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string s_LogsDirectory;

        /// <summary>The log file of this project.</summary>
        internal static string LogPath => Path.Combine(LogsDirectory, LogFileName);

        /// <summary>
        /// Where the log is written. Resolved from <see cref="Application.dataPath"/> on the main thread
        /// (<see cref="RotateForNewSession"/>, or the first read there), then read from any thread.
        /// Tests point it at a temporary directory.
        /// </summary>
        internal static string LogsDirectory
        {
            get => s_LogsDirectory ??= Path.Combine(Path.GetDirectoryName(Application.dataPath), "Logs");
            set => s_LogsDirectory = value;
        }

        /// <summary>
        /// On the first call of a Unity session, back up any existing pipeline.log to pipeline_old.log
        /// so the session starts with a fresh log. Gated by SessionState (resets on editor restart),
        /// so domain-reload server restarts within a session do not rotate. Main thread only.
        /// </summary>
        public static void RotateForNewSession()
        {
            try
            {
                var logsDir = LogsDirectory;
                if (SessionState.GetBool(SessionRotatedKey, false))
                    return;

                Rotate(logsDir);
                SessionState.SetBool(SessionRotatedKey, true);
            }
            catch (Exception ex)
            {
                PipelineLog.Warning($"Pipeline command log rotation failed: {ex.Message}");
            }
        }

        /// <summary>Appends <paramref name="entry"/> to the project's log. Never throws.</summary>
        public static void Append(CommandLogEntry entry)
        {
            try
            {
                Append(LogsDirectory, entry);
            }
            catch (Exception ex)
            {
                // Logging must never break a command.
                PipelineLog.Warning($"Pipeline command log write failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Back up an existing pipeline.log in <paramref name="logsDir"/> to pipeline_old.log,
        /// replacing any prior backup.
        /// </summary>
        internal static void Rotate(string logsDir)
        {
            Directory.CreateDirectory(logsDir);
            RotatingFileBackup.RotateToBackup(Path.Combine(logsDir, LogFileName), Path.Combine(logsDir, OldLogFileName));
        }

        /// <summary>
        /// Appends <paramref name="entry"/> as one line to the log in <paramref name="logsDir"/>,
        /// stamping its time when unset. A log in the older JSON-array format is rotated away first,
        /// so the file stays one JSON object per line.
        /// </summary>
        internal static void Append(string logsDir, CommandLogEntry entry)
        {
            entry.Time ??= DateTime.UtcNow.ToString("o");
            var line = ToLine(entry) + "\n";

            lock (s_AppendGate)
            {
                Directory.CreateDirectory(logsDir);
                var logPath = Path.Combine(logsDir, LogFileName);
                if (s_CheckedDirectories.Add(logsDir) && StartsWithArray(logPath))
                    Rotate(logsDir);

                File.AppendAllText(logPath, line, s_Utf8NoBom);
            }
        }

        /// <summary>The entry for a command that ran and ended, its output and error as captured.</summary>
        internal static CommandLogEntry EndedEntry(in CommandExecutionInfo info)
        {
            var request = info.Request;
            var entry = RequestEntry(request);
            entry.Command = info.Command?.FullName ?? request.Command;
            entry.CommandId = info.CommandId != 0 ? info.CommandId : (long?)null;
            entry.ClientSource = info.ClientSource;
            entry.ClientName = info.ClientName;
            entry.Caller = info.Caller;
            entry.Skill = info.Skill;
            entry.ExitCode = info.Result.ToString();
            entry.Success = info.Success;
            entry.FailureKind = info.FailureKind;
            entry.DurationMs = info.DurationMs;
            entry.Output = NullIfEmpty(request.CapturedOut);
            entry.OutputTruncated = request.OutTruncated ? true : (bool?)null;
            entry.Error = NullIfEmpty(request.CapturedError);
            entry.ErrorTruncated = request.ErrorTruncated ? true : (bool?)null;
            return entry;
        }

        /// <summary>The entry for a request refused before it ran, with why.</summary>
        internal static CommandLogEntry RefusedEntry(CommandRequest request, Exception reason)
        {
            var entry = RequestEntry(request);
            var requester = request.Requester;
            entry.CommandId = requester.InvocationId;
            entry.ClientSource = requester.Source;
            entry.ClientName = requester.Name;
            entry.Caller = requester.Caller;
            entry.Skill = requester.Skill;
            entry.Success = false;
            entry.Refused = true;
            entry.Error = Cap(reason.Message, DefaultCommandExecutor.MaxCapturedChars);
            return entry;
        }

        private static CommandLogEntry RequestEntry(CommandRequest request) => new CommandLogEntry
        {
            Command = request.Command,
            Args = CapArgs(request.Arguments),
            Parameters = ParametersToken(request.ParametersJson),
        };

        private static string NullIfEmpty(string value) => string.IsNullOrEmpty(value) ? null : value;

        /// <summary><paramref name="entry"/> as one line of compact, camelCase JSON, nulls left out.</summary>
        internal static string ToLine(CommandLogEntry entry) => JsonConvert.SerializeObject(entry, s_LineSettings);

        /// <summary>The arguments, each longer than <see cref="MaxArgumentChars"/> cut short.</summary>
        internal static IReadOnlyList<string> CapArgs(IReadOnlyList<string> arguments)
        {
            if (arguments == null || arguments.Count == 0)
                return null;

            var capped = new string[arguments.Count];
            for (var i = 0; i < arguments.Count; i++)
                capped[i] = Cap(arguments[i], MaxArgumentChars);
            return capped;
        }

        /// <summary>
        /// Structured parameters embedded as JSON; a string when they are not JSON or are longer than
        /// <see cref="MaxParametersChars"/>; null when there are none.
        /// </summary>
        internal static JToken ParametersToken(string parametersJson)
        {
            if (string.IsNullOrEmpty(parametersJson))
                return null;
            if (parametersJson.Length > MaxParametersChars)
                return new JValue(Cap(parametersJson, MaxParametersChars));

            try
            {
                return JToken.Parse(parametersJson);
            }
            catch (JsonException)
            {
                return new JValue(parametersJson);
            }
        }

        private static string Cap(string value, int maxChars) =>
            value == null || value.Length <= maxChars ? value : value.Substring(0, maxChars) + TruncatedMarker;

        private static bool StartsWithArray(string logPath)
        {
            if (!File.Exists(logPath))
                return false;

            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            int first;
            while ((first = stream.ReadByte()) != -1 && char.IsWhiteSpace((char)first)) { }
            return first == '[';
        }
    }
}
