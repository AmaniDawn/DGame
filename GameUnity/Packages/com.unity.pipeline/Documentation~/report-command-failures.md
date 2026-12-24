---
uid: report-command-failures
---
# Report command failures

Report command failures with an exit code and an error that tells the caller what failed and why, so the caller can fix the problem or retry.

When a command fails, its error and exit code are all the caller gets. The caller is often an agent that can't read the command's code or attach a debugger, so it decides its next step from the error. The error must say what went wrong and why. A vague error leaves the caller to investigate instead.

This page applies to commands that return `ExitCode` or `Task<ExitCode>`. A command with the [legacy signature](introduction-custom-commands.md#legacy-command-signature) reports a failure through the response it returns instead.

Follow these rules in every command:

- Log at least one error for each failure.
- Name what failed and on which input, and keep the reason Unity or the exception gave.
- Check the results of Unity APIs.
- End a failure by who can cause it, and handle exceptions as described.
- Report what was skipped.
- Test the failure.

The rest is recommended: saying what to do next, keeping an error to one or two sentences, and logging the steps that lead to a failure.

## Log at least one error for each failure

Before a command returns anything but `Success` or `Cancelled`, it logs at least one `cmd.Log.Error` that says why. A cancelled command needs no error, because the caller asked it to stop. A command that doesn't gets only `Command 'group name' returned Failed.` from the pipeline, which tells the caller nothing it didn't know. A warning doesn't count as an error.

```csharp
[CliGroupCommand(Group, "Open a scene.", Effect = CommandEffect.Destructive)]
internal static ExitCode Open(CommandContext cmd, [CliArg("path", "Scene to open", Required = true)] string path)
{
    if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))
    {
        cmd.Log.Error($"No scene at '{path}'. Find it with 'asset find --type SceneAsset'.");
        return ExitCode.NotFound;
    }

    EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
    cmd.Result.Write(new { path });
    return ExitCode.Success;
}
```

## Write an error the caller can act on

An error says:

- **What failed, and on which input.** Name the path, object, value or flag it was about, as the caller passed it.
- **Why, when the command knows.** Pass on the reason Unity or the exception gave rather than replacing it with a summary of your own.
- **What to do next, when there is a clear step.** The command to run first, the flag to change, or the values that are accepted.

Keep it to one or two sentences. Detail that only helps diagnose goes to `Debug` (refer to [Log the steps that lead to a failure](#log-the-steps-that-lead-to-a-failure)).

| **Instead of** | **Write** |
| :--- | :--- |
| `Not found.` | `No GameObject at 'Level/Player' in the active scene 'Main'.` |
| `Invalid argument.` | `--mode must be one of: single, additive; got 'merge'.` |
| `Failed to save.` | `Couldn't save 'Assets/Main.unity': the file is read-only.` |
| `Operation failed.` | `Can't start recording in edit mode. Enter Play mode first with 'editor.playmode start'.` |

## Check the results of Unity APIs

Many Unity APIs report a failure through what they return rather than by throwing: `null`, `false`, an empty string, or an error string, such as `AssetDatabase.MoveAsset`'s. Check what the API returns, fail on it, and log the error string it returns when it has one:

```csharp
var error = AssetDatabase.MoveAsset(from, to);
if (!string.IsNullOrEmpty(error))
{
    cmd.Log.Error($"Couldn't move '{from}' to '{to}': {error}");
    return ExitCode.Failed;
}
```

Check what could be missing, such as an asset, a component or the active scene, before using it, and name what is missing in the error. A `NullReferenceException` reaches the caller as `Object reference not set to an instance of an object.`, which says neither what was missing nor where.

When an API logs its reason to the Console and only returns `false`, say so in the error, so that the caller reads it with `console get` rather than retrying.

## End a failure by who can cause it

Who can cause a failure decides how the command ends and what its error holds:

| **Who can cause it** | **Example** | **How the command ends** | **What the error holds** |
| :--- | :--- | :--- | :--- |
| The caller, with a value they passed | A mode that isn't one of the accepted values, a malformed path | `InvalidUsage` | The value, as the caller passed it |
| The caller, by naming something that doesn't exist | A missing asset, session or camera | `NotFound` | The name, as the caller passed it |
| The project, the Editor's state or an API's failure | A read-only file, no GPU, a Unity API that refused | `Failed`, or `TimedOut` | What was being done, and the reason Unity gave |
| The command's own code: a bug | A null where the code expects a value, a call off the main thread | The exception leaves the command | The exception, with its type and stack trace |

The first three are failures the caller can act on: they fix an argument, fix a reference, or change the project and retry. The command reports them. The last one is not the caller's to fix, and the pipeline reports it: it logs any exception that leaves a command, other than `InvalidUsageException` and an `OperationCanceledException` after `cmd.CancellationToken` was cancelled, with its type and stack trace, and ends the command with `Failed`, or with `TimedOut` for a `TimeoutException`. An `OperationCanceledException` that an API throws while the token isn't cancelled, such as for its own timeout, is logged and ends the command with `Failed` like any other exception.

## Handle exceptions

- **Report a wrong input with `InvalidUsageException`, or by returning `InvalidUsage`.** Throw it where the input is checked, even deep in a helper, with a message that names the input as the caller passed it. The pipeline logs only the message and ends the command with `InvalidUsage`. Don't throw `ArgumentException` for this: an `ArgumentException` that leaves a command still ends as `InvalidUsage`, but that is deprecated, and any call can throw one.
- **Return `NotFound` for something the caller named that doesn't exist.** A helper that looks it up returns whether it found it, such as `TryFind(name, out found)`. Don't infer it from an exception's type: `catch (ArgumentException) { return NotFound; }` also ends Unity's own `ArgumentException`s about something else as `NotFound`.
- **Catch an exception that a call throws when the project, the Editor or an API fails, at that call.** Put the `try` around that call, not around the command's body or a block of calls, where it would report a bug or a call added later with the same message. Catch the type it throws and keep its message, since it holds the reason: `cmd.Log.Error($"Couldn't read '{path}': {ex.Message}");`. Then return `Failed`, or recover and go on, such as by skipping an item with a warning. A `catch` that reports nothing ends the command as if it had succeeded. Report through `cmd.Log`, even from a helper: `UnityEngine.Debug` writes to the Editor log, which the caller doesn't see. Catch every exception only around one call into code that can throw anything, such as a method invoked through reflection or a menu item.
- **Have your own helper return a failure the caller should hear about.** Use `TryX(…, out value, out string error)`, or a result type that carries an error, and check what it returns at every call.
- **Let a bug leave the command.** A check that fails only when the command's own code is wrong stays a `throw new InvalidOperationException(…)`, not a `Debug.Assert`, which only logs and is gone in a release build. Nothing in the command catches it, and the pipeline reports it, with its type and stack trace, as the bug it is.
- **Let `OperationCanceledException` propagate when `cmd.CancellationToken` is cancelled** (refer to [Handle cancellation](write-command-handler.md#handle-cancellation)).

## Report what was skipped

A command that skips some items but still produces a valid result exits with `Success` and logs a warning. The warning says how many items were skipped and why, naming at least the first one: `Skipped 2 of 40 scenes; 'Assets/Intro.unity' is read-only.` A count alone sends the caller looking for which items were skipped and why. When every item fails, the command fails.

## Log the steps that lead to a failure

Log at `Debug` the decisions a failure depends on, such as what a name resolved to, which path was tried or which case applied. A caller that doesn't understand an error reruns the command with `--log-level debug` (refer to [Log level](connectivity.md#log-level)) and reads those steps rather than reproducing them.

## Test the failure

Test each failure the command reports, not only its exit code. Assert that the error names what it's about, such as the path the caller passed: a test that checks only for `NotFound` still passes when the error says `Not found.`

## Additional resources

- [Write a command handler](write-command-handler.md)
- [Command results reference](command-results-reference.md)
