---
uid: declare-a-command
---
# Declare a command

Declare a command with an attribute, set its group, effect, and other properties, and choose which assembly it lives in, so that clients can call it.

Mark a `static` method with `[CliGroupCommand]` or `[CliCommand]` to declare a command. The attribute sets the command's group, description, and behavior. For an overview of the parts of a command, refer to [Introduction to custom commands](introduction-custom-commands.md). To add parameters to a command, refer to [Declare command parameters](declare-command-parameters.md).

## Create a command

To create a command:

1. In the class that holds your commands, declare the command's group as a `const string`.
1. Mark a `static` method with `[CliGroupCommand]`.
1. Mark each method parameter, except the `CommandContext`, with `[CliArg]`:

   ```csharp
   using Unity.Pipeline.Commands;

   static class MyCommands
   {
       const string Group = "mytool";

       [CliGroupCommand(Group, "Print the text several times.", Effect = CommandEffect.ReadOnly)]
       internal static ExitCode Echo(
           CommandContext cmd,
           [CliArg("text", "Some input", Required = true)] string text,
           [CliArg("count", "How many times")] int count = 1)
       {
           // Runs on the main thread (MainThreadRequired defaults to true).
           for (var i = 0; i < count; i++)
               cmd.Result.WriteRecord(text);
           return ExitCode.Success;
       }
   }
   ```

1. Recompile your project.
1. Run the command from your client:

   ```bash
   unity command mytool echo --text hello --count 3
   ```

The command also appears in the `/api/commands` listing.

## Set a command's effect

Set `Effect` on a command so clients know what it changes. A client can use the effect to decide whether to ask the user before it runs the command.

To set a command's effect:

1. Identify the biggest change any single call to the command can make.
1. Pick the matching `CommandEffect` value. For more information, refer to [Command effects](command-attributes-reference.md#command-effects).
1. Set `Effect` in the command's attribute:

   ```csharp
   [CliGroupCommand(Group, "Delete an asset.", Effect = CommandEffect.Destructive)]
   ```

After the next recompile, the `/api/commands` listing reports the command's effect.

## Set optional command arguments

`[CliGroupCommand]` has optional arguments that override the command's name, choose which thread it runs on, and add tags that help users browse commands. Add an argument only when the default doesn't fit.

To set optional command arguments:

1. Decide which arguments the command needs. For the available arguments and their defaults, refer to [Command attribute arguments](command-attributes-reference.md#command-attribute-arguments).
1. Add the arguments to the attribute:

   ```csharp
   [CliGroupCommand(Group, "Get the bake status.",
       MainThreadRequired = false,
       Tags = new[] { "baking/lighting" },
       Effect = CommandEffect.ReadOnly)]
   ```

## Declare a command with the CliCommand attribute

`[CliCommand]` is an alternative to `[CliGroupCommand]` that gives you more ways to set the group and name.

To declare a command with `[CliCommand]`:

1. Choose a form. For the available forms and how each one sets the group and name, refer to [Alternative command attribute forms](command-attributes-reference.md#alternative-command-attribute-forms).
1. Add `[CliCommand]` in that form to a `static` method:

   ```csharp
   [CliCommand("mytool", "bake", "Bake every lightmap")]
   internal static ExitCode Bake(CommandContext cmd) { ... }
   ```

1. Recompile your project.

> [!NOTE]
> If you use the description-only form and then rename the namespace or class, the command's group changes, and every client that calls the command breaks.

## Reference the right assembly

The attributes and types you need to declare a command are in `Unity.Pipeline.Attributes`, which compiles in every build. The rest of the command API is in `Unity.Pipeline`, which compiles only in the Editor and in the builds you select for Unity Pipeline. For more information, refer to [Command API assemblies](command-attributes-reference.md#command-api-assemblies).

To reference the right assembly:

1. In the assembly definition that declares your commands, reference `Unity.Pipeline.Attributes`.
1. If a command uses the rest of the command API, such as response models, `IStructuredCommandInput`, or `CommandRegistry`, also reference `Unity.Pipeline`.
1. If an assembly that runs in a Player references `Unity.Pipeline`, give the assembly the same define constraints as `Unity.Pipeline`, so it compiles only in builds that include the pipeline. For the constraints, refer to [Introduction to the runtime Pipeline](runtime-setup.md).

An assembly that references only `Unity.Pipeline.Attributes` compiles in every build, including Player builds that don't include the pipeline, where the commands do nothing. Scripts that aren't in an assembly definition don't need any reference.

## Additional resources

- [Custom commands](creating-commands.md)
- [Declare command parameters](declare-command-parameters.md)
- [Ship commands in your own package](ship-commands-in-package.md)
- [Command attributes reference](command-attributes-reference.md)
- [Register a command dynamically](register-command-dynamically.md)
- [Create safe mutating commands](create-safe-mutating-commands.md)
- [Command reference](command-reference.md)
