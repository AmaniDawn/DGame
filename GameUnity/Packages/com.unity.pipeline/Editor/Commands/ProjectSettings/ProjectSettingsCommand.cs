using System;
using System.Collections.Generic;
using Unity.Pipeline.Commands;

namespace Unity.Pipeline.Editor.Commands.ProjectSettings
{
    static class ProjectSettingsCommand
    {
        /// <summary>
        /// Read-only path: write the group's current values; fails when they can't be read.
        /// </summary>
        public static ExitCode Get(CommandContext cmd, string group, Func<Dictionary<string, object>> readValues)
        {
            if (readValues == null)
                throw new InvalidOperationException("ProjectSettingsCommand needs readValues, which every settings command passes.");

            if (!TryReadValues(readValues, out var values, out var readError))
            {
                cmd.Log.Error($"Failed to read {group} settings: {readError}");
                return ExitCode.Failed;
            }

            cmd.Result.Write(new ProjectSettingsResponse { Group = group, Values = values });
            return ExitCode.Success;
        }

        /// <summary>
        /// A <c>set</c> that asked for nothing different from the current values: says so and writes
        /// the group's values, as <see cref="Get"/> does.
        /// </summary>
        public static ExitCode NoChanges(CommandContext cmd, string group, Func<Dictionary<string, object>> readValues)
        {
            cmd.Log.Info("No changes specified; nothing to apply.");
            return Get(cmd, group, readValues);
        }

        /// <summary>Logs why a <c>set</c> can't go ahead and returns <paramref name="code"/>; writes no result.</summary>
        public static ExitCode Fail(CommandContext cmd, ExitCode code, string message)
            => CommandFailure.Fail(cmd, code, message);

        /// <summary>
        /// Doesn't save by default: a global save would also write unrelated unsaved assets, and
        /// ProjectSettings files can't be saved on their own.
        /// </summary>
        public static ExitCode Apply(
            CommandContext cmd,
            string group,
            bool confirm,
            bool dryRun,
            object auditParams,
            string action,
            IReadOnlyList<string> changes,
            Action apply,
            Func<Dictionary<string, object>> readValues,
            bool requiresDomainReload = false,
            bool requiresReimport = false,
            bool saved = false,
            string notSavedWarning = null)
        {
            if (changes == null)
                throw new InvalidOperationException("ProjectSettingsCommand needs changes, which every settings command passes.");
            if (apply == null)
                throw new InvalidOperationException("ProjectSettingsCommand needs apply, which every settings command passes.");
            if (readValues == null)
                throw new InvalidOperationException("ProjectSettingsCommand needs readValues, which every settings command passes.");

            var planText = $"{action}: {string.Join("; ", changes)}";

            // Inline confirm / dry-run gate (the codebase-wide mutating convention).
            var response = new ProjectSettingsResponse
            {
                Group = group,
                RequiresDomainReload = requiresDomainReload,
                RequiresReimport = requiresReimport,
                Changes = new List<string>(changes)
            };
            if (dryRun)
            {
                response.DryRun = true;
                cmd.Log.Info($"Dry run — no changes made. Intended effect: {planText}");
            }
            else if (!confirm)
            {
                cmd.Log.Error("Refused: this operation mutates the project. Re-run with confirm=true to apply, " +
                    "or dry-run=true to preview the change.");
                return ExitCode.InvalidUsage;
            }
            else
            {
                try
                {
                    apply();
                }
                catch (Exception ex)
                {
                    cmd.Log.Error($"Operation failed: {ex.Message}");
                    return ExitCode.Failed;
                }
                response.Applied = true;
                response.Saved = saved;
                cmd.Log.Info(planText);
                if (!saved)
                    cmd.Log.Warning(notSavedWarning ?? "Not saved to disk: the change is written by the next project save " +
                        $"({CommandNames.EditorSaveProject}, File > Save Project, or quitting the Editor).");
            }

            // Re-read so the caller sees the resulting (or, for a dry run, the unchanged) state. A
            // read failure must not mask the write outcome, so it is non-fatal here.
            if (TryReadValues(readValues, out var values, out var readError))
                response.Values = values;
            else
                cmd.Log.Warning($"Read-back of {group} settings failed: {readError}");

            cmd.Result.Write(response);
            return ExitCode.Success;
        }

        private static bool TryReadValues(Func<Dictionary<string, object>> readValues,
            out Dictionary<string, object> values, out string error)
        {
            try
            {
                values = readValues() ?? new Dictionary<string, object>();
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                values = null;
                error = ex.Message;
                return false;
            }
        }
    }
}
