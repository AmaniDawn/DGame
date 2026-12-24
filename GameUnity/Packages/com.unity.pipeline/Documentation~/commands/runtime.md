---
uid: runtime
---
# Runtime commands

Explore commands that run in a Player, such as commands to get status, quit, set the frame rate and time scale, read logs, evaluate code, and reload code.

The Player server serves these commands. Many require a development build with the runtime Pipeline enabled — refer to [Introduction to the runtime Pipeline](../runtime-setup.md). Commands tagged `runtime` target a running Player: they are registered and listed everywhere, but they can only do something useful against a Player, and an Editor batch refuses them.

### `runtime status`
Get comprehensive runtime application status.

No parameters.

**Returns:** `RuntimeStatusResponse`, one result. `IsFocused` is `Application.isFocused`: simulated input is held back while it is `false`. `RunInBackground` is `Application.runInBackground`: when it is `false`, the Player pauses while unfocused.
**Notes:** `MainThreadRequired = true`, tagged `runtime`.

### `runtime quit`
Gracefully quit the Unity application. In the Editor, behaves like editor quit.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `exit-code` | No | `0` | Exit code for the application |

**Returns:** `{ exitCode }`. What it scheduled is logged at `info`.
**Notes:** `MainThreadRequired = true`, tagged `runtime`. In the Editor it quits the Editor like [`editor quit`](editor-lifecycle-and-observability.md#editor-quit) with no flags, so unsaved changes make it fail.

### `runtime set_target_frame_rate`
Set the target frame rate for the application.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `frame-rate` | Yes | `–` | Target frame rate (-1 for platform default, 0 for unlimited) |

**Returns:** `{ frameRate, previousFrameRate }`.
**Notes:** `MainThreadRequired = true`, tagged `runtime`.

### `runtime set_time_scale`
Set the time scale for the application.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `scale` | Yes | `–` | Time scale multiplier (0.0 to pause, 1.0 for normal speed) |

**Returns:** `{ scale, previousScale }`.
**Errors:** a negative `scale` exits `InvalidUsage` and changes nothing.
**Notes:** `MainThreadRequired = true`, tagged `runtime`.

### `runtime simulate_key`
Simulate a keyboard key event (Input System). Drives the running app.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `key` | Yes | `–` | Input System Key name, for example, Space, W, Enter, LeftArrow. |
| `action` | No | `press` | One of `down`, `up`, or `press` (down+up). |

**Returns:** `{ Command, Detail }`, the detail naming the key and action injected.
**Errors:** on stderr, with a non-zero exit code: `InvalidUsage` for an unknown key or action; `Failed` when no keyboard is present in a Player, or when the Input System is unavailable (the error says how to enable it).
**Notes:** `MainThreadRequired = true`, tagged `runtime`. Requires the Input System package (`ENABLE_INPUT_SYSTEM`).
The event is queued, not processed: the app's next frame (in Edit Mode, the next Editor update) sees it, so the command returns before the key is down. `press` holds the key until one input update has applied it (one frame; with Fixed update mode, a fixed step or two), which both `wasPressedThisFrame` and `isPressed` see; use `down` and `up` for longer holds. While Play Mode is paused, input waits until play resumes or steps a frame, and is dropped if Play Mode stops first; the command logs a warning. In Fixed update mode, wait for a fixed step between commands: two commands before one runs can leave only the last one's keys held.
Input reaches the app whether or not it has focus: in Play Mode, a simulated event switches the Input System to `AllDeviceInputAlwaysGoesToGameView` and `IgnoreFocus` until Play Mode stops (in a Player, for the rest of the session), and re-enables a keyboard disabled while in the background. The project's Input System settings asset isn't changed. A batch-mode Editor has no keyboard, so one is added; a Player never gets one.
The key reaches the Input System only. UI Toolkit panels receive no `KeyDownEvent`, `KeyUpEvent` or text from it, because UI Toolkit reads keys from the IMGUI event queue; when a runtime panel has a focused element, the command logs a warning saying so. Navigation keys (arrows, Tab, Enter, Escape) can still move focus or submit through UI Toolkit's navigation events.

### `runtime simulate_pointer`
Simulate a mouse/pointer event at screen coordinates (Input System).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `x` | Yes | `–` | Screen X in pixels (origin bottom-left). |
| `y` | Yes | `–` | Screen Y in pixels (origin bottom-left). |
| `action` | No | `click` | One of `move`, `down`, `up`, or `click` (down+up). |
| `button` | no | `left` | left \| right \| middle. |

**Returns:** `{ Command, Detail, Hits }`: the detail names the position, action and button injected; `Hits` lists everything under the position, front-most first, and only the first entry receives the event, except as noted below; each `{ Kind, Name, Type?, Source? }`. `Kind` is `uitoolkit` (with the element's `Type` and its panel as `Source`, omitted for a panel no `UIDocument` hosts), `ugui` or `physics` (with the raycaster as `Source`). `Hits` is empty when nothing is there.
**Errors:** on stderr, with a non-zero exit code: `InvalidUsage` for an unknown action or button; `Failed` when no mouse is present in a Player, or when the Input System is unavailable (the error says how to enable it).
**Warnings:** a `click` or `down` that reaches nothing still reaches the Input System's mouse and succeeds, with a warning naming the position and the screen size. When objects are there but no `EventSystem` has an enabled input module to dispatch to them, the warning names the front-most one instead.
**Notes:** `MainThreadRequired = true`, tagged `runtime`. Requires the Input System package (`ENABLE_INPUT_SYSTEM`).
As with `runtime simulate_key`, the event lands on the app's next frame, `click` holds the button the same way, input reaches the app in Play Mode without focus, and a batch-mode Editor gets a mouse added. Before Unity 7.0, UI Toolkit holds pointer events while the app is unfocused; in Play Mode in the Editor the command lifts that for UI Toolkit too, until Play Mode ends. A development player keeps the hold.

Positions are screen pixels with the origin at the bottom-left. In the Editor the screen is the Game view's render target, whatever window has focus: `capture game_view` reports its size as `gameViewWidth` × `gameViewHeight`. A panel's scale is applied, so a position over an element is the same whatever the panel's scale mode.

`Hits` follows how Unity dispatches the event, found when the command runs:
- With an `EventSystem` that has an enabled input module (uGUI package installed; modules derived from `PointerInputModule`, such as the legacy `StandaloneInputModule`, don't count, since they read `UnityEngine.Input`): its raycast hits, which order UI Toolkit panels, canvases and physics objects together. World-space panels are reported when their raycaster reports them. With a `PanelInputConfiguration` whose panel input redirection is `Never`, UI Toolkit still dispatches its own panels: their hits come first, and the `EventSystem` also dispatches to the first hit after them.
- With an `EventSystem` and no enabled input module, the `EventSystem` dispatches nothing: `Hits` holds only the panels UI Toolkit still dispatches itself (none unless redirection is `Never`), and a `click` or `down` that reaches nothing warns naming what is there.
- Without one, only UI Toolkit dispatches: the topmost element of each screen-space panel, by the panel settings' sorting order; the order of panels with the same sorting order isn't defined. Panels on another display or in world space are skipped: a screen point on the main display doesn't reach them. A panel with a target texture is included: UI Toolkit hands it screen positions as its own.
- After a `down` on a UI Toolkit element that captures the pointer, such as a `Button`, the following events go to that element until the pointer is released, so it comes first in `Hits` wherever the position is.

### `console write`
Write a message to Unity console.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `message` | Yes | `–` | Message to log to console |
| `level` | No | `info` | Log level: info, warning, error |

**Returns:** `{ level, message }`: the level it logged at and the message. An unknown `level` logs at `info`, with a warning on stderr.
**Errors:** an empty `message` exits `InvalidUsage`.
**Notes:** `MainThreadRequired = true`, tagged `runtime`.

### `console get`
Get captured Unity console output (Editor or Player; supports tail, level filtering, and follow via a cursor).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `tail` | No | `100` | Maximum number of most-recent entries to return. |
| `level` | No | `log` | Minimum severity to include: `log`, `warn`, or `error`. |
| `since` | No | `-1` | Cursor: only return entries newer than this seq. Use the 'cursor' from a previous response to follow. |
| `since-session` | no | `–` | Session the `since` cursor came from: pass the `session` from a previous response. A cursor from another session is refused and the tail returned with `reset=true`. |

**Returns:** `ConsoleLogResponse`, one result: its entries travel with the `cursor` and `session` that follow them.
**Notes:** `MainThreadRequired = false`. Available in both the Editor and player builds.

A cursor is only meaningful paired with the `session` that issued it. Sequence numbers restart from
zero when the Editor restarts (the buffer is persisted under `Temp/`, which Unity deletes at every
launch), so a cursor from an earlier session names different entries. Always echo `session` back as
`since-session`; when the pair cannot be honored the response sets `reset=true`, returns the tail
instead of nothing, and gives you a fresh `cursor`/`session` to adopt.

In the Editor, compile errors and warnings leave the entries once a compile removes them from the
Editor console, so after a clean compile `console get` no longer lists the errors it fixed.

Beyond the entries, the response carries:

- `counts` — errors/warnings/logs the buffer currently retains, before the level filter and `tail`.
- `groundTruth` — what the Editor itself reports: `compilationFailed`, `compiling`, the Editor
  console's own `consoleErrors`/`consoleWarnings`/`consoleLogs`, whether the buffer has been
  `seeded` from the console's store, and `ageMs` for how stale the sample is. Null in a player.

`groundTruth.consoleErrors` exceeding `counts.error` means the Editor console is showing entries the
buffer does not hold. That is expected for output produced before the package was first imported;
otherwise it is the signal that something was missed.

### `console status`
Console ground truth and buffer counters without pulling entries: compile-failure flag, Editor
console counts, and the buffer's retained counts and cursor.

No parameters.

**Returns:** `ConsoleLogResponse` with an empty `entries` array.
**Notes:** `MainThreadRequired = false`. Cheap enough to poll in a loop while a compile runs; use
`console get` when you want the entries themselves.

### `console clear`
Clear the captured log buffer and the Unity Editor console.

No parameters.

**Returns:** `{ cleared: true }`
**Notes:** Available in both the Editor and player builds; in a player only the captured buffer is
cleared, since there is no Editor console. Editor compile errors are logged as sticky entries, which
Unity's own clear skips, so they remain in the Console window until the next compile completes.
Clearing keeps the cursor, so a client following `console get` sees `dropped=true` on its next poll
rather than silently skipping the window that was cleared.

### `script eval`
Runs in a Mono desktop development Player as well as the Editor; IL2CPP players refuse it. For more information, refer to [`script eval`](scripts.md#script-eval) in Script commands.

### `script.methodreload reload`
Compile and apply [MethodReload] edits from a source file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `filename` | Yes | `–` | Source file containing [MethodReload] methods, under Assets/ or a loaded package, such as `Assets/Scripts/Player.cs`. A relative path is tried under `Assets/`, then `Assets/Scripts/`, then against the working directory (the project root in the Editor). |
| `timeout` | No | `60` | Compilation timeout in seconds. |
| `assembly-dir` | No | `–` | Directory to save compiled assemblies to disk. Optional; by default, assemblies stay in memory only. A relative path resolves against the working directory (the project root in the Editor). |
| `pdb` | No | `false` | Emit debug symbols (portable PDB) mapped to the original source so breakpoints bind in your editor. Compiles unoptimized. |

**Returns:** `{ AssemblyName, Items }`: the assembly it loaded and the ids of the methods it registered. When every method already matches the compiled baseline it reloads nothing: `AssemblyName` is empty and `info` says so. Methods it compiled but skipped are warnings on stderr.
**Errors:** Every failure exits `Failed`, with the reason on stderr: an empty or unknown file, a file outside `Assets/` or a loaded package, a compile error, or an edit that compiled but bound no method (each skip reason follows as an error).
**Notes:** `MainThreadRequired = true`. For more information, refer to [Reloading code](../method-reload.md).

### `script.methodreload reload_editor`
Compile [MethodReload] edits and run them through the IlInterpreter VM in this process instead of `Assembly.Load` (only a minimal host API + the target type are available). It compiles in this process, so it runs in the Editor and Mono desktop development builds, not in IL2CPP players.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `filename` | Yes | `–` | Source file containing [MethodReload] methods, under Assets/ or a loaded package, such as `Assets/Scripts/Player.cs`. A relative path is tried under `Assets/`, then `Assets/Scripts/`, then against the working directory (the project root in the Editor). |
| `timeout` | No | `60` | Compilation timeout in seconds. |
| `assembly-dir` | No | `–` | Directory to also save the compiled IL to disk. Optional; by default, the IL stays in memory only. A relative path resolves against the working directory (the project root in the Editor). |
| `pdb` | No | `false` | Emit a portable PDB mapped to the original source. Runtime errors already report source lines on this backend, so this only matters if you also want the .pdb on disk. |

**Returns:** `{ AssemblyName, Items }`, with the same warnings and failures as `script.methodreload reload`.
**Notes:** `MainThreadRequired = true`. The public-members-only constraint of `script.methodreload reload` does not apply. For more information, refer to [Editor interpreter](../method-reload.md#editor-interpreter).

### `script.methodreload reload_player`
Compile a file's (or folder's) [MethodReload] methods in the Editor and push the IL to connected development players over PlayerConnection (IL2CPP-safe), then wait for each player to apply it. Folders are walked recursively; files that do not mention `MethodReload` are skipped.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `filename` | Yes | `–` | Source `.cs` file or a folder containing [MethodReload] methods, such as `Assets/pong.cs` or `Assets/Scripts`. A relative path is tried as a folder against the project root, then under `Assets/`; otherwise as a file under `Assets/`, then `Assets/Scripts/`, then against the project root. |
| `player` | No | `-1` | Target connected player id; `-1` broadcasts to all connected players |

**Returns:** For a file, `{ file, pushed, diagnostics? }`; for a folder, one record per reloadable file, `{ file, pushed, error?, diagnostics? }`. `pushed` is true once every target player has applied the push. The push summary, with each player's ack, is logged at the `info` level. A file that fails to compile, that a player rejects, or that a player does not apply within 5 seconds of receiving it fails (`Failed`, exit 6) with the error and its diagnostics on stderr; a folder with any failed file fails after writing every record. A path that doesn't exist, or a folder with no reloadable file, exits `NotFound` (13).
**Notes:** `MainThreadRequired = true`, async, so it cannot run in `job batch`. Right after an Editor domain reload a push waits up to 10 seconds for the player's handshake. Served by the **Editor** server (it needs Roslyn and PlayerConnection), not the Player; the Player only needs the runtime Pipeline driver, not its HTTP server. For more information, refer to [Player interpreter](../method-reload.md#player-interpreter).

### `script.methodreload status`
Show current method reload registry status and statistics.

No parameters.

**Returns:** `{ ReloadableMethodCount, ActiveOverrideCount, LoadedTypeCount, ActiveOverrideIds }`.
**Notes:** `MainThreadRequired = true`, tagged `scripts/methodreload`. Reachable on an Editor server too — it only reads registry statics.

### `script.methodreload generate_link_xml`
Generate the method-reload `link.xml` at `ProjectSettings/Packages/com.unity.pipeline/MethodReload.link.xml`. Development builds pass it to the linker while **Enable in Development & Profiled Builds** is on, so method reloaded onto an IL2CPP device can call any member of a type the game already uses. Same as **Generate link.xml** in Project Settings → Pipeline → Runtime → Method Reload.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `delete` | No | `false` | Remove the generated file instead of (re)generating it. |

**Returns:** `object` with `path` and `stats` (types kept per source: referenced engine/package types, the game's own types, the interpreter's host surface, `[MethodReload]` targets; file size). With `delete=true`: `deleted` (whether a file existed) and `path`.
**Notes:** `MainThreadRequired = true`. A one-line summary of the stats is logged at the `info` level. Reads the compiled player assemblies under `Library/ScriptAssemblies`, so run it after a successful compile. The file is a snapshot: run again after larger code changes. For more information, refer to [Method reload and code stripping](../runtime-setup.md#method-reload-and-code-stripping).

### `script.methodreload cleanup`
Remove old method reload DLL versions and clear registry.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `assembly-dir` | Yes | `–` | Directory containing assemblies to cleanup. A relative path resolves against the working directory (the project root in the Editor). |
| `force-domain-reload` | No | `true` | Force Unity domain reload after cleanup |

**Returns:** `{ DeletedFiles, DomainReloadRequested }`. A failed cleanup exits `Failed`, with the reason on stderr.
**Notes:** `MainThreadRequired = true`, tagged `scripts/methodreload`. Reachable on an Editor server too, but excluded from `job batch`: it requests a domain reload, which would tear the batch down mid-run.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
