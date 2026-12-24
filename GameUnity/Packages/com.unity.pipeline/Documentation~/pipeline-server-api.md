---
uid: pipeline-server-http-api
---
# Pipeline server HTTP API

Run, track, and list Unity Pipeline commands from your own tools over HTTP, in a running Unity Editor or development Player.

The Pipeline server is an HTTP server that runs inside the Unity Editor. It also runs inside development Players built with the Pipeline runtime server enabled. The server accepts requests only from the local machine.

Clients send the server requests to run commands, track their progress, and list the commands it can run. Each server writes its port and an authentication token to a descriptor file on disk.

To run commands with the `unity` CLI instead of your own client, refer to [Connect to Unity from the command line](connect-to-unity.md).

| **Topic** | **Description** |
| :--- | :--- |
| [Pipeline server connections](pipeline-server-connections.md) | Understand how a client finds a running Editor or Player, and how the Pipeline server accepts connections only from clients on the same machine. |
| [Connect your own client to the Pipeline server](connect-custom-client.md) | Connect your own client to a running Editor or Player, so it can send requests to the Pipeline server and check that the server is ready to run commands. |
| [Editor readiness for commands](editor-readiness.md) | Understand when the Editor can run commands, and how startup, Play mode, and modal dialogs change what the Pipeline server reports. |
| [Manage long-running commands](manage-long-running-commands.md) | Extend request timeouts, track command progress, and run commands in the background, so your client gets the result of a command that takes minutes. |
| [Pipeline server endpoints reference](server-endpoints-reference.md) | Find the HTTP endpoints of the Pipeline server, and the response fields you can use to track progress and manage detached jobs from your own client. |
| [Descriptor file reference](descriptor-file-reference.md) | Find the descriptor file fields and server capabilities you can use to connect your client to a running Editor or Player. |
| [Command request reference](command-request-reference.md) | Find the request fields, command-line syntax, reply fields, and errors you can use to run a command from your own client. |
| [Command catalog reference](command-catalog-reference.md) | Find the query parameters and response fields you can use to list, filter, and page through the commands a server can run. |

## Additional resources

- [Connect to Unity from the command line](connect-to-unity.md)
- [Format command output](format-command-output.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
- [Command results reference](command-results-reference.md)
