---
uid: declare-command-parameters
---
# Declare command parameters

Declare the values clients pass to a command, so that they arrive as typed parameters, stay compatible as the command changes, and fit within the request timeout.

A command's parameters are the values a client passes when it calls the command. Before you add parameters, create the command. For more information, refer to [Declare a command](declare-a-command.md).

## Add parameters to a command

To add parameters to a command:

1. Add a method parameter for each value the client passes.
1. Mark each parameter with `[CliArg]` to set its flag name and its description in help. For the full list of `[CliArg]` properties and the package's naming conventions, refer to [Parameter attribute properties](command-attributes-reference.md#parameter-attribute-properties).

   > [!IMPORTANT]
   > Don't use a reserved option name as a flag name, such as `format` or `verbose`. The pipeline removes these options from the command line, so the parameter never receives a value. For the full list, refer to [Reserved parameter names](command-attributes-reference.md#reserved-parameter-names).

1. For a parameter clients must pass, set `Required = true` on its `[CliArg]`. Without it, the parameter is optional, even if it has no C# default value. If a client doesn't pass it, the command receives the C# default value, or else the `DefaultValue` of its `[CliArg]`, or else the type's default value, such as `0` for an `int`.
1. For a parameter that takes one of a fixed set of values, use an enum type.

The server converts and validates each value before the command runs, so your command receives typed values. For the conversion rules, refer to [Parameter value conversion](command-attributes-reference.md#parameter-value-conversion).

## Add a parameter to an existing command

Clients can pass values by position instead of by flag name, through `argv` or `commandLine` on `/api/exec`. The server assigns positional values to required parameters first, in the order you declare them, and then to optional parameters.

> [!IMPORTANT]
> Don't reorder parameters, and don't change a parameter from required to optional or the reverse. Clients that pass values by position then send them to the wrong parameters, and the compiler doesn't warn you.

To add a parameter to an existing command:

1. Add the parameter at the end of the parameter list.
1. Make the parameter optional. Give it a C# default value, and don't set `Required = true`.

## Use a structured parameter

If a command needs an input with several related fields, use one structured parameter instead of a separate `[CliArg]` parameter for each field. Clients send the structured parameter as a single JSON object.

To use a structured parameter:

1. Create a class that implements `IStructuredCommandInput`. `IStructuredCommandInput` is in the `Unity.Pipeline` assembly. For more information, refer to [Reference the right assembly](declare-a-command.md#reference-the-right-assembly).
1. Add a public, writable property for each value the command takes.
1. If a value keeps its current setting when a client omits it, make its property a nullable type, such as `float?`.
1. Mark each property with `[CliArg]` to set the key clients send, its description, and whether it's required.
1. Take the class as a single parameter of the command:

   ```csharp
   [CliGroupCommand(Group, "Change Time settings. Requires confirm=true; use dry-run to preview.", Effect = CommandEffect.Destructive)]
   internal static ExitCode Set(
       CommandContext cmd,
       [CliArg("settings", "Fields to change; omitted fields are left unchanged.")] TimeSettingsArgs settings = null,
       [CliArg("confirm", "Apply the change. Without it the call is refused.")] bool confirm = false,
       [CliArg("dry-run", "Preview the change without applying it.")] bool dryRun = false)
   { /* ... */ }

   public class TimeSettingsArgs : IStructuredCommandInput
   {
       [CliArg("fixed-delta-time", "Fixed timestep in seconds (for example, 0.02).")]
       public float? FixedDeltaTime { get; set; }

       [CliArg("time-scale", "Time scale (1 = real-time).")]
       public float? TimeScale { get; set; }
   }
   ```

The pipeline converts the client's JSON into an instance of the class before it calls your method. On the command line, clients pass the object as a JSON value on the parameter's flag, such as `--settings '{"time-scale":0.5}'`. For the rules that decide which properties the pipeline includes, refer to [Structured parameter rules](command-attributes-reference.md#structured-parameter-rules).

> [!NOTE]
> A structured parameter often changes several settings at once. If your command changes the project, add `confirm` and `dry-run` parameters, as in the example. For more information, refer to [Create safe mutating commands](create-safe-mutating-commands.md).

## Set and read the request timeout

Each request has a single timeout in seconds. A command without a timeout parameter gets 60 seconds. If a command declares a timeout parameter, its C# default becomes the command's default timeout. Before the command runs, the server sets the parameter to the time left on the request. For more information, refer to [Timeouts](connectivity.md#timeouts).

To set a different default timeout, or read the time left inside the command:

1. Add a `double` parameter, and mark it with `[CliArg("timeout", ...)]`. The server finds the parameter by its flag name, `timeout`, and its type. The C# name doesn't matter, but `timeoutInSeconds` is the convention.
1. Set the parameter's default to the timeout you want.
1. Convert the value to a `TimeSpan`. A detached job has no time limit, so the value is positive infinity. Convert that case to `Timeout.InfiniteTimeSpan`.
1. Pass the `TimeSpan` on to the work the command does:

   ```csharp
   [CliGroupCommand(Group, "Bake every lightmap")]
   internal static ExitCode BakeAll(
       CommandContext cmd,
       [CliArg("timeout", "Timeout in seconds")] double timeoutInSeconds = 600)
   {
       // The time left on the request. A detached job has no limit, so this is positive infinity.
       var timeout = double.IsPositiveInfinity(timeoutInSeconds)
           ? System.Threading.Timeout.InfiniteTimeSpan
           : TimeSpan.FromSeconds(timeoutInSeconds);
       cmd.Result.Write(Lightmaps.BakeAll(timeout));
       return ExitCode.Success;
   }
   ```

1. If the command reports its own timeout, stop the work a few seconds before `timeoutInSeconds` runs out, so the command can return its result before the server responds with `504`.

When the timeout runs out, the server responds with `504 TIMEOUT`, whatever the command is doing, and cancels `cmd.CancellationToken`.

## Additional resources

- [Declare a command](declare-a-command.md)
- [Command attributes reference](command-attributes-reference.md)
- [Create safe mutating commands](create-safe-mutating-commands.md)
- [Connectivity](connectivity.md)
