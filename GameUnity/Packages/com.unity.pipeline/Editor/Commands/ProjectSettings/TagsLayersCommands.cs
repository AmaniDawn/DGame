using System.Collections.Generic;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;

namespace Unity.Pipeline.Editor.Commands.ProjectSettings
{
    static class TagsLayersCommands
    {
        const string Domain = "tags_layers";
        const string Group = "settings." + Domain;
        const string TagManagerPath = "ProjectSettings/TagManager.asset";
        const int FirstUserLayer = 8;
        const int LastUserLayer = 31;

        [CliGroupCommand(Group, "Read the project's tags and (named) layers.", MainThreadRequired = true, Tags = new[] { "settings/tags_layers" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode Get(CommandContext cmd) => ProjectSettingsCommand.Get(cmd, Domain, Read);

        [CliGroupCommand(Group, "Add/remove tags and assign user layer names (index 8-31). Requires confirm=true; use dry-run to preview. Not undoable via Ctrl+Z. Not saved to disk until the project is saved.", MainThreadRequired = true, Tags = new[] { "settings/tags_layers" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode Set(CommandContext cmd,
            [CliArg("settings", "Tag/layer changes to make.")] TagsLayersInput settings = null,
            [CliArg("confirm", "Apply the change. Without it the call is refused.")] bool confirm = false,
            [CliArg("dry-run", "Preview the change without applying it.")] bool dryRun = false)
        {
            if (settings == null)
                return ProjectSettingsCommand.Fail(cmd, ExitCode.InvalidUsage, "No 'settings' object provided.");

            if (settings.SetLayers != null)
            {
                foreach (var layer in settings.SetLayers)
                {
                    if (layer == null)
                        continue;
                    if (layer.Index < FirstUserLayer || layer.Index > LastUserLayer)
                        return ProjectSettingsCommand.Fail(cmd, ExitCode.InvalidUsage,
                            $"layer index {layer.Index} is reserved or out of range; user layers are {FirstUserLayer}..{LastUserLayer}.");
                }
            }

            // Walked in Apply's order, removals first, so a tag removed and re-added shows both.
            var tags = new HashSet<string>(InternalEditorUtility.tags);
            var changes = new List<string>();

            if (settings.RemoveTags != null)
                foreach (var tag in settings.RemoveTags)
                    if (!string.IsNullOrEmpty(tag) && tags.Remove(tag))
                        changes.Add($"remove tag '{tag}'");

            if (settings.AddTags != null)
                foreach (var tag in settings.AddTags)
                    if (!string.IsNullOrEmpty(tag) && tags.Add(tag))
                        changes.Add($"add tag '{tag}'");

            if (settings.SetLayers != null)
                foreach (var layer in settings.SetLayers)
                    if (layer != null)
                    {
                        var desired = layer.Name ?? string.Empty;
                        // InternalEditorUtility.layers lists named layers only, so it can't be indexed by slot.
                        var current = LayerMask.LayerToName(layer.Index);
                        if (current != desired)
                            changes.Add($"layer[{layer.Index}] '{current}' -> '{desired}'");
                    }

            if (changes.Count == 0)
                return ProjectSettingsCommand.NoChanges(cmd, Domain, Read);

            void Apply()
            {
                // Remove before add so a remove+re-add in one call behaves predictably.
                if (settings.RemoveTags != null)
                    foreach (var tag in settings.RemoveTags)
                        if (!string.IsNullOrEmpty(tag))
                            InternalEditorUtility.RemoveTag(tag);

                if (settings.AddTags != null)
                    foreach (var tag in settings.AddTags)
                        if (!string.IsNullOrEmpty(tag))
                            InternalEditorUtility.AddTag(tag);

                if (settings.SetLayers != null && settings.SetLayers.Length > 0)
                {
                    var so = ProjectSettingsAsset.Load(TagManagerPath);
                    var layersProp = so.FindProperty("layers");
                    foreach (var layer in settings.SetLayers)
                    {
                        if (layer == null)
                            continue;
                        layersProp.GetArrayElementAtIndex(layer.Index).stringValue = layer.Name ?? string.Empty;
                    }
                    so.ApplyModifiedProperties();
                }

            }

            return ProjectSettingsCommand.Apply(cmd, Domain, confirm, dryRun, settings, "Set tags/layers", changes, Apply, Read);
        }

        static Dictionary<string, object> Read() => new Dictionary<string, object>
        {
            ["tags"] = InternalEditorUtility.tags,
            ["layers"] = InternalEditorUtility.layers
        };
    }

    /// <summary>Tag/layer changes. All fields optional; omitted ones make no change.</summary>
    class TagsLayersInput : IStructuredCommandInput
    {
        [CliArg("add-tags", "Tag names to add.")]
        public string[] AddTags { get; set; }

        [CliArg("remove-tags", "Tag names to remove.")]
        public string[] RemoveTags { get; set; }

        [CliArg("set-layers", "User layer assignments (index 8-31).")]
        public LayerAssignment[] SetLayers { get; set; }
    }

    /// <summary>Assigns a name to a single user layer slot.</summary>
    class LayerAssignment : IStructuredCommandInput
    {
        [CliArg("index", "Layer index (8-31 for user layers).", Required = true)]
        public int Index { get; set; }

        [CliArg("name", "Layer name (empty string clears the slot).", Required = true)]
        public string Name { get; set; }
    }
}
