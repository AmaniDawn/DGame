---
uid: pipeline-server-connections
---
# Pipeline server connections

Understand how a client finds a running Editor or Player, and how the Pipeline server accepts connections only from clients on the same machine.

A client connects to a running Unity Editor or development Player through the instance's own Pipeline server, a local HTTP server. A Player has a Pipeline server only when you build it with the Pipeline runtime server enabled.

A client finds a server through the descriptor file that the server writes to disk. The file holds the server's port, an authentication token, and the optional features the server supports. Each server takes its port from a fixed range. Each Multiplayer Play Mode clone runs its own server and writes its own descriptor file.

The server accepts requests only from the local machine. It listens on the IPv4 loopback address and refuses requests from web pages by default. Every request must include the authentication token.

For the steps to connect your own client, refer to [Connect your own client to the Pipeline server](connect-custom-client.md). To connect with the `unity` CLI, refer to [Connect to Unity from the command line](connect-to-unity.md).

## Descriptor file

The descriptor file, also called the port descriptor file, is the only way a client discovers a server. Servers don't broadcast their presence. Each server writes a small JSON file to a known location, and a client reads the file to get the port and token before it sends its first request.

The Editor writes its descriptor file to `Library/Pipeline/.unity-pipeline-port` in the project folder. The file is in the `Library` folder, which projects normally exclude from version control. A Player writes `.unity-pipeline-runtime-port` to a location that depends on the platform:

- Windows and Linux: Beside the executable, for example `C:\Builds\MyGame\.unity-pipeline-runtime-port`.
- macOS: At the root of the `.app` bundle, for example `MyGame.app/.unity-pipeline-runtime-port`, because `Application.dataPath` is `<Game>.app/Contents`. As a result, `unity command --runtime-path` takes the `.app` bundle path on macOS. For more information, refer to [Introduction to the runtime Pipeline](runtime-setup.md).
- Android: In `Application.persistentDataPath`, because `Application.dataPath` points inside the read-only APK install folder.

The file exists while at least one endpoint is registered. The instance writes the file when its first server starts, rewrites it whenever its endpoints change, and deletes it when its last server stops and when it quits. Every 15 seconds, it also refreshes the file's heartbeat, a timestamp that shows the server is still running. A file whose heartbeat is more than 60 seconds old belongs to an instance that has stopped.

The file also survives a domain reload, such as a script recompile or entering Play mode. As the reload starts, the server rewrites the file with a fresh heartbeat. The rewritten file lists only the server's HTTP endpoint. After the reload, the server takes the same port back. While the reload runs, a client can find the file but gets no answer from the server.

The file contains the authentication token, so only the current user can read it. The Editor sets the file's permissions to enforce this. If it can't set them, for example because `icacls` or `chmod` is blocked, it doesn't write the file. Instead, it logs an error, and clients can't connect.

Servers that tests start don't write a descriptor file, because each test already knows its server's port. For more information, refer to [Tests architecture](testing.md).

For the fields of each descriptor file, refer to [Descriptor file reference](descriptor-file-reference.md).

### Descriptors for Multiplayer Play Mode clones

Multiplayer Play Mode (MPPM) runs virtual players, also called clones, alongside the main Editor. Each clone is a separate Unity project under `<mainProject>/Library/VP/<vpId>`, with its own `Library` folder. MPPM launches each clone with the `--virtual-project-clone` argument, which also starts the clone's Pipeline server.

Each clone runs its own server on its own port. It writes its own descriptor file at `<mainProject>/Library/VP/<vpId>/Library/Pipeline/.unity-pipeline-port`. Because each instance has its own project path, instances never overwrite each other's descriptor files.

The descriptor file names the instance with these fields, which come from the arguments MPPM launches the clone with:

- `role`: `main` for the main Editor, `clone` for a virtual player.
- `vpId`: The clone's identifier, which names its folder under `Library/VP`.
- `instanceName`: The instance's display name, such as `Player 2`.

For information on how to list the running instances and send commands to a clone, refer to [Multiplayer Play Mode and instance commands](commands/multiplayer-play-mode.md).

## Port ranges

Each server takes the first free port in a fixed range. The range depends on the instance type, and on whether a test started the server:

| **Instance** | **Ports** | **Ports for servers that tests start** |
| :--- | :--- | :--- |
| Editor | 7800 to 7849 | 7850 to 7899 |
| Player | 7900 to 7949 | 7950 to 7999 |

If no port in the range is free, the server doesn't start. It reports `No available ports in range`.

Within an Editor session, the Editor server tries the port it had earlier in the session first. As a result, it keeps the same port across script reloads and restarts, as long as the port is still free.

The Editor server's port and HTTP availability depend on two settings in **Project Settings** > **Pipeline** > **Editor** > **HTTP Service**. **Port** sets a fixed port, and a value of `0` restores automatic assignment. When **Enable** is disabled, the Editor doesn't serve HTTP. Its descriptor file then lists only the Pipeline protocol endpoint. A change to either setting takes effect the next time the server starts.

## Loopback-only address

The server listens only on the IPv4 loopback address, `127.0.0.1`, so other machines on the network can't reach it. This restriction matters because `/api/exec` runs arbitrary code.

The server listens on the address itself rather than on a host name such as `localhost`. A host name depends on a DNS lookup. If the lookup fails, the server could listen on every network interface.

The server adds two more checks:

- It rejects any request that comes from an address other than a loopback address, before it authenticates or routes the request. This check covers a misconfigured listener and a proxy that forwards outside connections as local ones.
- It refuses any request that carries an `Origin` header, which blocks web pages in a browser from calling the server. Command-line and CI clients never send that header.

The Editor server can make one exception for browser clients. When you enable **Allow Browser Clients** in **Project Settings** > **Pipeline** > **Editor**, the server accepts `Origin: null`, which a sandboxed browser frame sends, and answers that frame's CORS preflight request. A sandboxed frame still needs the authentication token, and an ordinary web page is still refused. The setting applies the next time the server starts.

### Host names the server accepts

The server matches the `Host` header of each request literally, so it answers only requests addressed to `127.0.0.1`. A request addressed to `localhost` gets a `400` response, even though it arrives on the loopback address. Clients build their base URL from `127.0.0.1` and the port in the descriptor file.

The server doesn't support IPv6, because Mono can't serve the IPv6 loopback address, `::1`. This limitation makes `localhost` unreliable. Some systems resolve `localhost` to `::1` and others to `127.0.0.1`, and the order can change between lookups. Windows with Node's default DNS order is a common example. A client that uses `localhost` can therefore fail intermittently.

With **Allow Browser Clients** enabled, a sandboxed browser frame can also use `http://localhost:<port>/`. On Mono, and on CoreCLR outside Windows, the Editor server then listens on `localhost` as well, but only if `localhost` resolves to loopback addresses alone. This condition keeps the server unreachable from the network. On Windows under CoreCLR, no extra listener is needed. Mono serves `localhost` only on the first address it resolves to, which is often the IPv6 address `::1`, so a browser that connects over `127.0.0.1` instead gets a `400` response. If a browser client can't connect to `localhost`, use `127.0.0.1` instead. Every other client must use `127.0.0.1`.

## Authentication

Every request carries a bearer token in its `Authorization` header. The token is a random 256-bit value, encoded in base64, that the server creates when it starts. The server publishes the token in the descriptor file's `evalToken` field.

In the Editor, the token survives domain reloads, such as script recompiles and entering Play mode. As a result, long-lived clients such as MCP sessions and IDE integrations keep working across reloads. The Editor creates a new token when it restarts, or when its token is explicitly rotated. A Player creates a new token each time it starts.

The server rewrites the descriptor file with the current token on every heartbeat. After a rotation, the descriptor file has the new token within 15 seconds.

The server checks the token on every request, before it routes the request, with a comparison that takes the same time whatever the token. A request with a missing or wrong token gets a `401 Unauthorized` response.

## Capability negotiation

Servers advertise the optional features they support in a `capabilities` list. The list is in the descriptor file and in the response to `GET /api/status`. Clients already read the descriptor file to get the token, so checking the capabilities costs no extra request.

A server that predates a feature doesn't list it. A descriptor file with no `capabilities` field at all comes from a server that predates capabilities, and supports none of them. A client doesn't test a feature by trying it, because an older server rejects a request it doesn't understand with a generic `400 {"error":"Invalid JSON"}` response, which looks like a client bug.

Any process that runs as the same user can write to the descriptor file, so a client treats the list as a hint rather than a guarantee. If a request fails in a way that shows the server doesn't support a feature, the client falls back to a form the server supports.

For the capabilities a server can advertise, refer to [Descriptor file reference](descriptor-file-reference.md#capabilities). To check them from a client, refer to [Check which features the server supports](connect-custom-client.md#check-the-servers-features).

## Additional resources

- [Connect your own client to the Pipeline server](connect-custom-client.md)
- [Connect to Unity from the command line](connect-to-unity.md)
- [Descriptor file reference](descriptor-file-reference.md)
- [Pipeline server endpoints reference](server-endpoints-reference.md)
- [Introduction to the runtime Pipeline](runtime-setup.md)
