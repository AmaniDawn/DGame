---
uid: command-results-reference
---
# Command results reference

Find the log levels, exit codes, and response fields you can use to report what a command did.

For step-by-step instructions, refer to [Write a command handler](write-command-handler.md).

## Log levels

The following table describes when to use each log level:

| **Level** | **Use for** | **Example** |
| :--- | :--- | :--- |
| `Error` | The command failed. Return an exit code other than `Success` with it. For more information, refer to [Report command failures](report-command-failures.md). | `cmd.Log.Error("Asset 'Assets/Player.prefab' not found.");` |
| `Warning` | Something unexpected happened, but the result is still valid. | `cmd.Log.Warning("Skipped 2 of 40 scenes; 'Assets/Intro.unity' is read-only.");` |
| `Info` | What the command did, as milestones rather than a line for each item. | `cmd.Log.Info("Imported 38 assets.");` |
| `Debug` | Decisions and internal state that help diagnose a problem. | `cmd.Log.Debug("Resolved 'Player' to Assets/Prefabs/Player.prefab.");` |

## Exit codes

A command returns one of the following `ExitCode` values:

| **`ExitCode`** | **Use when** |
| :--- | :--- |
| `Success` | The command did what the client requested. |
| `InvalidUsage` | The arguments are wrong in a way the parser can't detect, such as two flags that conflict. |
| `Failed` | The command failed. |
| `NotFound` | The target of the command doesn't exist, such as an asset path. |
| `TimedOut` | The command ran out of a time limit of its own, such as a batch's `timeout`. The request's own timeout is the pipeline's to report. |
| `Cancelled` | The user stopped the command, for example when they cancel a dialog it opened. |

For the `error` text that a client receives for each exit code, refer to [Failed command replies](command-request-reference.md#failed-command-replies).

## Response envelope

Whatever your command returns, the client receives a `CommandExecutionResponse`. If the command returns any exit code other than `Success`, or throws an exception, `success` is `false`. The `error` field names the category of the failure, and `errorDetails` holds the details, such as the exception's message or the errors the command logged.

The following table lists the main fields. Some responses carry more, such as `errorCode`, `retryable`, `status`, `argProblems`, and `dialogs`. For more information, refer to [Connectivity](connectivity.md).

| **Field** | **Type** | **Description** | **Included by default** |
| :--- | :--- | :--- | :--- |
| `success` | `bool` | Whether the command returned `ExitCode.Success`. | Always |
| `result` | `object` | The command's result: what it wrote with `cmd.Result`, with records as a list, or a legacy command's return value. | Always on success, even when the value is `null`. On failure, only if the command wrote a result. |
| `error` | `string` | The category of the failure when `success` is `false`, such as `Command Execution Failed`, `Not Found`, or `Request Timed Out`. | When not `null` |
| `errorDetails` | `string` | The details of the failure, such as the exception's message or the errors the command logged. | When not `null` |
| `warnings` | `string[]` | Guidance the server wants the caller to see, such as an unrecognized option value. | When not `null` |
| `command` | `string` | The full name of the command that ran, such as `asset delete`. | Only in verbose replies, and in replies to `argv` or `commandLine` requests |
| `executedAt` | `DateTime` | When the reply was produced. | Only in verbose replies |
| `executionTimeMs` | `long?` | How long the command took, in milliseconds. | Only in verbose replies |

### Default reply format

By default, the reply is compact: it has no indentation, leaves out the envelope's `null` fields, and leaves out `command`, `executedAt`, and `executionTimeMs`. A minimal successful reply is `{"success":true,"result":...}`.

The following rules apply to the default format:

- Only the envelope's `null` fields are removed. Fields inside `result` keep their `null` values, such as `"assetPath": null`, because a missing field would look the same as a field that doesn't exist or is misspelled.
- A successful reply always includes `result`, even when its value is `null`, because `null` can be the command's actual result, such as an unassigned object reference.
- A failed reply can include `result`. Some commands return data even when they fail. For example, [`test status`](commands/build-and-compilation.md#test-status) fails for a failed test run but still returns the run's counts and results, so clients must not ignore `result` on failure.
- Metadata is removed throughout the reply. If a command's result contains another response, such as the `EvalResponse` that `script eval` returns, its `executedAt` and `executionTimeMs` fields are also removed.

### Request options

Two request options change the reply format. You can use them separately or together.

| **Option** | **Effect** |
| :--- | :--- |
| `"verbose": true` | Returns the envelope's metadata fields, keeps `null` values in `message`, `error`, `errorDetails`, and `result`, and keeps metadata in nested responses. Other `null` fields, such as `warnings`, are still left out. Use it for debugging or to correlate requests. It also applies to replies for requests that fail validation. |
| `"omitNulls": true` | Removes `null` fields inside `result`. A successful reply still includes the `result` field itself, unless you also set `verbose`, in which case a `null` result is removed too. Use it only when you already know the result's schema, such as for large lists like `material list_shaders` that repeat `"assetPath": null` for each item. |

### GET endpoints

The `GET` endpoints, `/api/job` and `/api/progress`, don't use the envelope, so every field is part of the result. They include `null` fields by default and accept `omit_nulls=true` as a query parameter to remove them. If the value isn't recognized, such as `omit_nulls=1`, the reply keeps its `null` fields and includes a `warnings` field that lists the accepted values.

## Additional resources

- [Write a command handler](write-command-handler.md)
- [Command attributes reference](command-attributes-reference.md)
- [Connectivity](connectivity.md)
