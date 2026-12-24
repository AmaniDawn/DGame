---
uid: connect-to-unity
---
# Connect to Unity from the command line

Connect the unity CLI to an open Unity Editor or a running development Player, so you can run Pipeline commands against it.

## Prerequisites

- An installed `unity` CLI. For more information, refer to [Unity Pipeline package](https://docs.unity.com/en-us/unity-cli/unity-pipeline/unity-pipeline-package).
- To connect to the Editor: a project open in the Unity Editor, with the Pipeline server running. The server starts with the Editor by default. To start it manually, refer to [Manage the Editor server](#manage-the-editor-server).

## Connect to the Editor

The CLI can find the Editor automatically from your project folder, or you can point it at a specific project. Either way, identify the Editor by its project, because this method has the following advantages for people, scripts, and agents:

- It's unambiguous: a project folder holds one Editor at a time.
- It's fast: the CLI reads the Editor's port and token directly from the project's [descriptor file](pipeline-server-connections.md#descriptor-file), without looking through the running processes.
- It works for every Editor, including [Multiplayer Play Mode clones](commands/multiplayer-play-mode.md), each of which is its own project under `<mainProject>/Library/VP/<vpId>`.

The CLI remembers the project that each working folder last connected to. A later command from the same folder goes straight to that project's Editor while it's running, and searches the running Editors again after it closes.

### Connect from your project folder

To connect to a running Editor, run `unity command` from inside your Unity project folder with no group or command name.

```bash
# Auto-discover a Unity instance from the current directory and list its command groups
unity command
```

The CLI finds the running Editor and lists its command groups.

### Connect to a specific project

If you're not in the project folder, or you have more than one project open, use `--project-path` to specify the project:

```bash
# Connect to a specific project
unity command --project-path /path/to/your/unity/project
```

The CLI finds the running Editor and lists its command groups.

### Connect by port, process ID, or instance name

If you already know an Editor's port or process ID, or you want a specific Multiplayer Play Mode instance, you can select the Editor with an option instead of its project.

To connect to an Editor by port, process ID, or instance name:

1. Find the value that identifies the Editor:
    - Port: In Unity 6.3 and later, hover over the **Pipeline Server** toggle. You can also find the port in the Unity logs. For more information, refer to [Find the server port in the Unity logs](#find-the-server-port-in-the-unity-logs).
    - Process ID: Read the `pid` field of the project's [descriptor file](descriptor-file-reference.md), or find the Unity process in your operating system's process list.
    - Instance name: Use the Multiplayer Play Mode instance name, such as `Player 2`, or its `vpId`.
1. Add the matching option after `unity command`: `--port <number>`, `--pid <number>`, or `--instance <name>`. You can combine options, but they must all identify the same Editor.
1. Add `--project-path` with the project's path, unless you run the command from inside the project folder.
1. Add the group and command name, and run the command.

For example, the following command runs `editor status` on the `Player 2` clone of a project:

```bash
unity command --project-path /path/to/project --instance "Player 2" editor status
```

With `--project-path`, the option chooses among the project's main Editor and its clones, which is the most common use of `--instance`. Without `--project-path`, and outside the project folder, the CLI searches every running Editor for the one you named. In Unity 6 (6000.x), that search scans every running process, which adds a second or more to every command, and the CLI warns about it on stderr. In Unity 7 and later, the Editors answer the search directly, so there's no scan.

## Connect to a development Player

The runtime server runs in a development Player build with the Pipeline server enabled. To build one, refer to [Run Pipeline in a development build](run-in-development-build.md).

To connect to a running development Player, add one of these options to `unity command`:

- `--runtime`: connect by the Player's process name, for example, `MyGame.exe`.
- `--runtime-path`: connect by the Player's location. On Windows and Linux, use the folder that contains the executable. On macOS, use the `.app` bundle.

Put the option after `command` and before the group:

```bash
# By Player process
unity command --runtime MyGame.exe runtime status

# By the Player's location
# Windows: the folder that contains the .exe
unity command --runtime-path "C:\Builds\MyGame" runtime status

# macOS: the .app bundle
unity command --runtime-path "/Users/me/Builds/MyGame.app" runtime status

# Linux: the folder that contains the executable
unity command --runtime-path "/home/me/Builds/MyGame" runtime status
```

## Run a command

To run a command, add its group and name to `unity command`:

```bash
unity command editor status
```

Use `unity command <group>` to list the available commands in a group.

## Manage the Editor server

The Editor server starts when the Editor opens, unless you disable **Auto Start**. You can start and stop the server in three ways: from **Project Settings**, from the **Window** menu, or from the **Pipeline Server** toggle on the main toolbar. All three always show the same server state.

To manage the server from Project Settings:

1. Navigate to Unity’s main menu and select, **Edit** > **Project Settings** > **Pipeline** > **Editor**.
1. Do one of the following:
    - Select **Start**, **Stop**, or **Restart**.
    - Enable or disable **Auto Start** to change whether the server starts with the Editor.

To manage the server from the main menu: Navigate to Unity’s main menu and select **Window** > **Pipeline** > **Start Server** or **Window** > **Pipeline** > **Stop Server**.

### Use the Pipeline Server toggle

In Unity 6.3 and later, you can also start or stop the server from the **Pipeline Server** toggle on the main toolbar. If the toggle isn't on the toolbar, add it:

1. Right-click (macOS: **Ctrl**+click) an empty area of the toolbar, or open the **More** (**⋮**) menu.
1. Select **Pipeline/Server**.

To start or stop the server, select the **Pipeline Server** toggle.

A green dot means the server is running and a red dot means the server is stopped. To view the port, hover over the toggle.

## Find the server port in the Unity logs

The server writes its port to the Unity log when it starts. Use the log when you can't read the descriptor file directly.

To find the server port in the Unity logs:

1. Open the log file for the Editor or Player:
    - Editor on Windows: `C:\Users\<user>\AppData\Local\Unity\Editor\Editor.log`
    - Editor on macOS: `~/Library/Logs/Unity/Editor.log`
    - Player on Windows: `C:\Users\<user>\AppData\LocalLow\<company>\<product>\Player.log`
    - Player on macOS: `~/Library/Logs/<company>/<product>/Player.log`

    `<company>` and `<product>` are the **Company Name** and **Product Name** in the project's Player settings.
1. Search for the lines that start with `[Pipeline]`.
1. Read the port from that line.

The Editor logs a line like `[Pipeline] Pipeline started (HTTP port 7801, protocol transport port 51538)` each time its server starts, and `[Pipeline] Pipeline stopped` when it stops. These lines go to `Editor.log` only, not to the **Console** window.

A Player logs its port and the location of its descriptor file when its server starts, and a line when it stops:

```
[Pipeline] Runtime server started on port 7901
[Pipeline] Descriptor written to /path/to/MyGame/.unity-pipeline-runtime-port
[Pipeline] Runtime server stopped
```

## Additional resources

- [Connectivity](connectivity.md)
- [Format command output](format-command-output.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
- [Command reference](command-reference.md)
