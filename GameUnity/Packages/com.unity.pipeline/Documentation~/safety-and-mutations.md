---
uid: safety-and-mutations
---
# Safety conventions for mutating commands

Understand the conventions that mutating commands follow so that clients and agents can call them safely.

A mutating command is any command that changes the project. For example, a mutating command writes assets, edits project settings, changes packages, or runs builds. Mutating commands follow shared conventions, so command authors and clients can rely on consistent behavior. For steps to apply these conventions, refer to [Create safe mutating commands](create-safe-mutating-commands.md).

Mutating commands follow these conventions:

- Confirmation before destructive changes: destructive commands require `confirm` and support a `dry-run` preview.
- Undo grouping: scene and object changes revert as a single Undo step.
- Path confinement: caller-supplied asset paths stay inside the authoring root or a writable package.

Command authors can find the helpers for these conventions in the package's `Editor/Authoring/` folder.

## Confirmation before destructive changes

Commands that delete, overwrite, or otherwise permanently change data refuse to run unless the caller passes `confirm`. The `confirm` requirement protects users from losing work by accident. Callers can also pass `dry-run` to preview a change before they apply it.

Each destructive command exposes two boolean `[CliArg]` parameters:

- `confirm`: the caller agrees to the change.
- `dry-run`: the caller wants a preview of the change without applying it.

The package doesn't enforce confirmation for you. Instead, each command checks these two arguments itself and follows the same rules:

| **`dry-run`** | **`confirm`** | **Result** |
| :--- | :--- | :--- |
| `true` | `true` or `false` | The command validates its input, describes the intended change, and writes a preview. It doesn't change anything. |
| `false` | `false` | The command refuses to run. It logs the reason with `cmd.Log.Error` and returns `ExitCode.InvalidUsage`. |
| `false` | `true` | The command performs the change. |

### Commands that don't need confirmation

Commands that only add something, and don't remove or overwrite existing data, don't take `confirm` or `dry-run`. They perform the change directly. For example, `asset create_folder` and `animation.animator add_parameter` don't need confirmation.

## Undo grouping

A command that makes several scene or object changes can use `AuthoringUndoScope` to revert all of them as a single Undo step. When a command creates the scope, the scope increments Unity's current Undo group. When the command disposes of the scope, the scope calls `Undo.CollapseUndoOperations`, which collapses every change the command registered inside it into one named step.

A command registers a change through `Undo.RecordObject`, `Undo.RegisterCreatedObjectUndo`, and similar APIs. Undo support is opt-in: a change that the command doesn't register this way isn't part of the step. For the full pattern and the per-change `Undo` API table, refer to [Creating authoring commands](authoring-commands.md).

Some changes are outside Unity's Undo system, including `AssetDatabase` operations, UPM package changes, project settings, and settings that native assets store. The scope has no effect on these changes, and Ctrl+Z doesn't reverse them. Undo can't clean up a partial write, so commands that make these changes validate their input before they write anything. Their descriptions also say that the change is permanent, such as `Not undoable via Ctrl+Z.`

### Changes in Play mode

Scene commands, such as `gameobject create`, `component add`, and `prefab instantiate`, also work in Play mode. They change the playing scene in the same way as an edit in the **Hierarchy** window: the change lasts until Play mode ends, and Unity doesn't mark the saved scene as dirty.

Leaving Play mode doesn't reverse changes to assets. For example, `prefab apply_overrides` saves the instance's overrides to the prefab asset permanently.

Scene commands usually call `EditorSceneManager.MarkSceneDirty` after they make a change, to mark the scene as having unsaved changes. `MarkSceneDirty` throws an exception in Play mode, so the command would fail even though its change is already in place. To avoid the exception, commands skip the `MarkSceneDirty` call in Play mode. For an example, refer to [Creating authoring commands](authoring-commands.md).

## Path confinement

Asset paths from a caller could point outside the project and let a command read or overwrite unintended files. To prevent unintended writes, commands pass asset paths through `ProjectPaths.Resolve`, which keeps them inside the authoring root (the folder commands write assets to, `Assets` by default) or a writable package.

`ProjectPaths.Resolve` checks each path as follows:

- It normalizes the path into a consistent form.
- It rejects any path that uses `..` to move up out of a folder.
- It confirms that the path is inside one of the allowed locations: the authoring root, which is `Assets` by default, or an embedded or local package under `Packages/`. Registry, Git, and built-in packages are read-only, so it refuses paths inside them.

If the path passes, `ProjectPaths.Resolve` returns it as a project-relative path. Otherwise, it returns `null` along with an `error` string that explains why it refused the path.

You can change the authoring root with the `authoring set_root` command and check its current value with `authoring get_root`. For the full path-handling rules, refer to [Creating authoring commands](authoring-commands.md).

### Parameters that aren't confined

Parameters that name an arbitrary file rather than a project asset aren't confined and accept any path the user can access:

| **Command** | **Parameter** |
| :--- | :--- |
| `asset import` | `source` (the command confines the destination `path`) |
| `capture editor_element`, `capture runtime_element` | `output-path` |
| `diagnostics run_audit` | `output-path` |
| `build run` | `output-path` |
| `script eval`, `script run` | `file` |
| `script.methodreload reload_player` | `filename` |

Unlike `reload_player`, the `script.methodreload reload` command confines its file parameter. It accepts only files under `Assets/` or in a package that the project has loaded.

## Additional resources

- [Custom commands](creating-commands.md)
- [Creating authoring commands](authoring-commands.md)
- [Batch command](commands/batch.md)
- [Create safe mutating commands](create-safe-mutating-commands.md)
