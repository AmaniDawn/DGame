---
uid: server-endpoints-reference
---
# Pipeline server endpoints reference

Find the HTTP endpoints of the Pipeline server, and the response fields you can use to track progress and manage detached jobs from your own client.

Every request goes to `http://127.0.0.1:<port>/` and carries the token from the descriptor file in an `Authorization: Bearer <token>` header. For the steps to connect, refer to [Connect your own client to the Pipeline server](connect-custom-client.md).

This page covers every endpoint and the responses of the progress and job endpoints. For the requests and replies of `POST /api/exec`, refer to [Command request reference](command-request-reference.md). For the response of `GET /api/commands`, refer to [Command catalog reference](command-catalog-reference.md).

## Endpoints

The following table lists the endpoints the server answers:

| **Method** | **Path** | **Description** |
| :--- | :--- | :--- |
| `GET` | `/api/status` | Returns the server's status, `ready`, `settling`, or `blocked_by_dialog`, and the capabilities it advertises. For more information, refer to [Editor readiness for commands](editor-readiness.md). |
| `GET` | `/api/editor_status` | Returns the Editor's state, the same as the [`editor status`](commands/editor-lifecycle-and-observability.md#editor-status) command. |
| `GET` | `/api/dialog` | Returns the modal dialogs that are open in the Editor. For more information, refer to [Modal dialogs](editor-readiness.md#modal-dialogs). |
| `GET` | `/api/commands` | Returns the commands the server can run. For more information, refer to [Command catalog reference](command-catalog-reference.md). |
| `POST` | `/api/exec` | Runs a command. For more information, refer to [Command request reference](command-request-reference.md). |
| `GET` | `/api/test-status` | Editor only. Returns the status of the latest asynchronous test run, with its `summary` and `results`, or a `status` of `no_tests` when no run is in progress. Unlike the [`test status`](commands/build-and-compilation.md#test-status) command, it takes no parameters and returns `200` even when tests failed. A Player answers `400`. |
| `GET` | `/api/progress` | Returns the progress of the command that's running. For more information, refer to [Progress response fields](#progress-response-fields). |
| `GET` | `/api/job?id=<jobId>` | Returns the state and result of a detached job. For more information, refer to [Job response fields](#job-response-fields). |
| `POST` | `/api/job/cancel` | Cancels a detached job. The request body is `{"id": "<jobId>"}`. |

## Status response fields

The following table describes the fields of the `GET /api/status` response. A Player's response leaves out the fields that this table describes as Editor only:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `status` | String | Whether the server can run commands: `ready`, `settling`, `blocked_by_dialog`, or `error`. `settling` and `blocked_by_dialog` are Editor only. `error` means the server hasn't registered its endpoint for clients to find. For more information, refer to [Editor readiness for commands](editor-readiness.md). |
| `lastHeartbeat` | String | The time of the response, in UTC. |
| `capabilities` | Array of strings | The optional features the server supports. For more information, refer to [Capabilities](descriptor-file-reference.md#capabilities). |
| `dialog` | Object | Editor only. The first open modal dialog, present only when `status` is `blocked_by_dialog`. It has the same fields as an entry in the `dialogs` array of `GET /api/dialog`. For more information, refer to [Modal dialogs](editor-readiness.md#modal-dialogs). |

In Play mode, the Editor's response adds the following fields. In Edit mode, it leaves them out.

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `frameCount` | Number | The value of `Time.frameCount` when the server last read it on the main thread. |
| `playerLoopTicking` | Boolean | `true` if the frame count increased within the last second. `false` while the game is paused, while the loop is stalled, and before the first frame of the session. |
| `runInBackground` | Boolean | The value of `Application.runInBackground` when the server last read it. When it's `false`, the player loop stops whenever the Editor loses focus. |

## Progress response fields

`GET /api/progress` answers even while a long command blocks the Editor's main thread. The following table describes the fields of its response:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `active` | Boolean | `true` while a command runs. |
| `progress` | Object | The progress the command reported, or `null` when it reported none. All of its fields are optional. |
| `progress.title` | String | The title of the operation, such as `Generating World`. |
| `progress.info` | String | A description of the current step, such as `Processing 42/100`. |
| `progress.current` | Number | The number of items done. |
| `progress.total` | Number | The total number of items. |
| `progress.pct` | Number | The fraction done, from 0 to 1. |

The following example is a response while a command reports progress:

```json
{
  "active": true,
  "progress": {
    "title": "Generating World",
    "info": "Processing 42/100",
    "current": 42,
    "total": 100,
    "pct": 0.42
  }
}
```

## Job response fields

The following table describes the fields of the `GET /api/job` response:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `jobId` | String | The job's ID. |
| `command` | String | The full name of the command the job runs. |
| `state` | String | The job's state. For more information, refer to [Job states](#job-states). |
| `progress` | Object | The same as the `progress` field of `GET /api/progress`, while the job runs. |
| `result` | Any | The command's result. |
| `error` | String | The category of the failure, when the job failed. |
| `errorDetails` | String | The details of the failure, such as the errors the command logged. |

The server keeps the results of the last 100 finished jobs for one hour, so a client can fetch a result more than once. Jobs live in the Editor's memory, so a domain reload discards them.

### Job states

The following table describes the values of `state`:

| **State** | **Description** |
| :--- | :--- |
| `queued` | The job waits for the commands before it. |
| `running` | The command is running. |
| `completed` | The command succeeded. |
| `failed` | The command failed. `error`, `errorDetails`, and `result` follow the same rules as a command that runs in a request. For more information, refer to [Failed command replies](command-request-reference.md#failed-command-replies). |
| `canceled` | A client canceled the job through `POST /api/job/cancel`. `result` keeps anything the command wrote before it stopped, and `errorDetails` keeps the errors it logged, such as how far it got. |

## Request limits

The server runs one command at a time, in the order requests arrive. At most 100 commands can wait in the queue or run at once, counting detached jobs and `POST /api/exec` requests together. The server answers a request beyond that limit with `429`.

## Additional resources

- [Connect your own client to the Pipeline server](connect-custom-client.md)
- [Manage long-running commands](manage-long-running-commands.md)
- [Command request reference](command-request-reference.md)
- [Command catalog reference](command-catalog-reference.md)
- [Pipeline server connections](pipeline-server-connections.md)
