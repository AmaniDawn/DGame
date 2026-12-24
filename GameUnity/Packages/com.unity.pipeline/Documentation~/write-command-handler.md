---
uid: write-command-handler
---
# Write a command handler

Write the body of a command so that it returns results, logs messages, reports failures, and stops when the user cancels it.

The handler is the code inside your command method. The pipeline passes the handler a `CommandContext`, which the handler uses to write its result and its log messages. The handler returns an `ExitCode` that says how the command ended. For an overview of the parts of a command method, refer to [Introduction to custom commands](introduction-custom-commands.md).

## Write the result

Write the command's result with `cmd.Result`. The pipeline sends the result to `stdout`, and log messages to `stderr`. When the client asks for formatted output, as the `unity` CLI does, the pipeline formats the result for the `--format` the user chose, such as a table, TSV, or JSON, so every command supports every format. Other clients, such as those that call over HTTP, get the result as JSON in the `result` field of the response. For more information, refer to [Output format reference](output-format-reference.md) and [Response envelope](command-results-reference.md#response-envelope).

> [!NOTE]
> TSV output has no nested values. It leaves out fields that hold an object or a list, with a warning that names them, and fails if the user names one with `--fields`.

How you write the result depends on whether the command returns one thing or a list.

### Write a single result

To write a single result, such as a status, a summary, or an object the command created:

1. Build the object that holds the result.
1. Pass the object to `cmd.Result.Write`:

   ```csharp
   cmd.Result.Write(new { path });
   ```

The pipeline sends the object to the client as the command's result. Call `cmd.Result.Write` only once. The pipeline throws an exception if the command calls it more than once, or calls both `cmd.Result.Write` and `cmd.Result.WriteRecord`.

### Write a list

To return a list:

1. Call `cmd.Result.WriteRecord` once for each item, as soon as the item is ready.
1. Write each item directly. Don't wrap the list in an object that carries it with its count.

The output streams to the client while the command runs. Each record becomes one table row, one TSV line, or one JSON object per line. An empty list writes nothing and exits with `0`.

The following command writes one record for each scene in the build:

```csharp
[CliGroupCommand(Group, "List the scenes in the build.", Effect = CommandEffect.ReadOnly)]
internal static ExitCode ListBuildScenes(CommandContext cmd)
{
    foreach (var scene in EditorBuildSettings.scenes)
        cmd.Result.WriteRecord(new { path = scene.path, enabled = scene.enabled });
    return ExitCode.Success;
}
```

## Write output that's not a result

To write output that's not part of the result, such as a file's raw contents, use `cmd.Std.Out`.

> [!IMPORTANT]
> Don't also write a result with `cmd.Result` in the same command. The extra output makes `--format json` output invalid.

## Change a result without breaking clients

Clients depend on the fields in a command's result.

To change a command's result without breaking clients, add new fields as you need them, in any release.

If you remove or rename a field, or change its type, existing clients break.

## Log messages

Log messages tell the user what the command does or why it failed.

To log a message:

1. Choose the level that matches the message. For what each level is for, refer to [Log levels](command-results-reference.md#log-levels).
1. Call the `cmd.Log` method for that level:

   ```csharp
   cmd.Log.Error("Asset 'Assets/Player.prefab' not found.");
   cmd.Log.Warning("Skipped 2 of 40 scenes because they are read-only.");
   cmd.Log.Info("Imported 38 assets.");
   cmd.Log.Debug("Resolved 'Player' to Assets/Prefabs/Player.prefab.");
   ```

The pipeline writes log messages to `stderr`, in the `--log-format` the user chose. The user's `--log-level` controls which levels appear, and the default is `warning`. The log level never changes what the command writes to `stdout`. For more information, refer to [Set the log level](format-command-output.md#set-the-log-level).

## Report how the command ended

To report how the command ended:

1. Decide whether the failure is one you expect, such as a missing asset or an exception that a call you make is documented to throw. Report a failure you expect with an exit code and an error, and catch its exception at the call that throws it, not around the whole command. A failure you don't expect is a bug: let its exception propagate. The pipeline logs the full exception, with its type and stack trace, as an error and ends the command with `ExitCode.Failed`, or with `ExitCode.TimedOut` for a `TimeoutException`. For more information, refer to [Handle exceptions](report-command-failures.md#handle-exceptions).
1. To report a wrong input, return `ExitCode.InvalidUsage`, or throw `InvalidUsageException` with a message that names the input. Throwing helps when a helper deep in the command checks the input. The pipeline logs only the message and ends the command with `ExitCode.InvalidUsage`.
1. Don't rely on `ArgumentException` to report a wrong input. An `ArgumentException` that leaves the command still ends it with `ExitCode.InvalidUsage`, with its message as the error, but this is deprecated: the next major version ends it with `ExitCode.Failed`, because any call the command makes can throw one. Throw `InvalidUsageException` instead.
1. If the command finds nothing to return, don't write a result. Return `ExitCode.NotFound` instead.
1. Return the `ExitCode` that describes the outcome. For a description of each exit code, refer to [Exit codes](command-results-reference.md#exit-codes).
1. Before you return anything other than `ExitCode.Success`, log the reason with `cmd.Log.Error`:

   ```csharp
   [CliGroupCommand(Group, "Open a scene.", Effect = CommandEffect.Destructive)]
   internal static ExitCode Open(CommandContext cmd, [CliArg("path", "Scene to open", Required = true)] string path)
   {
       if (string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))
       {
           cmd.Log.Error($"No scene at '{path}'.");
           return ExitCode.NotFound;
       }

       EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
       cmd.Result.Write(new { path });
       return ExitCode.Success;
   }
   ```

The pipeline handles the following cases itself, so your handler doesn't need to:

- The request times out.
- The server can't run commands right now.
- A modal dialog blocks the Editor.
- The command fails without an error in its log. The pipeline logs a one-line error for it. A warning doesn't count as an error.

After a command ends, or runs past its timeout, the pipeline ignores anything else it writes.

## Run a command across frames

A command that returns `ExitCode` and runs on the main thread, which is the default, blocks the main thread until it finishes. While it runs, the Editor doesn't repaint or show progress, and the command can stop only if it checks the cancellation token itself. If a command processes many items or waits for anything, make it async.

To make a command async:

1. Declare the method `async` and make it return `Task<ExitCode>`.
1. Give the frame back to the Editor with `await Task.Yield()`. Don't use `Awaitable.NextFrameAsync`, which never completes in Edit mode, or `Task.Delay`, which waits for clock time rather than frames.
1. If each item is quick to process, yield after a batch of items rather than after every item.
1. Keep the work on the main thread. Don't use `Task.Run`, and don't add `ConfigureAwait(false)` to an `await`, because most Unity APIs throw an exception when code calls them from another thread. You can use `CommandContext` from any thread.

The following command reimports each asset in a folder, yields after each one, and checks for cancellation:

```csharp
[CliGroupCommand(Group, "Reimport each asset under a folder.", Effect = CommandEffect.Idempotent)]
internal static async Task<ExitCode> Reimport(CommandContext cmd, [CliArg("folder", "Folder to reimport")] string folder)
{
    var imported = 0;
    foreach (var guid in AssetDatabase.FindAssets("", new[] { folder }))
    {
        var path = AssetDatabase.GUIDToAssetPath(guid);
        AssetDatabase.ImportAsset(path);
        cmd.Result.WriteRecord(path);
        imported++;
        await Task.Yield(); // Gives the frame back to the Editor.
        cmd.CancellationToken.ThrowIfCancellationRequested();
    }
    cmd.Log.Info($"Reimported {imported} assets.");
    return ExitCode.Success;
}
```

> [!NOTE]
> A [`job batch`](commands/batch.md) can't run an async command.

## Report progress

A client can show a command's progress while the command runs, through `GET /api/progress`. The `unity` CLI shows it as a progress bar in the terminal.

To report progress from a command, use one of the following methods:

- Call `CliProgress.Report(title, info, current, total, progress)`. You can call it from any thread, including while the command blocks the main thread.
- Run a `UnityEditor.Progress` item. The server reports it automatically.
- If your code already calls `EditorUtility.DisplayProgressBar` and `EditorUtility.ClearProgressBar`, replace them with `CliEditorProgress.DisplayProgressBar` and `CliEditorProgress.ClearProgressBar`. The Editor still shows its progress dialog, and the client also gets the progress.

When a command reports progress in more than one way, `CliProgress.Report` takes precedence over `UnityEditor.Progress` items.

For the fields a client receives, refer to [Progress response fields](server-endpoints-reference.md#progress-response-fields).

## Read piped input

To read input the client sends, such as text or a file piped to the `unity` CLI, make the command async and read from `cmd.Std.In`. A command that a client calls over HTTP, or that runs in a `job batch`, has no input.

`cmd.Std.In` has two methods:

- `await ReadLineAsync()` reads a line as UTF-8 text, and returns `null` when the input ends.
- `await ReadAsync(buffer)` reads the bytes as the client sent them, and returns `0` when the input ends.

Both methods wait for the client without holding the Unity Editor, and read from the same position, so a command can mix them, such as to read a header line followed by binary data. Cancellation ends the input, so check the cancellation token after the input ends.

The following command counts the lines piped to it:

```csharp
[CliGroupCommand(Group, "Count the lines piped in.", Effect = CommandEffect.ReadOnly)]
internal static async Task<ExitCode> CountLines(CommandContext cmd)
{
    var count = 0;
    while (await cmd.Std.In.ReadLineAsync() != null)
        count++;
    cmd.Result.Write(count);
    return ExitCode.Success;
}
```

## Handle cancellation

A user can stop a command at any time, with **Ctrl**+**C** in a terminal or SIGTERM from a script or CI job. When a request's timeout runs out, the pipeline also signals the token and reports the command as timed out. The command finds out through `cmd.CancellationToken`.

Cancellation works only if the command checks for it. A command that never checks the token runs to the end.

To handle cancellation:

1. Check the token between units of work, such as after each asset, scene, or test. In an async command, check it after each `await`.
1. Pass the token to every API that accepts one.
1. If a long Unity operation has its own cancel method, register it with the token:

   ```csharp
   using (cmd.CancellationToken.Register(Lightmapping.Cancel))
   {
       // Start the bake and wait for it.
   }
   ```

1. Let the `OperationCanceledException` propagate. Don't catch it to return a partial result, and don't log it as an error. The pipeline ends the command as canceled.
1. Put cleanup code in `finally` blocks and keep it short, so the project stays in a consistent state.

## Test a command

Your tests can call a command method that doesn't take a `CommandContext` like any other method your test assembly can reach. They can't call one that takes a `CommandContext`, because only the pipeline can create one.

To test a command that takes a `CommandContext`:

1. Keep the handler thin: move its logic into a method that takes and returns ordinary types, and have the handler only pass its parameters to that method and write what it returns.
1. Test that method with the Unity Test Framework, like any other code in your project.
1. Test the command itself by running it against the Editor, such as with `unity command <group> <name>`, and checking its result and exit code. For how clients call commands, refer to [Connectivity](connectivity.md).

## Additional resources

- [Introduction to custom commands](introduction-custom-commands.md)
- [Declare a command](declare-a-command.md)
- [Command results reference](command-results-reference.md)
- [Connectivity](connectivity.md)
