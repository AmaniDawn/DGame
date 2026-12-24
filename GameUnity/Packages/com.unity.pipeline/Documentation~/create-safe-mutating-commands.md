---
uid: create-safe-mutating-commands
---
# Create safe mutating commands

Add confirmation, Undo grouping, and path confinement to a command that changes the project so that clients and agents can call it safely.

Mutating commands change the project, so they follow safety conventions that protect the user's work. A safe mutating command asks for confirmation before any destructive change, groups its scene changes into a single Undo step, and rejects any caller-supplied path outside the authoring root or the project's embedded and local packages. For background on these conventions, refer to [Safety conventions for mutating commands](safety-and-mutations.md).

The Undo and path helpers on this page, `AuthoringUndoScope` and `ProjectPaths`, are in the `Unity.Pipeline.Editor.Authoring` namespace of the `Unity.Pipeline.Editor` assembly. If your commands are in an assembly definition, add a reference to `Unity.Pipeline.Editor`.

## Add confirmation to a destructive command

If your command deletes or overwrites content, require confirmation from the caller and offer a preview of the proposed changes.

To add confirmation to a destructive command:

1. Set `Effect = CommandEffect.Destructive` on the command attribute, so that clients know to ask before they run it. For more information, refer to [Set a command's effect](declare-a-command.md#set-a-commands-effect).
1. Add `confirm` and `dry-run` boolean `[CliArg]` parameters with a default value of `false`.
1. Check `dry-run` and `confirm` in the command before you make any changes.
1. If `dry-run` is `true`, return a preview of the changes.
1. If `confirm` is `false`, log the reason with `cmd.Log.Error` and return `ExitCode.InvalidUsage` without making any changes.

The following example applies this pattern to a simplified command that clears baked lighting. The package's own `lighting clear_bake` command differs: it checks `confirm` before `dry-run`, and takes more parameters.

```csharp
[CliGroupCommand(Group, "Clear baked lightmap data for the open scene(s). Destructive: requires confirm=true (use dry-run to preview). Not undoable via Ctrl+Z.", Effect = CommandEffect.Destructive)]
internal static ExitCode ClearBake(CommandContext cmd,
    [CliArg("confirm", "Apply the clear. Without it the call is refused.")] bool confirm = false,
    [CliArg("dry-run", "Preview what would be cleared without clearing it.")] bool dryRun = false)
{
    if (dryRun)
    {
        cmd.Result.Write(new { status = "dry_run", wouldClear = true });
        return ExitCode.Success;
    }
    if (!confirm)
    {
        cmd.Log.Error("Refusing to clear baked lighting. Pass confirm=true to apply, or dry-run=true to preview.");
        return ExitCode.InvalidUsage;
    }

    Lightmapping.Clear();
    cmd.Result.Write(new { cleared = true });
    return ExitCode.Success;
}
```

## Group scene and object changes for Undo

If the command changes scenes or objects, group the changes so they revert as a single **Ctrl**+**Z** step.

To group scene and object changes for Undo:

1. Wrap the changes in `using (new AuthoringUndoScope("<operation name>"))`.
1. Register each undoable change with the matching Undo API, inside the scope. For example, call `Undo.RecordObject` before you modify an object, or `Undo.RegisterCreatedObjectUndo` after you create one.

## Confine caller-supplied asset paths

If your command accepts an asset path from the caller, confine it to the authoring root (`Assets` by default) or to an embedded or local package.

To confine caller-supplied asset paths:

1. Resolve the path through `ProjectPaths.Resolve` before the command touches the file system.
1. If `ProjectPaths.Resolve` returns `null`, log the returned error with `cmd.Log.Error` and return `ExitCode.InvalidUsage`.
1. Use the returned project-relative path for all further operations.

The following example shows this check:

```csharp
var normalized = ProjectPaths.Resolve(path, out var error);
if (normalized == null)
{
    cmd.Log.Error(error);
    return ExitCode.InvalidUsage;
}
// normalized is project-relative and inside the authoring root or an embedded or local package.
```

## Additional resources

- [Custom commands](creating-commands.md)
- [Safety conventions for mutating commands](safety-and-mutations.md)
- [Write a command handler](write-command-handler.md)
- [Asset and file commands](commands/assets-and-files.md)
- [GameObject and component commands](commands/gameobjects-and-components.md)
