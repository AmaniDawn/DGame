---
uid: project-settings
---
# Project settings commands

Explore commands to manage project-wide settings, such as Audio, Graphics, Physics, Player, Quality, Tags and Layers, and Time settings.

Read and change a representative slice of Unity's project-wide settings (Audio, Graphics, Input, Physics, Player, Quality, Runtime Pipeline, Tags & Layers, Time). Each area is a `settings.<area>` group (`settings.audio`, `settings.graphics`, …) with a `get` and a `set` command. `get` reads the current values into a `ProjectSettingsResponse`, under the same kebab-case keys `set` accepts in its `settings` object, so a value read by `get` can be edited and sent back; `set` mutates them through the shared `confirm`/`dry-run` convention, so `confirm=true` is required to apply and `dry-run=true` previews the change without applying it. Every command in these groups is `MainThreadRequired = true`. On a `set`, omitted fields are left unchanged, and the group is re-read after the write so the response reflects the resulting state. Settings writes are not undoable via Ctrl+Z.

A `ProjectSettingsResponse` is one object:

```json
{
  "group": "time",
  "applied": true,
  "saved": false,
  "dryRun": false,
  "requiresDomainReload": false,
  "requiresReimport": false,
  "changes": ["time-scale 1 -> 2"],
  "values": { "fixed-delta-time": 0.02, "maximum-delta-time": 0.3333333, "time-scale": 2.0 }
}
```

`applied` is true only when a `set` changed the project; `dryRun` marks a preview. `changes` lists each change a `set` made or, on a dry run, would make, such as `"product-name 'Old' -> 'New'"`; `get` and a `set` that changes nothing omit it. `values` is always the state after the call, so on a dry run it still holds the current values. `saved` is false: a `set` changes the setting in the Editor but doesn't write it to `ProjectSettings/`, because saving would also write every other unsaved asset in the project. The change is written by the next project save ([`editor save_project`](scenes.md#editor-save_project), File > Save Project, or quitting the Editor), and a warning on stderr says so. `settings.runtime_pipeline` writes its own settings file at once and reports `saved: true`, unless the change also toggles a build define: defines wait for that save too, so it then reports `saved: false` (`saved` is true only when everything is on disk; the warning says when the settings file was written but the define wasn't). Until the save, anything that reads the settings from disk, such as another Editor or batch-mode process, an external build or the Scene Preview importer, sees the old values, and an Editor crash loses the change: automation that hands off to another process should run `editor save_project` first. `requiresDomainReload` and `requiresReimport` describe the change, so a dry run reports them too. What happened (the change applied, the dry-run preview, "No changes specified") is logged at the `info` level on stderr, not part of the result.

A `set` that can't go ahead writes no result and exits non-zero with the reason on stderr:

| **Exit** | **When** |
| :--- | :--- |
| `InvalidUsage` | No `settings` object; `confirm` missing (and not a dry run); a value out of range or of the wrong kind; a removed field. |
| `NotFound` | The named input axis, or the render pipeline asset reference, doesn't exist. |
| `Failed` | The change threw while being applied; the group couldn't be read; the change is refused in Play Mode (`settings.multiplayer_roles`, `settings.runtime_pipeline`). |

A `get` exits `Failed` when the group can't be read.

### `settings.audio get`
Read project Audio settings (volume, rolloff scale, doppler factor).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.audio set`
Change project Audio settings. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `volume` | No | `–` | Global audio volume (0..1). |
| `rolloff-scale` | No | `–` | Global rolloff scale. |
| `doppler-factor` | No | `–` | Global doppler factor. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`.

### `settings.graphics get`
Read GraphicsSettings (default render pipeline).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.graphics set`
Set the default render pipeline asset. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `render-pipeline-asset` | No | `–` | Reference (path / guid / globalId) to a RenderPipelineAsset to set as the default. Pass an empty reference (`{}`) to select the built-in pipeline; omit to leave unchanged. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`.

### `settings.input get`
Read the legacy Input Manager axes (names and count).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.input set`
Tune a legacy Input Manager axis (sensitivity/gravity/dead) by name. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Axis change. 'axis' selects the axis by name; omitted numeric fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `axis` | Yes | None | Name of the axis to modify, such as `Horizontal`. |
| `sensitivity` | No | `–` | New sensitivity. |
| `gravity` | No | `–` | New gravity. |
| `dead` | No | `–` | New dead-zone size. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`.

### `settings.multiplayer_roles get`
Read Multiplayer Roles settings (enabled, safety-checks, strip-audio, strip-rendering, strip-ui). Unity 6000.6+ only.

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. The Editor's role and per-object roles are in the
[Multiplayer Roles commands](multiplayer-roles.md).

### `settings.multiplayer_roles set`
Change Multiplayer Roles settings. Requires confirm=true; use dry-run to preview. Unity 6000.6+ only.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `enabled` | No | `–` | Enable Multiplayer Roles for the project. Nothing is stripped for any role until they are enabled. |
| `safety-checks` | No | `–` | Warn on entering Play Mode or building about stripped objects that other objects still reference. |
| `strip-audio` | No | `–` | Strip common audio components from the server. |
| `strip-rendering` | no | `–` | Strip common rendering components from the server. |
| `strip-ui` | no | `–` | Strip common UI components from the server. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`. Refused
while in Play Mode, where roles have already been applied.

### `settings.physics get`
Read Physics settings (gravity, solver iterations, bounce threshold).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.physics set`
Change Physics settings. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `gravity-x` | No | `–` | Gravity X component. |
| `gravity-y` | No | `–` | Gravity Y component, such as `-9.81`. |
| `gravity-z` | No | `–` | Gravity Z component. |
| `default-solver-iterations` | No | `–` | Default solver iteration count. |
| `bounce-threshold` | No | `–` | Bounce threshold velocity. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`.

### `settings.player get`
Read PlayerSettings (company/product/version, scripting backend, API level).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.player set`
Change PlayerSettings. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved. Scripting backend / API level changes trigger a domain reload.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `company-name` | No | `–` | Company name. |
| `product-name` | No | `–` | Product name. |
| `bundle-version` | No | `–` | Bundle/application version string. |
| `scripting-backend` | No | `–` | Scripting backend, such as `Mono2x` or `IL2CPP`. Triggers a domain reload. |
| `api-compatibility-level` | No | `–` | API compatibility level, such as `NET_Standard_2_0` or `NET_Unity_4_8`. Triggers a domain reload. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`. Changing `scripting-backend` or `api-compatibility-level` triggers a domain reload (`requiresDomainReload`); scripting-backend / API-level changes are read and written against the active build target.

### `settings.quality get`
Read QualitySettings (current level, level names, vSync, anti-aliasing).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.quality set`
Change QualitySettings. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `level` | No | `–` | Quality level index (see level-names from `settings.quality get`). |
| `vsync-count` | No | `–` | VSync count (0 = off, 1, 2). |
| `anti-aliasing` | No | `–` | MSAA sample count (0, 2, 4, 8). |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`.

### `settings.runtime_pipeline get`
Read Pipeline Runtime settings (enable-in-development-builds, enable-in-release-builds, port, enable-audit-logging, auto-start, max-work-items-per-frame). Reports the settings in effect, falling back to built-in defaults when none have been authored; never creates the settings file. The two toggles are reported for the active build target.

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.runtime_pipeline set`
Change Pipeline Runtime settings. Requires confirm=true; use dry-run to preview.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `enable-in-development-builds` | No | `–` | Compile the Pipeline into development builds. Writes a scripting define symbol for every installed build target, so it triggers a recompile. |
| `enable-in-release-builds` | No | `–` | Compile the Pipeline into release builds. SECURITY WARNING: a release build carrying the Pipeline exposes code execution over a local HTTP server. |
| `port` | No | `–` | HTTP port for the Pipeline server. 0 = auto-assign from range 7900-7999. |
| `enable-audit-logging` | no | `–` | Log every remote request for security auditing. |
| `auto-start` | no | `–` | Start the server automatically when the Player boots (or Play Mode is entered). |
| `max-work-items-per-frame` | no | `–` | Maximum work items the dispatcher processes per frame. |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`. Changing `enable-in-development-builds` or `enable-in-release-builds` triggers a domain reload (`requiresDomainReload`). Refused while in Play Mode — the running driver already loaded its own settings, so a change would silently not apply until the next Play session or build. `port` (0-65535) and `max-work-items-per-frame` (1-50) are rejected outright (exit `InvalidUsage`) if outside these bounds — the same ones the Project Settings page enforces — rather than being clamped or silently applied.

### `settings.tags_layers get`
Read the project's tags and (named) layers.

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.tags_layers set`
Add/remove tags and assign user layer names (index 8-31). Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Tag/layer changes to make (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `add-tags` | No | `–` | Tag names to add. |
| `remove-tags` | No | `–` | Tag names to remove. |
| `set-layers` | No | `–` | User layer assignments (index 8-31); array of layer-assignment objects (fields below). |

`setLayers[]` (layer-assignment) fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `index` | Yes | None | Layer index (8-31 for user layers). |
| `name` | Yes | None | Layer name (empty string clears the slot). |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`. User layers are indices 8-31 (0-7 are reserved).

### `settings.time get`
Read Time settings (fixed-delta-time, maximum-delta-time, time-scale).

No parameters.

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`.

### `settings.time set`
Change Time settings. Requires confirm=true; use dry-run to preview. Not saved to disk until the project is saved.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged (fields below). |
| `confirm` | No | `false` | Apply the change. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields:

| **Field** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `fixed-delta-time` | No | `–` | Fixed timestep in seconds, such as `0.02`. |
| `maximum-delta-time` | No | `–` | Maximum allowed timestep in seconds. |
| `time-scale` | No | `–` | Time scale (1 = real-time). |

**Returns:** `ProjectSettingsResponse`
**Notes:** `MainThreadRequired = true`. `confirm=true` required to apply; supports `dry-run`.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
