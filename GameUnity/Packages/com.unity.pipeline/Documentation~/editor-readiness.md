---
uid: editor-readiness
---
# Editor readiness for commands

Understand when the Editor can run commands, and how startup, Play mode, and modal dialogs change what the Pipeline server reports.

The Pipeline server can be running before the Unity Editor can run commands. After startup, the Editor imports assets and compiles scripts. Until it finishes, the server refuses commands that run on the Editor's main thread. It sends a busy reply that tells the client to retry, and `GET /api/status` reports the reason.

In Play mode, `GET /api/status` also reports whether the player loop is running.

A modal dialog, such as a prompt to save changes, blocks the Editor's main thread until someone closes it. While a dialog is open, the server refuses main-thread commands in the same way.

## Startup readiness

When the Editor opens a project that needs a full import, the Pipeline server starts and writes its descriptor file. At this point, the Editor hasn't yet imported its assets or compiled its scripts. Until then, the Editor can't run commands on its main thread. This settle period ends the first time the server sees the Editor idle after the server starts.

During the settle period:

- `GET /api/status` reports a `status` of `settling` instead of `ready`. A client waits for `ready` before it sends commands.
- `POST /api/exec` refuses main-thread commands with an HTTP `503` response. The response marks the refusal as retryable, so a client can tell it apart from a command that failed.
- The server doesn't create a detached job for a main-thread command, so a job can't start in the background before the Editor is ready.
- Commands that don't run on the main thread still run, such as `script recompile_status`, `package status`, and `console get`. So does `editor status`. A client can use them to follow the Editor's progress.

The following example is the busy response by default:

```json
{
  "success": false,
  "error": "Server Busy",
  "errorDetails": "The Editor is still settling after startup (importing assets / compiling scripts), so main-thread commands are not serviceable yet. Retry once it is ready.",
  "status": "busy",
  "busyReason": "settling",
  "retryable": true
}
```

The `busyReason` field gives the cause. Its values match the `status` values of `GET /api/status`: `settling` during the settle period, and `blocked_by_dialog` while a modal dialog is open. A client reads `busyReason` to find the cause. Whether the `dialogs` field has entries isn't a reliable sign of the cause. When the request sets `"verbose": true`, the response also includes the `command` and `executedAt` fields. For more information, refer to [Command request reference](command-request-reference.md).

The settle period happens once per Editor session. After the Editor is idle for the first time, the server reports `ready` for the rest of the session. The server doesn't return to `settling` after a domain reload, or when a script compile or asset import starts later in the session. When the Editor opens a project that doesn't need a full import, the settle period ends immediately.

## Player loop status in Play mode

A `playMode` value of `playing` means the Editor is in Play mode, not that the game is running. An Editor that a client drives from a terminal is usually unfocused. If you disable **Run In Background** (`Application.runInBackground`), Unity pauses the player of an unfocused Editor. The Editor stays in Play mode, but its player loop stops. Commands that render on demand, such as `capture game_view`, still return a frame. [Auto-tick](commands/editor-lifecycle-and-observability.md#editor-set_auto_tick) doesn't prevent the pause.

In Play mode, `GET /api/status` and `editor status` add three fields that show whether the player loop runs: `frameCount`, `playerLoopTicking`, and `runInBackground`. `playerLoopTicking` gives the most direct answer. Two reads of `frameCount` within the same frame can match, even when the loop runs normally. `runInBackground` shows the setting, not whether the loop runs, so it can be `true` while the game is paused. For a description of each field, refer to [Status response fields](server-endpoints-reference.md#status-response-fields).

Servers older than these fields never send them. In Play mode, a missing field means the state is unknown, not that the player loop has stopped.

## Modal dialogs

While a modal dialog is open, the Editor can't run any command on its main thread. The server detects two kinds of modal dialog through `UnityEditor.EditorDialogEvents`: message boxes that the operating system draws, such as a prompt to save changes, and `EditorWindow` modals. It doesn't detect the operating system's file and folder pickers, or dialogs that open in other ways. For those dialogs, a client needs another signal, such as a command timeout.

While a dialog that the server detects is open:

- `GET /api/dialog` reports the open dialogs. Its response has an `active` field and a `dialogs` array. Each entry in `dialogs` has the fields `id`, `source`, `title`, `message`, `level`, `buttons`, `openedAt`, and `dismissedAt`.
- `GET /api/status` reports a `status` of `blocked_by_dialog` instead of `ready`. Its `dialog` field describes the first open dialog, with the same fields as an entry in `dialogs`. As a result, the endpoint that clients check most often doesn't report `ready` while the Editor can't run commands.
- `POST /api/exec` refuses main-thread commands with an HTTP `503` response. The response has the same fields as the busy response during startup. Its `busyReason` is `blocked_by_dialog`, and it also has a `dialogs` array.

`editor status` is the only main-thread command that still runs while a dialog is open. It returns an HTTP `200` response with the values that the server recorded just before the dialog blocked the main thread. These values stay accurate, because the Editor can't compile scripts, reload the domain, or change Play mode while the dialog blocks its main thread. The player loop fields are different: the server reads them when the request arrives, so `playerLoopTicking` changes to `false` while the dialog blocks the loop. The response also has a `status` of `blocked_by_dialog` and the same `dialog` field as `GET /api/status`, so a client can tell a blocked Editor from an idle one.

## Additional resources

- [Pipeline server connections](pipeline-server-connections.md)
- [Manage long-running commands](manage-long-running-commands.md)
- [Editor lifecycle and observability commands](commands/editor-lifecycle-and-observability.md)
