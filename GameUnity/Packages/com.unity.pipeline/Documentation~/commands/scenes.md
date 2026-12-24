---
uid: scenes
---
# Scene commands

Explore commands to create, open, save, or inspect scenes, and manage the Build Settings scene list.

Commands for creating, opening, saving and inspecting scenes, controlling the active scene, snapshotting a scene's hierarchy, and managing the Build Settings scene list. Mutating scene operations are blocked while the editor is entering or in play mode (they exit `Failed` with an error on stderr before touching any state); read-only commands are safe in play mode. Every command writes its result to stdout and its errors to stderr; a path outside the authoring root exits `InvalidUsage`.

### `scene create`
Create a new scene and save it to the given path under the authoring root.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Scene path relative to the authoring root (default `Assets/`), such as `Scenes/Level1`. The `Assets/` prefix and the `.unity` extension are optional. |
| `additive` | No | `false` | Open the new scene additively alongside currently open scenes instead of replacing them. |
| `template` | No | `empty` | Initial contents: 'empty' (default) for a blank scene, or 'default' to seed a Main Camera + Directional Light matching Unity's built-in 3D template. |
| `confirm` | No | `false` | Required (true) only when overwriting an existing scene at the path. |
| `dry-run` | No | `false` | If true, validate inputs and report the scene that would be created without writing anything. |
| `save` | No | `false` | Save open scenes and the open prefab that have unsaved changes before replacing them. Fails if a changed scene has never been saved. With `additive`, only the open prefab. |
| `discard` | No | `false` | Replace open scenes and close the open prefab even if they have unsaved changes, dropping those changes. With `additive`, only the open prefab. |

**Returns:** `AuthoringResult` of the saved scene asset (`assetPath`, `guid`, `type`, …). With `dry-run`, the target path, and the existing scene's identity if there is one.
**Fails:** `InvalidUsage` for an unknown `template`, for `--save` with `--discard`, or when a scene already exists at `path` and `confirm` isn't set (nothing is changed); `Failed` in play mode, when the scene can't be saved, or when it would replace scenes or a prefab with unsaved changes and neither `--save` nor `--discard` is passed.
**Notes:** Blocked during Play mode. Refuses to close unsaved work: the error lists the unsaved scenes and prefab, and nothing is changed. It never shows a save dialog. With `additive` the open scenes stay open, but Prefab Mode still closes, so only an unsaved prefab is refused. `dry-run` neither saves nor drops anything.

```
unity command scene create --path Scenes/Level2            # fails and lists the unsaved scenes, if any
unity command scene create --path Scenes/Level2 --save     # saves them, then creates the scene
unity command scene create --path Scenes/Level2 --discard  # drops them
```

### `scene open`
Open an existing scene from the given path.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Scene path relative to the authoring root (default Assets/); the Assets/ prefix and the .unity extension are optional. |
| `additive` | No | `false` | Open additively alongside currently open scenes instead of replacing them. |
| `save` | No | `false` | Save open scenes and the open prefab that have unsaved changes before replacing them. Fails if a changed scene has never been saved. With `additive`, only the open prefab. |
| `discard` | No | `false` | Replace open scenes and close the open prefab even if they have unsaved changes, dropping those changes. With `additive`, only the open prefab. |

**Returns:** `AuthoringResult` of the opened scene asset.
**Fails:** `NotFound` when no scene asset is at `path`; `InvalidUsage` for `--save` with `--discard`; `Failed` in play mode, when it can't be opened, or when it would replace scenes or a prefab with unsaved changes and neither `--save` nor `--discard` is passed.
**Notes:** Blocked during Play mode. Refuses to close unsaved work, as `scene create` does, including an unsaved prefab with `additive`.

### `scene save`
Save an open scene. Saves the active scene when no path is given.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | No | `–` | Path of the open scene to save (authoring-root relative; Assets/ prefix and .unity optional). Omit to save the active scene. |

**Returns:** `AuthoringResult` of the saved scene asset.
**Fails:** `NotFound` when the scene isn't open (or there's no active scene); `Failed` in play mode, for a never-saved (untitled) scene, or when the save fails.
**Notes:** Blocked during Play mode.

### `editor save_all`
Save all open scenes that have unsaved changes.

No parameters.

**Returns:** One record per scene it saved: `{ path }`. Nothing when no open scene had unsaved changes. Logs `Saved N scene(s).` at info level.
**Fails:** `Failed` in play mode, when a dirty scene has never been saved (nothing is saved), or when a save fails.
**Notes:** Blocked during Play mode.

### `editor save_project`
Save every asset and project setting that has unsaved changes, like File > Save Project. This also writes unsaved changes the caller didn't make. Scenes are not saved: use `editor save_all`.

No parameters.

**Returns:** nothing. It logs `Saved the project's unsaved assets and settings.` at the `info` level.
**Notes:** Other commands save only what they change, and `settings.* set` commands don't save at all (see [Project settings commands](project-settings.md)). Run this before another process reads the project from disk, such as a batch-mode Editor or an external build.

### `scene list_open`
List all currently open scenes with their load/active/dirty state.

No parameters.

**Returns:** One record per open scene: `{ name, path, isLoaded, isDirty, isActive, rootCount }`.

### `scene set_active`
Set which open scene is the active scene (new objects are created in the active scene).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Path of an already-open scene to make active (authoring-root relative; Assets/ prefix and .unity optional). |

**Returns:** `AuthoringResult` of the now-active scene asset.
**Fails:** `NotFound` when the scene isn't open; `Failed` in play mode or when it can't be made active.
**Notes:** Blocked during Play mode.

### `scene get_hierarchy`
Return the GameObject tree of an open scene (or the active scene), or of one GameObject in a scene or prefab asset. Each node carries instanceId + hierarchyPath usable by GameObject commands.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | No | `–` | Path of the open scene to snapshot (authoring-root relative; Assets/ prefix and .unity optional). Omit for the active scene. |
| `root` | No | `–` | Handle of a GameObject in an open scene or a prefab asset (or the prefab asset itself) to return the tree of, instead of a whole scene. Can't be given with `path`. |
| `depth` | No | `–` | How many levels of children to return below each root; `0` returns the roots only. Omit for every level. |
| `include-components` | No | `true` | Whether each node lists its component type names. |

**Returns:** `SceneHierarchy` — `{ sceneName, scenePath, isDirty, isActive, assetPath, roots: [node] }`, each node `{ name, instanceId, hierarchyPath, activeSelf, components, childCount, children }`. `instanceId` is a decimal string. Children are in Transform order. With `root`, `roots` holds that GameObject alone. `assetPath` is given only for a prefab asset root, whose nodes' `hierarchyPath` starts at the prefab's root: address them by `instanceId` or by `path` `<assetPath>:<hierarchyPath>`. A `hierarchyPath` resolves to the first match across open scenes, and not at all in Prefab Mode: use `instanceId` when names repeat across scenes or for a prefab open in Prefab Mode. `components` is left out when `include-components` is false, and `childCount` is given only on a node whose children `depth` leaves out.
**Fails:** `NotFound` when the scene isn't open (or there's no active scene) or `root` matches nothing; `InvalidUsage` when both `path` and `root` are given, `depth` is negative, or `root` isn't a GameObject.

### `scene add_to_build`
Add a scene to the Build Settings scene list (idempotent). Optionally enable it.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Scene path to add (authoring-root relative; Assets/ prefix and .unity optional). |
| `enabled` | No | `true` | Whether the scene is enabled in the build list. |

**Returns:** `{ path, enabled, buildIndex, count }` — `count` is the size of the build scene list.
**Fails:** `NotFound` when no scene asset is at `path`; `Failed` in play mode.
**Notes:** Blocked during Play mode.

### `scene remove_from_build`
Remove a scene from the Build Settings scene list (idempotent).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Scene path to remove (authoring-root relative; Assets/ prefix and .unity optional). |

**Returns:** `{ path, removed, count }` — `removed` is false when the scene wasn't in the list.
**Fails:** `Failed` in play mode.
**Notes:** Blocked during Play mode.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
