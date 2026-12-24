using System;
using System.Collections.Generic;
using System.IO;
using Unity.Pipeline.Commands;
using Unity.Pipeline.Editor.Authoring;
using Unity.Pipeline.Editor.Commands.GameObjects;
using Unity.Pipeline.Models;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Unity.Pipeline.Editor.Commands.Scenes
{
    /// <summary>
    /// Mutating commands refuse during Play mode, where scene manager mutations can discard play state.
    /// </summary>
    static class SceneCommands
    {
        const string Group = "scene";
        const string EditorGroup = "editor";

        private const string SceneExtension = ".unity";

        // create_scene --template values. "empty" is the historical default (blank scene); "default"
        // seeds Unity's built-in "3D" new-scene contents (Main Camera + Directional Light).
        private const string TemplateEmpty = "empty";
        private const string TemplateDefault = "default";

        private const string SaveDescription = "Save open scenes and the open prefab that have unsaved changes before replacing them. " +
            "Fails if a changed scene has never been saved. With additive, only the open prefab.";
        private const string DiscardDescription = "Replace open scenes and close the open prefab even if they have unsaved changes, " +
            "dropping those changes. With additive, only the open prefab.";

        #region Create / Open / Save

        [CliGroupCommand(Group, "Create a new scene and save it to the given path under the authoring root.", Tags = new[] { "scenes" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode Create(CommandContext cmd,
            [CliArg("path", "Scene path relative to the authoring root (default Assets/); the Assets/ prefix and the .unity extension are optional. e.g. Scenes/Level1", Required = true)] string path,
            [CliArg("additive", "Open the new scene additively alongside currently open scenes instead of replacing them.", DefaultValue = false)] bool additive = false,
            [CliArg("template", "Initial contents: 'empty' (default) for a blank scene, or 'default' to seed a Main Camera + Directional Light matching Unity's built-in 3D template.", DefaultValue = TemplateEmpty)] string template = TemplateEmpty,
            [CliArg("confirm", "Required (true) only when overwriting an existing scene at the path.")] bool confirm = false,
            [CliArg("dry-run", "If true, validate inputs and report the scene that would be created without writing anything.")] bool dryRun = false,
            [CliArg("save", SaveDescription)] bool save = false,
            [CliArg("discard", DiscardDescription)] bool discard = false)
        {
            if (RefuseSaveAndDiscard(cmd, save, discard))
                return ExitCode.InvalidUsage;
            if (RefuseInPlayMode(cmd, CommandNames.SceneCreate))
                return ExitCode.Failed;

            // Validate the template up front (before touching scene state) so an unknown value fails
            // recoverably with a clear, enumerated error rather than silently doing the wrong thing.
            if (!TryResolveSceneSetup(template, out var sceneSetup))
            {
                cmd.Log.Error($"Unknown template '{template}'. Valid values: '{TemplateEmpty}', '{TemplateDefault}'.");
                return ExitCode.InvalidUsage;
            }

            var normalized = ResolveScenePath(path);

            if (dryRun)
            {
                cmd.Result.Write(DescribeSceneAsset(normalized));
                return ExitCode.Success;
            }

            // File.Exists also catches a scene copied in but not imported yet, which SaveScene would replace.
            if (!confirm && (File.Exists(normalized) || AssetDatabase.LoadMainAssetAtPath(normalized) != null))
            {
                cmd.Log.Error($"A scene already exists at '{path}' ({normalized}). Pass confirm=true to overwrite it.");
                return ExitCode.InvalidUsage;
            }

            var prepared = PrepareToReplaceScenes(cmd, CommandNames.SceneCreate, additive, save, discard);
            if (prepared != ExitCode.Success)
                return prepared;

            EnsureParentFolder(normalized);

            // NewSceneMode.Single replaces all open scenes; Additive keeps them. NewSceneSetup.EmptyScene
            // gives a blank scene (no default camera/light) — predictable for programmatic population;
            // NewSceneSetup.DefaultGameObjects gives exactly a Main Camera (tagged MainCamera) + a
            // Directional Light, identical to Unity's built-in "3D" new-scene template.
            var setup = additive ? NewSceneMode.Additive : NewSceneMode.Single;
            var scene = EditorSceneManager.NewScene(sceneSetup, setup);

            if (!EditorSceneManager.SaveScene(scene, normalized))
            {
                cmd.Log.Error($"Failed to save new scene to '{normalized}'.");
                return ExitCode.Failed;
            }

            AssetDatabase.Refresh();
            cmd.Result.Write(DescribeSceneAsset(normalized));
            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Open an existing scene from the given path.", Tags = new[] { "scenes" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode Open(CommandContext cmd,
            [CliArg("path", "Scene path relative to the authoring root (default Assets/); the Assets/ prefix and the .unity extension are optional.", Required = true)] string path,
            [CliArg("additive", "Open additively alongside currently open scenes instead of replacing them.", DefaultValue = false)] bool additive = false,
            [CliArg("save", SaveDescription)] bool save = false,
            [CliArg("discard", DiscardDescription)] bool discard = false)
        {
            if (RefuseSaveAndDiscard(cmd, save, discard))
                return ExitCode.InvalidUsage;
            if (RefuseInPlayMode(cmd, CommandNames.SceneOpen))
                return ExitCode.Failed;

            var normalized = ResolveScenePath(path);
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(normalized)))
            {
                cmd.Log.Error($"No scene asset at '{normalized}'.");
                return ExitCode.NotFound;
            }

            var prepared = PrepareToReplaceScenes(cmd, CommandNames.SceneOpen, additive, save, discard);
            if (prepared != ExitCode.Success)
                return prepared;

            var mode = additive ? OpenSceneMode.Additive : OpenSceneMode.Single;
            var scene = EditorSceneManager.OpenScene(normalized, mode);
            if (!scene.IsValid())
            {
                cmd.Log.Error($"Failed to open scene '{normalized}'.");
                return ExitCode.Failed;
            }

            cmd.Result.Write(DescribeSceneAsset(normalized));
            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Save an open scene. Saves the active scene when no path is given.", Tags = new[] { "scenes" }, Effect = CommandEffect.Idempotent)]
        internal static ExitCode Save(CommandContext cmd,
            [CliArg("path", "Path of the open scene to save (authoring-root relative; Assets/ prefix and .unity optional). Omit to save the active scene.")] string path = null)
        {
            if (RefuseInPlayMode(cmd, CommandNames.SceneSave))
                return ExitCode.Failed;

            var scene = string.IsNullOrEmpty(path)
                ? EditorSceneManager.GetActiveScene()
                : FindOpenScene(ResolveScenePath(path));

            if (!scene.IsValid() || !scene.isLoaded)
            {
                cmd.Log.Error(string.IsNullOrEmpty(path)
                    ? "No valid active scene to save."
                    : $"Scene '{path}' is not open.");
                return ExitCode.NotFound;
            }

            // An untitled/never-saved scene has an empty path. SaveScene(scene) with no explicit path
            // would either trigger a modal "Save Scene" dialog (hangs a headless editor) or fail
            // non-deterministically. Refuse up front with a recoverable error so the caller picks a path.
            if (string.IsNullOrEmpty(scene.path))
            {
                cmd.Log.Error(
                    $"Scene '{scene.name}' has never been saved (no path). " +
                    $"Save it to a path first ({EditorQuit.SaveUntitledHint}) — no scene state was changed.");
                return ExitCode.Failed;
            }

            if (!EditorSceneManager.SaveScene(scene))
            {
                cmd.Log.Error($"Failed to save scene '{scene.name}'.");
                return ExitCode.Failed;
            }

            AssetDatabase.Refresh();
            cmd.Result.Write(DescribeSceneAsset(scene.path));
            return ExitCode.Success;
        }

        [CliGroupCommand(EditorGroup, "Save all open scenes that have unsaved changes.", Tags = new[] { "scenes" }, Effect = CommandEffect.Idempotent)]
        internal static ExitCode SaveAll(CommandContext cmd)
        {
            if (RefuseInPlayMode(cmd, CommandNames.EditorSaveAll))
                return ExitCode.Failed;

            // SaveOpenScenes saves every loaded, dirty scene. A dirty untitled scene (empty path) would
            // make it pop a modal "Save Scene" dialog, which hangs a headless editor. Fail fast with a
            // recoverable error before saving anything so the caller saves that scene with an explicit path.
            var dirty = new List<Scene>();
            var untitled = new List<string>();
            foreach (var s in OpenScenes())
            {
                if (!s.isDirty)
                    continue;
                dirty.Add(s);
                if (string.IsNullOrEmpty(s.path))
                    untitled.Add(s.name);
            }

            if (untitled.Count > 0)
            {
                cmd.Log.Error(
                    $"Cannot save all: {untitled.Count} dirty scene(s) have never been saved ({string.Join(", ", untitled)}). " +
                    $"Save each to a path first ({EditorQuit.SaveUntitledHint}) — no scenes were saved.");
                return ExitCode.Failed;
            }

            // Report which scenes it touched.
            var dirtyBefore = new List<string>(dirty.Count);
            foreach (var s in dirty)
                dirtyBefore.Add(s.path);

            if (!EditorSceneManager.SaveOpenScenes() && dirtyBefore.Count > 0)
            {
                cmd.Log.Error("Failed to save one or more open scenes.");
                return ExitCode.Failed;
            }

            AssetDatabase.Refresh();
            foreach (var scenePath in dirtyBefore)
                cmd.Result.WriteRecord(new { path = scenePath });
            cmd.Log.Info($"Saved {dirtyBefore.Count} scene(s).");
            return ExitCode.Success;
        }

        [CliGroupCommand(EditorGroup, "Save every asset and project setting that has unsaved changes, like File > Save Project. " +
            "This also writes unsaved changes the caller didn't make. Scenes are not saved: use " + CommandNames.EditorSaveAll + ".",
            Tags = new[] { "assets" }, Effect = CommandEffect.Idempotent)]
        internal static ExitCode SaveProject(CommandContext cmd)
        {
            AssetDatabase.SaveAssets();
            cmd.Log.Info("Saved the project's unsaved assets and settings.");
            return ExitCode.Success;
        }

        #endregion

        #region Inspect / Active

        [CliGroupCommand(Group, "List all currently open scenes with their load/active/dirty state.", Tags = new[] { "scenes" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode ListOpen(CommandContext cmd)
        {
            // Read-only; safe in play mode, so no guard here.
            var active = SceneManager.GetActiveScene();
            foreach (var s in OpenScenes())
            {
                cmd.Result.WriteRecord(new
                {
                    name = s.name,
                    path = s.path,
                    isLoaded = s.isLoaded,
                    isDirty = s.isDirty,
                    isActive = s.handle == active.handle,
                    rootCount = s.isLoaded ? s.rootCount : 0
                });
            }

            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Set which open scene is the active scene (new objects are created in the active scene).", Tags = new[] { "scenes" }, Effect = CommandEffect.Idempotent)]
        internal static ExitCode SetActive(CommandContext cmd,
            [CliArg("path", "Path of an already-open scene to make active (authoring-root relative; Assets/ prefix and .unity optional).", Required = true)] string path)
        {
            if (RefuseInPlayMode(cmd, CommandNames.SceneSetActive))
                return ExitCode.Failed;

            var normalized = ResolveScenePath(path);
            var scene = FindOpenScene(normalized);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                cmd.Log.Error($"Scene '{path}' is not open; open it with {CommandNames.SceneOpen} before making it active.");
                return ExitCode.NotFound;
            }

            if (!SceneManager.SetActiveScene(scene))
            {
                cmd.Log.Error($"Failed to set '{normalized}' as the active scene.");
                return ExitCode.Failed;
            }

            cmd.Result.Write(DescribeSceneAsset(scene.path));
            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Return the GameObject tree of an open scene (or the active scene), or of one GameObject in a scene or prefab asset. Each node carries instanceId + hierarchyPath usable by GameObject commands.", Tags = new[] { "scenes" }, Effect = CommandEffect.ReadOnly)]
        internal static ExitCode GetHierarchy(CommandContext cmd,
            [CliArg("path", "Path of the open scene to snapshot (authoring-root relative; Assets/ prefix and .unity optional). Omit for the active scene.")] string path = null,
            [CliArg("root", "Handle of a GameObject in an open scene or a prefab asset (or the prefab asset itself) to return the tree of, instead of a whole scene. Can't be given with path.")] ObjectRef root = null,
            [CliArg("depth", "How many levels of children to return below each root; 0 returns the roots only. Omit for every level.")] int? depth = null,
            [CliArg("include-components", "Whether each node lists its component type names.")] bool includeComponents = true)
        {
            if (depth < 0)
                throw new InvalidUsageException($"'depth' must be 0 or more, got {depth}.");
            var levels = depth ?? int.MaxValue;

            if (root != null && !root.IsEmpty)
            {
                if (!string.IsNullOrEmpty(path))
                    throw new InvalidUsageException("Give either 'path' or 'root', not both.");
                return GetSubtree(cmd, root, levels, includeComponents);
            }

            // Read-only; safe in play mode.
            var scene = string.IsNullOrEmpty(path)
                ? SceneManager.GetActiveScene()
                : FindOpenScene(ResolveScenePath(path));

            if (!scene.IsValid() || !scene.isLoaded)
            {
                cmd.Log.Error(string.IsNullOrEmpty(path)
                    ? "No valid active scene to read."
                    : $"Scene '{path}' is not open.");
                return ExitCode.NotFound;
            }

            var hierarchy = DescribeScene(scene);
            foreach (var go in scene.GetRootGameObjects())
                hierarchy.Roots.Add(BuildNode(go, "/" + go.name, levels, includeComponents));

            cmd.Result.Write(hierarchy);
            return ExitCode.Success;
        }

        private static ExitCode GetSubtree(CommandContext cmd, ObjectRef root, int levels, bool includeComponents)
        {
            var code = GameObjectCommands.TryResolveGameObject(root, "root", out var go, out var error);
            if (code != ExitCode.Success)
            {
                cmd.Log.Error(error);
                return code;
            }

            SceneHierarchy hierarchy;
            if (EditorUtility.IsPersistent(go))
                hierarchy = new SceneHierarchy { AssetPath = AssetDatabase.GetAssetPath(go) };
            else
                hierarchy = DescribeScene(go.scene);

            hierarchy.Roots.Add(BuildNode(go, PathFromRoot(go.transform), levels, includeComponents));
            cmd.Result.Write(hierarchy);
            return ExitCode.Success;
        }

        private static SceneHierarchy DescribeScene(Scene scene) => new SceneHierarchy
        {
            SceneName = scene.name,
            ScenePath = scene.path,
            IsDirty = scene.isDirty,
            IsActive = scene.handle == SceneManager.GetActiveScene().handle
        };

        #endregion

        #region Build settings

        [CliGroupCommand(Group, "Add a scene to the Build Settings scene list (idempotent). Optionally enable it.", Tags = new[] { "scenes", "build/settings" }, Effect = CommandEffect.Additive)]
        internal static ExitCode AddToBuild(CommandContext cmd,
            [CliArg("path", "Scene path to add (authoring-root relative; Assets/ prefix and .unity optional).", Required = true)] string path,
            [CliArg("enabled", "Whether the scene is enabled in the build list.", DefaultValue = true)] bool enabled = true)
        {
            if (RefuseInPlayMode(cmd, CommandNames.SceneAddToBuild))
                return ExitCode.Failed;

            var normalized = ResolveScenePath(path);
            if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(normalized)))
            {
                cmd.Log.Error($"No scene asset at '{normalized}'.");
                return ExitCode.NotFound;
            }

            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            var existing = scenes.FindIndex(s => PathsEqual(s.path, normalized));
            if (existing >= 0)
            {
                // Idempotent: just reconcile the enabled flag.
                if (scenes[existing].enabled != enabled)
                    scenes[existing] = new EditorBuildSettingsScene(normalized, enabled);
            }
            else
            {
                scenes.Add(new EditorBuildSettingsScene(normalized, enabled));
            }

            EditorBuildSettings.scenes = scenes.ToArray();
            cmd.Result.Write(new { path = normalized, enabled, buildIndex = SceneUtility.GetBuildIndexByScenePath(normalized), count = scenes.Count });
            return ExitCode.Success;
        }

        [CliGroupCommand(Group, "Remove a scene from the Build Settings scene list (idempotent).", Tags = new[] { "scenes", "build/settings" }, Effect = CommandEffect.Destructive)]
        internal static ExitCode RemoveFromBuild(CommandContext cmd,
            [CliArg("path", "Scene path to remove (authoring-root relative; Assets/ prefix and .unity optional).", Required = true)] string path)
        {
            if (RefuseInPlayMode(cmd, CommandNames.SceneRemoveFromBuild))
                return ExitCode.Failed;

            var normalized = ResolveScenePath(path);
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            var removed = scenes.RemoveAll(s => PathsEqual(s.path, normalized));
            EditorBuildSettings.scenes = scenes.ToArray();
            cmd.Result.Write(new { path = normalized, removed = removed > 0, count = scenes.Count });
            return ExitCode.Success;
        }

        #endregion

        #region Helpers

        /// <summary>
        /// Refuse a mutating scene op while entering or in play mode, logging why, *before* touching
        /// any state, so the command ends as a clean failure rather than leaving the scene manager
        /// inconsistent. Returns true when the command must stop.
        /// </summary>
        private static bool RefuseInPlayMode(CommandContext cmd, string command)
        {
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                return false;

            cmd.Log.Error(
                $"'{command}' cannot run while the editor is in (or entering) play mode. " +
                $"Exit play mode ({CommandNames.EditorPlaymodeStop}) and retry — no scene state was changed.");
            return true;
        }

        private static bool RefuseSaveAndDiscard(CommandContext cmd, bool save, bool discard)
        {
            if (!(save && discard))
                return false;
            cmd.Log.Error("Pass --save or --discard, not both.");
            return true;
        }

        /// <summary>
        /// Saves or drops the unsaved scenes and prefab changes a scene command would close, which it
        /// would otherwise do without asking. Returns the exit code to stop with, or Success.
        /// </summary>
        private static ExitCode PrepareToReplaceScenes(CommandContext cmd, string command, bool additive, bool save, bool discard)
        {
            var (dirtyScenes, dirtyStage, unsaved) = EditorQuit.CollectUnsaved();

            // An additive open keeps the open scenes but still closes Prefab Mode.
            if (additive)
            {
                dirtyScenes.Clear();
                unsaved = dirtyStage != null ? new List<string> { dirtyStage.assetPath } : new List<string>();
            }

            if (unsaved.Count == 0)
                return ExitCode.Success;

            if (save)
            {
                try
                {
                    EditorQuit.Save(dirtyScenes, dirtyStage, ", or add '--discard' to the command", $"'{command}' did not run.");
                }
                catch (InvalidOperationException ex)
                {
                    cmd.Log.Error(ex.Message);
                    return ExitCode.Failed;
                }
                return ExitCode.Success;
            }

            if (discard)
            {
                // Closing it here, not in the scene change, means no save dialog, and a later failure
                // can't leave its edits marked clean.
                if (dirtyStage != null)
                {
                    dirtyStage.ClearDirtiness();
                    StageUtility.GoToMainStage();
                }
                return ExitCode.Success;
            }

            cmd.Log.Error(
                $"Cannot run '{command}': it would close {string.Join(", ", unsaved)} with unsaved changes. " +
                "Add '--save' to the command to save them first, or '--discard' to drop them — nothing was changed.");
            return ExitCode.Failed;
        }

        /// <summary>
        /// Map the create_scene <c>template</c> argument to a <see cref="NewSceneSetup"/>. "empty"
        /// (or a null/blank value) keeps the historical blank-scene behavior; "default" seeds Unity's
        /// built-in "3D" template (Main Camera tagged MainCamera + Directional Light). Returns false
        /// for an unknown value.
        /// </summary>
        private static bool TryResolveSceneSetup(string template, out NewSceneSetup setup)
        {
            // Treat a null/blank template as the default ("empty") for parity with an omitted argument.
            var value = string.IsNullOrWhiteSpace(template) ? TemplateEmpty : template.Trim();

            setup = NewSceneSetup.EmptyScene;
            if (string.Equals(value, TemplateEmpty, StringComparison.OrdinalIgnoreCase))
                return true;
            if (string.Equals(value, TemplateDefault, StringComparison.OrdinalIgnoreCase))
            {
                setup = NewSceneSetup.DefaultGameObjects;
                return true;
            }

            return false;
        }

        /// <summary>Resolve an agent path through the sandbox and normalize it to a "*.unity" asset path.</summary>
        private static string ResolveScenePath(string path)
        {
            var normalized = ProjectPaths.Resolve(path, out var error);
            if (normalized == null)
                throw new InvalidUsageException(error);

            if (!normalized.EndsWith(SceneExtension, StringComparison.OrdinalIgnoreCase))
                normalized += SceneExtension;

            return normalized;
        }

        /// <summary>Create the scene's parent folder chain if missing (mirrors FolderCommands).</summary>
        private static void EnsureParentFolder(string scenePath)
        {
            var parent = Path.GetDirectoryName(scenePath)?.Replace('\\', '/');
            if (string.IsNullOrEmpty(parent) || AssetDatabase.IsValidFolder(parent))
                return;

            CreateFolderRecursive(parent);
        }

        private static void CreateFolderRecursive(string assetsPath)
        {
            if (AssetDatabase.IsValidFolder(assetsPath))
                return;

            var parent = Path.GetDirectoryName(assetsPath)?.Replace('\\', '/');
            var name = Path.GetFileName(assetsPath);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
                throw new InvalidUsageException($"Invalid folder path '{assetsPath}'.");

            if (!AssetDatabase.IsValidFolder(parent))
                CreateFolderRecursive(parent);

            AssetDatabase.CreateFolder(parent, name);
        }

        /// <summary>Build the canonical identity envelope for a scene asset path.</summary>
        private static AuthoringResult DescribeSceneAsset(string scenePath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath);
            var result = ObjectResolver.Describe(asset) ?? new AuthoringResult { Type = nameof(SceneAsset) };
            result.AssetPath = scenePath;
            return result;
        }

        /// <summary>Enumerate every open scene (loaded or not) by index.</summary>
        private static IEnumerable<Scene> OpenScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                yield return SceneManager.GetSceneAt(i);
        }

        /// <summary>Find an open scene by its (normalized) asset path. Returns an invalid Scene when not open.</summary>
        private static Scene FindOpenScene(string normalizedPath)
        {
            foreach (var scene in OpenScenes())
            {
                if (PathsEqual(scene.path, normalizedPath))
                    return scene;
            }

            return default;
        }

        private static bool PathsEqual(string a, string b) =>
            string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string PathFromRoot(Transform transform)
        {
            var path = "/" + transform.name;
            for (var parent = transform.parent; parent != null; parent = parent.parent)
                path = "/" + parent.name + path;
            return path;
        }

        private static SceneHierarchyNode BuildNode(GameObject go, string hierarchyPath, int levels, bool includeComponents)
        {
            var node = new SceneHierarchyNode
            {
                Name = go.name,
                InstanceId = PipelineUtils.GetObjectId(go),
                HierarchyPath = hierarchyPath,
                ActiveSelf = go.activeSelf
            };

            if (includeComponents)
                node.Components = ComponentNames(go);

            var transform = go.transform;
            if (levels == 0)
            {
                if (transform.childCount > 0)
                    node.ChildCount = transform.childCount;
                return node;
            }

            for (int i = 0; i < transform.childCount; i++)
            {
                var child = transform.GetChild(i).gameObject;
                node.Children.Add(BuildNode(child, hierarchyPath + "/" + child.name, levels - 1, includeComponents));
            }

            return node;
        }

        private static List<string> ComponentNames(GameObject go)
        {
            var components = go.GetComponents<Component>();
            var names = new List<string>(components.Length);
            foreach (var c in components)
            {
                // A missing/broken script serializes as a null component; skip it rather than NRE.
                if (c != null)
                    names.Add(c.GetType().Name);
            }

            return names;
        }

        #endregion
    }
}
