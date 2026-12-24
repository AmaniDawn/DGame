---
uid: build-and-compilation
---
# Build, compilation, and test commands

Explore commands to build the Player, switch the build target, edit build settings or profiles, recompile scripts, and run tests.

These commands drive the build/compile/test dev loop, plus build configuration: triggering Player builds and reading the resulting BuildReport, switching the active build target, enumerating targets, reading/writing EditorUserBuildSettings, and listing, creating, editing and activating Build Profiles. Several commands are asynchronous: trigger the operation, then poll the matching status command (`build status`, `build.target switch_status`, `script recompile_status`, `test status`) until it reports completion. The client must tolerate connection errors during a domain reload (recompile, target switch) or a long blocking build.

The `test` commands need the `com.unity.test-framework` package, version 1.1.33 or later, in the project. Without it, `test list`, `test run` and `test cancel` fail and say so, and `test status` reports `no_tests`.

### `build run`
Trigger an async Player build and report the full BuildReport. Returns immediately (queued) with an operation handle to wait on; poll `build status` until status is 'completed'. Without 'options', it builds with DetailedBuildReport plus the Development Build, Script Debugging and Autoconnect Profiler settings of the Build Settings or active Build Profile. Use dry-run to validate without building.

To build and wait for the result in one call, pass the CLI's `--wait`. It exits non-zero when the build fails:

```
unity command build run --confirm true --output-path Builds/Win/Game.exe --wait
```

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | No | `–` | BuildTarget name, such as `StandaloneWindows64`. Defaults to the active target. Must be installed. |
| `output-path` | No | `–` | Output path (absolute, or relative to the project root). Defaults to the last/auto path. |
| `profile-name` | No | `–` | Build Profile to activate and build with (Unity 6 only). Must be on the active build target; without scenes, its scene list is built. |
| `options` | No | `–` | BuildOptions names, used as given. Omit to use DetailedBuildReport plus the development settings of the Build Settings or the build's Build Profile. |
| `scenes` | No | `–` | Scene asset paths to build, such as `Assets/Scenes/Main.unity`. Defaults to the profile's scene list, or EditorBuildSettings. |
| `confirm` | No | `false` | Acknowledge and run the build; without it the call is refused. Use `dry-run` to validate only. |
| `dry-run` | No | `false` | Validate target/output-path/profile-name/scenes without building; reports the target and scenes the build would use. |

Supported `options` values (case-insensitive): `Development`, `AllowDebugging`, `ConnectWithProfiler`, `EnableHeadlessMode`, `SymlinkSources`, `BuildAdditionalStreamedScenes`, `CleanBuildCache`, `DetailedBuildReport`. Any unrecognized value is a validation error.

**Returns:** `object`: `{ "status": "queued", "buildId", "operation" }`, where `operation` polls `build status --id <buildId>` (refer to [Waiting across a domain reload](wait.md#waiting-across-a-domain-reload)), or `{ "status": "dry_run", "valid": true, "target", "scenes" }` for a dry run that passed validation, with the target and scenes the build would use. The finished build's summary is read via `build status`, and its full report via `build export_status`.
**Notes:** `MainThreadRequired = false`. Async — validates + queues, returns `queued` immediately, then an editor tick runs the (blocking) build; poll `build status` until status is `completed`. Only one build at a time: another build queued or running exits `Failed`. Mutating: gated by the `confirm`/`dry-run` convention — pass `confirm=true` for a real build, or `dry-run=true` to validate target/outputPath/scenes without building (nothing is queued on a dry run or on validation failure). An invalid configuration (dry run or not) and a missing `confirm` exit `InvalidUsage`, with every validation error on stderr; an invalid configuration outside a dry run also sets `build status` to `refused`; an error about an argument is prefixed by its name (`target`, `options`, `scenes`, `output-path`, `profile-name`). While scripts are compiling or have compile errors, the Editor won't start a player build, so either is a validation error: wait for the compile, or fix the errors, then run `build run` again. With no scene list (no `scenes`, and an empty profile or Build Settings list), Unity builds the open scenes, so an untitled open scene is also a validation error: save it to a path, pass `scenes`, or add scenes to the list. A build asks to save open scenes with unsaved changes in a dialog that blocks the Editor, so an open scene or prefab with unsaved changes is also a validation error: save them first (`editor save_all` saves scenes; a scene that has never been saved needs a path first; save the open prefab in Prefab Mode in the Editor). A target with Adaptive Performance enabled, in the project settings or in the Build Profile the build uses, while Player Settings > Frame Timing Stats is off (in the profile's own Player Settings when it has them) is also a validation error outside batchmode, because Adaptive Performance would stop the build on an Editor dialog; if the profile enables it only after the build is queued, the build fails instead. The error is prefixed `profile-name` when only the profile enables it. With `profile-name`, the profile is resolved when the command runs, not when the build starts: without `scenes`, the build uses the profile's scene list (its own list when `override-global-scenes` is on, otherwise the global one), even if the profile is not active yet. A missing profile, `profile-name` on an editor without Build Profiles, a `target` that differs from the profile's platform, and a profile on another build target or standalone subtarget are validation errors: activating such a profile would switch the target inside the build. For another build target, run `build.target switch` first; for another standalone subtarget (Player or Server), switch it from the Build Profiles window, since `build.target switch` takes no subtarget. On a standalone target, a profile that is not active is also refused when the editor cannot read whether it is a Player or a Server profile; activate it from the Build Profiles window first. If the profile cannot be activated when the build starts, the build fails instead of using the current settings.

### `build status`
Status of the current/most recent build: idle | queued | building | completed | refused, or superseded for an id a later build replaced. refused carries the errors and the previous build as lastBuild. Once completed: result, failed, sizes, times, errors and warnings, plus reportPath, the JSON file holding the full BuildReport (files, packedAssets, buildSteps); `build export_status` copies it elsewhere. Retained until the next build.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `id` | No | `–` | The `buildId` a `build run` returned. Reports that build, also after a refused `build run`, or `superseded` when a later build replaced it. |

**Returns:** `object` (the status file, so the command succeeds even when the build it reports failed). `idle` when no build has run; `superseded` with the `buildId` asked for, when `id` names a build that is no longer the most recent; `queued`/`building` (the latter with live `elapsedMs`) while in progress; the build summary when `completed`; `refused` when the last `build run` failed validation and queued nothing. The summary leaves out `files`, `packedAssets` and `buildSteps`, which grow with the build's content, so polling stays cheap on a large project; `reportPath` names the file that holds them.

Fields when `status` is `completed` (the summary has all but `files`, `packedAssets` and `buildSteps`; the full report at `reportPath` has all but `reportPath`):

| **Field** | **Description** |
| :--- | :--- |
| `status` | Always `completed` here. |
| `buildId` | Id returned by the triggering `build run` call. |
| `result` | `Succeeded` \| `Failed` \| `Cancelled` \| `Unknown`. |
| `failed` | `true` unless `result` is `Succeeded`. |
| `platform` | Build target the report is for. |
| `outputPath` | Final output location. |
| `totalSizeBytes` | Total build size in bytes. |
| `buildTimeMs` | Total build duration in milliseconds. |
| `buildStartedAt` / `buildEndedAt` | ISO-8601 UTC timestamps ending in `Z` (omitted when unset). |
| `totalWarnings` / `totalErrors` | Aggregate counts from the report summary. |
| `files` | Output files (path, role, sizeBytes). Present only on success. |
| `packedAssets` | Packed bundles with per-asset breakdown, one entry per serialized object. Present only on success. |
| `buildSteps` | Per-step name, durationMs, depth, and messages. `DetailedBuildReport` adds the detailed steps. |
| `errors` / `warnings` | Build issues, each with `message` and best-effort `file`. |
| `reportPath` | Absolute path of the full report (`Temp/pipeline_build_report.json` in the project). Omitted when the build failed to start, or the report could not be written. |

Fields when `status` is `refused`:

| **Field** | **Description** |
| :--- | :--- |
| `refusedAt` | ISO-8601 time of the refusal. |
| `errors` | The validation errors, each with `message`. |
| `lastBuild` | The status of the build before the refusal, as `build status --id` reports it. Omitted when no build had run. |

```json
{
  "status": "refused",
  "refusedAt": "2026-12-04T20:31:02.1234567Z",
  "errors": [ { "message": "target: Build target 'PS5' is not installed (isInstalled=false in build.target list)." } ],
  "lastBuild": { "status": "completed", "buildId": "build_3f2a9c1e7b40", "result": "Succeeded", "failed": false }
}
```

A build the Editor refuses to start, such as one queued just before a compile started, reports `result` `Failed`, with the reason from the Editor log in `errors`.

**Notes:** `MainThreadRequired = false`. Reads a Temp status file off-thread, so polling keeps working while a build holds the main thread. The status and report files also survive the domain reload a build can incur, so the last report is retained until the next build; queueing a build deletes the previous report.

### `build export_status`
Write the completed build's full report (JSON: the `build status` summary plus files, packedAssets and buildSteps) to output-path, overwriting an existing file. Fails until the build is 'completed'. Destructive: requires confirm=true (use dry-run to preview).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `output-path` | Yes | `–` | Path to write the report to: absolute, or relative to the project root. |
| `confirm` | No | `false` | Write the report, overwriting any file at output-path. Without it the call is refused. |
| `dry-run` | No | `false` | Report what would be written and whether it overwrites a file, without writing. |

**Returns:** `object`: the `build status` summary, with `reportPath` set to the file written (after a refused `build run`, the summary of `lastBuild`); or, for a dry run, `{ "status": "dry_run", "buildId", "outputPath", "overwrites" }`.
**Notes:** `MainThreadRequired = false`, so it works while a build holds the main thread. Exits `Failed`, dry run included, while no build has completed (idle, queued, building) and when the completed build left no report (it failed to start, or the report could not be written); also when the file cannot be written. Gated by the `confirm`/`dry-run` convention: without `confirm` (and not a dry run) it exits `InvalidUsage` and writes nothing. Creates missing parent directories.

### `build.target switch`
Switch the active build target (destructive, long-running: triggers a full reimport + domain reload). Requires confirm=true. Returns immediately; poll `build.target switch_status`.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | `–` | BuildTarget name to switch to (must be installed; see `build.target list`). |
| `confirm` | No | `false` | Apply the switch. Without it the call is refused. |

**Returns:** `object`: `{ "status": "switching", "fromTarget", "toTarget" }`, or `{ "status": "completed", "activeBuildTarget" }` immediately if already on the requested target.
**Notes:** `MainThreadRequired = false`. Async — validates + queues, returns `switching` immediately, then an editor tick performs the (blocking) switch; poll `build.target switch_status` until `completed`. A missing or unknown `target` and a missing `confirm` exit `InvalidUsage`; a target whose build support isn't installed, or a switch already queued or in progress, exits `Failed`. Errors are on stderr. The status file survives the domain reload the switch causes, and is reconciled against the active target on the next load.

### `build.target switch_status`
Status of the last target switch: idle | switching | completed (with success + activeBuildTarget).

No parameters.

**Returns:** `object` (the status file, so the command succeeds even when the switch it reports failed). `idle`, `switching`, or `completed` (with `success` and `activeBuildTarget`, or `errors` on failure).
**Notes:** `MainThreadRequired = false`. Reads a Temp status file off-thread, so it keeps answering while the switch holds the main thread.

### `build.target list`
List the known BuildTarget values with their group and whether build support is installed.

No parameters.

**Returns:** one record per target (`BuildTargetInfo`: `name`, `displayName`, `targetGroup`, `isInstalled`), sorted by group then name. Obsolete and sentinel targets are excluded.
**Notes:** `MainThreadRequired = true`.

### `build get_settings`
Read the current build configuration from EditorUserBuildSettings / EditorBuildSettings.

No parameters.

**Returns:** `object` (`BuildSettingsResult`).

`BuildSettingsResult` fields:

| **Field** | **Description** |
| :--- | :--- |
| `active-build-target` | Active BuildTarget name. |
| `active-build-target-group` | Active BuildTargetGroup name. |
| `development-build` | Whether a Development Player is configured. |
| `allow-debugging` | Whether script debugging is allowed. |
| `connect-with-profiler` | Whether the Profiler auto-connects. |
| `build-scripts-only` | Whether only scripts are built (skip data). |
| `symlink-sources` | Whether runtime/plugin sources are symlinked. |
| `il2cpp-code-generation` | `OptimizeSpeed` \| `OptimizeSize` for the active target. |
| `scenes` | Build Settings scene list (each: `path`, `guid`, `enabled`). |

**Notes:** `MainThreadRequired = true`.

### `build set_settings`
Set mutable EditorUserBuildSettings fields. Does NOT manage scenes (use `scene add_to_build` / `scene remove_from_build`) or switch target (use `build.target switch`). Use dry-run to preview.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `settings` | No | `–` | Fields to change; omitted fields are left unchanged. |
| `confirm` | No | `false` | Apply the changes. Without it the call is refused. |
| `dry-run` | No | `false` | Preview the change without applying it. |

`settings` fields (a structured input DTO; every field is optional — only supplied fields change):

| **Field** | **Description** |
| :--- | :--- |
| `development-build` | Build a Development Player (enables the debugger/profiler). |
| `allow-debugging` | Allow script debugging (only effective with development-build=true). |
| `connect-with-profiler` | Auto-connect the Profiler (only effective with development-build=true). |
| `build-scripts-only` | Build only the scripts (skip data) for faster iteration. |
| `symlink-sources` | Symlink runtime/plugin sources instead of copying (where supported). |
| `il2cpp-code-generation` | IL2CPP code generation for the active target: OptimizeSpeed \| OptimizeSize. |

**Returns:** `object` (`SetBuildSettingsResult`: `dryRun`, `applied` map of fields that changed, `skipped` map of supplied fields that already matched). A count of the changed and unchanged fields is logged at the `info` level.
**Notes:** `MainThreadRequired = true`. Mutating: refused unless `confirm=true` (or `dry-run=true` to preview). Fields already at the requested value are reported under `skipped` rather than re-applied. No `settings` object, a missing `confirm` and an invalid `il2cpp-code-generation` exit `InvalidUsage` with the reason on stderr, and change nothing.

### `build list_profiles`
List Build Profile assets in the project (Unity 6 only). Fails on earlier versions.

No parameters.

**Returns:** one record per profile (`BuildProfileInfo`: `name`, `guid`, `platform`, `isActive`). Exits `Failed` on editors older than Unity 6.
**Notes:** `MainThreadRequired = true`.

### `build list_platforms`
List the platforms a Build Profile can target, with their platform id (Unity 6 only). Use the `displayName` or `id` with `build create_profile`.

| **Parameter** | **Type** | **Description** |
| :--- | :--- | :--- |
| `show-all` | `bool` | Include platforms whose build support module is not installed. Defaults to `false`. |

**Returns:** one record per platform (`BuildPlatformInfo`: `displayName`, `id`, `buildTarget`, `subtarget`, `isInstalled`, `isDerived`). Exits `Failed`, with the reason on stderr, on editors older than Unity 6.
**Notes:** `MainThreadRequired = true`. By default only platforms with build support installed are listed, since those are the only ones `build create_profile` will accept; pass `show-all=true` to see the rest. A Build Profile platform is not the same thing as a `BuildTarget` — Meta Quest, Android XR and Android all report `buildTarget: "Android"`, with the first two flagged `isDerived`. Use `id` to select one unambiguously.

### `build create_profile`
Create a Build Profile asset for a platform (Unity 6 only). Call `build list_platforms` first to get a platform id.

| **Parameter** | **Type** | **Description** |
| :--- | :--- | :--- |
| `name` | `string` | **Required.** Profile name, such as `"Meta Quest"`. A Build Profile is named after its file, so this is also the file name and the name `build run --profile-name` matches. |
| `platform` | `string` | **Required.** Platform id, display name (`"Meta Quest"`) or `BuildTarget` name (`"Android"`). |
| `subtarget` | `string` | Standalone only: `Player` \| `Server`. Disambiguates desktop platforms; ignored for platforms that have no Player/Server split. |
| `folder` | `string` | Folder to create the profile in. Defaults to `Assets/Settings/Build Profiles`. The file is always `<folder>/<name>.asset`. |
| `activate` | `bool` | Make the new profile the active Build Profile after creating it. Defaults to `false`. Only allowed when the profile's platform uses the editor's active build target: activating another target would switch it, so switch first with `build.target switch`. |
| `confirm` | `bool` | Required (true) only when overwriting an existing profile of the same name in the folder. |
| `dry-run` | `bool` | Validate the name, platform and folder and report what would be created, without writing anything. |

**Returns:** `object` (`CreateBuildProfileResult`: `dryRun`, `assetPath`, `platform`, `profile` (omitted on a dry run), `activated`). Exits `Failed` on editors older than Unity 6; a refused argument exits `InvalidUsage`. What was created (or would be, on a dry run) is logged at the `info` level.
**Notes:** `MainThreadRequired = true`. `platform` is resolved as id, then exact display name, then `BuildTarget` name — the last of which only matches a non-derived platform, so `"Android"` never selects Meta Quest. Refuses a platform whose build support module is not installed, since the resulting profile would be unusable. A `name` the command cannot use is refused rather than rewritten: one containing `/` or `\` (on every host, since either would put the profile in a subfolder), one containing a character this host cannot put in a file name, and a location Unity does not import (a name starting with a dot, or a folder inside the project starting with a dot or ending in `~`). Whether a name also works on the team's other operating systems — Windows reserved names such as `CON`, or characters only Windows refuses — is the caller's choice, as it is in the Build Profiles window. A name already used by a profile in another folder is refused, because `build --profile-name` matches by name. With `confirm=true`, an existing profile is overwritten in place, and keeps its GUID, so references to it — including the active-profile setting — stay valid. The overwrite sets only the platform: a profile that already targets it is left unchanged, and one changed to another platform keeps its scene list, `override-global-scenes` setting and scripting defines, while its old platform's own settings and its player-settings override are reset. To reset a profile, delete it with `asset delete` and create it again. Overwriting the active profile with a different platform is refused, since the in-place copy would skip the build-target switch; a non-profile asset at the path is never overwritten, nor is a file there that Unity cannot load (corrupt, or not imported yet) — it is refused rather than created around under another name. On a Unity 6 editor whose internal Build Profile API has changed, `build list_platforms` and `build create_profile` exit `Failed` naming the missing members, rather than an empty or wrong platform list. `activate=true` for a profile on another build target (or another standalone subtarget) is refused, because activating it would perform a full reimport and domain reload inside the create; switch with `build.target switch` first (confirm-gated, polled with `build.target switch_status`), then create with `activate=true`. A derived platform on the active target, such as Meta Quest on an Android project, activates without a switch. If activation itself fails after the profile is written, the command still succeeds and reports `activated: false`, with the reason as a warning on stderr. Missing parent folders are created. To build with the new profile without activating it, pass `build --profile-name`; to activate an existing profile without building, use `build activate_profile`.

### `build set_profile`
Edit an existing Build Profile's scene list and scripting defines (Unity 6 only). Every setting is optional; only the ones supplied change. The platform cannot be changed here: recreate the profile with `build create_profile` and `confirm=true`.

| **Parameter** | **Type** | **Description** |
| :--- | :--- | :--- |
| `name` | `string` | **Required.** Name of the profile to edit (see `build list_profiles`). |
| `folder` | `string` | Folder holding the profile. Only needed when several profiles share the name. |
| `override-global-scenes` | `bool?` | Build with the profile's own scene list instead of the global Build Settings list. Omit to leave unchanged. |
| `scenes` | `string[]` | Scene asset paths in build order, replacing the profile's scene list; all are enabled. An empty list clears it. Omit to leave unchanged. |
| `scripting-defines` | `string[]` | Scripting define symbols replacing the profile's own. An empty list clears them. Omit to leave unchanged. |
| `confirm` | `bool` | Accepted for parity; not required, since the edit is undoable. |
| `dry-run` | `bool` | Validate the changes and report what would change, without writing anything. |

From the CLI, pass lists as JSON: `unity command build set_profile --name "Meta Quest" --scripting-defines '["QUEST","DEBUG_OVERLAY"]' --override-global-scenes true`.

**Returns:** `object` (`EditBuildProfileResult`: `dryRun`, `assetPath`, `profile`, `applied` map of settings that changed, `skipped` map of supplied settings that already matched). Exits `Failed` on editors older than Unity 6; a refused argument exits `InvalidUsage`.
**Notes:** `MainThreadRequired = true`. Every supplied value is validated before anything is written, so one bad value leaves the profile untouched: scene paths must be scene assets anywhere in the project, `Packages/` included, like `build --scenes` — a scene in the list is only referenced, so the authoring root does not confine it (bare paths still resolve against the root, and the `.unity` extension is optional) — and a rejected path names its reason, and defines must be valid C# preprocessor symbols. A name shared by several profiles is refused until `folder` picks one. The profile itself is what the command writes, so it must lie under the authoring root, however it was found. The edit is saved to the asset and reverts as a single Undo step; undo and redo are saved too — including an undo of a `batch` that edited several profiles in one step — so the file on disk always matches what the editor shows. In a transactional `batch` the command is refused, since its disk write is outside Undo. A warning on stderr points out a scene list that builds will ignore because `override-global-scenes` is off, and defines changed on the active profile, which alter script compilation. Platform settings and the player-settings override are not editable: Unity keeps them internal.

### `build activate_profile`
Make a Build Profile the active one, without building (Unity 6 only). Refused when activating it would switch the build target, which `build.target switch` switches first, or the standalone subtarget, which only the Build Profiles window switches.

| **Parameter** | **Type** | **Description** |
| :--- | :--- | :--- |
| `profile` | `string` | **Required.** Build Profile asset path, such as the `assetPath` that `build create_profile` returns, or a name from `build list_profiles`. |
| `dry-run` | `bool` | Check that the profile can be activated and report it, without activating it. |

**Returns:** `object` (`ActivateBuildProfileResult`: `dryRun`, `assetPath`, `profile`, `activated`, which is `true` only when this call made the profile active). Exits `Failed` on editors older than Unity 6.
**Notes:** `MainThreadRequired = true`. `profile` is looked up as an asset path, then as a name, as the multiplayer role commands look one up; a name several profiles share is refused (`InvalidUsage`, listing their paths) until the asset path picks one, and a profile that doesn't exist exits `NotFound`. Activating a profile writes nothing to it, so the authoring root doesn't confine it. Like `build run --profile-name`, it refuses (`InvalidUsage`) a profile on another build target, which `build.target switch` switches to first, a profile on the other standalone subtarget (Player or Server), which only the Build Profiles window switches, and, on a Standalone target, an inactive profile whose Player or Server subtarget the editor cannot read. An already-active profile succeeds with `activated: false`. If Unity refuses the activation, the command exits `Failed` with Unity's reason. When the new profile's scripting defines differ from the previously active profile's, scripts recompile, and a warning on stderr says to check `script recompile_status`.

### `script recompile`
Force a script recompile (works while unfocused/minimized). Poll `script recompile_status` for completion.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `focus` | No | `false` | Bring the Editor to the foreground before compiling. |

**Returns:** `{ status, operation }` — `status` is `compiling` (a compile started), `resolving` (new packages are being registered first), `up_to_date` (nothing needed recompiling) or `failed`. With `compiling` and `resolving`, `operation` names the status command to poll and the recompile's `id`; for more information, refer to [Waiting across a domain reload](wait.md#waiting-across-a-domain-reload). What happened is logged at the `info` level.
**Notes:** `MainThreadRequired = true`. Async — poll `script recompile_status --id <id>` until status is `completed`, `up_to_date` or `superseded`. A successful compile triggers a domain reload, so the triggering request cannot stay open. When nothing needed recompiling but scripts still have compile errors, it writes `{ "status": "failed" }` and exits `Failed` (6), pointing to `console get` on stderr. In play mode, when **Preferences > General > Script Changes While Playing** is **Recompile After Finished Playing**, Unity compiles only once play mode exits: the command refuses at once with exit `Failed` (6) and changes nothing. Exit play mode with `editor.playmode stop` first.

A package folder copied into `Packages/` is registered too: when one is not yet known to the Package Manager, the command resolves packages first (status `resolving`) and compiles once the package is registered, so no separate `package resolve` is needed. If the package can't be registered, for example because its `package.json` is malformed, `script recompile_status` reports `completed` with `failed=true` and the Package Manager's error. Later recompiles then compile as usual, with a warning naming the skipped folders, and don't try again until a new package folder is added or removed, or one's `package.json` changes. A recompile called while a resolve is still pending replies `resolving` again and starts nothing new.

### `script recompile_status`
Get the status of the last recompile: idle | triggered | compiling | reloading | completed | up_to_date, or superseded for an id a later compile replaced.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `id` | No | `–` | The `id` a `script recompile` returned. Reports that recompile, or `superseded` when a later one replaced it. |

```bash
unity command script recompile_status --id 63cb2e15f8fb42a591645db5b3c66671
```

**Returns:** `{ status, id, failed, errors, compilationFailed, generation, updatedUtc }`. It exits `Success` whatever the status: read `failed` and `errors` for the outcome of the compile.
**Notes:** `MainThreadRequired = false`. A successful compile reads `reloading` until the domain reload that follows it is over, so `completed` means the Editor serves commands again. If no reload follows within 30 seconds, as when the compile changed no assembly, it reads `completed`. While assembly reloads are locked it keeps reading `reloading`, since unlocking them runs the reload. A failed compile suppresses the reload and reads `completed` with `failed=true` at once. An assembly definition error that stops the compile, such as a duplicate assembly name or a reference cycle, also reads `completed` with `failed=true`, and `errors` holds Unity's message, which names the `.asmdef` file.

### `test list`
List all available tests (EditMode and/or PlayMode) without running them.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `mode` | No | `all` | Test mode: `all`, `editor`, or `playmode`. |

**Returns:** one record per test: `{ FullName, Mode, Assembly, Categories, Explicit }`. How many were found is logged at the `info` level. An unknown `mode` exits `InvalidUsage` (2).
**Notes:** `MainThreadRequired = true`.

### `test run`
Execute Unity tests with filtering options.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `mode` | No | `editor` | Test mode: `editor`, `playmode`, or `all`. `playmode` and `all` need `async-tests`. |
| `filter` | No | `–` | Test name filter pattern (case-insensitive partial match). One filter per run: `\|` and other characters are matched literally. |
| `filter-type` | No | `TestName` | One of `TestName`, `Assembly`, `Category` (case-insensitive). Any other value is rejected. |
| `include-explicit` | No | `false` | Include tests marked with [Explicit] attribute |
| `async-tests` | No | `false` | Start the run and return at once with no results; poll `test status` for them |
| `timeout` | No | `600` | Test execution timeout in seconds |
| `save` | No | `false` | Save open scenes and the open prefab with unsaved changes, and close Prefab Mode, before the run. Saving scenes also writes the project's other unsaved assets. Fails if a changed scene has never been saved. |

```bash
unity command test run --mode editor --filter-type category --filter Smoke
```

A run succeeds only when at least one test ran and none failed. Skipped and inconclusive tests don't fail it.

| **Exit** | **Outcome** |
| :--- | :--- |
| 0 | All tests that ran passed |
| 2 | Invalid arguments, including a synchronous `mode playmode` or `mode all`, or no tests matched the filter in any mode, sync or async, or, without `save`, an open scene or prefab has unsaved changes or Prefab Mode is open |
| 6 | Tests failed (the message lists them), or the run errored, or it ran none of the tests it selected |
| 14 | The run timed out (6 over HTTP) |

**Returns:** one record per test that ran: `{ fullName, status, duration, message, stackTrace }`, written on failure too. The summary (passed, failed, skipped, duration) is logged at the `info` level; why a run failed, including the failed tests' names and the message and stack trace of each of the first 10, is logged as an error, so a client that drops a failed command's result still shows them. An async run writes no records and exits 0 once the run has started: it returns `{ operation }`, which names `test status --id <id>` as the command to poll for the results.
**Notes:** `MainThreadRequired = true`. Synchronous by default: it returns when the run ends, with every result. With `async-tests=true` it returns as soon as the run starts — poll `test status` for results. Entering play mode reloads the domain, which drops the request, so `mode playmode` and `mode all` run only with `async-tests=true`. An async `mode all` run is one run: the EditMode tests, then the PlayMode tests, even when EditMode tests failed. `test status` reports it running until both are done, then reports their combined summary and results. A test that recompiles scripts or reloads the domain drops a synchronous run's request, so its results are lost and `test status` reports the run as interrupted; run such tests with `async-tests=true`. A filter that matches no test is refused before anything else: nothing is saved and a run in progress is not cancelled. Before a run, the Test Framework asks to save open scenes with unsaved changes, in a dialog that blocks the Editor. It also closes Prefab Mode and, after the run, puts the prefab file back as it was, even when its changes were saved. So `test run` never starts a run while a scene or the open prefab has unsaved changes, or while Prefab Mode is open: without `save` it fails at once and says why, and with `save` it saves the changes and closes Prefab Mode first. Like Unity's own Save, saving scenes also writes every other asset with unsaved changes. A scene that has never been saved can't be saved this way; save it to a path first. Nothing is saved without `save`.

### `test status`
Get status of running async test execution.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `detail` | No | `full` | `full` for every test's result; `failures` for only the failed tests' results; `summary` for the counts and no per-test results. |
| `id` | No | `–` | The `id` an asynchronous `test run` returned. Reports that run, or `superseded` when a later run replaced it. |

**Returns:** the run's status payload with its `id`, or `{"status":"no_tests"}` when no run is in progress. With `id`, `{"status":"superseded","id":...}` when a later run replaced that one; its results are gone. It is written whatever the exit code; why a finished run failed is logged as an error.
**Notes:** `MainThreadRequired = false`. Immediate: it answers at once while another command runs. A poll for a finished run fails with the `test run` exit codes when tests failed or none matched, and its error names the failed tests and gives the message and stack trace of each of the first 10, whatever the `detail`; an errored run exits 6, and a cancelled run exits 130. The `summary` has `selected`, how many tests the run selected. A run that selected tests but ran none, or an `all` run whose PlayMode half did, reads `error`, keeping its summary and results, and exits 6: the message says the Test Framework's test assembly cache, not the project, is the likely cause. `detail` trims only the finished run's `results` list, whether the run passed or failed; `summary` is kept at every level. Pass `--detail failures` to read the failed tests' messages and stack traces without every other result, or `--detail summary` to keep polling a large suite cheap. With the default `full`, a failed poll of a large suite returns every result. Any other value is refused.

### `test cancel`
Cancel running test execution.

No parameters.

**Returns:** `{ status }` — `cancelled`, or `no_tests` when no run was in progress (which still succeeds).
**Notes:** `MainThreadRequired = true`. Stops the run in the Test Framework, including one a domain reload interrupted; the remaining tests don't run. Starting a new `test run`, or a synchronous run timing out, stops the previous run the same way.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
