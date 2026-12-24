---
uid: output-format-reference
---
# Output format reference

Find the result formats, field options, and log formats you can use to read a command's output in a terminal or a script.

The `unity` CLI writes a command's result to `stdout`, and the lines the command logs to `stderr`. Options on the command line set the format of each, and which fields the result includes. Formats for people are the default, and TSV and JSON formats suit scripts and other tools.

This information covers the `unity` CLI only. For clients that you write yourself, refer to [Command request reference](command-request-reference.md#reply-fields).

## Result formats

The following table describes what each `--format` value writes:

| **Format** | **Output** |
| :--- | :--- |
| `human` | The default. For people and agents. For what this format writes for each kind of result, refer to [Human format](#human-format). |
| `tsv` | For scripts. One line per record, with fields separated by tabs and no header row. The CLI escapes tabs, newlines, and backslashes in a value as `\t`, `\n`, and `\\`, and writes a missing value as an empty field. TSV has no nested values, so the CLI leaves out fields that hold an object or a list. |
| `json` | A single result as one line of JSON, and records or a list as one JSON value per line (NDJSON). |

The CLI treats `--json` as `--format json`. It also accepts `github` and `ndjson`, which it treats as `human` and `json`.

The CLI writes each record as soon as the command produces it. A command that returns an empty list writes nothing and exits with code `0`.

### Human format

The following table describes what the `human` format writes for each kind of result:

| **Result** | **Output** |
| :--- | :--- |
| A list of records | A table with a header row and one row per record. The CLI sets column widths from the first record, and keeps each cell on one line. |
| A single result | One `name: value` line per field. A value that spans several lines continues on indented lines. |
| Text | The text as it is. |

On a terminal, the CLI cuts lines to the terminal's width.

## Field options

The following table describes the options that change which fields the result includes:

| **Option** | **Effect** |
| :--- | :--- |
| `--fields` | Lists only the named fields, in the order you name them. |
| `--omit-nulls` | Leaves out fields whose value is `null`. Applies to JSON and to the `name: value` lines of a single result. In a table, the column stays and the cell is blank. |

## Log formats

The following table describes what each `--log-format` value writes to `stderr`:

| **Format** | **Output** |
| :--- | :--- |
| `human` | The default. Information lines appear as written. Error, warning, and debug lines start with a label: `error: `, `warning: `, or `debug: `. When the client sends `stderr.tty=1`, the CLI colors the label red, yellow, or dim. |
| `json` | One JSON object per line, such as `{"level":"error","message":"…"}`, where `level` is `info`, `warning`, `error`, or `debug`. The CLI never colors these lines. The CLI also accepts `ndjson` for this format. |

When a command fails, its failure message holds only its error lines, not its warning, information, or debug lines.

## Additional resources

- [Format command output](format-command-output.md)
- [Connect to Unity from the command line](connect-to-unity.md)
- [Command reference](command-reference.md)
