using Newtonsoft.Json;
using Unity.Pipeline.Commands;
using UnityEngine;

namespace Unity.Pipeline.Editor.Commands.Observability
{
    /// <summary>
    /// Turns the command log on or off and says where it is written. The setting is saved with
    /// the Editor Pipeline settings and applies to the running server at once.
    /// </summary>
    static class CommandLogCommand
    {
        /// <summary>Whether commands are logged, and the log file.</summary>
        internal sealed class State
        {
            [JsonProperty("enabled")]
            public bool Enabled { get; set; }

            [JsonProperty("path")]
            public string Path { get; set; }
        }

        [CliGroupCommand("diagnostics",
            "Turn the command log on or off, or report whether it is on. Each command the Editor runs, from any client, is written to Logs/pipeline.log with its arguments, result and errors.",
            Tags = new[] { "observability/logging" },
            Effect = CommandEffect.Idempotent)]
        internal static ExitCode CommandLog(CommandContext cmd,
            [CliArg("enabled", "Turn the command log on (true) or off (false). Omit to report its state.")] bool? enabled = null)
        {
            var cfg = EditorPipelineConfig.Load();
            try
            {
                if (enabled.HasValue)
                {
                    cfg ??= ScriptableObject.CreateInstance<EditorPipelineConfig>();
                    cfg.SetLogRequestsResponses(enabled.Value);
                    cfg.Save();
                    PipelineServerStartup.ApplyLiveSettings(cfg);
                }

                cmd.Result.Write(new State
                {
                    Enabled = cfg?.LogRequestsResponses ?? EditorPipelineConfig.DefaultLogRequestsResponses,
                    Path = PipelineTransactionLog.LogPath,
                });
                return ExitCode.Success;
            }
            finally
            {
                if (cfg != null)
                    Object.DestroyImmediate(cfg);
            }
        }
    }
}
