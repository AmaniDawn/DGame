---
uid: format-command-output
---
# Format command output

Choose how a command writes its result and log lines, so a script or a person can read them.

By default, the `unity` CLI writes a command's result to `stdout` in a format for people. It writes the lines that the command logs to `stderr`.

You can choose a different format, such as TSV or JSON, when a script or another tool reads the result. You can also limit the result to the fields you need, and choose how much the command logs and in which format.

This information covers the `unity` CLI only. For clients that you write yourself, refer to [Command request reference](command-request-reference.md#reply-fields).

## Choose an output format

The following table describes the formats you can choose for a command's result:

| **Format** | **Use it for** |
| :--- | :--- |
| `human` | The default. For people and agents. |
| `tsv` | For scripts. One line per record. |
| `json` | One JSON value per line. |

For what each format writes, refer to [Output format reference](output-format-reference.md).

To choose the format of a command's result, add the following options anywhere before `--`, if the command line has one:

1. Add `--format` with one of the formats in the table.
1. Optional: To show only some fields, in the order you choose, add `--fields` with a comma-separated list of field names. With `--format tsv`, the command fails if you name a field that holds an object or a list. Use `--format json` for those fields.
1. Optional: To leave out fields whose value is `null`, add `--omit-nulls`.
1. Run the command.

The following examples print the Editor's Play mode state as TSV, and the full Editor status as JSON:

```bash
unity command editor status --format tsv --fields playMode
unity command editor status --format json
```

> [!TIP]
> Formats can gain fields in any release. In scripts, name the fields you read with `--fields` instead of reading columns by position.

## Set the log level

A command that takes a `CommandContext` logs messages to `stderr`. For more information, refer to [The command context](introduction-custom-commands.md#the-command-context).

To set the log level, add the following option anywhere before `--`, if the command line has one:

1. Add `--log-level` with one of the following levels:
    - `error`: Errors only.
    - `warning`: The default. Errors and warnings.
    - `info`: Errors, warnings, and information messages.
    - `debug`: Every message.
1. Run the command.

For example, the following command shows information messages:

```bash
unity command editor status --log-level info
```

The log level never changes what the command writes to `stdout`. If you give an unknown level, the request ends with exit code `2` before the command runs.

## Choose the log format

The output format options don't change log lines. With `--json` or `--format json`, log lines stay as text.

To choose the format of log lines, add the following option anywhere before `--`, if the command line has one:

1. Add `--log-format` with `human`, the default, or `json`. For what each format writes, refer to [Output format reference](output-format-reference.md#log-formats).
1. Run the command.

For example, the following command writes both the result and the log lines as JSON:

```bash
unity command editor status --format json --log-format json
```

## Additional resources

- [Connect to Unity from the command line](connect-to-unity.md)
- [Write a command handler](write-command-handler.md)
- [Command attributes reference](command-attributes-reference.md)
