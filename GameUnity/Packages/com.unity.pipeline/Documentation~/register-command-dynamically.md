---
uid: register-command-dynamically
---
# Register a command dynamically

Register and remove commands from code while the Editor or Player runs, so clients can call commands that depend on runtime state.

You declare most commands with an attribute such as `[CliGroupCommand]`, so they're fixed when your code compiles. If you don't know which commands you need until your code runs, register them at runtime with `CommandRegistry` instead. For example, you might do this in the following cases:

- When a document editor adds a command for each document the user opens.
- When a plug-in host adds commands as each plug-in loads.
- When a test adds a temporary command and removes it afterward.

Clients can't tell the difference between a command you register this way and one you declare with an attribute. Both appear in the `/api/commands` listing and run through `/api/exec`.

## Write the handler

The handler is the method that runs when a client calls the command.

To write the handler:

1. Create a named method for the handler. Don't use a lambda, because a lambda can't carry `[CliArg]` on its parameters.
1. Mark each parameter except the `CommandContext` with `[CliArg]` to set its flag name and description. Don't add `[CliGroupCommand]` to the method.
1. In the method body, write the result with `cmd.Result` and return an `ExitCode`:

   ```csharp
   private static ExitCode MyHandler(
       CommandContext cmd,
       [CliArg("text", "Some input", Required = true)] string text,
       [CliArg("count", "How many times")] int count = 1)
   {
       cmd.Result.Write(new { echoed = text, count });
       return ExitCode.Success;
   }
   ```

For more information about writing the method body, refer to [Write a command handler](write-command-handler.md).

> [!NOTE]
> If you register a lambda, its parameters use their C# names as flag names, and their description in help is `Parameter: <name>`. Clients must pass a value for each parameter that has no default value.

## Register a command

To register the command:

1. Wrap the handler in a delegate whose type matches its signature, such as `Func<CommandContext, string, int, ExitCode>`.
1. Call `CommandRegistry.RegisterCommand` with the group, the name, a description, and the delegate.
1. Add any optional arguments the command needs, such as tags. They work the same as the matching [`[CliGroupCommand]` arguments](command-attributes-reference.md#command-attribute-arguments). To mark a command that targets a running Player, also include `"runtime"` in `tags`:

   ```csharp
   CommandRegistry.RegisterCommand(
       "mytool",
       "my_dynamic_command",
       "What this command does",
       new Func<CommandContext, string, int, ExitCode>(MyHandler),
       effect: CommandEffect.Additive);
   ```

Clients can now run the command as `unity command mytool my_dynamic_command`.

If `RegisterCommand` can't register the command, it throws one of the following exceptions:

- `ArgumentNullException` if the group, name, description, or handler is `null`.
- `ArgumentException` if the group or name doesn't follow the [naming rules](introduction-custom-commands.md#naming-rules), or if the handler takes a `CommandContext` but doesn't return `ExitCode` or `Task<ExitCode>`.
- `InvalidOperationException` if another command already uses the same group and name, whether you declared it with an attribute or registered it earlier. To replace a dynamic command, unregister it first. For more information, refer to [Remove a command](#remove-a-command).

### Register a command for an object

Unlike an attribute-declared command, a dynamic command can call an instance method, so the command runs against a specific object.

To register a command that runs against an object:

1. Create the object that the command runs against.
1. Pass `RegisterCommand` a delegate bound to an instance method of that object:

   ```csharp
   var session = new MySession(documentId);
   CommandRegistry.RegisterCommand("mytool", "read_document", "Read the open document",
       new Func<CommandContext, ExitCode>(session.Read));
   ```

## Re-register after a domain reload

A domain reload clears every dynamic registration, so you must register your commands again after each reload. Where you register a command also decides when the registration ends:

- Edit mode: By default, entering Play mode reloads the domain, which removes the command, so register it again after each reload. If you disable domain reload in [Enter Play Mode Options](https://docs.unity3d.com/Manual/configurable-enter-play-mode.html), the command stays registered when you enter and exit Play mode, until you unregister it or the domain reloads.
- Play mode: The pipeline removes the command when you exit Play mode. A script that registers commands from `Awake` or `OnEnable` starts with no leftover registrations each time you enter Play mode, even when you disable domain reload.

To register your commands after every domain reload:

1. Create a `static` method that calls `RegisterCommand` for each command.
1. Mark the method so that Unity runs it automatically:
   - In Editor code, use `[InitializeOnLoadMethod]`. Unity runs the method after each domain reload.
   - In Player code, use `[RuntimeInitializeOnLoadMethod]`. Unity runs the method when the Player starts.

   ```csharp
   [InitializeOnLoadMethod]
   static void RegisterCommands()
   {
       CommandRegistry.RegisterCommand(
           "mytool",
           "my_dynamic_command",
           "What this command does",
           new Func<CommandContext, string, int, ExitCode>(MyHandler));
   }
   ```

## Remove a command

To remove a command:

1. Call `CommandRegistry.UnregisterCommand` with the group and name you registered the command with:

   ```csharp
   bool removed = CommandRegistry.UnregisterCommand("mytool", "my_dynamic_command");
   ```

1. Check the return value of `UnregisterCommand`:

   - `true`: The method removed the command.
   - `false`: No dynamic command has that group and name. The method also returns `false` for a command you declared with an attribute, because you can only remove dynamic commands.

## Additional resources

- [Introduction to custom commands](introduction-custom-commands.md)
- [Declare a command](declare-a-command.md)
- [Write a command handler](write-command-handler.md)
- [Command attributes reference](command-attributes-reference.md)
- [Command reference](command-reference.md)
