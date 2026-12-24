---
uid: add-command-package
---
# Add a built-in command to Unity Pipeline

Add a command to the com.unity.pipeline package so that it follows the same conventions as the package's built-in commands.

Follow these steps only if you contribute to the Unity Pipeline package itself. For commands in your own project, refer to [Declare a command](declare-a-command.md) instead. For commands in a package you distribute, refer to [Ship commands in your own package](ship-commands-in-package.md).

## Declare the command

To declare a command:

1. Choose a group. Reuse an existing group if one fits, or create a new one. If an object has several commands of its own, consider giving it a subgroup, such as `animation.animator`. For the groups the package already uses, refer to [Groups in the package](command-groups-tags-reference.md#groups-in-the-package).
1. Declare the group as `const string Group` in the command class.
1. Create an `internal` method that takes a `CommandContext` and returns `ExitCode` or `Task<ExitCode>`, and mark it with `[CliGroupCommand]`. For more information, refer to [The command method](introduction-custom-commands.md#the-command-method).
1. Name the method verb first, and reuse the package's existing verbs where they fit, such as `create`, `get`, `set`, `list`, or `status`. The pipeline derives the command name from the method name, so set `Name` only if the derived name is wrong.
1. Name each parameter in kebab-case, such as `output-path`, and reuse the package's existing words for the same concept. There are no aliases: each concept has one name. For the names to use, refer to [Parameter naming conventions](command-attributes-reference.md#parameter-naming-conventions).
1. In the method body, write results with `cmd.Result` and messages with `cmd.Log`.
1. Report each failure as described in [Report command failures](report-command-failures.md), and test each one.
1. Add `Tags` so users can find the command when they browse across groups. For the tags the package already uses, refer to [Tag taxonomy](command-groups-tags-reference.md#tag-taxonomy).
1. Set `Effect`. Every command in the package must declare one. For more information, refer to [Set a command's effect](declare-a-command.md#set-a-commands-effect).
1. If any code refers to the command by name, add a `CommandNames` constant for it that holds the command's full name. Name the constant after its value in PascalCase, such as `AssetDelete` for `asset delete`. `CommandNamesTests` checks the name.

## Document the command

To document the command:

1. Describe the command on the matching page in the `Documentation~/commands/` folder.
1. Add a row for the command to the [Command index](index.md#command-index).
1. If you created a new page in the `commands/` folder, add an entry for it to `TableOfContents.md` and to the [Command reference](command-reference.md) table.

## Test the command

To test the command:

1. Run `CommandNamesTests`, `ParameterNamesTests`, `CommandEffectTests`, `CommandSignatureTests`, and `CommandCompatibilityTests` to check that the command follows the package's conventions. `ParameterNamesTests` checks that parameter names use kebab-case and refuses names the package has retired. If you retire a parameter name, add it to `k_RetiredNames` in that test.
1. Record the new command in the 1.0.0 compatibility baseline that `CommandCompatibilityTests` compares the package with.

## Keep shipped commands compatible

From version 1.0.0, the commands the package ships are stable until the next major version. Their names, parameter names, types, formats, defaults, enum values, required settings, and effects don't change, and nothing is removed.

Changes you can make in any release:

- Add a new command.
- Add a new optional parameter. New parameters must be optional.
- Add a new enum value.

A command or parameter that has shipped isn't renamed or removed before the next major version. If a better name comes up, it waits for that release.

## Rename a command or parameter

A rename is a breaking change for every client that calls the command, so rename a shipped command or parameter only in a major version. For more information, refer to [Keep shipped commands compatible](#keep-shipped-commands-compatible).

To rename a command or parameter:

1. Add a changelog entry to the pull request description.
1. Check whether the `unity` CLI calls the command or passes the parameter by name, and update the CLI if it does.
1. Update any example that uses the old name in `packages/com.unity.pipeline/.claude/skills/unity-pipeline/SKILL.md` and in the documentation. For a command, `CommandNamesTests` fails if the skill shows a command that doesn't exist.

## Additional resources

- [Declare a command](declare-a-command.md)
- [Command attributes reference](command-attributes-reference.md)
- [Command groups and tags reference](command-groups-tags-reference.md)
- [Command reference](command-reference.md)
