---
uid: prefabs
---
# Prefab commands

Commands covering the prefab lifecycle an agent needs to build content procedurally: saving a configured GameObject as a prefab asset, instantiating it into a scene, deriving a variant, applying/reverting instance overrides, unpacking, and editing prefab contents through the prefab stage. Asset paths are sandboxed to the authoring root; scene-side mutations are Undo-able except `prefab unpack`, but prefab asset writes are AssetDatabase operations and are not part of Unity's Undo system.

Each command writes one `AuthoringResult` (`globalId`, `assetPath`, `guid`, `instanceId`, `hierarchyPath`, `type`) to stdout and its errors to stderr. A reference that doesn't resolve exits `NotFound`; a reference to the wrong kind of object (not a GameObject, not a prefab asset, not part of a prefab instance) or a path outside the authoring root exits `InvalidUsage`; a Unity operation that fails exits `Failed`.

### `prefab create`
Save a GameObject as a prefab asset at a project path; the source becomes a connected instance.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `source` | Yes | None | Reference to the source GameObject to save as a prefab (globalId/path/guid/instanceId/hierarchyPath). |
| `path` | Yes | None | Prefab asset path relative to the authoring root, such as `Prefabs/Enemy` or `Prefabs/Enemy.prefab`. The `Assets/` prefix is optional, and the `.prefab` extension is added if missing. |

**Returns:** `AuthoringResult` of the saved prefab asset.
**Notes:** Scene-side effects are Undo-able; the prefab asset write is not undoable.

### `prefab instantiate`
Instantiate a prefab asset into a loaded scene and return the created instance.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `prefab` | Yes | None | Reference to the prefab asset to instantiate (path/guid/globalId). |
| `scene-path` | No | `–` | Optional path of a loaded scene to instantiate into; defaults to the active scene. |
| `name` | No | `–` | Optional name for the created instance; defaults to the prefab name. |

**Returns:** `AuthoringResult` of the scene instance (with `instanceId` and `hierarchyPath`).
**Fails:** `NotFound` when no loaded scene matches `scene-path`.
**Notes:** Undo-able.

### `prefab create_variant`
Create a prefab variant asset that inherits from a base prefab.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `base` | Yes | None | Reference to the base prefab asset (path/guid/globalId). |
| `path` | Yes | None | Variant prefab asset path relative to the authoring root (.prefab added if missing). |

**Returns:** `AuthoringResult` of the variant asset.
**Notes:** Prefab asset write is not undoable.

### `prefab apply_overrides`
Apply a prefab instance's overrides back to its source prefab asset.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `instance` | Yes | None | Reference to a prefab instance GameObject in a scene (instanceId/hierarchyPath/globalId). |

**Returns:** `AuthoringResult` of the source prefab asset.
**Notes:** Scene-side effects are Undo-able; the asset write is not, and in Play Mode it outlives Play Mode. The instance's source prefab asset must live under the authoring root.

### `prefab revert_overrides`
Revert a prefab instance's overrides so it matches its source prefab asset.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `instance` | Yes | None | Reference to a prefab instance GameObject in a scene (instanceId/hierarchyPath/globalId). |

**Returns:** `AuthoringResult` of the instance root.
**Notes:** Undo-able.

### `prefab unpack`
Unpack a prefab instance into plain GameObjects (outermost level or completely).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `instance` | Yes | None | Reference to a prefab instance GameObject in a scene (instanceId/hierarchyPath/globalId). |
| `completely` | No | `false` | If true, unpack all nested prefab levels (Completely); if false, only the outermost level (OutermostRoot). |

**Returns:** `AuthoringResult` of the unpacked root.
**Notes:** Not undoable: Unity records no Undo for the unpack, so a transactional `job batch` refuses it.

### `prefab save_contents`
Open a prefab asset in an isolated prefab stage, apply a declarative edit, and save it back (nested-prefab safe).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `prefab` | Yes | None | Reference to the prefab asset to edit (path/guid/globalId). |
| `rename-child` | No | `–` | Optional child name to rename, as a relative path under the root, such as `Body/Head`. |
| `new-name` | No | `–` | New name for the child identified by rename-child. |
| `set-active-child` | No | `–` | Optional child name (relative path under the root) whose active state to set. |
| `active` | No | `true` | Active state to apply when set-active-child is provided. |

**Returns:** `AuthoringResult` of the edited prefab asset.
**Fails:** `InvalidUsage` when `rename-child` is given without `new-name`; `NotFound` when a named child doesn't exist (nothing is saved).
**Notes:** Prefab asset write (prefab-stage save) is not part of Unity's Undo system. The prefab asset must live under the authoring root.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
