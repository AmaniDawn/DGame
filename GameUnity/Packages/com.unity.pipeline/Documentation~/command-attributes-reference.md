---
uid: command-attributes-reference
---
# Command attributes reference

Find the attribute arguments, effects, and parameter properties you can use to declare a command.

For step-by-step instructions, refer to [Declare a command](declare-a-command.md) and [Declare command parameters](declare-command-parameters.md).

For the requirements a command method must meet, refer to [Command method signature](introduction-custom-commands.md#command-method-signature).

## Command attribute arguments

`[CliGroupCommand]` takes the following arguments:

| **Argument** | **Description** | **Default** |
| :--- | :--- | :--- |
| `group` | The group the command belongs to: one or more segments separated by `.`, such as `asset` or `animation.animator`. Clients run the command as `unity command <group> <name>`. | Required |
| `description` | The text that appears in help and in the `/api/commands` listing. | Required |
| `Name` | The command's name within its group. Set it only when the name derived from the method name is wrong. For more information, refer to [Groups and names](introduction-custom-commands.md#groups-and-names). | Derived from the method name |
| `MainThreadRequired` | Whether the command must run on Unity's main thread. | `true` |
| `Tags` | Tags that let clients browse commands across groups. Each tag is a path, with `/` between a tag and its subtag, such as `assets/import`. For the tags in use, refer to [Tag taxonomy](command-groups-tags-reference.md#tag-taxonomy). | No tags |
| `Effect` | What running the command changes. For the available values, refer to [Command effects](#command-effects). | `CommandEffect.Unspecified` |
| `MayReloadDomain` | Whether the command can start a domain reload after it replies, such as by compiling scripts or entering Play Mode. The `/api/commands` listing returns it as `mayReloadDomain: true`, so a client waits for the Editor before its next command. `[CliGroupCommand]` only. | `false` |
| `Revertible` | Whether Undo can take back every change the command makes. A transactional `job batch` refuses a command that doesn't set it, unless its `Effect` is `ReadOnly`. Leave it `false` for a command that writes assets, files or settings. For more information, refer to [Transactional restrictions](commands/batch.md#transactional-restrictions). | `false` |

## Alternative command attribute forms

`[CliCommand]` is an alternative to `[CliGroupCommand]`. It accepts the same `MainThreadRequired`, `Tags`, `Effect`, and `Revertible` arguments, and takes one of the following forms:

| **Form** | **Example** | **Group and name** | **Clients run it as** |
| :--- | :--- | :--- | :--- |
| Group, name, and description | `[CliCommand("mytool", "bake", "Bake every lightmap")]` | Set as separate arguments. | `unity command mytool bake` |
| Dotted name and description | `[CliCommand("animation.skeleton.set_bone", "Set a bone")]` | The text before the last `.` is the group, and the text after it is the name. If there's no `.`, the group is `global`. | `unity command animation.skeleton set_bone` |
| Description only | `[CliCommand("Bake every lightmap")]` in class `My.Tools.Lighting` | The group is the declaring type's namespace and class name, in lowercase, with a nested class joined to its outer class by `.`. The name comes from the method name. | `unity command my.tools.lighting bake` |

A command in the `global` group runs by its name alone or with the group, such as `unity command bake_lighting` or `unity command global bake_lighting`. A method can't have both `[CliGroupCommand]` and `[CliCommand]`.

## Command effects

The `Effect` argument tells clients what a command changes. The `/api/commands` listing returns it as three Boolean values on the command's entry.

A command's effect describes the biggest change any single call can make, not the typical call. If any call can overwrite or delete work, the effect is `Destructive`. For example, a command with a `confirm` parameter is `Destructive`, because that parameter exists to guard a call that overwrites or deletes work.

| **`Effect`** | **`readOnly`** | **`destructive`** | **`idempotent`** | **Use for** |
| :--- | :--- | :--- | :--- | :--- |
| `ReadOnly` | `true` | `false` | `true` | Commands that change nothing, such as `get`, `list`, `find`, and `status`. |
| `Idempotent` | `false` | `false` | `true` | Changes that lose nothing and give the same result if repeated, such as most `set` commands. |
| `Additive` | `false` | `false` | `false` | Changes that lose nothing but give a different result if repeated, such as `create`, `add`, and `run`. A rename or reparent also counts, because the first call changes the path a repeat would use. |
| `Destructive` | `false` | `true` | `false` | Changes that can delete or overwrite work, and commands that run code the caller supplies. |
| `Unspecified` | None | None | None | No effect is reported, so the client decides on its own. |

## Parameter attribute properties

`[CliArg]` describes a command parameter. It's optional:

- A parameter without `[CliArg]` uses its C# name as the flag name and `Parameter: <name>` as its description in help. It's required only if it has no C# default value.
- A parameter with `[CliArg]` is optional unless you set `Required = true`. If it has neither a C# default value nor a `DefaultValue`, and a client doesn't pass it, the command receives the type's default value.

```csharp
[CliArg("name", "description", Required = false, DefaultValue = null)]
```

| **Property** | **Description** | **Default** |
| :--- | :--- | :--- |
| `name` | The parameter's name as clients pass it, such as `--name value`. | Required |
| `description` | The text that appears in help. | Required |
| `Required` | Whether clients must pass the parameter. | `false` |
| `DefaultValue` | The value used when a client doesn't pass the parameter. A C# default value takes priority over this. | `null` |

You can also use `[CliArg]` on the fields and properties of a class that implements `IStructuredCommandInput`.

### Structured parameter rules

The `/api/commands` listing describes an `IStructuredCommandInput` class to clients as a JSON object with one key for each included property. The pipeline includes only public, writable fields and properties, and treats them as follows:

| **Member** | **Behavior** |
| :--- | :--- |
| Marked with `[CliArg]` | Uses the key, description, and required setting from `[CliArg]`. |
| Not marked with `[CliArg]` | Uses its C# name, or its `[JsonProperty]` name if it has one, and is optional. |
| Marked with `[JsonIgnore]` | Left out. |
| Another `IStructuredCommandInput` class, or an array or list of them | Included as a nested object or list. The same rules apply at every level. |

If a client sends a key that doesn't match any member, at any level, the pipeline rejects the request and suggests the closest key. On a command line, clients pass a structured parameter as a JSON value on a flag. For the quoting rules, refer to [Tokenizer dialect](connectivity.md#tokenizer-dialect-commandline-only).

### Reserved parameter names

The pipeline removes the following options from anywhere on the command line before `--`, so they never reach a parameter with one of these names:

- `format`
- `json`
- `fields`
- `verbose`
- `omit-nulls`
- `log-level`
- `log-format`

A command that declares a parameter with one of these names still registers, and the pipeline logs a warning that names the command and the parameter: `--json` on a command line is the pipeline's option and never reaches a parameter named `json`. The names are matched case-sensitively, as the options are: a parameter named `Verbose` gets no warning and is set with `--Verbose`.

For more information, refer to [Output formats](connectivity.md#output-formats).

### Parameter value conversion

The server converts each value to the parameter's type before the command runs. If a value doesn't convert, the server rejects the request with a `400` error and doesn't run the command.

The following table lists how the server matches enum values:

| **Enum type** | **Accepted values** |
| :--- | :--- |
| Any enum | A value name, or the value's number. |
| `[Flags]` enum | Any of the above, or a comma-separated list of names, such as `--channels Info,Warning`. |

If an enum value doesn't match, the server rejects the request. For a value passed on a command line, through `argv` or `commandLine`, the error lists the valid values.

### Parameter naming conventions

The registry doesn't enforce these conventions, so commands in your own assemblies can use any naming style. The package's own commands follow these conventions:

- Kebab-case names, the same as the `unity` CLI's own flags, such as `--output-path` and `--dry-run`. This also applies to keys inside a structured parameter.
- One name for each concept, with no aliases.

The following table lists the name to use for each concept:

| **Concept** | **Name** | **Don't use** |
| :--- | :--- | :--- |
| An on/off switch | `enabled` | `enable` |
| A file the command writes | `output-path` | `output`, `out`, `out-path`, `output-file`, `save-path` |
| A package's identity | `name` | `identifier`, `package`, `package-name` |
| Check a change without making it | `dry-run` | `dryrun` |
| Acknowledge a destructive change | `confirm` | None |

## Command API assemblies

The command API is split across two assemblies, so that command declarations compile in every build, even builds that exclude the pipeline:

| **Assembly** | **Contains** | **Compiles in** |
| :--- | :--- | :--- |
| `Unity.Pipeline.Attributes` | `[CliGroupCommand]`, `[CliCommand]`, `[CliArg]`, `CommandContext`, `ExitCode`, and `CommandEffect` | Every build |
| `Unity.Pipeline` | The rest of the command API, such as response models, `IStructuredCommandInput`, and `CommandRegistry` | The Editor, and the Player builds you select in **Project Settings** > **Pipeline** > **Runtime**. For its define constraints, refer to [Define constraints](runtime-setup.md#define-constraints). |

In a build without `Unity.Pipeline`, such as a Player build you didn't select in the Runtime settings, commands in an assembly that references only `Unity.Pipeline.Attributes` still compile but do nothing.

A Player build includes `Unity.Pipeline.Attributes.dll` only when another assembly in the build references it. A build whose command assemblies are compiled out, for example by a define constraint, doesn't include it, unless the build includes the Pipeline runtime.

## Additional resources

- [Declare a command](declare-a-command.md)
- [Declare command parameters](declare-command-parameters.md)
- [Command groups and tags reference](command-groups-tags-reference.md)
- [Command results reference](command-results-reference.md)
