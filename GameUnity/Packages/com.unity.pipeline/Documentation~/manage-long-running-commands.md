---
uid: manage-long-running-commands
---
# Manage long-running commands

Extend request timeouts, track command progress, and run commands in the background, so your client gets the result of a command that takes minutes.

Some commands, such as test runs, builds, and bakes, run for minutes. Two timeouts can end the request before the command finishes: the request timeout, which the Pipeline server applies to every request, and your client's own HTTP timeout.

You can extend the request timeout so it covers the whole command, and show the command's progress while it runs. A detached job avoids the HTTP timeout: it runs the command in the background, and your client fetches the result later.

This information covers clients that you write yourself only. For the `unity` CLI, use the `--timeout` option, which sets the request timeout.

## Prerequisites

- A client that can send authenticated requests to the Pipeline server. For more information, refer to [Connect your own client to the Pipeline server](connect-custom-client.md).

## Set a request timeout

If a command can take longer than its default timeout, set a longer timeout for the request. The timeout also covers any time the request waits in the queue behind other commands.

To set a timeout for a request:

1. Estimate how long the command can take, plus any time it can wait in the queue behind other commands.
1. Add a `timeout` field, in milliseconds, at the top level of the `POST /api/exec` request body, not inside `parameters`.
1. Send the request.

The following request sets a timeout of 900 seconds for a test run:

```json
{"command": "test run", "parameters": {"mode": "editor"}, "timeout": 900000}
```

If the timeout runs out, the server returns an HTTP `504` response. For the default timeouts, and what happens to a command when its timeout runs out, refer to [Request timeout](command-request-reference.md#request-timeout).

## Track command progress

A separate endpoint, `GET /api/progress`, reports the progress of the command that's running. This endpoint responds even while a long command blocks the Unity Editor's main thread. Your client can use it to show progress while it waits for the command's result. The `unity` CLI uses this endpoint for the progress bars it shows in the terminal.

To track a command's progress:

1. Send the command with `POST /api/exec`.
1. Send `GET /api/progress` on a separate connection while that request is open.
1. Show the `progress.pct`, `progress.title`, and `progress.info` values from each response. Skip a response whose `active` field is `false` or whose `progress` field is `null`.
1. Stop the `GET /api/progress` requests when the `POST /api/exec` response arrives.

For a description of each field, refer to [Progress response fields](server-endpoints-reference.md#progress-response-fields).

## Run a command as a detached job

A detached job runs a command in the background, so the command can run longer than your client's HTTP timeout. The server replies at once with a job ID. Your client can then disconnect and fetch the result later, from the same process or another one. A detached job has no request timeout.

To run a command as a detached job:

1. Send `POST /api/exec` with the command and `"job": true`:

    ```json
    {"command": "test run", "parameters": {"mode": "editor"}, "job": true}
    ```

1. Read the job ID from the response's `result.jobId` field. The response is `{"success": true, "result": {"jobId": "…", "state": "queued"}}`.
1. Send `GET /api/job?id=<jobId>` until its `state` is `completed`, `failed`, or `canceled`. While the job runs, its `progress` field reports the same progress as `GET /api/progress`.
1. Read the `result`, `error`, and `errorDetails` fields of the last response.

A domain reload, such as after a script recompile, discards all jobs. For the job states, how long the server keeps results, and the limit on queued commands, refer to [Job response fields](server-endpoints-reference.md#job-response-fields) and [Request limits](server-endpoints-reference.md#request-limits).

### Cancel a job

You can cancel a job that's queued or running.

To cancel a job:

1. Send `POST /api/job/cancel` with the job ID:

    ```json
    {"id": "<jobId>"}
    ```

1. Send `GET /api/job?id=<jobId>` until the response's `state` field is `canceled`, `completed`, or `failed`.

A queued job never starts. A running job stops only if its code checks for cancellation, because the server can't stop synchronous code that doesn't check. For what a canceled job keeps in `result` and `errorDetails`, refer to [Job states](server-endpoints-reference.md#job-states).

## Additional resources

- [Pipeline server endpoints reference](server-endpoints-reference.md)
- [Command request reference](command-request-reference.md)
- [Declare command parameters](declare-command-parameters.md)
- [Editor readiness for commands](editor-readiness.md)
- [Pipeline commands](commands/pipeline.md)
