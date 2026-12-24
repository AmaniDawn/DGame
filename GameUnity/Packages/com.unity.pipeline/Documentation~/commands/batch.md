---
uid: batch
---
# Batch command

Explore how to run several commands in one transactional request, with cross-operation result references, atomic Undo, and dry-run validation.

The `job batch` command runs several existing pipeline commands in a single request, with cross-operation result references, atomic Undo, and dry-run validation. It exists to collapse the round-trips of a "create → add components → wire fields" job (otherwise 10–90 sequential calls) into one request, and to add what `eval` structurally lacks: **transactionality and rollback**, so a failure mid-way never leaves partial state on a user-owned scene.

**Scope guard:** `job batch` is transactional object CRUD with references. It intentionally has **no** `invoke`/loop/conditional op types — arbitrary logic belongs in code-on-disk (`script run`/`script eval`), not in JSON. This keeps the command surface auditable and allowlistable.

### `job batch`
Run multiple registered commands in one transactional request.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `operations` | Yes | None | Ordered list of operations, each `{ id?, command, params }`. Max 200. |
| `transactional` | No | `true` | Group every op into one Editor Undo step and revert all applied ops if any op fails. Forced `false` when `on-error=continue`. Rejects commands whose mutations Undo cannot revert (refer to [Transactional restrictions](#transactional-restrictions)). |
| `on-error` | No | `abort` | `abort`: stop at the first failing op. `continue`: run every op, collecting per-op errors (forces `transactional=false`). |
| `dry-run` | No | `false` | Validate command names, parameters, reference topology, and excluded/non-batchable commands without mutating anything. |
| `result-fields` | No | None | Optional per-op result projection: a map of op id-or-index → array of result field paths to keep (context economy). |
| `timeout` | no | `60` | Timeout for the whole batch, in seconds. Checked before each op after the first; when it is about to run out, the remaining ops are skipped and a transactional batch rolls back. |

**Returns:** `BatchResult` — `{ results: [{ id?, command, success, result? | error?, output?, log?, skipped?, resultTruncated?, unmatchedResultFields?, revertible? }], applied, reverted, transactional, onError, undoGroup?, dryRun?, valid?, unmatchedResultFieldKeys? }`, written whether or not the batch succeeded.

**Exit codes:** `Success` when every op succeeded (or, on a dry run, validated). Otherwise:

| **Outcome** | **Exit code** | **stderr** |
| :--- | :--- | :--- |
| An op failed under `on-error=abort` | `Failed` (6) | the failing op and its error, and whether applied ops were reverted |
| One or more ops failed under `on-error=continue` | `Failed` (6) | how many ops failed; each op's `error` says why |
| The timeout was about to run out | `TimedOut` (14) | "batch timeout about to run out", with how far it got |
| The job was canceled | `Cancelled` (130) | "batch canceled", with how far it got; also in the job's `errorDetails` |
| A dry run found invalid ops (`valid: false`) | `InvalidUsage` (2) | how many ops failed validation |
| No operations, more than 200, an unknown `on-error`, or a malformed op `id` | `InvalidUsage` (2) | the error; no result is written |

**Notes:** Runs on the main thread. Each sub-operation goes through the same dispatch path as `/api/exec`, so its result is shaped identically to running that command standalone.

#### Operation shape

Each entry of `operations` is:

```json
{ "id": "createHead", "command": "component add", "params": { "target": "$root.instanceId", "type": "Rigidbody" } }
```

- `id` (optional) — a name for referencing this op's result from a later op. Must be unique within the batch and match `^[A-Za-z_][A-Za-z0-9_-]*$` (purely numeric ids would be ambiguous with index selectors, and `.` collides with the reference path separator).
- `command` — the registered command to run, written as `<group> <name>`, such as `gameobject create` (any command except the non-batchable ones below). It is resolved the way a raw request names a command: a group followed by a name in it (refer to [Connectivity](../connectivity.md#how-a-raw-request-names-its-command)). A group alone is refused as not a command. Results and errors name the command as `<group> <name>` however it was written.
- `params` — the command's parameters, same shape as `/api/exec` `parameters`. Operations are **always** `command` + `params`; the `argv`/`commandLine` raw forms are exec-only and are not accepted inside a batch operation.

#### Cross-operation references

Any **string** value in a later op's `params` may reference an earlier op's result:

```
"$<id-or-index>.<jsonPath>"
```

- `<id-or-index>` names an earlier op by its `id` or its 0-based index (an `id` match takes precedence).
- `<jsonPath>` is a Newtonsoft SelectToken path into that op's result, for example, `instanceId`, `components[0].instanceId`.
- `"$$"` escapes a literal `$` (so `"$$5"` is the literal string `"$5"`).
- References are **backward-only** and resolved as **whole values** (the entire string must be the reference). The substituted JSON token keeps its type, so an `instanceId` string deserializes into an `ObjectRef` parameter exactly as a literal would. References may appear anywhere in the parameter tree (including inside nested objects/arrays).
- Referencing an op that **failed** or was **skipped** errors explicitly (this can happen under `on-error=continue`); referencing a succeeded op that **returned no result** errors with "returned no result". A reference never silently resolves to `null`.
- References always resolve against the **full** result of the earlier op, even when the reported copy was truncated or projected via `result-fields`.
- **Result size bounds** (both measured in serialized UTF-8 bytes, in other words, wire size): a single op's reported result above **16 KiB** is replaced by a truncation marker (`resultTruncated: true` + a preview), and the **aggregate** of all reported results in one batch is bounded to **256 KiB** — past that, later results are elided the same way (the ops still execute; only the echoed copy is dropped). Use `result-fields` to project results down when a batch reads large objects.
- An op whose result, output, log or error was cut, or whose result couldn't be serialized and was replaced by an error, has `resultTruncated` set. The batch still succeeds, and logs a warning naming each such op by id (or index) and command.
- A malformed `result-fields` path never fails its op (the op has already executed); the bad path is reported inside the projection as `invalidResultFields`.
- A `result-fields` path that selects nothing in its op's result is listed in that op's `unmatchedResultFields`. A key that selects no op is listed in the batch's `unmatchedResultFieldKeys`: a key selects an op by its `id`, or by its index when its `id` isn't a key, so an index key is unmatched when the op's `id` is also a key. The batch still succeeds, and logs a warning naming them.

Example — create a GameObject, add a Rigidbody to it, then set the Rigidbody's mass:

```json
{
  "operations": [
    { "command": "gameobject create", "params": { "name": "Ball" } },
    { "command": "component add", "params": { "target": "$0.instanceId", "type": "Rigidbody" } },
    { "command": "component set_field", "params": { "target": "$1.instanceId", "field": "m_Mass", "value": 2.5 } }
  ]
}
```

#### Commands that take a `CommandContext`

A command that takes a `CommandContext` and returns its `ExitCode` (not a `Task<ExitCode>`, which a batch refuses like any async command) runs in a batch like any other, with these differences, since the batch's own reply carries what it produces:

- The result it writes through `Result.Write` is the op's `result`; records it writes through `Result.WriteRecord` are the op's `result` as a list. References and `result-fields` read it as they read any result.
- Any exit code other than `ExitCode.Success` fails the op: `on-error=abort` stops the batch, and a transactional batch rolls back. The op's `error` names the exit code, followed by what the command logged to Error; that log counts against the result size bounds like `output`, and when too little room is left to keep the command's name, `error` only names the command and its exit code. A command that throws fails the op the same way, with what it threw logged last. A result the failing command wrote is still reported as the op's `result`, but later ops can't reference it.
- What it writes to `Std.Out` is kept in the op's `output`, whether it succeeded or failed. What a command that succeeded logged to Error, such as a warning, is in `log`. Both count against the result size bounds above, after the op's `result`, and are cut past them; a cut sets `resultTruncated`.
- It logs at the batch request's `--log-level`, reads nothing from `Std.In`, and its `Arguments` are empty: its parameters come by name in `params`.

#### Atomicity

The whole batch runs inside one `AuthoringUndoScope`, so every op (each of which registers its own Undo operations) collapses into a **single** Editor Undo step. When `transactional` (the default) and the batch aborts — an op fails under `on-error=abort`, the time budget runs out, or the job is canceled — every applied op is reverted with `Undo.RevertAllDownToGroup` (including partial mutations registered by the failing op itself), the scene returns to its pre-batch state, and nothing is left on the Undo stack. `reverted: true` and the failing op's `error` are reported, and the batch fails.

#### Transactional restrictions

Rollback is only real for **Undo-tracked** mutations (scene objects, components, serialized fields). A transactional batch runs a command only when it declares `Revertible = true` on its `[CliGroupCommand]` or `[CliCommand]` attribute, or is `ReadOnly`. Any other command, a third-party one included, is **rejected** with a structured `not_batchable_transactional` error: asset and file writes, scene saves, Build Settings, project settings, baked data, and any command that doesn't declare it. Run them with `transactional: false`, or call them standalone. Their per-op result reports `revertible: false` so the limitation is visible.

The built-in commands that declare `Revertible`: `component add`, `component remove`, `component set_field`, `component set_properties`, `gameobject create`, `gameobject create_many`, `gameobject delete`, `gameobject rename`, `gameobject set_active`, `gameobject set_layer`, `gameobject set_parent`, `gameobject set_tag`, `gameobject set_transform`, `prefab instantiate`, `prefab revert_overrides`, `script attach`, `multiplayer.role set_game_object`, `multiplayer.role set_component`.

`component set_field` and `component set_properties` are revertible on a scene object, but save the file when they edit an asset (a `.asset`, or a component on a prefab asset). A transactional batch refuses them on an asset target with `not_batchable_transactional`, and a `transactional: false` batch reports `revertible: false` for that op. A dry run can't see the target, so it doesn't catch this.

`scene open` and `scene create` are **always** rejected inside a batch (even with `transactional: false`): they clear the Editor Undo stack, which would silently destroy the batch's ability to revert anything that ran before them.

#### Timing, budget and cancellation

The batch executes in a **single main-thread turn** — the Editor UI is frozen for its duration, bounded by `timeout` (frame-spanning execution is future work). The elapsed time is checked cooperatively before each op after the first; when the timeout is about to run out, the remaining ops are reported `skipped: true`, the batch fails with "batch timeout about to run out" on stderr, and a transactional batch rolls back. For long batches, submit the request as a detached job (`"job": true` on `/api/exec`), which has no timeout — jobs also make the batch cancelable: cooperative cancellation (`POST /api/job/cancel`) is checked between ops and aborts the batch the same way, exiting `Cancelled` with "batch canceled" on stderr. Per-op progress is reported (`op i/n: <command>`) and visible via `GET /api/progress`.

#### Dry run

`dry-run: true` validates without executing anything: it catches unknown commands, excluded/non-batchable (`not_batchable`) commands, transactional rejections (`not_batchable_transactional`), unknown/missing parameters, and unresolvable reference topology (unknown or forward references). It mutates nothing and reports `valid` plus a per-op `success`/`error`. It also lists the `result-fields` keys that select no op in `unmatchedResultFieldKeys`, with a warning, without making the batch invalid; it can't check paths, which need results.

#### Excluded commands

The following are rejected with a structured `not_batchable` error:

- **Out of scope:** `build run`, `build.target switch`, every command in the `package` group, `editor.playmode start`/`editor.playmode stop`/`editor.playmode pause`, `script recompile`
- **Arbitrary code:** `script eval`, `script run`, and nested `job batch`
- **Modal-dialog hazard:** `editor invoke_menu` (menu items can open modal dialogs that wedge an unattended batch)
- **Cannot make progress:** synchronous `job wait` — the batch holds the main thread for its whole turn, so the editor state a condition watches cannot change; the wait would just burn its timeout inside the batch. Run an async `job wait` before/after the batch instead (`job wait_status`/`job wait_cancel` are quick reads and stay batchable)
- **Undo-stack wipe:** `scene open`, `scene create`
- **Async commands** (`test run`, `test list`, and any command returning `Task`): they are completed by `EditorApplication.update` callbacks, which cannot fire while the batch holds the main thread — dispatching one would freeze the Editor permanently
- **Runtime-only commands**, such as `runtime set_time_scale`: they belong to the Player server surface and cannot execute on the Editor server

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
