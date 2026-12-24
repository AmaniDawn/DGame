---
uid: editor-lifecycle-and-observability
---
# Editor lifecycle and observability commands

Explore commands to control Play mode, Editor focus, and menus, and to observe the Editor's state, console, and performance.

### `editor.playmode start`
Enter Unity Editor play mode, after importing changes made to project files on disk. Turns Run In Background on until play mode exits, so the game keeps running while the Editor is unfocused.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `run-in-background` | No | `true` | Turn Run In Background on for this Play session (`true`), or keep the project's own value (`false`) to reproduce how the game behaves when it loses focus. |

**Returns:** nothing. It logs `Entering play mode.` (or `Already in play mode.`, still a success) at the `info` level.
**Notes:** An unfocused Editor doesn't import files changed on disk, so the command runs an AssetDatabase refresh first, as [`asset refresh`](assets-and-files.md#asset-refresh) does. When scripts changed, the refresh starts a compile: the command still succeeds, logs `Scripts changed on disk are compiling; play mode starts once compilation finishes.`, and Unity enters Play mode after the compile and its domain reload. If that compile fails, Unity stays in Edit mode.

An Editor driven from a terminal is usually unfocused, and Unity pauses the player of an unfocused Editor whose Run In Background (`Application.runInBackground`) is off: Play mode stops at the first frame while `editor status` still reports `"playing"`. Auto-tick ([`editor set_auto_tick`](#editor-set_auto_tick)) doesn't prevent this.

When the project's value is off, the command turns Run In Background on with the same recorded override as [`editor.playmode set_run_in_background`](#editorplaymode-set_run_in_background), and logs so at the `info` level: `Run In Background on until play mode exits; the project's value, off, is restored then and builds keep it`. The project's value comes back when the Editor returns to Edit mode, through `editor.playmode stop` or the Stop button, or right away if Unity refuses to enter Play mode. A build and `ProjectSettings/ProjectSettings.asset` always keep the project's own value. During the session, game code reads `Application.runInBackground` as `true` and isn't sent `OnApplicationPause` when the Editor loses focus. With `run-in-background` set to `false` and the project's value off, it logs a warning that the game pauses while the Editor is unfocused. Entering Play mode from the Editor's Play button changes nothing.

While scripts have compile errors and none are compiling, including after the refresh, the command fails without entering Play mode; fix them and run `script recompile` first. While a compile runs, the previous compile's errors don't block it.

On Unity 6000.5 and later, while a Multiplayer Play Mode scenario asset is active (`editor.playmode get_scenario_status` reports `isDefaultScenario: false`), the command fails without entering Play mode or launching the scenario's players; run [`editor.playmode start_scenario`](multiplayer-play-mode.md#editorplaymode-start_scenario) instead.

### `editor.playmode set_run_in_background`
Override the project's Run In Background Player Setting so the Play-mode player loop keeps running while the Editor is unfocused.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `enabled` | No | `true` | Turn the override on (`true`), recording the project's own value so it can be restored later — or stop the override and restore the project's own value (`false`), unless the "Ensure editor runs in background in PlayMode" setting is still forcing it on right now. |

**Returns:** `{ runInBackground, overridden, projectValue }` — the live Run In Background value, whether an override (the command's or the Play-mode setting's) is holding it, and the project's own value. A sentence describing the state is logged at the `info` level; with `enabled: false` while the "Ensure editor runs in background in PlayMode" setting still forces it on, it is a warning instead.
**Notes:** [`editor.playmode start`](#editorplaymode-start) already turns Run In Background on for the Play session it starts. In a Multiplayer Play Mode clone, this command changes that clone's value in memory only and records no override: clones share the main project's settings file, where the override record belongs to the main Editor. Use this command to keep it on across Play sessions, or during a session to take over from the one `editor.playmode start` made. The override lasts until reverted or until the Editor quits. Its record lives in the same `UserSettings/Packages/com.unity.pipeline/EditorPipelineConfig.json` file as the rest of the editor server's settings, which is per-user and not version-controlled. If you turn Run In Background off yourself while the override is active, your value wins and the override ends; run the command again to bring it back. An Editor restart reloads the project's own value, which reads the same way, so an override from the command does not survive a restart. It stacks with, and survives independently of, the "Ensure editor runs in background in PlayMode" project setting (Project Settings > Pipeline > Editor): either one alone is enough to force Run In Background on, and it comes back off only once neither still calls for it. In the Editor, Run In Background is the project's Player Settings value — a build always uses the project's own value regardless of either override, and saving the project or quitting the Editor writes the project's own value to `ProjectSettings/ProjectSettings.asset`, so neither override can leak into a shipped build or into version control.

### `editor.playmode stop`
Exit Unity Editor play mode.

No parameters.

**Returns:** nothing. It logs `Exiting play mode.` (or `Already in edit mode.`, still a success) at the `info` level.

### `editor.playmode pause`
Toggle pause state of Unity Editor play mode (calling it again while paused resumes play mode).

No parameters.

**Returns:** `{ paused }`, the pause state after the toggle.
**Notes:** Outside play mode it changes nothing and fails (`Failed`, exit 6) with an error on stderr.

### `editor status`
Get detailed Unity Editor status and state information.

No parameters.

**Returns:** `StatusResponse` — `{ status, compiling, domainReloadInProgress, codeLoadCount, autoRefresh, playMode, sceneDirty, foreground, runInBackground, lastHeartbeat, projectPath, unityVersion, … }`, the same shape `/api/editor_status` answers with.
**Notes:** Immediate: it doesn't wait for the commands before it, only for the main thread. In Play mode the response also carries `frameCount` (`Time.frameCount`) and `playerLoopTicking` (whether the frame count advanced in the last second, `false` while paused). Both keys are absent in Edit mode. The response always carries `runInBackground` (`Application.runInBackground`, the setting; `playerLoopTicking` is whether frames actually advance). `/api/status` carries the same three keys in Play mode only; refer to [Play mode and the player loop](../connectivity.md#play-mode-and-the-player-loop).

`editor status` also always carries:

- `codeLoadCount`: how many times scripts have loaded in this Editor session. It is 1 after the Editor starts and goes up by one each time scripts reload. If it changes between two reads, scripts reloaded in between. It resets when the Editor restarts.
- `autoRefresh`: the Editor's Auto Refresh preference, `"enabled"`, `"disabled"`, or `"enabled_outside_play_mode"`. When it isn't `"enabled"`, Unity doesn't pick up new or changed scripts on its own, so they don't compile until the Asset Database refreshes; run `script recompile` to refresh it.
- `autoTick`: whether [auto-tick](#editor-set_auto_tick) is keeping the Editor ticking, by your choice or for a test run in progress. While it is, `autoTickIntervalMs` gives its interval.
- `sceneDirty`: whether an open scene or the open prefab has unsaved changes. Check it after a command that may have edited the scene, such as `editor invoke_menu`.
- `foreground`: whether the Editor is the OS foreground app.

In Play mode it also carries `playModeGameViewFocused`, which is `Application.isFocused`. Simulated input is held back while it is `false`; run [`editor focus`](#editor-focus) to restore it. The key is absent in Edit mode.

### `editor get_bug_report_args`
Get the launch arguments the Unity Editor passes to the Unity Bug Reporter.

No parameters.

**Returns:** `{ unityProject, editorMode, editorAnalyticsId, editorLogOption, editorLogPath, companyName, productName, args }`. `args` is the flattened argument list (`--unity_project <path> --editor_mode <mode> …`, keys and values as separate unquoted elements). A value that doesn't apply is absent from the result and from `args`; `editorLogOption` is always present.
**Notes:** Mirrors the Editor's own Bug Reporter launch, minus `--origin`. `editorAnalyticsId` is a string, because the session id exceeds what a JSON number holds exactly; it is absent when Editor analytics is disabled. `editorLogOption` is `none`, `console`, `specified`, `project` or `global`. `args` can be appended after your own `--origin` (and `--mcp`) when you launch the Bug Reporter. The command reads the Editor command line only to look for the log flags; it never returns any other argument.

### `editor focus`
Bring the Unity Editor window to the foreground and, in Play Mode, give the Game view play mode focus.

No parameters.

**Returns:** `{ foreground, gameViewFocused }`. `foreground` is whether the Editor is the OS foreground app when the command returns. `gameViewFocused` is `Application.isFocused` after the command in Play Mode, and `null` outside it. When the Editor's internal window API can't be found, the focus call throws, or in Play Mode the Game view still doesn't have play mode focus, it exits `Failed` (6) with the reason on stderr.
**Notes:** `MainThreadRequired = true`. In Play Mode, simulated input is held back while `Application.isFocused` is false; this command restores it even when another app stays in front. Focus holds when the command returns: switching to another app afterwards clears it again. The OS can refuse to bring the Editor forward from the background (Windows does when another app holds the foreground): `foreground` is then `false` and the command warns but succeeds.

### `editor invoke_menu`
Execute an Editor menu item by path, or list available items when no path is given.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | No | `–` | Menu item path to execute, for example, "Assets/Reimport All". Omit to list available menu items. |

**Returns:** with a `path`, `{ path }` of the item it executed; without one, one record `{ path }` per available menu item, with the count logged at the `info` level. A path that doesn't exist or is disabled exits `NotFound` (13); `File/Exit` exits `InvalidUsage` (2), pointing to `editor quit`; a menu item that throws exits `Failed` (6). The reason is on stderr.
**Notes:** `MainThreadRequired = true`.

### `editor quit`
Quit the Editor without a save prompt. Fails if scenes or a prefab have unsaved changes, unless `--save` or `--discard` is passed.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `save` | No | `false` | Save every dirty open scene and the open prefab before quitting. Fails if a dirty scene has never been saved. |
| `discard` | No | `false` | Quit without saving unsaved scenes or prefab changes. |
| `exit-code` | No | `0` | Exit code for the Editor process. |

```bash
unity command editor quit             # fails and lists the unsaved scenes, if any
unity command editor quit --save      # saves them, then quits
unity command editor quit --discard   # drops them, then quits
```

**Returns:** `EditorQuitResult` (`quitting`, `exitCode`, `saved`, `discarded`). Unsaved changes without `--save` or `--discard`, a failed save, or `--save` in Play Mode exit `Failed` (6) with guidance on stderr; `--save` with `--discard` exits `InvalidUsage` (2).
**Notes:** `MainThreadRequired = true`. The Editor exits shortly after the reply is sent. In Play Mode, `--save` is refused; stop Play Mode first or pass `--discard`. Not batchable.

### `editor set_auto_tick`
Keep the editor ticking while unfocused by forcing EditorApplication.SignalTick at a throttled rate.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `enabled` | No | `true` | Turn auto-tick mode on (`true`) or off (`false`). |
| `interval-ms` | No | `16` | Minimum milliseconds between forced ticks. 0 = every update (max rate, pegs a CPU core). Default 16 (~60Hz). |
| `persist` | No | `true` | Persist this choice to SessionState so it survives a domain reload. Set `false` for a one-off/expensive setting, such as `interval-ms=0`, that should revert to the last persisted choice (or the default) after the next recompile instead of sticking for the rest of the session. |

**Returns:** `{ enabled, intervalMs, persisted }` — the auto-tick state after the call, and whether it was persisted. What changed is logged at the `info` level. Exits `Failed` (6) when the Editor's internal tick API can't be found.
**Notes:** `MainThreadRequired = true`. Auto-tick is off when the Editor starts. A test run turns it on until the run ends, then returns to your choice. Persisted in SessionState by default: your enabled/interval choice survives a domain reload (dies with the editor process/session). Auto-tick keeps the Editor's update loop, and with it compiles, test runs and command handling, at full rate while the Editor is unfocused. Unity runs `EditorApplication.delayCall` only while the Editor has focus; auto-tick runs it for an unfocused or minimized Editor, every 150 ms as Unity does. It doesn't keep Play mode running: an unfocused Editor pauses its player unless Run In Background is on, which [`editor.playmode start`](#editorplaymode-start) handles.

Use `persist=false` for a change you only want in effect until the next unrelated recompile — for example, a short profiling run at `interval-ms=0` (pegs a CPU core) or a one-off test/CI script — so it can't outlive its purpose and silently burn CPU for the rest of the session. Leave `persist` at its default `true` for a setting you want to remain in effect across recompiles, such as a 16ms tick you want for the whole session.

### `editor skill_info`
Check whether the `unity-pipeline` agent skill is installed for an AI agent client, and get the Unity CLI command that installs it. It looks for the skill's `SKILL.md` in each client's skills folder: in your home folder, and in the project and each folder above it up to the repository root.

```bash
unity command editor skill_info
```

No parameters.

**Returns:** `object` — `{"installed","locations":[{"clients","scope","path"}],"installCommand","packageInstallCommand","message"}`. `clients` lists every client that reads the copy: `codex` and `antigravity` share `.agents/skills`. `scope` is `user` or `project`; `installCommand` is `unity skill install <client> --skill unity-pipeline`. The human format prints where the skill is installed, or how to install it.
**Notes:** Editor only. Not immediate: it waits while another command runs.

### `diagnostics get_performance`
Read render, memory, and frame-timing stats (structured, read-only).

No parameters.

**Returns:** `PerformanceStats` — `{ render, memory, frameTiming }`.

### `diagnostics run_audit`
Run a Project Auditor static-analysis scan. Returns immediately; poll `diagnostics audit_status` until status is `completed`, then read the CSV.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `categories` | No | `–` | Comma-separated issue categories to scan, such as `Code,ProjectSetting,Texture`. Default: all categories. An unknown name is rejected with an error listing the valid values. |
| `output-path` | No | `–` | CSV output path (absolute, or relative to the project root). Defaults to `<project>/Temp/pipeline-audit/<scanId>.csv`. |

**Returns:** `object` — `{ status: "scanning", scanId, csvPath }`. Exits `InvalidUsage` for an unknown category, and `Failed` when Project Auditor is absent or a scan is already queued or running, with the reason on stderr.
**Notes:** Requires Project Auditor in the Editor. Only one scan runs at a time (a second call fails). Not cancellable: stop polling to abandon a scan.

### `diagnostics audit_status`
Get the status of the last audit: `idle` | `scanning` | `completed` | `failed` | `interrupted` | `unavailable`.

No parameters.

**Returns:** `AuditStatus` (JSON) — `issueCount` and `csvPath` are populated when `completed`; `error` when `failed`; `message` when `unavailable`.
**Notes:** `MainThreadRequired = false`, so it answers while a scan holds the main thread (Code analysis compiles assemblies). `interrupted` means a domain reload killed an in-flight scan — re-run `diagnostics run_audit`.

#### Project Auditor prerequisites

`diagnostics run_audit` needs both Project Auditor **and** its rules:

- **Project Auditor absent** — `diagnostics run_audit` fails immediately, and `diagnostics audit_status` reports `unavailable`.
- **Rules absent** — when Project Auditor ships as a built-in editor module, its rules (descriptors,
  API/obsolete databases, Roslyn analyzers) come from the separate `com.unity.project-auditor-rules`
  package. Without it Project Auditor registers no analysis modules and cannot analyze anything, so
  `diagnostics run_audit` returns `scanning` and the first `diagnostics audit_status` poll reports `unavailable` with a message
  naming the package to install. It never reports an empty `completed` scan, which would read as a
  clean project.

The CSV columns are `Category, Severity, Areas, Description, RelativePath, Line, DescriptorId, Recommendation`;
only diagnostics (things to fix) are emitted, not raw inventory rows.

### `diagnostics command_log`
Turn the command log on or off, or report whether it is on. Off by default.

```bash
unity command diagnostics command_log                  # report the state and the log file
unity command diagnostics command_log --enabled true   # start logging
unity command diagnostics command_log --enabled false  # stop logging
```

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `enabled` | No | — | `true` to log commands, `false` to stop. Omit to report the state only. |

**Returns:** `{ enabled, path }`
**Notes:** The setting is saved with the Editor Pipeline settings (**Log commands** in **Project Settings > Pipeline > Editor**) and applies at once.

While logging is on, every command the Editor runs, from the CLI, HTTP or any other client, is appended as one JSON line to `<project>/Logs/pipeline.log`:

| **Field** | **Meaning** |
| :--- | :--- |
| `time` | ISO-8601 UTC timestamp. |
| `command` | The command, as resolved, or as the client named it when it was refused. |
| `args` / `parameters` | The arguments as sent: command-line tokens, or a structured request's parameters. |
| `commandId`, `clientSource`, `clientName`, `caller`, `skill` | Who sent the command, as far as the client said. |
| `exitCode`, `success`, `failureKind`, `durationMs` | How it ended. |
| `refused` | `true` when it was refused before it ran (unknown command, bad arguments, Editor busy). |
| `output` / `error` | What the command returned, and why it failed. |

Fields with no value are left out. An argument is cut at 4 K characters, structured parameters at 16 K, and output and error at 64 K each, with `outputTruncated` / `errorTruncated` set. The log is moved to `pipeline_old.log` when a new Editor session starts.

Pipeline start and stop are written to the Editor log file, not the Console:

```
[Pipeline] Pipeline started (HTTP port 7801, protocol transport port 61014)
[Pipeline] Pipeline stopped
```

### `authoring get_root`
Get the base folder (under Assets/) that bare authoring paths resolve against.

No parameters.

**Returns:** `{ root }`, the authoring root, for example, `{ "root": "Assets" }`.

### `authoring set_root`
Set the base folder (under Assets/) that bare authoring paths resolve against and are confined to. Use 'Assets' for full project access.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `root` | Yes | `–` | Project-relative folder under Assets/, for example, Assets/AgentWork. Use 'Assets' to allow the whole project. |

**Returns:** `{ root }`, the authoring root now in effect.
**Fails:** `InvalidUsage` for a root outside `Assets/` or containing `..`.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
