---
uid: descriptor-file-reference
---
# Descriptor file reference

Find the descriptor file fields and server capabilities you can use to connect your client to a running Editor or Player.

Each Editor, and each Player built with the Pipeline runtime server enabled, writes a JSON descriptor file while its Pipeline server runs. A client reads the file before its first request. The file gives the server's port and token, and lists which optional features the server supports.

For where the Editor and Player write each file, and when it changes, refer to [Pipeline server connections](pipeline-server-connections.md#descriptor-file). For the steps to read the file from a client, refer to [Connect your own client to the Pipeline server](connect-custom-client.md).

## Editor descriptor fields

The following table describes the fields of the Editor descriptor file, `<projectPath>/Library/Pipeline/.unity-pipeline-port`:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `pid` | Number | The process ID of the Unity Editor. |
| `port` | Number | The port of the first `http` entry in `endpoints`, for clients older than `endpoints`. `0` when there's no `http` entry. |
| `projectPath` | String | The absolute path to the Unity project. |
| `projectName` | String | The name of the project folder. |
| `unityVersion` | String | The Editor version. |
| `mode` | String | `editor`, or `batchmode` when the Editor runs in batch mode. |
| `role` | String | The Multiplayer Play Mode role of the instance: `main` or `clone`. |
| `instanceName` | String | The instance's display name, such as `Player 2`. |
| `vpId` | String | The Multiplayer Play Mode identifier of a clone, which names its folder under `Library/VP`. |
| `startedAt` | String | When the instance started, in UTC, such as `2026-06-25T10:00:00Z`. |
| `lastHeartbeat` | String | The last heartbeat, in UTC, such as `2026-06-25T10:05:00Z`. The server refreshes it every 15 seconds. For how clients use it, refer to [Pipeline server connections](pipeline-server-connections.md#descriptor-file). |
| `evalToken` | String | The bearer token that authenticates requests. |
| `capabilities` | Array of strings | The optional features the server supports. If the field is missing, the server is older than this field and supports none of them. For more information, refer to [Capabilities](#capabilities). |
| `info` | String | Guidance for the client to read before it runs commands. The Editor writes it only when it's interactive and you didn't start it with `-automated`. Missing when there's nothing to say. |
| `endpoints` | Array of objects | The ways to connect. Each entry has a `type`, such as `http`, and that type's fields. Older versions don't write this field. Clients then use `port`. For more information, refer to [Endpoint entry fields](#endpoint-entry-fields). |

## Player descriptor fields

The Player descriptor file, `.unity-pipeline-runtime-port`, has the following fields of the Editor descriptor file, with the same meanings: `pid`, `port`, `unityVersion`, `startedAt`, `lastHeartbeat`, `evalToken`, `capabilities`, and `endpoints`.

In place of the Editor's `projectPath`, `projectName`, and `mode` fields, it has the following fields:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `platform` | String | The Unity runtime platform, such as `WindowsPlayer`. |
| `buildGuid` | String | The unique identifier of the build, from `Application.buildGUID`. |
| `workingDirectory` | String | The folder the Player runs from. |

## Endpoint entry fields

Each entry in `endpoints` has a `type` field, plus the fields for that type. All values are strings. The following table describes the entry types:

| **`type`** | **Fields** | **Description** |
| :--- | :--- | :--- |
| `http` | `port` | The server's HTTP endpoint. |
| `pipeline` | `port` | The Pipeline protocol endpoint. The Editor drops this entry during a domain reload, and advertises it again on a new port after the reload. |

## Capabilities

A server lists its optional features in `capabilities`, in the descriptor file and in the response to `GET /api/status`. The following table describes each capability:

| **Capability** | **Description** |
| :--- | :--- |
| `exec.argv` | `POST /api/exec` accepts the `argv` request format. |
| `exec.commandLine` | `POST /api/exec` accepts the `commandLine` request format. |
| `exec.commandTimeouts` | A request can leave out `timeout` and get the command's own default. When a timeout runs out, the server always answers `504` with `TIMEOUT`. For more information, refer to [Request timeout](command-request-reference.md#request-timeout). |
| `instanceId.string` | Command results carry an object's `instanceId` as a decimal string. An older server writes a JSON number, which readers that hold numbers as doubles round once it passes 2^53. |
| `transport.pipelineProtocol` | The `pipeline` entry in `endpoints` uses the Pipeline protocol. |
| `pipeline.terminal` | The Pipeline protocol endpoint formats and streams a command's result, with `--format` and `--fields`, for a client that sends `stdout.tty`. For more information, refer to [Format command output](format-command-output.md). Editor only. |
| `tests.camelCase` | `test run` and `test status` name every reply field in camelCase, such as `summary.total` and `results[].fullName`. An older Editor uses `Summary.Total` in `test run` replies, and `results[].FullName` in the replies of both commands. Editor only. |
| `operation.handle` | `script recompile`, an asynchronous `test run`, and `build run` answer with an `operation` handle. The command catalog marks the commands that can reload the domain with `mayReloadDomain`. Other commands that continue after they reply, such as bakes and captures, keep their own status command. For more information, refer to [Waiting across a domain reload](commands/wait.md#waiting-across-a-domain-reload). Editor only. |

## Example

The following example is an Editor descriptor file:

```json
{
  "pid": 12345,
  "port": 7800,
  "projectPath": "/path/to/Project",
  "projectName": "Project",
  "unityVersion": "6000.x.y",
  "mode": "editor",
  "startedAt": "2026-06-25T10:00:00Z",
  "lastHeartbeat": "2026-06-25T10:05:00Z",
  "evalToken": "<base64 token>",
  "capabilities": ["exec.argv", "exec.commandLine", "exec.commandTimeouts", "instanceId.string", "transport.pipelineProtocol", "pipeline.terminal", "tests.camelCase", "operation.handle"],
  "info": "This editor has not been opened in automated mode and therefore could get stuck on modal dialogs. Human intervention may be required.",
  "endpoints": [
    { "type": "http", "port": "7800" }
  ]
}
```

## Additional resources

- [Pipeline server connections](pipeline-server-connections.md)
- [Connect your own client to the Pipeline server](connect-custom-client.md)
- [Pipeline server endpoints reference](server-endpoints-reference.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
