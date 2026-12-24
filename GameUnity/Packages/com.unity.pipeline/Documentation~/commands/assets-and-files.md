---
uid: assets-and-files
---
# Asset and file commands

Explore commands to create, import, move, copy, rename, delete, and find project assets.

Commands for creating, importing, moving, copying, renaming, deleting and finding project assets, plus folder and text-file operations. Every agent-supplied project path is funnelled through the authoring-root sandbox (it rejects `../` and out-of-project writes); the one exception is `asset import`'s `source`, an external file that can be anywhere on disk; destructive or overwriting operations require `confirm=true` and support `dry-run`. AssetDatabase create/move/copy/rename/delete are not part of Unity's Undo system.

Each command writes its result to stdout and its errors to stderr. Bad arguments — a path outside the authoring root, an unknown type or platform, an overwrite or delete without `confirm=true` — exit `InvalidUsage`; an asset reference or file that doesn't exist exits `NotFound`; an AssetDatabase operation that fails exits `Failed`. A `dry-run` writes the same result it would on success.

### `asset create`
Create a new ScriptableObject (or other UnityEngine.Object) asset of the given type at a path under the authoring root.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Asset path relative to the authoring root, including extension, such as `Data/Config.asset` or `Materials/Wall.mat`. The Assets/ prefix is optional. |
| `type` | Yes | None | Fully-qualified or short type name to instantiate, such as `UnityEngine.Material` or `MyGame.GameConfig`. Must derive from UnityEngine.Object and be creatable. |
| `shader` | No | `–` | Material-only (ignored otherwise): shader name to assign, such as `Standard` or `Universal Render Pipeline/Lit`. When omitted, defaults to "Universal Render Pipeline/Lit" if a Scriptable Render Pipeline is active, otherwise the built-in "Standard" shader (falling back to "Standard" if URP/Lit is unavailable). |
| `confirm` | No | `false` | Required (true) only when overwriting an existing asset at the path. Ignored when the path is empty. |
| `dry-run` | No | `false` | If true, validate inputs and report what would be created without writing anything. |

**Returns:** `AuthoringResult` of the created asset.
**Fails:** `InvalidUsage` for a path without an extension, a type that doesn't resolve or isn't a creatable `UnityEngine.Object`, an unknown `shader`, or an existing asset without `confirm=true`.
**Notes:** `confirm=true` required to overwrite an existing asset; supports `dry-run`.

### `asset import`
Import an external file, such as a texture, model, or audio clip, into the project by copying it to a path under the authoring root, then importing it.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `source` | Yes | None | Absolute filesystem path to the external file to import. |
| `path` | Yes | None | Destination asset path relative to the authoring root, including extension. The Assets/ prefix is optional. |
| `confirm` | No | `false` | Required (true) only when overwriting an existing asset at the destination path. |
| `dry-run` | no | `false` | If true, validate inputs and report what would be imported without writing anything. |

**Returns:** `AuthoringResult` of the imported asset.
**Fails:** `NotFound` when `source` doesn't exist.
**Notes:** `confirm=true` required to overwrite an existing asset; supports `dry-run`.

### `asset move`
Move (or rename via a new path) an asset to a new location under the authoring root. Preserves the asset's GUID.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `asset` | Yes | None | Reference to the asset to move (path / guid / globalId). |
| `destination` | Yes | None | Destination asset path relative to the authoring root, including extension. The Assets/ prefix is optional. |
| `dry-run` | No | `false` | If true, validate the move (via AssetDatabase.ValidateMoveAsset) without performing it. |

**Returns:** `AuthoringResult` at the destination.
**Fails:** `NotFound` when `asset` doesn't resolve; `InvalidUsage` when Unity refuses the move.
**Notes:** Supports `dry-run`.

### `asset copy`
Copy an asset to a new path under the authoring root. The copy gets a fresh GUID.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `asset` | Yes | None | Reference to the asset to copy (path / guid / globalId). |
| `destination` | Yes | None | Destination asset path relative to the authoring root, including extension. The Assets/ prefix is optional. |
| `confirm` | No | `false` | Required (true) only when overwriting an existing asset at the destination path. |
| `dry-run` | no | `false` | If true, validate inputs and report what would be copied without writing anything. |

**Returns:** `AuthoringResult` of the copy.
**Fails:** `NotFound` when `asset` doesn't resolve.
**Notes:** `confirm=true` required to overwrite an existing asset; supports `dry-run`.

### `asset rename`
Rename an asset in place (keeps it in the same folder, keeps its GUID).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `asset` | Yes | None | Reference to the asset to rename (path / guid / globalId). |
| `new-name` | Yes | None | New file name WITHOUT a folder path. The extension is preserved if omitted. |
| `dry-run` | No | `false` | If true, validate the rename without performing it. |

**Returns:** `AuthoringResult` at the new path.
**Fails:** `NotFound` when `asset` doesn't resolve; `InvalidUsage` when `new-name` is a path or an asset already has that name.
**Notes:** Supports `dry-run`.

### `asset delete`
Delete an asset from the project. Destructive: requires confirm=true.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `asset` | Yes | None | Reference to the asset to delete (path / guid / globalId). |
| `confirm` | No | `false` | Must be true to actually delete. Without it the command refuses (destructive guard). |
| `dry-run` | No | `false` | If true, report the asset that would be deleted without deleting it. |

**Returns:** `AuthoringResult` of the deleted asset, captured before deletion.
**Fails:** `NotFound` when `asset` doesn't resolve; `InvalidUsage` without `confirm=true` (the asset is kept).
**Notes:** Destructive — `confirm=true` required; supports `dry-run`. Not undoable via Unity's Undo.

### `asset find`
Find assets by type and/or name and/or label, returning their path, GUID and type. At least one filter is required.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `type` | No | `–` | Type name to filter by, such as `Material`, `GameObject`, `ScriptableObject`, or `MyGame.GameConfig`. Resolved to a System.Type and matched against each asset's actual main type. |
| `name` | No | `–` | Name substring to filter by (AssetDatabase name filter). |
| `label` | No | `–` | Asset label to filter by (AssetDatabase 'l:' filter). |
| `search-in` | No | `–` | Folder to scope the search to, relative to the authoring root (default: the authoring root). |
| `limit` | no | `200` | Maximum number of results to return (default 200). |

**Returns:** One `AuthoringResult` record per matching asset, with `assetPath`, `guid` and `type` set. Nothing when no asset matches. When more than `limit` assets match it stops at `limit` and logs a warning.
**Fails:** `InvalidUsage` when no filter is given or `type` doesn't resolve.
**Notes:** At least one of `type`, `name`, or `label` is required.

### `asset refresh`
Import changes made to project files on disk (`AssetDatabase.Refresh`). Use it after writing, moving or deleting files outside the Editor, instead of an eval.

No parameters.

**Returns:** `{ compiling }`, true when the refresh started a script compile.
**Notes:** If scripts changed, a compile starts and a successful compile reloads the domain: poll `script recompile_status` until `completed`. A package folder copied into `Packages/` is not registered by a refresh; use `script recompile`.

### `asset set_import_settings`
Set import settings on an asset's AssetImporter, such as a texture's `isReadable`, and re-import it.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `asset` | Yes | None | Reference to the asset whose importer to edit (path / guid / globalId). |
| `settings` | Yes | None | JSON object of importer property/field names to values, for example, {"isReadable": true, "textureType": "NormalMap"}. On a texture at the Default platform, a key the importer doesn't have is looked up on its `TextureImporterSettings`, which reaches sprite settings such as `spriteMeshType`, `spriteAlignment` and `spriteExtrude`. |
| `dry-run` | No | `false` | If true, validate which settings would apply (and which are unknown) without writing or re-importing. |

**Returns:** `SetImportSettingsResult` — `{ assetPath, importerType, platform, applied, unknown }`. Each key in `unknown` (no such member, or a value that doesn't convert) is also logged as a warning.
**Fails:** `NotFound` when `asset` doesn't resolve; `InvalidUsage` for an empty `settings`, an unknown `platform`, a real platform on an importer without per-platform overrides, or when none of the keys can be applied.
**Notes:** Supports `dry-run`. Import settings live in the asset's .meta file and are not part of Unity's Undo system.

### `asset get_import_settings`
Read an asset's import settings, structured by importer type (texture/model/audio), including the default-platform fields and (for textures/audio) one platform override block.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `asset` | Yes | None | Reference to the asset whose importer to read (path / guid / globalId). |
| `platform` | No | `Default` | Platform whose override to read: Default \| Standalone \| iOS \| Android \| WebGL \| tvOS. |
| `importer-type` | No | None | Importer type the asset must have, such as `TextureImporter` or `AssetImporter` (case-insensitive). Fails when it has another. |

**Returns:** `GetImportSettingsResult` — `{ assetPath, importerType, settings, platform, platformOverride, importedWidth, importedHeight }`; `platformOverride` is null for models and non-imported assets. A texture's `settings` include `spriteMeshType`, `spriteAlignment`, `spriteExtrude`, `spriteBorder` (`{ x, y, z, w }`) and `spritePivot` (`{ x, y }`, the custom pivot, which the sprite uses only when `spriteAlignment` is 9, Custom). `importedWidth` and `importedHeight` are the imported texture's size for the active build target, whatever `platform` you pass, after `maxTextureSize` and NPOT scaling; they're left out for anything but a texture, and for a texture with no imported texture (such as after a failed import).
**Fails:** `NotFound` when `asset` doesn't resolve; `InvalidUsage` for an unknown `platform`, an asset under `Assets/` outside the authoring root, or an importer other than `importer-type`.
**Notes:** Reads assets in any package under `Packages/`, registry and git packages included.

### `asset create_folder`
Create a folder under the authoring root (creates intermediate folders).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Folder path relative to the authoring root (default `Assets/`), such as `Gameplay/Enemies` or `Assets/Gameplay/Enemies`. The `Assets/` prefix is optional. |

**Returns:** `AuthoringResult` of the folder.

### `asset read_text`
Read a UTF-8 text file under the authoring root and return its contents.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Text file path relative to the authoring root. The Assets/ prefix is optional. |
| `max-bytes` | No | `1048576` | Reject files larger than this many bytes (default 1048576 = 1 MiB) to avoid huge payloads. |

**Returns:** `ReadTextFileResult` — `{ assetPath, bytes, contents }`.
**Fails:** `NotFound` when there's no file at `path`; `InvalidUsage` when it's larger than `max-bytes`.
**Notes:** `MainThreadRequired = true`.

### `asset write_text`
Write UTF-8 text to a file under the authoring root, then import it. Overwriting an existing file requires confirm=true.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | None | Text file path relative to the authoring root, including extension. The Assets/ prefix is optional. |
| `contents` | Yes | None | The full text content to write (replaces the file). |
| `confirm` | No | `false` | Required (true) only when overwriting an existing file at the path. |
| `dry-run` | no | `false` | If true, validate inputs and report what would be written without writing anything. |

**Returns:** `AuthoringResult` of the written file.
**Fails:** `InvalidUsage` for an existing file without `confirm=true`.
**Notes:** `confirm=true` required to overwrite an existing file; supports `dry-run`. Filesystem writes are not part of Unity's Undo system.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
