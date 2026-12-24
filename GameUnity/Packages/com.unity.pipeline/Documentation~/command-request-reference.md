---
uid: command-request-reference
---
# Command request reference

Find the request fields, command-line syntax, reply fields, and errors you can use to run a command from your own client.

A client runs a command with a `POST /api/exec` request. The request names the command in one of three formats. The structured format names the command and passes its parameters as a JSON object, so the client needs the command's schema from the command catalog first. The two raw formats, `argv` and `commandLine`, pass the command the way you type it after `unity command`, so a client can run any command in a single request without knowing its schema.

For the steps to connect and send a request, refer to [Connect your own client to the Pipeline server](connect-custom-client.md). For timeouts and detached jobs, refer to [Manage long-running commands](manage-long-running-commands.md). For the reply envelope that every command returns, refer to [Command results reference](command-results-reference.md).

## Request body fields

The following table describes the fields of a `POST /api/exec` request body. Each request uses exactly one of `command`, `commandLine`, or `argv`:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `command` | String | Structured format. The command's full name, `<group> <name>`, such as `script.methodreload reload`. The server also accepts the other names in [Command name resolution](#command-name-resolution). |
| `parameters` | Object | Structured format only. The command's parameters. Each key must match a parameter name exactly as the command's schema spells it. For more information, refer to [Structured parameters](#structured-parameters). |
| `argv` | Array of strings | Raw format. The command line as tokens that are already split, such as `["script", "eval", "return 2+2;"]`. The server binds the tokens to the command's parameters directly. |
| `commandLine` | String | Raw format. The command line as one string, such as `script.methodreload reload Assets/A.cs`. The server splits the string into tokens, then binds them. For more information, refer to [Quotes and escape characters](#quotes-and-escape-characters). |
| `timeout` | Number | The request's timeout, in milliseconds. For more information, refer to [Set a request timeout](manage-long-running-commands.md#set-a-request-timeout). |
| `job` | Boolean | `true` runs the command as a detached job. For more information, refer to [Run a command as a detached job](manage-long-running-commands.md#run-a-command-as-a-detached-job). |
| `verbose` | Boolean | `true` adds the reply's metadata fields, such as `command` and `executedAt`. For more information, refer to [Command results reference](command-results-reference.md#request-options). |

The request can also carry fields that describe the client. For more information, refer to [Caller context fields](#caller-context-fields).

The following examples run commands in each format:

```jsonc
{"command": "script.methodreload reload", "parameters": {"filename": "Assets/A.cs"}}  // Structured
{"commandLine": "script.methodreload reload Assets/A.cs"}                         // Raw, as one string
{"argv": ["script", "eval", "return 2+2;"]}                                     // Raw, as tokens
```

The server rejects a request that uses more than one format, or that sends `parameters` with `commandLine` or `argv`, rather than ignoring the extra field. Ignoring it would make a request whose payload the server discarded look the same as a request that sent no payload.

Use `argv` whenever your client already has the tokens. On macOS and Linux, a command-line tool never sees the original command string, because the shell has already split it and removed its quotes. Quoting the tokens again for the server to split them again can change them, because the shell and the server use different quoting rules. Use `commandLine` only when your client has raw text, such as a chat message, an MCP argument, or a pasted line.

`argv` and `commandLine` apply to `POST /api/exec` only. The operations of `job batch` use `command` and `params`, where `command` is a full name or a one-word name. For more information, refer to [Batch command](commands/batch.md).

### Request timeout

Every request has one timeout. If the request doesn't set `timeout`, it uses the command's default:

| **Command** | **Default timeout** |
| :--- | :--- |
| A command with its own `timeout` parameter | The default of that parameter, such as 600 seconds for `test run` or 30 seconds for `script eval`. |
| Any other command | 60 seconds. |

The timeout includes any time the request waits in the queue behind other commands.

The request's `timeout` field, in milliseconds, overrides the command's own `timeout` parameter, which takes seconds. A request can set the parameter instead, for example `{"argv": ["test", "run", "--timeout", "900"]}`.

The following table describes what happens when the timeout runs out:

| **Situation** | **Result** |
| :--- | :--- |
| The command is running. | The server returns a `504` response with `errorCode` set to `TIMEOUT`. The command might still be running, because the server can't stop a command from outside. |
| The request is waiting in the queue. | The server returns the same `504` response, and the command never runs. |
| A modal dialog is open. | `errorDetails` starts with "The Editor is waiting for user input" and names the dialog. The response also has a `dialogs` array that lists the dialog. For more information, refer to [Modal dialogs](editor-readiness.md#modal-dialogs). |
| The command reports its own timeout, such as `job wait`, `job batch`, `test run`, or `script run`. | The command stops 2 seconds early, or 10% of the timeout early, whichever is less. The client gets the command's own result instead of the server's `504` response. |

### Structured parameters

Every key in `parameters` must match one of the command's parameters, spelled exactly as the command's schema spells it. The server refuses a key that matches none of them, whether it's misspelled, differently capitalized, or a parameter's former name, with `INVALID_COMMAND_ARGS` and an `unknownName` problem. The server refuses the key rather than dropping it, because dropping it would run the command with that parameter's default value.

The same rule applies inside a structured argument, such as `settings` or `on-met`. A key that the object doesn't declare, at any depth, refuses the request with an error that names the key, and the closest key when there is one, such as `unknown key 'fixedDeltaTime'. Did you mean 'fixed-delta-time'?`.

The server accepts one key that no command declares: `token`. The `unity` CLI adds it to the parameters of some commands, such as its MCP tools for `script eval`, `test run`, and `script recompile`. The server drops it without effect. Authenticate with the `Authorization` header instead.

## Command name resolution

The server reads the first tokens of `argv` or `commandLine` in the following order, and uses the first rule that matches:

1. The first token is a group and the second token is a command in that group. The server runs that command, and binds the rest of the tokens as its arguments.
1. The first token is the name of a command in the `global` group, which holds the commands declared with `[CliCommand(name, description)]`. For example, `unity command bake_lighting --scene Main` runs `global bake_lighting`.
1. The first token is the command's one-word name, which joins the group and the name with a dot, `<group>.<name>`. The server binds the rest of the tokens as its arguments.
1. The first token is the name of exactly one command, in any group, and isn't itself a group. The server binds the rest of the tokens as its arguments. For example, `unity command eval "return 2+2;"` runs `script eval`.
1. The first token is a group, with no tokens after it. The server lists the group. For more information, refer to [Group listings](#group-listings).
1. Anything else gets a `Command Not Found` reply. For more information, refer to [When no command matches](#when-no-command-matches).

The following rules also apply:

- A group is one token, including its dots. For example, `animation animator add_state` isn't found, but `animation.animator add_state` runs.
- A global command that has the same name as a group runs instead of the group's listing. For example, with a `global build` command, `unity command build` runs that command, but `unity command build run` still runs `build run`.
- A group followed by a token that isn't one of its commands gets a `Command Not Found` reply, and the reply lists that group's commands first.
- A name that several commands share gets a `Command Not Found` reply, and the reply lists those commands.
- A structured `command` and a `job batch` operation also accept a global command's name, a one-word name, and a name that only one command has.
- Adding a command can make a short name ambiguous, so in scripts, name commands as `<group> <name>`. Replies never show the one-word name.

### Group listings

A group with nothing after it returns a successful reply that lists the group. The reply carries `listedGroup` and an empty `parameters` object. Its `result` holds the group's direct subgroups, as full names, and its direct commands, each as `{ "command": "<group> <name>", "name", "description" }`, both sorted.

The following example is the reply to `{"argv": ["animation"]}`:

```json
{
  "success": true,
  "result": {
    "group": "animation",
    "subgroups": ["animation.animator", "animation.clip", "animation.timeline"],
    "commands": []
  },
  "listedGroup": "animation",
  "parameters": {}
}
```

### When no command matches

A `Command Not Found` reply never suggests a single command to run instead, because the closest name can be a command with an effect the caller didn't want. Instead, `errorDetails` lists the following candidates, each with its effect and description:

- The commands of the group the request named.
- Up to five other commands that share words of three letters or more with what was typed. When the request named a group, at least one of those words comes after the group's name. A word in a command's name or tags scores two, and a word only in its description scores one. A command needs a score of two to be listed. The highest score comes first, then the name.
- The group's subgroups, or the groups whose names match a typed word. When nothing matches, the top-level groups.
- How to search: `unity command --query <term>`.

Each effect reads `[read-only]`, `[changes state]`, or `[effect not declared]`. When several commands share the name that was typed, the reply lists those commands instead.

The following example is the `errorDetails` text for `editor.playmode status`:

```text
No command named 'editor.playmode status' is available.

Commands in editor.playmode:
  editor.playmode list_instances  [read-only]      List running Editor instances
  editor.playmode start           [changes state]  Enter Play Mode

Related commands:
  editor status  [read-only]  Editor state, including Play Mode

Search with 'unity command --query <term>'.
```

The reply also carries the candidates as fields: `group`, when the request named one, `candidates`, and `groups`, when it lists any. Each candidate is `{ "name", "description", "effect" }`, where `effect` is the command's declared effect: `readOnly`, `idempotent`, `additive`, `destructive`, or `unspecified`. For more information, refer to [Set a command's effect](declare-a-command.md#set-a-commands-effect).

```json
{
  "success": false,
  "error": "Command Not Found",
  "errorDetails": "No command named 'editor.playmode status' is available.\n\nCommands in editor.playmode:\n…",
  "command": "editor.playmode status",
  "group": "editor.playmode",
  "candidates": [
    { "name": "editor.playmode list_instances", "description": "List running Editor instances", "effect": "readOnly" },
    { "name": "editor.playmode start", "description": "Enter Play Mode", "effect": "idempotent" },
    { "name": "editor status", "description": "Editor state, including Play Mode", "effect": "readOnly" }
  ]
}
```

Over the Pipeline protocol, the request exits with code `13`. When its options ask for JSON, with `--format json` or `--json`, stderr holds one JSON object with `error`, which is the text's first sentence, `group`, `candidates`, and `groups`. Otherwise, stderr holds the text.

## Quotes and escape characters

The server splits a `commandLine` string into tokens with its own rules, which are the same on every operating system and don't depend on the caller's shell. As a result, the same string gives the same tokens from cmd.exe, bash, an MCP client, or a chat box. These rules are a versioned contract.

The following table describes the rules:

| **Rule** | **Example** | **Tokens** |
| :--- | :--- | :--- |
| Whitespace separates tokens, and several whitespace characters count as one. | `a   b` | `a`, `b` |
| Double quotes group characters, and a backslash escapes the next character. | `"a b"`, `"a\"b"` | `a b`, `a"b` |
| Single quotes group characters, with no escape characters at all. | `'a\b'` | `a\b` |
| Outside quotes, a backslash escapes the next character. | `a\ b` | `a b` |
| Adjacent quoted and unquoted parts join into one token. | `a"b c"d` | `ab cd` |
| Two double quotes make one empty token. | `--message ""` | `--message`, and an empty token |
| A quote without a closing quote, or a backslash at the end, is an error. | `"oops` | An error |

The server doesn't expand anything: `$VAR`, wildcards, `~`, comments, and operators keep their literal meaning, and `&&`, `|`, and `>` are ordinary characters.

These rules have the following consequences:

- Single quotes pass double quotes through unchanged, which is the practical way to send `script eval 'obj.name = "x";'` or `job batch --operations '[{…}]'`.
- Windows `CommandLineToArgvW` rules don't apply. `"a""b"` is `ab`, not `a"b`. Backslash as a path separator isn't a concern, because every path the API accepts is a Unity asset path with forward slashes.

## Argument syntax

The server binds the tokens after the command name to the command's parameters. The following table describes the forms an argument can take:

| **Form** | **Description** |
| :--- | :--- |
| `--key value` | Sets `key` to the next token, unless that token starts with `--`. As a result, `--path -foo` sets `path` to `-foo`. |
| `--key=value` | Sets `key` to `value`. |
| `--key` | Sets `key` to `true`. An error on a parameter that isn't Boolean. |
| `--` | Ends the flags. Every token after it is a positional value, even if it starts with `-` or contains `=`. |
| A positional value | Fills the next free parameter: the required parameters in the order the command declares them, then the optional parameters in the same order. A parameter that a flag already set is skipped, not overwritten. |

The server doesn't support short flags, bundled flags such as `-abc`, `--no-x` negation, repeated flags as an array, abbreviated flag names, or `@argfile`.

> [!IMPORTANT]
> The order in which a command declares its parameters is part of its interface for raw clients. Reordering the parameters, or changing one between required and optional, changes what a positional value binds to without any error. Add new optional parameters at the end. For more information, refer to [Declare command parameters](declare-command-parameters.md).

## Reply fields

A reply to `POST /api/exec` uses the standard reply envelope, with `success`, `result`, `error`, and `errorDetails`. For the envelope, refer to [Command results reference](command-results-reference.md#response-envelope). The following table describes the fields that depend on the request:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `command` | String | The command that ran, as `<group> <name>`, whichever name the request used. A reply to an `argv` or `commandLine` request always carries it, in every kind of reply, so a client can tell which command its tokens named. A `Command Not Found` reply carries what was typed, and a group listing carries the group. A reply to a structured request carries it only with `verbose`. |
| `parameters` | Object | `argv` and `commandLine` requests only. The parameter values exactly as the server bound them, so a client that doesn't bind arguments itself can show the user what the server understood. |
| `listedGroup` | String | Group listings only. The group the reply lists. |
| `group` | String | `Command Not Found` replies only. The group the request named. |
| `candidates` | Array of objects | `Command Not Found` replies only. The commands the reply suggests. |
| `groups` | Array of strings | `Command Not Found` replies only. The groups the reply suggests. |
| `errorCode` | String | Argument errors and timeouts only. For more information, refer to [Argument errors](#argument-errors). |
| `argProblems` | Array of objects | Argument errors only. For more information, refer to [Argument errors](#argument-errors). |
| `commandSchema` | Object | Argument errors only. The command's catalog entry, without the generated `schema`, so a client can print the command's usage without another request. |

The following example is a successful reply to an `argv` request:

```json
{"success": true, "result": "pong", "parameters": {"message": "hi"}}
```

The reply holds the result as JSON. The server accepts `--log-format` but it has no effect, and `errorDetails` holds each error message as the command wrote it, without a label. For how the `unity` CLI formats output, refer to [Format command output](format-command-output.md).

## Argument errors

Most failed `POST /api/exec` requests get a `400` response, so the HTTP status can't tell wrong arguments apart from a command that failed. Use `errorCode` instead. The following table describes its values:

| **`errorCode`** | **Description** |
| :--- | :--- |
| `INVALID_COMMAND_ARGS` | The server found the command, but couldn't bind its arguments. The command didn't run. |
| `TIMEOUT` | The request's timeout ran out. The response is `504`. |
| No `errorCode` | Any other failure, such as an unknown command, a validation error, or an exception in the command. |

A request with a malformed body gets a `400` response with `error` set to `Invalid Request` and no `errorCode`, because the server never found a command. A malformed body uses two formats at once, sends `parameters` with `argv`, sends an empty `argv`, sends a `commandLine` that the server can't split into tokens, or uses none of the three formats. The reply has no `argProblems` and no `commandSchema`.

The `argProblems` array reports every problem with the arguments, not only the first, so a user who fixes a command line sees all of its problems at once. The entries aren't English text: the `unity` CLI renders and localizes them itself. Use `errorDetails` as the English text, and for any `kind` your client doesn't recognize. The following table describes each `kind`:

| **`kind`** | **Description** |
| :--- | :--- |
| `emptyName` | A flag with no name: `--=` or `--=value`. A bare `--` ends the flags, and is never this problem. |
| `emptyValue` | `--key=` with nothing after it, or a bare `--key` on a parameter that isn't Boolean. |
| `singleDash` | A `-x` token where a positional value goes. |
| `duplicate` | The same `--key` more than once. |
| `unknownName` | A parameter that doesn't exist. Carries `suggestion` when a parameter with a close name exists. |
| `bareAssignment` | A `key=value` positional value whose `key` names the parameter that the value fills, which usually means a mistyped `--key value`. A `key` that names another parameter is a value: `script eval "timeout=5;"` binds `timeout=5;` to `code`. |
| `excessPositional` | More positional values than free parameters. `capacity` is the number of parameters still free after the flags, `given` is the number of positional values, and `token` is the first value with no parameter. |
| `positionalConflict` | A positional value for a parameter that a flag already set. Carries `name`, the parameter, and `token`. |
| `typeMismatch` | A value that the parameter's type can't accept. Carries `expectedType`. |

The following example is a reply to a mistyped parameter name:

```json
{
  "success": false,
  "error": "Invalid Command Arguments",
  "errorCode": "INVALID_COMMAND_ARGS",
  "errorDetails": "console write has no parameter --mesage. Did you mean --message?",
  "argProblems": [{"kind": "unknownName", "name": "mesage", "suggestion": "message"}],
  "commandSchema": {"command": "console write", "name": "write", "group": "console", "parameters": [{"name": "message", "type": "String", "required": true}]}
}
```

## Failed command replies

A command that returns an exit code succeeds or fails by that code alone, whatever it wrote. For more information, refer to [The command method](introduction-custom-commands.md#the-command-method).

A command that succeeds gets a `200` response, with what it wrote in `result`, or `null` when it wrote nothing. A command that fails gets a `400` response, or `504` for a timeout. Its `errorDetails` holds the errors it logged, and its `result` keeps anything it wrote before it failed, such as the progress of a wait that timed out. The following table describes the `error` value for each exit code:

| **Exit code** | **`error`** |
| :--- | :--- |
| `InvalidUsage` | `Parameter Validation Failed` |
| `NotFound` | `Not Found` |
| `Cancelled` | `Command Cancelled` |
| `TimedOut` | `Request Timed Out`, with `errorCode` set to `TIMEOUT` |
| `Failed` | `Command Execution Failed` |

## Caller context fields

A request can carry optional fields that describe the client. They never change how the command runs, and a server that predates them ignores them. The following table describes the fields:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `commandId` | Integer | The ID of the client's invocation. The server reports it on `Pipeline_CommandExecuted`, so it can be matched with the client's own event. Keep it at or below 2^53 − 1, so JSON readers don't round it. |
| `clientSource` | String | Who drove the client: `human`, `agent`, `ci`, or `unknown`. |
| `clientName` | String | The AI client family that drove the client, such as `claude` or `cursor`, or `none`. |
| `caller` | String | What started the client, such as `plugin` or `other`. |
| `skill` | String | The agent skill that drove the client, such as `unity-editor`. |

The server ignores a value of the wrong type, a `commandId` that isn't an integer or is out of range, and a value longer than 64 characters. The command still runs.

The following example sends caller context with a command:

```json
{"argv": ["editor", "status"], "commandId": 4503599627370495, "clientSource": "agent", "clientName": "claude", "caller": "plugin", "skill": "unity-editor"}
```

## Additional resources

- [Connect your own client to the Pipeline server](connect-custom-client.md)
- [Pipeline server endpoints reference](server-endpoints-reference.md)
- [Command catalog reference](command-catalog-reference.md)
- [Command results reference](command-results-reference.md)
- [Batch command](commands/batch.md)
