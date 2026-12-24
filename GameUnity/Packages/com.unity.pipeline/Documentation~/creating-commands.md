---
uid: creating-commands
---
# Custom commands

Create commands that clients and agents can discover and run in the Editor or a Player.

A command is a method that the Pipeline server runs when a client calls it over HTTP. You can add your own commands to a project or ship them in a package.

| **Topic** | **Description** |
| :--- | :--- |
| [Introduction to custom commands](introduction-custom-commands.md) | Understand the parts of a command, the command's naming structure, where they run, and how the pipeline discovers commands. |
| [Declare a command](declare-a-command.md) | Declare a command with an attribute, set its group, effect, and other properties, and choose which assembly it lives in, so that clients can call it. |
| [Declare command parameters](declare-command-parameters.md) | Declare the values clients pass to a command, so that they arrive as typed parameters, stay compatible as the command changes, and fit within the request timeout. |
| [Write a command handler](write-command-handler.md) | Write the body of a command so that it returns results, logs messages, reports failures, and stops when the user cancels it. |
| [Report command failures](report-command-failures.md) | Report command failures with an exit code and an error that tells the caller what failed and why, so the caller can fix the problem or retry. |
| [Register a command dynamically](register-command-dynamically.md) | Register and remove commands from code while the Editor or Player runs, so clients can call commands that depend on runtime state. |
| [Create safe mutating commands](create-safe-mutating-commands.md) | Add confirmation, Undo grouping, and path confinement to a command that changes the project so that clients and agents can call it safely. |
| [Ship commands in your own package](ship-commands-in-package.md) | Add Unity Pipeline commands to a package you distribute, and keep Unity Pipeline an optional dependency. |
| [Add a built-in command to Unity Pipeline](add-command-package.md) | Add a command to the com.unity.pipeline package so that it follows the same conventions as the package's built-in commands. |
| [Command attributes reference](command-attributes-reference.md) | Find the attribute arguments, effects, and parameter properties you can use to declare a command. |
| [Command groups and tags reference](command-groups-tags-reference.md) | Find the groups and tags the package uses, so you can choose a group and tags for your own commands. |
| [Command results reference](command-results-reference.md) | Find the log levels, exit codes, and response fields you can use to report what a command did. |

## Additional resources

- [Command reference](command-reference.md)
- [Creating authoring commands](authoring-commands.md)
- [Safety conventions for mutating commands](safety-and-mutations.md)
- [Connectivity](connectivity.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
