using System;
using System.IO;
using System.Threading.Tasks;
using Unity.Pipeline.Models;
using Unity.Pipeline.Compilation;
using Unity.Pipeline.Telemetry;
using UnityEngine;
using Unity.Pipeline.Commands;

namespace Unity.Pipeline.Runtime.Commands
{
    /// <summary>
    /// Command for evaluating C# code dynamically using Roslyn compilation.
    /// Requires security token for authorization.
    /// </summary>
    static class CodeEvalCommand
    {
        const string Group = "script";

        [CliGroupCommand(Group, "Evaluate C# code, given inline or read from a .cs file, using Roslyn's script mode", MainThreadRequired = true, Tags = new[] { "scripts/eval" }, Effect = CommandEffect.Destructive)]
        internal static async Task<ExitCode> Eval(CommandContext cmd,
            [CliArg("code", "C# code to evaluate. Give either code or file.")] string code = null,
            [CliArg("file", "Path to a .cs file to evaluate instead of code. In the Editor, relative paths resolve against the project root (the parent of Assets/); in a player, against the working directory.")] string file = null,
            [CliArg("timeout", "Timeout in seconds")] double timeoutInSeconds = 30,
            [CliArg("dry-run", "Compile only: report diagnostics; nothing is loaded or run.")] bool dryRun = false,
            [CliArg("auto-import", "On a type, name or extension method that is not found, add a using directive for the one namespace that declares it and compile again; the reply lists the usings added.")] bool autoImport = false,
            [CliArg("internals", "Editor only: compile under an assembly name that Unity's modules grant internal access, so their internal APIs are callable.")] bool internals = false)
        {
            return Report(cmd, await EvaluateAsync(code, file, dryRun, autoImport, internals), dryRun);
        }

        /// <summary>
        /// What <c>script eval</c> does, as a response: the evaluated value, or why it failed.
        /// Records the eval to analytics.
        /// </summary>
        internal static async Task<EvalResponse> EvaluateAsync(string code = null, string file = null, bool dryRun = false, bool autoImport = false, bool internals = false)
        {
            var hasCode = !string.IsNullOrWhiteSpace(code);
            var hasFile = !string.IsNullOrWhiteSpace(file);

            if (hasCode && hasFile)
                return RejectedEval("Give either code or file, not both");

            if (RejectInternals(internals, Application.isEditor) is { } internalsError)
                return RejectedEval(internalsError);

            if (hasFile)
                return await EvaluateFile(file, dryRun, autoImport, internals);

            if (!hasCode)
                return RejectedEval("Give the code to evaluate, or --file with a path to a .cs file");

            return await EvaluateSource(code, dryRun, autoImport, internals);
        }

        /// <summary>
        /// Writes an eval's value as the result, or logs why it failed: the error code leads the
        /// message so a reader can still tell a compile error from a runtime exception. Compiler
        /// warnings and the usings auto-import added are logged as warnings.
        /// </summary>
        static ExitCode Report(CommandContext cmd, EvalResponse response, bool dryRun)
        {
            if (response.AddedUsings != null)
            {
                foreach (var added in response.AddedUsings)
                    cmd.Log.Warning($"auto-import added: using {added};");
            }

            if (response.Diagnostics != null)
            {
                foreach (var diagnostic in response.Diagnostics)
                {
                    if (diagnostic.Severity == "warning")
                        cmd.Log.Warning(DescribeDiagnostic(diagnostic));
                    else if (diagnostic.Severity != "error")
                        cmd.Log.Debug(DescribeDiagnostic(diagnostic));
                }
            }

            var errors = response.Diagnostics?.FindAll(d => d.Severity == "error");
            if (!response.Success && response.ErrorCode == EvalResponse.CompilationErrorCode && errors?.Count > 0)
            {
                // One error per line, as compilers report them, after the line saying the compile failed.
                cmd.Log.Error($"{response.ErrorCode}: {response.Error}: {errors.Count} error(s)");
                foreach (var error in errors)
                    cmd.Log.Error(DescribeDiagnostic(error));
                return ExitCode.Failed;
            }

            if (!response.Success)
            {
                var message = string.IsNullOrEmpty(response.Error) ? "Eval failed" : response.Error;
                if (!string.IsNullOrEmpty(response.ErrorDetails))
                    message += ". " + response.ErrorDetails;
                cmd.Log.Error(string.IsNullOrEmpty(response.ErrorCode) ? message : $"{response.ErrorCode}: {message}");
                return response.ErrorCode == EvalResponse.InvalidArgsCode ? ExitCode.InvalidUsage : ExitCode.Failed;
            }

            if (!string.IsNullOrEmpty(response.Message))
                cmd.Log.Info(response.Message);
            if (!dryRun)
                cmd.Result.Write(response.Result);
            return ExitCode.Success;
        }

        static string DescribeDiagnostic(DiagnosticInfo diagnostic) =>
            $"line {diagnostic.Line}, col {diagnostic.Column}: {diagnostic.Severity} {diagnostic.Id}: {diagnostic.Message}";

        private static async Task<EvalResponse> EvaluateFile(string file, bool dryRun, bool autoImport, bool internals)
        {
            if (string.IsNullOrWhiteSpace(file))
                return RejectedEval("File parameter is required and cannot be empty");

            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                return RejectedEval("File must have a .cs extension");

            var path = ResolveFilePath(file);
            if (!File.Exists(path))
                return RejectedEval($"File not found: {path}");

            string code;
            try
            {
                code = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                return RejectedEval($"Failed to read file: {ex.Message}");
            }

            if (string.IsNullOrWhiteSpace(code))
                return RejectedEval($"File is empty: {path}");

            return await EvaluateSource(code, dryRun, autoImport, internals);
        }

        /// <summary>
        /// Why <c>internals</c> can't be honored here, or null when it can. Only the Editor
        /// supports it.
        /// </summary>
        internal static string RejectInternals(bool internals, bool isEditor) =>
            internals && !isEditor ? "internals is only available in the Editor" : null;

        /// <summary>
        /// In the Editor a relative path resolves against the project root (the parent of
        /// Assets/); in a Player, against the working directory.
        /// </summary>
        private static string ResolveFilePath(string file)
        {
            if (!Application.isEditor || Path.IsPathRooted(file))
                return file;

            var projectRoot = Directory.GetParent(Application.dataPath)?.FullName;
            return projectRoot == null ? file : Path.Combine(projectRoot, file);
        }

        private static EvalResponse RejectedEval(string errorDetails)
        {
            RecordFailureKind(CommandExecutionContext.Current?.EvalDetails, EvalResponse.InvalidArgsCode);
            return EvalResponse.EvalFailure(EvalResponse.InvalidArgsCode, "Bad Request", errorDetails);
        }

        /// <summary>
        /// Records why the eval failed for analytics: the eval returns only an exit code, so the
        /// finer category travels here.
        /// </summary>
        static void RecordFailureKind(EvalAnalyticsDetails details, string errorCode)
        {
            if (details != null)
                details.FailureKind = errorCode;
        }

        /// <summary>
        /// Shared evaluation path: compiles and executes the given C# source and returns the
        /// response. Inline code and code read from a file both funnel their source string into
        /// here.
        /// </summary>
        private static async Task<EvalResponse> EvaluateSource(string code, bool dryRun, bool autoImport, bool internals)
        {
            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var details = CommandExecutionContext.Current?.EvalDetails;
            EvalResponse response;

            try
            {
                // We're on the main thread (MainThreadRequired = true); the script's awaits resume here.
                var result = await EvalCodeCompiler.CompileAndExecuteAsync(code, null, dryRun, autoImport, internals, details);

                stopwatch.Stop();

                if (result != null)
                {
                    result.ExecutionTimeMs = stopwatch.ElapsedMilliseconds;
                }

                response = result ?? EvalResponse.EvalFailure(
                    EvalResponse.InternalErrorCode,
                    "Unknown Error",
                    "Compilation returned null result",
                    stopwatch.ElapsedMilliseconds);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();

                response = EvalResponse.EvalFailure(
                    EvalResponse.InternalErrorCode,
                    "Execution Failed",
                    ex.ToString(),
                    stopwatch.ElapsedMilliseconds);
            }

            RecordFailureKind(details, response.Success ? null : response.ErrorCode);

            return response;
        }
    }
}