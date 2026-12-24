using System.Collections.Generic;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Editor.Authoring;
using Unity.Pipeline.Models;
using UnityEditor;
using UnityEngine.Rendering;

namespace Unity.Pipeline.Editor.Commands.ProjectSettings
{
    static class GraphicsSettingsCommands
    {
        const string Domain = "graphics";
        const string Group = "settings." + Domain;

        [CliGroupCommand(Group, "Read GraphicsSettings (default render pipeline).", MainThreadRequired = true, Tags = new[] { "settings/graphics" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Get(CommandContext cmd) => ProjectSettingsCommand.Get(cmd, Domain, Read);

        [CliGroupCommand(Group, "Set the default render pipeline asset. Requires confirm=true; use dry-run to preview. Not undoable via Ctrl+Z. Not saved to disk until the project is saved.", MainThreadRequired = true, Tags = new[] { "settings/graphics" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode Set(CommandContext cmd,
            [CliArg("settings", "Fields to change; omitted fields are left unchanged.")] GraphicsSettingsInput settings = null,
            [CliArg("confirm", "Apply the change. Without it the call is refused.")] bool confirm = false,
            [CliArg("dry-run", "Preview the change without applying it.")] bool dryRun = false)
        {
            if (settings == null)
                return ProjectSettingsCommand.Fail(cmd, ExitCode.InvalidUsage, "No 'settings' object provided.");

            // omitted (null) = leave unchanged; an empty reference = built-in pipeline; otherwise a
            // handle to a RenderPipelineAsset resolved through the shared ObjectResolver.
            if (settings.RenderPipelineAsset == null)
                return ProjectSettingsCommand.NoChanges(cmd, Domain, Read);

            RenderPipelineAsset asset = null;
            if (!settings.RenderPipelineAsset.IsEmpty)
            {
                if (!ObjectResolver.TryResolve(settings.RenderPipelineAsset, out var obj, out var resolveError))
                    return ProjectSettingsCommand.Fail(cmd, ExitCode.NotFound, resolveError);
                asset = obj as RenderPipelineAsset;
                if (asset == null)
                    return ProjectSettingsCommand.Fail(cmd, ExitCode.InvalidUsage, $"'{settings.RenderPipelineAsset}' is not a RenderPipelineAsset.");
            }

            var current = GraphicsSettings.defaultRenderPipeline;
            if (current == asset)
                return ProjectSettingsCommand.NoChanges(cmd, Domain, Read);

            var changes = new[] { $"render-pipeline-asset {Describe(current)} -> {Describe(asset)}" };

            void Apply()
            {
                GraphicsSettings.defaultRenderPipeline = asset;
            }

            return ProjectSettingsCommand.Apply(cmd, Domain, confirm, dryRun, settings, "Set graphics settings", changes, Apply, Read);
        }

        // By path, since asset names need not be unique.
        static string Describe(RenderPipelineAsset asset)
        {
            if (asset == null)
                return "<built-in>";
            var path = AssetDatabase.GetAssetPath(asset);
            return string.IsNullOrEmpty(path) ? asset.name : path;
        }

        static Dictionary<string, object> Read()
        {
            var srp = GraphicsSettings.defaultRenderPipeline;
            return new Dictionary<string, object>
            {
                ["default-render-pipeline"] = srp != null ? srp.name : null,
                ["default-render-pipeline-path"] = srp != null ? AssetDatabase.GetAssetPath(srp) : null,
                ["using-scriptable-render-pipeline"] = srp != null
            };
        }
    }

    /// <summary>Graphics settings to change. Null/omitted fields are left unchanged.</summary>
    class GraphicsSettingsInput : IStructuredCommandInput
    {
        [CliArg("render-pipeline-asset", "Reference (path / guid / globalId) to a RenderPipelineAsset to set as the default. Pass an empty reference ({}) to select the built-in pipeline; omit to leave unchanged.")]
        public ObjectRef RenderPipelineAsset { get; set; }
    }
}
