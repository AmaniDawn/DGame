# Changelog

All notable changes to this package will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.2.0] - 2026-12-18

### Added

- [AUTHAPI-156] A Report command failures page: what a command's errors say, and where it catches exceptions.
- [UUM-157630] The Editor and Player advertise the `instanceId.string` capability.
- [UUM-164273] `runtime simulate_pointer` returns `Hits`, what the event reaches, and warns when a click reaches nothing.
- [UUM-164273] `capture game_view` reports the Game view's size as `gameViewWidth` and `gameViewHeight`.
- [UUM-165429] `build activate_profile` command, which activates a Build Profile without building.
- Support for glTFast 7 in the glTF-Binary previews, alongside glTFast 6.

### Changed

- [AUTHAPI-237] The `unity-pipeline` skill steers agents to the Input System and says how to fix an Input Manager-only project.
- [DOCATT-11520] The Connectivity content is split into concept, task, and reference pages that follow the documentation style guide.
- [UUM-157630] Command results give an object's `instanceId` as a decimal string on every Unity version, not a number.
- [UUM-163293] Without `auto-import`, a `script eval` error for a type, name or extension method that is not found names the namespace that declares it.
- [UUM-165429] `build create_profile` with confirm keeps the profile's scenes and scripting defines; a same-platform overwrite changes nothing.
- [AUTHAPI-202] Breaking: Unity.Pipeline.IlInterpreter and Unity.Pipeline.ScenePreview are no longer auto-referenced; scripts that use them need an assembly definition that references them.
- [AUTHAPI-202] Breaking: com.unity.test-framework is no longer a dependency; the test commands need it in the project.

### Removed

- [AUTHAPI-124] Settings from Pipeline 0.x are no longer migrated; upgrade a 0.x project through 1.0.x or 1.1.x first. A leftover EditorPipelineManager.asset now shows as a missing script.

### Fixed

- [UUM-164276] --json, --verbose and --omit-nulls take a following true or false instead of passing it to the command, and --json=… no longer reaches a parameter named json.
- [UUM-165428] `console get` no longer lists compile errors and warnings that a later compile removed from the Console.
- [UUM-164453] Field labels on the Pipeline Editor settings page are no longer cut off.
- [UUM-165427] `script recompile_status` lists assembly definition errors that stop a compile, with their file.
- [UUM-165421] A second PlayMode test run without a domain reload no longer finds 0 tests.
- [UUM-163290] `settings.* set` with `dry-run` lists the changes it would make, in a new `changes` field.
- [UUM-163296] Docs no longer tell users to test commands with CommandRun, which isn't shipped.
- [UUM-157058] A `hierarchyPath` now resolves to an object in the prefab open in Prefab Mode, and `gameobject find` lists its contents.
- [UUM-163280] `test run` refuses an asynchronous run whose filter matches no test, as it does a synchronous one.
- [UUM-165419] `--format tsv` warns when it leaves out a field that holds an object or a list.
- [UUM-163291] Command listings name the keys of structured arguments such as `settings`, and an unknown key names the accepted ones.
- [UUM-165423] `build run` without `options` follows the Development Build, Script Debugging and Autoconnect Profiler settings.
- [UUM-165426] `job batch` warns and names the operations whose results it truncated.
- [UUM-163298] Unity.Pipeline.Attributes.dll is left out of a Player build when no assembly in it references it.
- [UUM-157630] JSON readers no longer round an object's `instanceId` above 2^53 in command results.
- [UUM-163169] Device development players no longer start the runtime server or write its port file.
- [UUM-164274] `component set_field` and `component get_fields` support whole Vector2Int, Vector3Int, RectInt, BoundsInt, LayerMask, RenderingLayerMask, Hash128 and char values.
- [UUM-165420] `job batch` lists the `result-fields` paths and keys that select nothing, and warns about them.
- [UUM-164277] The `build run` error for an untitled open scene with no scene list says to save the scene.
- [DCME-1566] Reloaded `[MethodReload]` methods that return an enum return the enum, not its underlying integer.
- [DCME-1566] Expression-bodied `[MethodReload]` methods are reloaded instead of skipped.
- [DCME-1566] A reload that changes a method's return type is reported as not applied instead of failing on every call.
- [DCME-1566] `[MethodReload]` methods with a `ref` return get the MR023 warning and are skipped by a reload.
- Passing a `ulong`-based enum into the IL interpreter no longer throws an OverflowException.
- [DCME-1566] `[MethodReload]` methods that return or take a public nested type are reloaded instead of failing to compile.
- Interpreted code no longer mistakes a nested type for another type with the same name, such as `UnityEngine.Space`.
- [UUM-163293] `script eval --auto-import` adds the `using` for a missing extension method, such as UI Toolkit's `Q<T>()`.
- [UUM-167404] A failed test run, or a test status poll of one, gives each failed test's message and stack trace in its error.
- [UUM-163286] `editor.playmode start` imports assets changed on disk before entering Play mode.
- [UUM-164273] `runtime simulate_pointer` now clicks UI Toolkit panels in an unfocused Editor before Unity 7.0.
- [UUM-163295] The docs say a `[CliArg]` parameter is required only when it sets `Required = true`.
- [UUM-167524] A development player with the runtime server no longer allocates GC memory on idle frames.
- [UUM-167401] Method reload fails, naming the asmdef to fix, for a `[MethodReload]` method whose assembly doesn't reference `Unity.Pipeline`.
- The package compiles again on Unity 6000.2 and 7000.1.
- The package no longer fails to compile on Unity 7000.1 in projects without the IMGUI module.

## [1.1.0] - 2026-12-09

### Added

- [AUTHAPI-103] `asset refresh` imports changes made to project files on disk.
- [CLI-249] `terrain measure`, `terrain snapshot`, `terrain list_snapshots`, `terrain restore` and `terrain delete_snapshots` commands to check terrain edits and put part of a terrain back (Unity 7000.0.0a12 and later).
- [UUM-160700] An `editor save_project` command saves all unsaved assets and project settings.
- `editor get_bug_report_args` returns the launch arguments the Editor passes to the Unity Bug Reporter.
- [UUM-161785] `build export_status` writes the finished build's full report to a file.
- [AUTHAPI-149] A editor skill_info command reports whether the unity-pipeline agent skill is installed and how to install it.
- [DOCATT-11457] A page that explains how to create safe mutating commands.
- [EAD-2641] An on-demand importer that exports a prefab, model, material or texture as a single glTF-Binary (.glb) 3D preview when the glTFast package is installed.
- [DOCATT-11458] A page that explains how to connect to the Unity Editor or a development Player from the command line.
- `editor.playmode set_player_role` sets the Multiplayer Role a Play Mode Scenario player runs as, such as the Main Editor as the server.
- [DOCATT-11459] A page that explains how to run the Pipeline server in a development build.
- [COPT-4008] `profiler_record` stops after `stall-seconds` without a new frame and keeps Editor auto-tick on while recording.
- [AUTHAPI-162] test run --playmode can actually wait on all tests.
- [AUTHAPI-161] script recompile --wait : can wait for actual recompilation.
- [AUTHAPI-113] Add Package (or any package operation) can wait on the operation and domain reload.
- [AUTHAPI-156] Public InvalidUsageException: a command throws it to exit with InvalidUsage.
- [AUTHAPI-165] reports if the editor is in focus..
- [AUTHAPI-117] editor status reports if the scene is dirty.
- [UUM-157053] Commands can declare `Revertible = true` to say Undo can take back every change they make.
- [UUM-157056] `asset get_import_settings` takes `importer-type`, which fails when the asset has another importer.
- [UUM-157057] `scene get_hierarchy` takes `root` (a scene GameObject or prefab asset), `depth` and `include-components`.

### Changed

- Multiple doc files to fix formatting issues.
- [UUM-160700] Project settings `set` commands no longer save to disk; the result reports `saved` and warns until the project is saved.
- [UUM-161785] `build status` returns a summary of a finished build and the path of its full report, instead of the whole report.
- [AUTHAPI-147] The documentation now states that shipped commands and their parameters stay stable until the next major version.
- [EAD-2641] 2D asset previews of prefabs and materials are produced faster.
- [UUM-162523] A command that times out while a modal dialog is open says the Editor is waiting for user input and names the dialog.
- `editor.playmode list_players` reports each player's Multiplayer Role.
- [UUM-150908] multiplayer.role set_game_object and set_component are refused in Play Mode.
- [UUM-157052] `component set_field` and `component set_properties` refuse an asset or prefab outside the authoring root.
- [UUM-157052] A transactional `job batch` refuses `component set_field` and `component set_properties` on an asset or prefab target.
- [DOCATT-11789] The Creating commands page is now a Custom commands section with separate concept, task, and reference pages.
- [AUTHAPI-183] The unity-pipeline agent skill ships with the package, so the Unity CLI can install the version that matches it.
- [EAD-2702] In artifact-service mode, the Editor requests 2D and 3D previews only for asset types they can be made for.
- [AUTHAPI-156] An unexpected exception thrown by a command is reported with its type and stack trace.
- [UUM-157053] A transactional `job batch` refuses commands that are neither read-only nor declared `Revertible`, including third-party commands.
- [DOCATT-11519] The Safety and mutations page now explains the conventions that mutating commands follow, and follows the documentation style guide.
- [DOCATT-11518] The Runtime connection follows the documentation style guide.
- [UUM-157057] An object path `<asset>:/<root name>/...` counts from the prefab's root, even when a child is named like the root.
- `script.methodreload reload_player` is asynchronous and can no longer run inside `job batch`.

### Deprecated

- [AUTHAPI-156] An ArgumentException thrown by a command exits with InvalidUsage until the next major version, then with Failed.

### Fixed

- The Editor now writes its port file on Unity 6000.5, so the CLI can connect to it again.
- [UUM-160701] `test run` no longer hangs on a save prompt or reverts an open prefab: it fails at once on unsaved scenes or Prefab Mode, or saves them first with `--save`.
- [UUM-153629] `script recompile` now registers a package folder copied into `Packages/`, so no separate package resolve is needed.
- [UUM-160700] Commands that write an asset no longer save the project's other unsaved changes.
- `profiler_record` keeps GPU profiling on when recording a connected Player.
- [UUM-162148] Ensure the Skill insist on using --project-path to increase performance on CLI + Pipeline interaction.
- [AUTHAPI-152] Pipeline and the AI Desktop package can now be installed in the same project.
- [UUM-161028] Eval, script run and analytics now work in projects under a folder with non-ASCII characters on Windows.
- [AUTHAPI-153] The `unity` CLI no longer reports that no Editor is running while the Editor reloads scripts or enters Play mode.
- [AUTHAPI-150] Reformat all comments to make them more precise and remove all useless information.
- [UUM-162523] build run refuses to start while open scenes or a prefab have unsaved changes, instead of stopping on a save prompt.
- [UUM-153624] Simulated key presses and clicks are now seen by gameplay scripts on the next frame.
- [UUM-153625] Simulated input now reaches the game in Play Mode when the Editor is unfocused or in batch mode.
- [UUM-150908] Scene commands such as gameobject create, component add and prefab instantiate now succeed in Play Mode instead of failing after making their change.
- [UUM-157046] gameobject set_parent refuses to move a child of a prefab instance, or an object under itself, instead of reporting success.
- Compiler warning SYSLIB0023 from `SecurityTokenManager` on Unity 7000.0.
- [UUM-157052] `component set_field` and `component set_properties` save the asset or prefab they edit, instead of reporting success and leaving the file unchanged.
- [UUM-157055] `asset set_import_settings` can set a texture's sprite mesh type, alignment and extrude, and `asset get_import_settings` returns them with the sprite border.
- [MTT-16061] `editor.playmode start` fails instead of launching a scenario's players while a Play Mode Scenario is active, and points to `editor.playmode start_scenario`.
- [UUM-163275] `runtime simulate_key` warns when a focused UI Toolkit panel won't receive the key.
- [UUM-156883] `component set_field` and `component set_properties` fail on an object reference of the wrong type instead of clearing the field, and take a texture's one Sprite for a Sprite field.
- [UUM-163073] Auto tick is off by default, update doc about auto tick workflow.
- [UUM-163274] `editor focus` gives the Game view play mode focus in Play Mode and reports the focus state.
- [UUM-163282] `recompile` no longer reports success while a compile is still running.
- [UUM-163276] unity status can wait on domain reload.
- [AUTHAPI-88] playmode properly waits so capture can be done right after.
- [UUM-164309] Pipeline no longer calls the obsolete `CompilationPipeline.GetAssemblies` on Unity 7.
- [UUM-157050] A `job batch` operation with an unknown parameter now fails instead of ignoring it.
- [UUM-157056] `asset get_import_settings` returns a sprite's pivot and a texture's imported size, and reads assets in registry and git packages.
- [UUM-163269] An unknown command lists the commands it may mean, each with its effect and description, instead of suggesting one.
- [EAD-2786] Scene Preview archives are built for the preview build profile's platform.
- [UUM-165415] `scene create` refuses to overwrite an existing scene unless `confirm` is set, and supports `dry-run`.
- [UUM-165417] `scene open` and `scene create` refuse to close unsaved scenes or an unsaved prefab unless `--save` or `--discard` is passed.
- [UUM-165424] `gameobject` commands save the prefab asset when they edit a GameObject inside one.
- [UUM-165424] `gameobject set_parent`, `create` and `create_many` fail instead of reporting success when they would move a GameObject into or out of a prefab or model asset.
- [UUM-163288] `build status` reports a refused `build run` as `refused`, keeping the previous build under `lastBuild`.
- [UUM-164435] `build run` refuses while scripts compile or have errors, and an Editor-refused build reports `Failed` with its reason.
- [UUM-163279] `component set_field` accepts object references as `get_fields` prints them, and enum names written as JSON strings.
- [UUM-163285] In Play Mode, a later simulate_pointer or simulate_key call no longer releases a button or key an earlier call is holding.
- [UUM-163289] `build status` reports `buildStartedAt` and `buildEndedAt` in UTC.
- `script.methodreload reload_player` waits for each player to apply the push and fails when a player rejects it or doesn't answer, instead of reporting success on send.
- `script.methodreload reload_player` no longer drops every push when the Editor isn't ticking after a domain reload.
- Method reload pushes compile for internal types and bind private members of targets in `Unity.*`-named assemblies.
- `script.methodreload reload` compiles against the project's own assemblies in Mono development players.
- IL2CPP players no longer include the Roslyn compiler, and `script.methodreload reload` and `script eval` refuse them with a clear error.
- `[MethodReload]` methods with value return types are reloadable, matching the weaver.
- `recompile_status` no longer reads the reload lock off the main thread.
- [UUM-162802] `test run` fails at once, instead of at its timeout, when the Test Framework fails the run before it starts.
- [UUM-164272] `script recompile` refuses at once in Play Mode when Unity holds compilation until Play Mode exits, instead of never finishing.
- [UUM-165418] Auto-tick keeps an unfocused Editor ticking at its interval instead of about 20 Hz.

## [1.0.2] - 2026-11-20

### Changed

- [AUTHAPI-146] The test packages declare their bug-tracking ownership, and their code no longer uses LINQ.

## [1.0.1] - 2026-11-19

### Fixed

- [UUM-161354] When using the set_auto_tick command, we ensure to trigger delayCall at the same rate a unity in the foreground would do.

## [1.0.0] - 2026-11-11

### Changed

- First stable release. The package is no longer in pre-release.

## [1.0.0-pre.1] - 2026-11-05

### Added

- [AUTHAPI-111] Every command declares an effect, and the command catalog reports whether it is read-only, destructive or idempotent.
- Commands to open capture sessions on saved Profiler captures and summarize them, break down a frame and aggregate markers over a frame range, with marker descriptions.
- Commands to rank frames by CPU and GC time and trace a frame's hot path, with exclusions and drillable samples in marker rankings.
- Opening a capture session asks for confirmation before it replaces the Profiler history, and is refused while a memory snapshot runs.
- [EAD-2323] A Scene Preview importer, `Unity.Pipeline.Editor.Previews.PreviewSceneArtifactImporter`, that builds a content archive of an asset for Project Service.
- [EAD-2323] A `Unity.Pipeline.ScenePreview` runtime assembly with `ContentArchiveLoader`, for loading those archives in a player. It compiles only into players built with the `ENABLE_PIPELINE_SCENE_PREVIEW` scripting define, which the preview build profile sets.
- [EAD-2323] A Scene Preview section in Project Settings > Pipeline > Editor to pick the preview build profile, create one with the `ENABLE_PIPELINE_SCENE_PREVIEW` define, and generate the assemblies a preview may contain, kept in `Assets/Settings/ScenePreview/ScenePreviewSettings.asset`. Building the preview build profile without that define fails with a message naming the fix.
- [UUM-157054] An object reference path can name a GameObject inside a prefab, such as `Assets/UI/Screen.prefab:Canvas/Header`.
- Commands can take a context that writes results in the picked format, logs by level, reads piped input, and returns an exit code, at once or asynchronously.
- A `--log-level` option sets how much a command logs to stderr.
- Profiler capture analysis now covers counters, GPU time, GC allocation callstacks and overlapping samples.
- [AUTHAPI-39] `test status` takes `--detail` to return only the failed tests' results or only the counts.
- The Editor advertises the `tests.camelCase` capability.
- A `--log-format json` option that writes command logs as one JSON object per line.
- Commands can read and write binary data on their standard input and output.

### Changed

- [AUTHAPI-123] `ProjectPaths.ResetAuthoringRoot` is now internal.
- [UUM-157054] `component set_field` reads an enum number as the enum's value, not its declaration index, and accepts [Flags] combinations by name.
- An async command that ends on a cancellation nobody asked for now fails instead of ending cancelled.
- [UUM-154463] Building with a Build Profile that is missing, cannot be activated, or is on another build target is now refused instead of building with the current settings.
- [UUM-154463] A valid build dry run now reports the build target and scenes it would use.
- `test run` and `test status` name every field of their replies in camelCase, so both use `summary.total` and `results[].fullName`.
- Command logs label errors, warnings and debug messages, and color the labels when stderr is a terminal.
- [AUTHAPI-114] `editor.playmode start` and `start_scenario` turn Run In Background on until Play mode exits, so an unfocused Editor keeps running the game; `--run-in-background false` keeps the project's value.
- Every built-in command now reports failure through its exit code, with the reason in the error details, instead of a thrown exception.
- `test run` now defaults to editor mode.
- `test run` with mode `all` now needs `async-tests`, and runs as one run whose status reports both modes' results.
- A batch that runs out of time now exits with the timeout code (14) instead of failed (6).
- `script eval` now reports each compile error on its own error line, with its line and column.
- A canceled job's reply now includes what the command logged as an error.
- `test status` now exits cancelled (130) for a cancelled run.
- `test status` for an errored or cancelled run now reports "Command Execution Failed" instead of "Test Run Failed" or "Test Run Cancelled".

### Removed

- [AUTHAPI-123] The deprecated `capture screenshot` and `script eval_file` commands.
- [AUTHAPI-123] Old ungrouped command names no longer point to their replacements, and the commands catalog no longer lists them.
- [AUTHAPI-123] `MethodReloadAttribute.Id` and `MethodReloadOverrideMethodAttribute.Description`.
- [AUTHAPI-123] `CommandExecutionResponse.DialogsDuringExecution` and the public `ScriptCompileException`.
- [AUTHAPI-87] The server classes, the main-thread dispatcher and the runtime settings types are no longer public.
- [AUTHAPI-87] The status, console log, compile diagnostic and argument problem reply models are no longer public; replies are unchanged.
- [AUTHAPI-87] The compilation, console capture and object id types are no longer public.
- [AUTHAPI-87] Method reload's registry and statistics are no longer public, apart from the calls woven into reloadable methods.
- [AUTHAPI-87] The runtime driver no longer exposes its setup members, its server or its settings.
- The `FindAssetsResult`, `FindGameObjectsResult` and `CreateGameObjectsResult` wrapper types.
- [AUTHAPI-115] The pre-kebab-case parameter names `outputPath`, `since_session` and `group_by` are no longer accepted; older `unity` CLIs that send them get INVALID_COMMAND_ARGS.

### Fixed

- [AUTHAPI-123] The commands catalog reports the package version.
- [AUTHAPI-123] The Multiplayer Play Mode and connectivity docs use current command names.
- [AUTHAPI-100] Security fixes for STAR Process.
- [UUM-157047] test run and test status now fail with a non-zero exit when filter_type is invalid, no tests match, or any test fails.
- [AUTHAPI-121] `test cancel`, a synchronous `test run` timing out, and starting a new `test run` now stop the run in progress.
- [AUTHAPI-121] `test status` now reports a synchronous `test run` that a domain reload interrupted, instead of no run.
- [AUTHAPI-122] Eval no longer fails with an internal error after an eval with `internals` while analytics are on.
- [UUM-160005] `capture game_view` now says when Play Mode had no new frame to draw, instead of silently returning the last frame.
- [UUM-157054] `component set_field` accepts vectors, colors and rects as an array or an "x,y" string, not only as an object.
- [UUM-157054] `component set_field` and `component get_fields` read and write [Serializable] structs and lists of them as JSON objects.
- A command that stops because it was cancelled no longer logs an error.
- [UUM-154463] Building with a Build Profile now builds that profile's scene list even when the profile is not active yet.
- [AUTHAPI-39] A failed `test status` poll now includes the run's counts, failure messages and stack traces.
- Method reload of a partial class whose reloaded method is not in the first declaration of the class in the file.
- [AUTHAPI-114] `editor.playmode start` fails while scripts have compile errors instead of reporting that play mode was entered.
- [AUTHAPI-114] A Multiplayer Play Mode clone no longer clears the main Editor's Run In Background override, so the project's value comes back after a scenario stops.

### Security

- [AUTHAPI-100] In the Editor, `script.methodreload reload` and `script run --mode hotpatch` now reject source files outside `Assets/` and the loaded packages.
- [AUTHAPI-100] The Editor no longer writes its port descriptor when it can't restrict it to the current user; clients can't connect until that is fixed, and an error is logged.

## [0.10.0-exp.1] - 2026-11-02

### Added

- [AUTHAPI-104] The Pipeline Runtime settings page warns that the runtime workflow is experimental and currently targets desktop Player builds only.
- [EAD-2430] An importer that produces PNG previews of assets on demand, up to 512×512.
- The Editor advertises the Pipeline protocol transport in its capabilities.
- [MTT-16535] Add a top-level networking tag with a netcode subtag, and guidance on shipping commands from another package.
- Command-reference.md.
- [AUTHAPI-55] `editor status` reports the domain reload count and the Auto Refresh setting.
- [UUM-159061] Window > Pipeline menu items to open the Pipeline Editor and Runtime settings pages.
- [UUM-159061] A main toolbar toggle to start and stop the Pipeline Server, on Unity 6.3 and later.
- Commands to record Profiler captures and take memory snapshots from the Editor or a connected Player.
- [UUM-153627] `capture game_view` opens a Game view window when none is showing.
- [UUM-153627] Camera captures include Screen Space - Overlay UI on URP and HDRP, controlled by a new `overlay` argument.
- `capture editor_window` captures any open Editor window as drawn, found by title or type name.
- `capture scene_view` takes a `source`: `camera` (default) renders the Scene view camera, `screen` captures the Scene window as drawn.
- [AUTHAPI-112] A command's output can be formatted by the package and streamed to the `unity` CLI while the command runs, picked with `--format human|tsv|json`.
- [AUTHAPI-101] new analytics to get more data about eval usage.
- [AUTHAPI-101] diagnostics recent_analytics lists the last analytics events the Editor sent.
- [MTT-15607] `multiplayer.role` commands to read and set multiplayer roles for the Editor, objects, build profiles and component types on Unity 6000.6+.

### Changed

- The Pipeline protocol's server exit codes now start at 100, leaving 0–99 to commands.
- [AUTHAPI-74] Improve Async Eval.
- [UUM-159061] Moved the Window > Pipeline menu into the main tools section of the Window menu.
- [AUTHAPI-76] The Pipeline protocol transport returns the unity CLI's exit codes.
- [UUM-157059] A relative capture `output-path` resolves from the project root instead of `Assets/`, an absolute path is accepted, and `savedPath` is absolute.
- [AUTHAPI-112] `pipeline list_commands` and a bare group name list commands as the `unity` CLI lays them out, when the client asks for formatted output.
- [AUTHAPI-112] `component get_fields` takes `detail=value` in place of `format=value`.
- [AUTHAPI-112] `script run` lists a script's compile errors in its failure message.
- [AUTHAPI-112] A command can no longer name a parameter format, json, fields, verbose or omit-nulls; the executor takes those options from a command line.
- [DOCATT-11460] updating the samples page to make sure it matches the content model.
- [AUTHAPI-119] The editor server's settings are now stored per user in UserSettings/, no longer in version-controlled ProjectSettings/; an existing settings file is moved there.
- [AUTHAPI-119] An override from editor.playmode set_run_in_background now ends when the Editor quits, as documented.
- [AUTHAPI-115] Command parameters are kebab-case, like the unity CLI's own options (--dry-run, --output-path); the old spellings are refused.
- [AUTHAPI-115] On/off parameters are named enabled, files a command writes are output-path, and package add takes name.
- [AUTHAPI-115] A structured request naming a parameter or key the command does not have is refused instead of ignored.
- [AUTHAPI-115] Settings get results use the same keys as settings set, so a value read can be sent back.

### Deprecated

- `capture screenshot`; use `capture game_view` or `capture scene_view` with `output-path`.
- [AUTHAPI-115] build run still accepts outputPath, console get since_session and pipeline list_commands group_by, as keys or flags, which released unity CLIs send; all are removed in 1.0.0.

### Removed

- [DOCATT-11505] removing the command index section from the index page.

### Fixed

- [UUM-157583] Fix editor closing in automated.
- [UUM-153626] Fix editor closing in batchmode.
- [UUM-157051] Fix editor closing in batchmode.
- [UUM-156858] The Editor server no longer leaves a stale listener behind after a script reload, and keeps the same port.
- [MTT-16498]`recompile` no longer reports success while a compile is still running.
- [MTT-16496] Clones added with `editor.playmode add_player` now launch on Unity 6000.5 and newer, and a fourth clone is refused with an error.
- [MTT-16497] `editor.playmode list_players` and `editor.playmode get_scenario_status` now list a scenario's players on Unity 6000.5 and newer.
- [UUM-151576] The Pipeline Server now starts in Multiplayer Play Mode virtual players when a fixed port is set.
- [UUM-159191] Fix warning when using Pipeline in a project with unity 6.7 or 7.0.
- [UUM-150763] Test result callbacks no longer accumulate across test runs when domain reload is disabled.
- [UUM-150763] Async test results now include tests that finished before a domain reload.
- [UUM-150763] An async test run no longer gets a duplicate result collector on the first run after a recompile.
- [UUM-153627] `capture game_view` works in batchmode: it opens a Game view on demand, and falls back to a camera capture, saying so in the result's message, when that view has no frame yet.
- [AUTHAPI-119] Overriding Run In Background no longer writes the override into ProjectSettings.asset when the project is saved or the Editor quits.
- [AUTHAPI-116] A quoted command name such as "test run" now runs the command instead of failing as not found.
- [AUTHAPI-115] wait's on-met capture now writes its file and returns its inline image.

## [0.9.1-exp.1] - 2026-10-22

### Changed

- `[CliCommand(name, description)]` reads a dotted name as group and name (`"animation.skeleton.set_bone"`), and is no longer obsolete.
- `[CliCommand(description)]` infers the group from the declaring type's namespace and class, and the name from the method.

### Fixed

- UAL0010/UAL0013 AutoStaticsCleanup analyzer warnings when opening a project with Unity 7.0.
- Building for Android, iOS or any other non-Standalone platform no longer throws `ArgumentException: Subtarget property is not available for the platform` in the Pipeline's pre-build step, which skipped baking the runtime settings into the build.

## [0.9.0-exp.1] - 2026-09-22

### Added

- [AUTHAPI-82] A `list_build_platforms` command that lists the platforms a Build Profile can target.
- [AUTHAPI-82] A `create_build_profile` command that creates a Build Profile asset for a platform.
- [AUTHAPI-82] An `edit_build_profile` command that changes a Build Profile's scene list and scripting defines.
- [AUTHAPI-84] Added new analytics data allowing cross reference between CLI events and Pipeline events.
- [CLI-1432] `editor_set_run_in_background` keeps the game running while the Editor is unfocused; builds keep the project's own setting.
- [CLI-1432] An "Ensure editor runs in background in PlayMode" setting under Project Settings > Pipeline > Editor.
- [CLI-1432] `editor_status` and `/api/status` report Run In Background and whether the player loop is advancing while in Play mode.
- [AUTHAPI-48] `/api/commands` can filter, group and index commands by group.
- [AUTHAPI-75] The instance descriptor lists every way to connect to the instance.
- [AUTHAPI-77] Every command accepts `--verbose` and `--omit-nulls` on the command line, shaping its result as the `verbose` and `omitNulls` request flags do.
- [AUTHAPI-48] `[CliCommand(group, name, description)]` and `[CliGroupCommand(group, description)]` declare a command in a group.
- The Editor accepts commands over the Pipeline protocol, on a loopback port it lists in its instance descriptor, as well as over HTTP.
- `pipeline progress` and `pipeline list_commands` commands, which report the running command's progress and list the registered commands.
- Project Settings > Pipeline > Editor > HTTP Service settings to turn off the Editor's HTTP server or pin its port.

### Changed

- AUTHAPI-81 simplify how a user can link with Pipeline for a Build. A single options available in the Project Settings take care of enabling pipeline for Dev build or for Release build.
- Code Reload is now Method Reload. Attributes, namespaces, doc updated.
- [AUTHAPI-48] Commands are grouped: run them as `unity command <group> <name>`; the old names no longer work.
- [AUTHAPI-48] The first argument of `[CliCommand]` is now the command's group, and the name comes from the method.
- [AUTHAPI-48] `CommandRegistry.RegisterCommand` takes the group and the name first.
- [AUTHAPI-48] When two commands share a name, the package's own command is kept and the other is refused.
- [AUTHAPI-75] The instance descriptor refreshes its heartbeat every 15 seconds and is replaced in one step, so it is never read half-written.
- [AUTHAPI-75] In Play Mode, the runtime server is listed in the Editor's descriptor instead of writing its own file.
- [AUTHAPI-58] Ensure timeouts are per command and that any command supporting timeout properly uses the --timeout switch to allow timeout overrides.
- Moved the unity-pipeline agent skill out of the package to the repository root.
- [AUTHAPI-77] The editor_status and test-status endpoints no longer wait for the running command to finish; editor_status gives up after 60 seconds if the main thread stays blocked.
- [AUTHAPI-77] The limit of 100 waiting or running commands now counts synchronous `/api/exec` requests as well as jobs, and a request over it returns 429.
- [AUTHAPI-77] A detached job with a missing or invalid argument is refused when it is submitted, instead of failing after it starts.
- [AUTHAPI-48] A bare command name runs the `global` command of that name, including one named like a group.
- `editor status` and `test status` answer at once while another command is running.

### Deprecated

- [AUTHAPI-48] `[CliCommand(name, description)]` registers the command in the `global` group; it still runs by its name alone.

### Removed

- [AUTHAPI-48] `CliCommand.RuntimeOnly`; tag the command `runtime` instead.
- [AUTHAPI-77] The `GetBusyReason` and `OnCommandDone` hooks of `BasePipelineServer`, and the `CommandExecutionInfo` type they reported with.
- [AUTHAPI-77] `/api/exec` replies no longer include `dialogsDuringExecution`; `/api/dialog` and `/api/status` still report open dialogs.

### Fixed

- `create_asset` and `find_assets` resolve short type names such as "Material" correctly on Unity 7.
- [UUM-154017] An unknown command name suggests the closest match, or the commands starting with it, instead of listing every registered command.
- [UUM-154657] Allow browser connection from localhost.
- Paths starting with "assets/" or "packages/" in any casing are treated as project paths instead of being nested under the authoring root.
- [UUM-154806] Entering Play Mode no longer logs errors when the Test Framework assembly cannot be loaded.
- Add proper guidance if an old naming convention command is invoked.
- [AUTHAPI-106] Update license agreement.
- [SCP-2254] Unity pipeline package no longer fails the build when including development version of it into runtime builds when building development player with the release managed code variant. It will now only be included in debug, checked or instrumented managed code variants.

### Security

- The server refuses requests whose Host header is not its own 127.0.0.1 address, blocking DNS rebinding from a web page.

## [0.8.0-exp.1] - 2026-09-22

### Added

- IL interpreter: delegates naming an interpreted class now run. Single-target only.
- IL interpreter: `new string(char[])` and the `BitConverter` bit-casts are now callable.
- `/api/commands?detail=tags` returns one row per tag with its command count instead of the commands; combining it with `group_by` or `sort=package` is refused.

### Changed

- [UUM-152774] `capture_game_view` now defaults to `source=screen` and works in Edit Mode; pass `source=camera` for the previous behaviour.
- [UUM-153151] `[CliCommand]` and `[CliArg]` moved to the unconstrained `Unity.Pipeline.Attributes` assembly; reference it instead of `Unity.Pipeline` to declare commands.
- [UUM-153151] `CommandRegistry` is now public, allowing dynamic registration. Discovery and caching stay internal.
- The Player command surface is identified by the `runtime` tag instead of being hidden, so an Editor server lists those commands; `batch` still refuses them and no public signature changed.
- Development player builds no longer get a generated code-reload `link.xml`; the project's own stripping level applies, and a push warns which referenced members are missing.
- The bundled Roslyn compiler ships only to the Editor and desktop players; `reload_file` reports the platform as unsupported elsewhere.
- The Editor and Runtime servers answer only requests addressed to `127.0.0.1`; dial the port by IP, not `localhost`.
- [AUTHAPI-79] Samples moved to the separate `com.unity.pipeline.samples` package; add it to get them.
- [UUM-152382] `simulate_key` and `simulate_pointer` now report whether the Input System is missing or excluded by Active Input Handling.
- [AUTHAPI-66] The Editor server is configured from Project Settings > Pipeline > Editor, not an asset; the old menu item is gone and `EditorPipelineManager.asset` is not migrated.
- A runtime settings file replaced by another process is picked up within 500 ms rather than on the next frame.
- [AUTHAPI-43] The package is now made available under the Unity Terms of Service instead of the Unity Package Distribution License.

### Fixed

- [UUM-153645] Editing the Project Settings > Pipeline pages no longer marks the open scene as unsaved.
- `RuntimePipelineDriver.Update` no longer allocates every frame in the Editor and Play Mode. Player builds were unaffected.
- IL interpreter: correctness fixes to 64-bit values, struct copies, virtual dispatch, casts, `ToString`, delegates, parameter typing and malformed assemblies.
- [UUM-152380] The package assembly no longer fails to compile with CS0234 on Unity 6000.3.0a1 through 6000.3.0a4.
- [UUM-152630] The nine `*_status` commands return their payload as real JSON instead of a JSON string; the fields are unchanged, so a client no longer parses the result twice.
- [UUM-152630] `build_status` reports a real `elapsedMs` while a build runs; it was always `0` outside UTC.
- `get_lighting_settings` / `set_lighting_settings` now compile against Unity 6000.7+, where `LightingSettings.realtimeGI` became obsolete.
- The occlusion-culling bake commands now compile against Unity 6000.7+, where `StaticOcclusionCulling` became obsolete. They keep working.
- The runtime dev-server code is gated on `ENABLE_PROFILER` instead of the deprecated `DEVELOPMENT_BUILD` (UAC0009), so an instrumented non-development player build now includes it.
- Code reload now binds targets applied from Edit Mode instead of reporting them all as missing.
- A code-reloaded method with no dispatch target now names the cause instead of always blaming stale compiled code.
- `codereload_status` and `cleanup_codereload` are now available on the Editor server, not only with a runtime driver.
- [UUM-152953] Entering Play Mode no longer scans every loaded assembly with reflection to find `[CodeReload]` methods in the Editor; discovery now uses `TypeCache.GetMethodsWithAttribute`.

### Security

- The Editor and Runtime servers now bind to `127.0.0.1` instead of every interface; the port was previously reachable from the local network, though every request still required a loopback origin and the bearer token.

## [0.7.0-exp.1] - 2026-09-10

### Changed

- [AUTHAPI-71] The Pipeline runtime assemblies and the bundled Roslyn DLLs are no longer included in non-development Player builds. Enabling the runtime server for a release build now has no effect instead of warning. Add the `ENABLE_RUNTIME_PIPELINE` scripting define symbol to include them in a build that is not a Development Build.
- [AUTHAPI-71] The code reload attributes moved to their own `Unity.Pipeline.Attributes` assembly, so code tagged with them still compiles for a release build, where they do nothing. An assembly definition that referenced `Unity.Pipeline` to get the attributes must add `Unity.Pipeline.Attributes` to its references; scripts that are not in an assembly definition need no change.
- [UUM-151473] `console` is now robust across domain reloads, Editor restarts and play-mode transitions. It reports the capture session alongside its cursor and refuses a cursor it cannot honor rather than returning an empty result; it backfills from the Editor console's own store, so compile errors logged before capture started are visible; and it re-arms itself when Unity drops the log callback. Every response also carries the Editor's own console counts and compile-failure flag, so a client can tell in one call when the buffer and the Console window disagree.
- [UUM-151473] `clear_console` moved to the runtime assembly beside `console` and `console_status`, so all three console commands live in one file and `clear_console` now works in player builds too (where it clears the captured buffer; there is no Editor console to clear).

### Added

- [AUTHAPI-25] Added server-side condition waiting: a wait command that polls an editor/object state until it holds (or times out), synchronously or in the background with status polling and cancelation.
- [AUTHAPI-51] `CommandRegistry.RegisterCommand`/`UnregisterCommand`: register commands at runtime without a `[CliCommand]` attribute, for command sets that depend on runtime state. A dynamic registration behaves exactly like an attribute-declared one — same `/api/commands` metadata, same `[CliArg]` parameter discovery on the handler, same `/api/exec` execution — and additionally accepts an instance-bound delegate, so a command can run against a specific object. Registrations survive a discovery-mechanism swap and last until unregistered or the domain reloads — one made while in Play Mode is dropped when Play Mode exits, so a handler registered from `Awake` re-registers cleanly on the next entry even with domain reload disabled. A name already in use throws rather than shadowing the existing command. See `Documentation~/creating-commands.md`.
- [UUM-151473] `console` responses carry `counts` (entries the buffer retains per severity) and `groundTruth` (the Editor's own `compilationFailed`, `compiling`, console entry counts, whether the buffer was seeded, and the sample's `ageMs`), so a client can spot the buffer disagreeing with the Console window in one round trip.
- [UUM-151473] New `console_status` command: the same counters and compile-failure flag without the entries, cheap enough to poll while a compile runs.
- [UUM-151473] `console` entries carry `logType` (Unity's exact `LogType` name, keeping the Exception/Assert distinction that `level` collapses) and `seeded` (read from the Editor console store rather than captured live, so the timestamp is the read time).
- [UUM-151473] `recompile_status` reports `compilationFailed`.

### Fixed

- [UUM-151473] Fixed `console` returning an empty result that was indistinguishable from "nothing new" when the `since` cursor came from an earlier Editor session. Sequence numbers restart with the process (the buffer is persisted under `Temp/`, which Unity deletes at every launch), so such a cursor filtered out every entry held. Responses now carry a `session`, `console` accepts `since_session`, and a cursor that cannot be honored returns the tail with `reset=true` and `dropped=true`.
- [UUM-151473] Fixed `ConsoleLogBuffer.Load` discarding entries logged since the snapshot it restores, and lowering the sequence counter when the snapshot was stale. It now merges by sequence number and never rewinds a cursor already handed out.
- [UUM-151473] Fixed `console` never reporting Editor compile errors logged before capture started. Those are logged as sticky entries that survive every console clear until the next compile completes, so they can stand in the Console window indefinitely; the buffer is now backfilled once per session from the Editor console's own store.
- [UUM-151473] Fixed console capture staying dead after Unity unregistered the native log callback with no observable symptom. The Editor now samples the console's own counts and re-arms capture when they move while the buffer's cursor does not.
- [UUM-151473] Fixed `recompile` reporting `up_to_date` while compile errors were still standing. A failed editor compile suppresses the domain reload and leaves the errors in place, so a repeat call with nothing changed compiled nothing and erased the recorded failure. Both `recompile` and `recompile_status` now consult Unity's native compile-failure flag, which also covers the status file being deleted with `Temp/` at every Editor launch.
- [UUM-151473] Fixed `clear_console` clearing only one of the package's two console buffers, so `console` kept returning entries that had been cleared.
- [UUM-151968] The runtime instance descriptor now writes to `Application.persistentDataPath` on Android instead of beside `Application.dataPath`, which is read-only there.
- [AUTHAPI-49] `Pipeline_SessionStopped` now fires on `EditorApplication.wantsToQuit` instead of `EditorApplication.quitting`, since the Analytics service is already shutting down by the time `quitting` runs and the event was never actually sent.

### Removed

- [UUM-151473] Removed `get_console_logs`, which duplicated `console` over a second buffer of its own — every log line was captured twice, and `clear_console` cleared only one of them. Use `console`; its new `logType` field carries the exact log type `get_console_logs` reported.

## [0.6.0-exp.1] - 2026-08-31

### Changed

- Hot reload is now called **code reload** throughout. The attributes are `[CodeReload]`, `[OnCodeReload]` and `[CodeReloadOverrideMethod]` in namespace `Unity.Pipeline.CodeReload`; the registry is `CodeReloadRegistry`; the commands `hotreload_status` and `cleanup_hotreload` are now `codereload_status` and `cleanup_codereload` (tag `scripts/codereload`); the sample lives under `Samples~/CodeReload`; the documentation page is `code-reload.md`. The watcher and the folder push now pick up `.cs` files that mention `CodeReload` instead of `HotReload`. The `[HotReload]` family no longer exists, so user code must be updated.
- [AUTHAPI-49] `BasePipelineServer.OnTransactionProcessed(requestJson, responseJson)` is replaced by `OnCommandDone(in CommandExecutionInfo)`, which also carries the command that ran, whether it succeeded, and how long it took. A detached job now reports when it actually completes, not only when its job handle was returned.
- [UUM-149580] Reorganized the Pipeline Runtime settings page (Project Settings > Pipeline > Runtime) into "Server" and "Runtime Behavior" groups, moved the status/security HelpBox to the top, and added an always-visible feature description when there's nothing to warn about. All fields except Max Work Items Per Frame are now read-only while in Play Mode, since edits to them would silently not apply until the next Play session or build; Max Work Items Per Frame stays live-editable — `RuntimePipelineDriver` polls it fresh every frame (cheaply, gated on the settings file's timestamp), matching the pre-redesign component's behavior for that field.
- [UUM-149580] Every field except Enable In Builds itself is now greyed out on the Pipeline Runtime settings page while Enable In Builds is off, instead of staying editable for a server that will not run.
- `reload_file` result contract, stated: a reload that compiles but applies NO methods now fails with the per-method reasons (previously a silent success); a file whose `[HotReload]` methods all match the compiled baseline reports an explicit "up to date" success — naming any stale overrides it reverted — instead of "hot reload successful with 0 methods".
- [AUTHAPI-26] A non-positive `timeout`/`timeout_ms` on `eval`, `eval_file`, or `run_script` now returns a clear `400 Bad Request` instead of an opaque dispatcher timeout.
- Reformatted CHANGELOG.md to more accurately track [Keep a Changelog](https://keepachangelog.com/en/1.1.0/)
- [AUTHAPI-59] Test fixtures and test-only helper classes under `Tests/` are now `internal` instead of `public` — they were never part of the package's public API surface.
- [AUTHAPI-59] Command handler classes and their result/DTO types under `Editor/Commands/` and `Runtime/Commands/` are now `internal` instead of `public`. Command registration and dispatch work via reflection regardless of accessibility (see `Documentation~/creating-commands.md`), so this was never functionally required.
- [AUTHAPI-59] `EditorPipelineManager`, `EditorPipelineManagerEditor`, `PipelineServerStartup`, `EditorPipelineServer`, `PipelineRuntimeBuildProcessor`, `HotReloadInPlaceILPostProcessor`, and `SecurityTokenManager` are now `internal` instead of `public`. `[CustomEditor]`, `[InitializeOnLoad]`, the build pipeline, and `ILPostProcessor` discovery all work via reflection regardless of accessibility, and none of these types were referenced outside the package.
- [AUTHAPI-59] `RuntimePipelineConfigEditor`, `RuntimePipelineSettingsProvider`, `PushEnvelope`, `PushVerifier`, `PushVerifyStatus`, `RotatingFileBackup`, and the `Unity.Pipeline.Telemetry` eval-usage helper types are now `internal` instead of `public` — same rationale: `[CustomEditor]`/`[SettingsProvider]` discovery is reflection-based, and none of these are referenced outside the package.

### Removed

- The separate-override-file hot reload workflow: the `reload_file_override` command, the `[HotReloadWithOverrides]` attribute, `HotReloadHelper`, and the `HotReload_WithHelpers` sample. Tag methods `[HotReload]` and edit them in place with `reload_file` instead (see `Documentation~/hot-reload.md`). The unused `[HotReloadableComponent]`, `[HotReloadComponent]` and `[HotReloadTarget]` attributes are gone too.

### Fixed

- Code reload: a `var` local whose inferred type is nested in the reloaded class (`var inp = new BufferedInput { ... }`) no longer fails to compile with "The type name 'var' does not exist in the type ..."; a `using` alias for such a type is left alone too.
- Code reload: when a reload fails to compile, each diagnostic now names the user's file and line, the compiler error code, and the generated line that failed, and the full generated source is written to `Temp/CodeReload/<assembly>.failed.cs` for inspection.
- Code reload in the Editor no longer depends on the runtime Pipeline server being enabled. `[CodeReload]` targets were only discovered by the runtime driver, which is not created when `enableInBuilds` is off (the default), so an in-editor reload compiled but bound 0 methods with a misleading "added after the running build" reason. Entering Play Mode now registers the targets either way, and an empty registry is reported as such.
- Interpreter backend: `new S { x = 1 }` and `default(S)` on a host struct bound boxed (the auto-bind default, e.g. a `struct` nested in the reloaded MonoBehaviour) failed at runtime with "Non-static field requires a target". The default box is now created, both for `initobj` and for the initobj-free form Roslyn emits when every field is assigned (`S s; s.x = 1; s.y = 2;`), so object initializers, field-by-field construction and nullable-struct fields work in reloaded bodies. Reading or writing a host field on a null object now reports the field name and source line instead of the bare reflection error, and an exception escaping a reloaded body is logged with its script location before it propagates.
- `build`: a scripted build with `Development` in `options` no longer trips the "enableInBuilds without a Development Build" security dialog (the guard only looked at the Build Settings toggle, so a `build` command from the CLI stalled on a modal, or was cancelled).
- `reload_file_player_interpreter`: a push made before the player's signing handshake has arrived now waits up to 10 s for it instead of 2 s; the first push to a freshly connected IL2CPP player was dropped at 2 s.
- [UUM-149991] AutoStaticsCleanup: Fixed usage-analysis findings.
- [UUM-149991] Fixed `CommandRegistry` staying on reflection-based command discovery after exiting Play Mode without a domain reload; `PipelineServerStartup` now restores TypeCache discovery on `EnteredEditMode`.
- [UUM-149977] Removed the "Editor is not in automated mode" console warning. Now surfaced as `info` on the instance descriptor instead.
- [AUTHAPI-36] Fixed `TestResultCollector.RunFinished` throwing `InvalidOperationException` (double-complete) when a run had already been completed by `SetError`/`Cancel` (e.g. a timed-out or errored run): a late `RunFinished` is now a no-op and the original error/cancellation is preserved.
- [UUM-149580] The Pipeline server no longer permanently enables Player Settings "Run In Background" on start; the runtime driver now saves and restores the project's original value around start/stop.
- [UUM-149580] Transient `RuntimePipelineConfig`/`RuntimePipelineBuildInfo` assets left behind by an interrupted build are now purged at the start of every build, so a disabled build can no longer ship the runtime Pipeline server.
- [UUM-149580] Reading Runtime settings (Project Settings page, `get_runtime_pipeline_settings`, or a refused/dry-run `set_runtime_pipeline_settings`) no longer writes the settings file.
- [UUM-149580] `set_runtime_pipeline_settings` now rejects a `port`, `requestTimeoutMs`, or `maxWorkItemsPerFrame` outside the same bounds the Project Settings page enforces, instead of silently persisting an invalid value (a `maxWorkItemsPerFrame` of 0 permanently starved the dispatcher's work queue).

### Added

- [AUTHAPI-68] `POST /api/exec` accepts an unparsed command line as `commandLine` (a string the server tokenizes) or `argv` (pre-split tokens), binding positional and `--flag` arguments against the command's declared parameters server-side. Exactly one of `command`, `commandLine` or `argv` may be present, and `parameters` cannot accompany the raw forms. Argument failures return `400` with `errorCode: "INVALID_COMMAND_ARGS"`, a machine-readable `argProblems` array, and the command's `commandSchema`; successful raw-form replies echo the bound `parameters`. Servers advertise `exec.argv` / `exec.commandLine` in `capabilities` on `/api/status` and in the port descriptor. `command` is no longer a JSON-required property, so a body carrying none of the three forms is now rejected by request validation as `400 {"error":"Invalid Request","errorDetails":"Command name is required"}` instead of by deserialization as `400 {"error":"Invalid JSON"}`.
- [AUTHAPI-64] Added a new endpoint reporting currently-open modal dialogs, and command execution now reports any dialogs shown while it ran. Main-thread commands are rejected with a busy status while a dialog is open, and status polling reports that a dialog is blocking it. Requires a recent enough trunk build.
- [AUTHAPI-29] Instrument `eval`/`eval_file` usage: each call logs a JSONL record (timing, success, statement/expression shape, and an API fingerprint of top-level member accesses) to `<project>/Library/Pipeline/eval-usage.jsonl`, editor-only and local-first — raw source isn't stored unless `Store Eval Source` is enabled. Toggle via `Eval Telemetry Enabled`.
- [AUTHAPI-29] New `report_evals` command: ranks logged eval fingerprints by frequency and cross-references the command catalog to surface patterns not yet covered by an existing command.
- [AUTHAPI-49] Editor analytics: `Pipeline_SessionStarted` on the first command a client executes, `Pipeline_CommandExecuted` per command executed, and `Pipeline_SessionStopped` when the Editor quits. `isEvalWithExistingCommandAvailable` reuses the AUTHAPI-29 eval fingerprints and coverage map, so it agrees with `report_evals` by construction. Only commands shipped in the package report their name and tags; a project-declared command reports `<customUserCommand>` and no tags. See `Documentation~/analytics.md`.
- [UUM-149580] `runtime_status` now reports `pipelineDriver` (isServerRunning, actualPort, and the enableInBuilds/requestTimeoutMs/enableAuditLogging/autoStart/maxWorkItemsPerFrame values actually governing the running driver, not just what Project Settings currently shows) — `null` if no driver was ever bootstrapped.
- [UUM-149580] New `get_runtime_pipeline_settings`/`set_runtime_pipeline_settings` commands: structured, `confirm`/`dry_run`-gated read/write access to Pipeline Runtime settings (Project Settings > Pipeline > Runtime), matching the existing Audio/Graphics/Input/Physics/Player/Quality/Time settings command family. Refused while in Play Mode.
- [AUTHAPI-27] New `batch` command: run up to 200 ordered operations in one request, with later ops referencing earlier results. Transactional by default (single Undo step, rolled back on failure); supports `on_error`, `dry_run`, `time_budget_ms`, and detached `job` execution. See `Documentation~/commands/batch.md` for details.
- [AUTHAPI-26] New `run_script` command: compile a single C# file in memory (no domain reload) and execute a named static entry point. Supports `ephemeral` (compile→run→discard) and `hotpatch` modes, JSON-coerced args, custom references/defines, and `dry_run` compilation. Returns `{ result, diagnostics, compileMs, executeMs, assemblyName }`; runtime errors include source `file:line`.
- [AUTHAPI-21] Leaner `/api/exec` responses by default: compact JSON, no null envelope keys, no always-on metadata — a minimal success is just `{"success":true,"result":...}`. Use `"verbose": true` to restore the full envelope, or `"omitNulls": true` to also drop nulls inside `result`. Added `format="value"` to `get_serialized_fields` to return raw values instead of a full descriptor.
- [AUTHAPI-21] New `warnings` array on responses for non-fatal corrective guidance (e.g. an ignored/invalid query parameter).
- [AUTHAPI-21] `/api/job`, `/api/job/cancel`, and `/api/progress` now include null keys explicitly; pass `omit_nulls=true` to drop them.
- [AUTHAPI-21] `POST /api/exec` now rejects a literal JSON `null` body with a structured 400 instead of an internal error.
- Add an IL interpreter (IlInterpreter) that works in IL2CPP players and the editor. Opt in with the `reload_file_editor_interpreter` command or by pushing to a connected device with `reload_file_player_interpreter`; the hot-reload watch always uses it. A shipped Roslyn analyzer (MS002–MS023) marks the supported C# subset in `[HotReload]` method bodies.
- Add an `[OnHotReload]` attribute to react to code being hot-reloaded.
- Add a `.cs` change watcher, enabled from the Pipeline settings, that hot-reloads changed code without a domain reload — in editor play mode, or in a player connected via the profiler connection.

## [0.5.0-exp.1] - 2026-08-10

### Added

- [CLI-488] New `GET /api/progress` endpoint reporting the currently executing command's progress, served off the main thread so it responds even during a blocking command. Command authors report via `CliProgress.Report(...)` or `CliEditorProgress.DisplayProgressBar`; `UnityEditor.Progress` items are mirrored automatically. Powers live progress bars in the `unity` CLI. (with CLI-335)
- [CLI-335] Detached command jobs: `POST /api/exec` with `"job": true` runs in the background and returns a job id immediately; poll `GET /api/job?id=…` for state/progress/result. `POST /api/job/cancel` cancels a queued job or requests cooperative cancellation of a running one via the new `PipelineCancellation` API. Results are retained for 1 hour / last 100 jobs.
- [CLI-488] New `audit`/`audit_status` commands: run a Project Auditor static-analysis scan and poll it, producing an issue CSV. Works via reflection so the package still runs without Project Auditor installed; reports `unavailable` with install guidance when analysis rules are missing.
- [AUTHAPI-35] Report `settling` on `/api/status` and reject main-thread commands with `503 Server Busy` while the Editor is still importing/compiling after a cold start. Background commands (`recompile_status`, `package_status`, `console`, `editor_status`) stay servable throughout.

### Changed

- [CLI-335] Raised the `eval` timeout cap from 30 seconds to 24 hours.
- [CLI-335] The HTTP server now processes requests concurrently — `/api/status` and `/api/progress` answer immediately even during a long-running command. Command execution itself remains strictly serialized.
- [CLI-335] Hardening: a command's own timeout (not a fixed 60s) governs `/api/exec`'s wait; `editor_status`/`test_status` queue behind the exec gate; progress/job state is scoped per server instance; detached jobs are capped at 100 concurrent (further submissions get `429`).

### Fixed

- Fixed `executedAt` returning a zero-value instead of the actual execution time for `eval`/`eval_file`, `hot-reload`, and `run_tests`/`test_status`.
- [UUM-148802] Fixed `get_console_logs`/`clear_console`/`console` losing console capture after exiting Play Mode by re-subscribing to Unity's log callback on every play-mode transition.
- [UUM-148605] `set_autotick`'s enabled/interval state now persists across domain reloads via SessionState. Added a `persist` flag (default `true`) to opt out.
- [UUM-149016] Fixed `InvalidOperationException`s after repeated `run_tests` runs caused by a stale `TestResultCollector` still registered with Unity's TestRunnerApi.

## [0.4.0-exp.1] - 2026-07-23

- Persist the pipeline server auth token across editor domain reloads so long-lived clients (MCP/IDE) no longer get `401` after a recompile. (CLI-412)
- `capture_game_view` gains a `source` parameter: `camera` (default, unchanged) or `screen`. `source=screen` captures the composited game view backbuffer so Screen Space - Overlay UI (HUDs, menus) is included — the camera path never sees overlay canvases. Screen capture requires Play Mode; in Edit Mode it returns a clear error. (AUTHAPI-10)
- `capture_game_view`/`capture_scene_view` with `save_path` now return a path-only result (no base64) so agent tool results stay small; pass `include_inline_image=true` for the old behavior. Add `max_resolution` to cap the inline image size. (AUTHAPI-8)
- Object-reference string handles now accept authoring-root-relative asset paths (e.g. `Materials/Floor.mat`, not just `Assets/Materials/Floor.mat`): a relative string with a file extension is treated as an asset path and normalized under the authoring root, and a failed lookup now reports every strategy tried instead of a misleading hierarchy-path-only error. (AUTHAPI-9)

## [0.3.1-exp.1] - 2026-07-16

- Update docs

## [0.3.0-exp.1] - 2026-07-13

- Improve security by ensuring token usage and enforcing read control on the token.
- Fix all upm-pvp warnings.
- Fix Samples installation.
- All server works if the App is minimized (in the RunInBackground).
- Rework all docs.
- Improve connectivity regaridng IPv4 vs IPv6 support.
- Add `eval_file` command: evaluate C# code read from a `.cs` file on disk, as a file-based alternative to `eval` (which takes inline `code`). Both commands run the source through the same evaluation path.
- Add a large set of Editor automation commands for agentic content-pipeline control:
  - **Assets & files:** `create_asset`, `import_asset`, `move_asset`, `copy_asset`, `rename_asset`, `delete_asset`, `find_assets`, `create_folder`, `get_import_settings`, `set_import_settings`, `read_text_file`, `write_text_file`.
  - **Scenes:** `create_scene`, `open_scene`, `save_scene`, `save_all`, `list_open_scenes`, `set_active_scene`, `get_scene_hierarchy`, `add_scene_to_build`, `remove_scene_from_build`.
  - **GameObjects & components:** `create_gameobject`, `create_gameobjects`, `delete_gameobject`, `find_gameobjects`, `rename_gameobject`, `set_parent`, `set_transform`, `set_active`, `set_tag`, `set_layer`, `add_component`, `remove_component`, `get_component_properties`, `set_component_properties`.
  - **Prefabs:** `create_prefab`, `create_prefab_variant`, `instantiate_prefab`, `apply_prefab_overrides`, `revert_prefab_overrides`, `unpack_prefab`, `save_prefab_contents`.
  - **Scripts & serialized fields:** `create_script`, `attach_script`, `get_serialized_fields`, `set_serialized_field`.
  - **Selection & search:** `get_selection`, `set_selection`, `search`.
  - **Capture & screenshots:** `screenshot`, `capture_game_view`, `capture_scene_view`, `capture_editor_element`, `capture_runtime_element`.
  - **Build:** `build`, `build_status`.
  - **Console & diagnostics:** `console`, `clear_console`, `get_console_logs`, `get_performance_stats`.
  - **Editor menus & authoring root:** `menu`, `get_authoring_root`, `set_authoring_root`.
  - **Materials & shaders:** `get_material_properties`, `set_material_properties`, `get_shader_properties`, `list_shaders`.
  - **Animation & Animator:** `create_animation_clip`, `get_animation_clip`, `set_animation_curve`, `remove_animation_curve`, `create_animator_controller`, `get_animator_controller`, `add_animator_layer`, `add_animator_parameter`, `add_animator_state`, `add_animator_transition`.
  - **Timeline:** `create_timeline`, `get_timeline`, `add_timeline_track`, `add_timeline_clip`.
  - **Lighting:** `bake_lighting`, `cancel_lighting_bake`, `lighting_bake_status`, `clear_baked_lighting`, `get_lighting_settings`, `set_lighting_settings`.
  - **NavMesh:** `bake_navmesh`, `bake_navmesh_surfaces`, `cancel_navmesh_bake`, `navmesh_bake_status`, `clear_navmesh`, `get_navmesh_settings`, `set_navmesh_settings`.
  - **Occlusion culling:** `bake_occlusion_culling`, `cancel_occlusion_bake`, `occlusion_bake_status`, `clear_occlusion_culling`.
- Update Wrench
- Warn user if Unity Editor is started in non-automated mode.

## [0.2.0-exp.2] - 2026-06-24

- Fix security audit flaws
- First official published version

## [0.1.0-exp.1] - 2026-06-09

### This is the first release of _Unity Pipeline_.
