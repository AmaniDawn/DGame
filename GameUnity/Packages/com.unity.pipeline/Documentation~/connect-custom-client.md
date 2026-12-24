---
uid: connect-custom-client
---
# Connect your own client to the Pipeline server

Connect your own client to a running Editor or Player, so it can send requests to the Pipeline server and check that the server is ready to run commands.

Connect your own client when you build a tool that runs Unity Pipeline commands without the `unity` CLI, such as an IDE integration, a CI script, or an agent tool. To connect, your client reads the server's descriptor file to get its port and token. It sends each request to `127.0.0.1` with that token. Before it uses an optional feature, it checks that the server supports it.

For background on how the server limits connections, refer to [Pipeline server connections](pipeline-server-connections.md). To connect with the `unity` CLI instead, refer to [Connect to Unity from the command line](connect-to-unity.md).

## Prerequisites

- A Unity project open in the Editor with the Pipeline server running, or a running development Player with the runtime server enabled. To build a Player with the runtime server, refer to [Run Pipeline in a development build](run-in-development-build.md).

## Find the server's port and token

Each running server publishes its port and token in its descriptor file.

To find the server's port and token:

1. Open the descriptor file for the instance you want to connect to:
    - Editor: `<projectPath>/Library/Pipeline/.unity-pipeline-port`
    - Player: `.unity-pipeline-runtime-port`, in a location that depends on the platform. For each platform's location, refer to [Descriptor file](pipeline-server-connections.md#descriptor-file).
1. Check the `lastHeartbeat` field. If it's more than 60 seconds old, the instance has stopped. Don't connect to it.
1. Read the port from an entry in `endpoints` whose `type` your client supports, such as `http`. If the file has no `endpoints` field, read the `port` field instead.
1. Read the token from the `evalToken` field.
1. If the file has an `info` field, read it before you send commands. The Editor writes it only when it's interactive and wasn't started with `-automated`, because a modal dialog can then block every command until someone closes it.

If you find the descriptor file but the server doesn't answer, the Editor is probably in a domain reload, for example after a script recompile. Retry until the reload ends, rather than report that no Editor is running.

For every field in the descriptor file, refer to [Descriptor file reference](descriptor-file-reference.md).

## Send a request

The server answers only requests addressed to `127.0.0.1` that carry the token.

To send a request to the server:

1. Build the base URL from `127.0.0.1` and the port, for example `http://127.0.0.1:7800/`. Don't use `localhost`, because the server answers requests addressed to `localhost` with a `400` response.
1. Add an `Authorization` header with the value `Bearer <token>`, where `<token>` is the token from the descriptor file.
1. Send the request to an endpoint, such as `GET /api/status`.

The following example checks whether the Editor is ready to run commands:

```http
GET /api/status HTTP/1.1
Host: 127.0.0.1:7800
Authorization: Bearer <token>
```

The response tells you whether to run commands:

- `401 Unauthorized`: The token is missing or wrong. Read the token again from the descriptor file, then retry.
- A `status` of `ready`: The server can run commands.
- A `status` of `settling` or `blocked_by_dialog`: Wait before you run commands. For more information, refer to [Editor readiness for commands](editor-readiness.md).

For every endpoint the server answers, refer to [Pipeline server endpoints reference](server-endpoints-reference.md). To run a command, refer to [Command request reference](command-request-reference.md).

## Check the server's features

Servers advertise optional features in the descriptor file's `capabilities` field. For example, `exec.argv` means the server accepts the `argv` request format. For more information, refer to [Capability negotiation](pipeline-server-connections.md#capability-negotiation).

To check the server's features:

1. Read the `capabilities` field from the descriptor file.
1. If the field is missing, send only structured requests, and tell the user to update the Unity Pipeline package. A server without the field supports none of the optional features. For the format, refer to [Command request reference](command-request-reference.md).
1. If the field lists a feature, such as `exec.argv`, use that feature.

If a request that uses the `argv` format gets a `400` response with `error` set to `Invalid JSON` or `Invalid Request` and no `errorCode`, the server doesn't support the feature. Send the request again as a structured request.

For every capability a server can advertise, refer to [Capabilities](descriptor-file-reference.md#capabilities).

## Additional resources

- [Pipeline server connections](pipeline-server-connections.md)
- [Descriptor file reference](descriptor-file-reference.md)
- [Pipeline server endpoints reference](server-endpoints-reference.md)
- [Command request reference](command-request-reference.md)
- [Editor readiness for commands](editor-readiness.md)
