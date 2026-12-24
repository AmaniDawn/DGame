---
uid: introduction-custom-commands
---
# Introduction to custom commands

Understand the parts of a command, the command's naming structure, where they run, and how the pipeline discovers commands.

A command is a method that the Pipeline server runs when a client calls it over HTTP. An attribute turns a `static` method into a command and gives it a group and a name. You can also register a method as a command from code while the Editor or Player runs. A command runs on the main thread or a background thread, and targets the Unity Editor or a running Player.

## The command method

A command method has these parts:

- The `[CliGroupCommand]` attribute, or the alternative `[CliCommand]` attribute, turns the method into a command. It sets the command's group and the description that appears in help. The group is the first word clients type to run the command, such as `asset` in `unity command asset delete`. For more information, refer to [Groups and names](#groups-and-names).
- Each parameter becomes a flag on the command line, such as `--name`. `[CliArg]` sets the flag's name and its description in help. The pipeline converts each flag's value to the parameter's type before the method runs.
- A `CommandContext` parameter gives the method a way to write its result, log messages, and check whether the user canceled the command.
- An `ExitCode` return value tells the pipeline whether the command succeeded.

The following example shows these parts:

```csharp
const string Group = "example";

[CliGroupCommand(Group, "Print a greeting.", Effect = CommandEffect.ReadOnly)]
internal static ExitCode Greet(
    CommandContext cmd,
    [CliArg("name", "Who to greet")] string name = "world")
{
    cmd.Result.Write($"Hello {name}!");
    return ExitCode.Success;
}
```

A client runs this command as `unity command example greet --name Ada`.

### Command method signature

Command methods have the following signature:

- The method is `static`. If you mark an instance method with a command attribute, the registry skips it and logs a warning. To use an instance method as a command, register it dynamically. For more information, refer to [Register a command dynamically](register-command-dynamically.md).
- The method returns `ExitCode` if the command finishes within a single frame. It returns `Task<ExitCode>` if it runs across frames. For more information, refer to [Run a command across frames](write-command-handler.md#run-a-command-across-frames).
- If the command writes a result or logs, it takes one `CommandContext` parameter. The pipeline passes the context itself, so it's never a flag, and it can sit anywhere among the parameters. By convention, it's the first.
- By convention, the method is `internal`, which keeps the command out of your public API. Any access modifier works, because the pipeline calls commands through reflection.

If a method takes a `CommandContext` and returns anything other than `ExitCode` or `Task<ExitCode>`, the pipeline doesn't register it and logs the reason to the Console. A method that returns `ExitCode` or `Task<ExitCode>` without a `CommandContext` is also valid. A method that does neither uses the [legacy signature](#legacy-command-signature).

### The command context

`CommandContext` gives the command access to its result, its log, its input and output streams, and its cancellation state:

| **Member** | **Description** |
| :--- | :--- |
| `Result` | Writes the command's result, either as a single object or as a list of records, in the format the user chose. For more information, refer to [Write the result](write-command-handler.md#write-the-result). |
| `Log` | Writes `Error`, `Warning`, `Info`, and `Debug` messages. For more information, refer to [Log messages](write-command-handler.md#log-messages). |
| `Std.In` | Reads what the client sends, such as text or a file piped to the `unity` CLI. For more information, refer to [Read piped input](write-command-handler.md#read-piped-input). |
| `Std.Out`, `Std.Error` | Writes output that's not a result, such as a file's contents. `Write(text)` and `WriteLine(text)` write UTF-8 text, and `Write(bytes)` writes bytes in order with the text. A client that takes only text, such as one calling over HTTP, gets the bytes decoded as UTF-8. |
| `Arguments` | The arguments the client passed to the command, without the pipeline's own options. |
| `CancellationToken` | Canceled when the user stops the command, with **Ctrl**+**C** or SIGTERM, or when its timeout runs out. For more information, refer to [Handle cancellation](write-command-handler.md#handle-cancellation). |

## Groups and names

A command has a group and a name. On the command line they're two separate words. A group is one word, even when it contains dots, such as `animation.animator`:

```bash
unity command asset delete
unity command animation.animator add_state
```

Together, the group and name form the command's full name, such as `asset delete`, which `CommandInfo.FullName` returns. Responses, errors, help text, logs, the registry, batch policy lists, and the `CommandNames` constants all identify a command by its full name. For example, the `command` field of a response is `asset delete`, and a batch operation writes `"command": "asset delete"`.

The package's own code refers to each command through an internal `CommandNames` constant that holds its full name. `CommandNames` is `internal`, so your own code can't use it.

### How a command gets its name

The pipeline derives a command's name from its method name. It splits the method name at each capital letter, joins the words with `_`, and converts them to lowercase. An acronym counts as one word, and digits stay with the word before them:

| **Method** | **Command name** |
| :--- | :--- |
| `CreateController` | `create_controller` |
| `GetUIElement` | `get_ui_element` |
| `Vector3Field` | `vector3_field` |

The package's own commands are named verb first, with a shared set of verbs, such as `create`, `get`, `set`, `list`, and `status`.

> [!IMPORTANT]
> If you rename a method, you rename its command, and every client that calls it breaks.

### Group declarations

Each group is declared as a `const string Group` beside the commands that use it. There's no central list of groups. Any code can add commands to an existing group or start a new one, and a busy group can split into subgroups, such as `animation.animator`. For how to declare a group, refer to [Create a command](declare-a-command.md#create-a-command).

### Naming rules

The registry checks the same rules for every command, whether it ships with the package, comes from a third party, or your code registers it dynamically. If an attribute-declared command breaks a rule, the registry doesn't register it and logs an error that names it. A dynamic registration throws an exception instead. For more information, refer to [Register a command dynamically](register-command-dynamically.md).

The registry checks the following rules:

- The group is one or more non-empty segments separated by `.`, with no whitespace.
- The name isn't empty and has no whitespace and no `.`.
- The combination of group and name is unique. If two or more methods declare the same group and name, the registry registers none of them and logs an error that names each method.

There's one exception to the uniqueness rule. If exactly one of the declarations that clash belongs to Unity Pipeline itself, the registry keeps that one and refuses the others. As a result, a project can't disable a built-in command with a declaration that has the same group and name. The error names the kept method and each refused method.

The registry enforces nothing else about names. Lowercase snake_case command names, kebab-case parameter names (refer to [Parameter naming conventions](command-attributes-reference.md#parameter-naming-conventions)), the shared verb vocabulary, and subgroups are conventions the package follows, not requirements.

## Command threads

The `MainThreadRequired` argument of `[CliGroupCommand]` controls whether a command runs on Unity's main thread. The default is `true`.

- Most commands need `true`, including any command that uses Unity APIs such as scenes, GameObjects, assets, or Play mode, because most Unity APIs must run on the main thread. The server dispatches these commands to the main thread for you.
- Only thread-safe, read-only commands, such as a status or buffer-read command, use `false`. These commands run on a background thread, so they never block the main thread or deadlock while the Editor is busy.

## Player commands

A command that targets a running Player carries the `runtime` tag, or a subtag such as `runtime/input`. `CommandInfo.RuntimeOnly` is `true` for any command tagged `runtime` or one of its subtags.

The tag doesn't hide a command. A server lists every command compiled into it, and clients use the `runtime` tag to tell which commands target a running Player. However, an Editor server excludes runtime commands from a `job batch`, because they can't do anything useful in the Editor. For more information, refer to [Batch command](commands/batch.md).

## How the pipeline discovers commands

`CommandRegistry` scans for methods that carry a command attribute and registers each one as a command. A pluggable `ICommandDiscovery` does the scan:

- In the Editor, `TypeCacheCommandDiscovery` uses `TypeCache` for fast discovery.
- In a Player, the registry falls back to reflection over the loaded assemblies.

The registry caches what it finds until the next domain reload, so a new command becomes available after the next recompile. You don't need to call anything to register it.

## Legacy command signature

A command method that doesn't take a `CommandContext` and doesn't return `ExitCode` uses the legacy signature. The pipeline still supports it and doesn't warn about it. The method returns its result, and the pipeline writes it: a list as records, and anything else as a single result. The command fails if it throws an exception or returns a `CommandExecutionResponse` or `BaseResponse` that carries an error.

```csharp
[CliGroupCommand(Group, "Print a greeting.")]
static string Greet([CliArg("name", "Who to greet")] string name = "world") => $"Hello {name}!";
```

Because a legacy command can't take a `CommandContext`, it can't log at a specific level or stream records as they're ready. The `CommandContext` signature is recommended for new commands. Every command that ships with the package uses it, and `CommandSignatureTests` enforces this.

## Additional resources

- [Command reference](command-reference.md)
- [Connectivity](connectivity.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
- [Declare a command](declare-a-command.md)
- [Declare command parameters](declare-command-parameters.md)
- [Write a command handler](write-command-handler.md)
- [Command attributes reference](command-attributes-reference.md)
