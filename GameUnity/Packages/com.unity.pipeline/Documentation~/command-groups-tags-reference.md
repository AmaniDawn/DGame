---
uid: command-groups-tags-reference
---
# Command groups and tags reference

Find the groups and tags the package uses, so you can choose a group and tags for your own commands.

To set a command's group and tags, refer to [Declare a command](declare-a-command.md).

## Groups in the package

The package's own commands use the following groups. Group names follow the [naming rules](introduction-custom-commands.md#naming-rules).

| **Group** | **Covers** | **Subgroups** |
| :--- | :--- | :--- |
| `animation` | Animation authoring | `animator`, `clip`, `timeline` |
| `asset` | Creating, reading, updating, and deleting assets, search, import settings, and text files | None |
| `authoring` | Authoring-root configuration | None |
| `build` | Player builds, build settings, and build profiles | `target` |
| `capture` | Screenshots and view or element capture | None |
| `component` | Components on GameObjects and serialized fields | None |
| `console` | Reading, writing, and counting Console logs | None |
| `diagnostics` | Project audit, performance stats, profiling, and the command log | None |
| `editor` | Editor application control, menus, search, and saving | `playmode` |
| `gameobject` | GameObject manipulation and selection in scenes | None |
| `job` | Transactional batches and server-side waits | None |
| `lighting` | Lighting bakes and settings | None |
| `material` | Materials and shaders | None |
| `multiplayer` | Multiplayer roles for GameObjects, components, and builds. Requires Unity 6000.6 or later. | `role` |
| `navmesh` | NavMesh bakes and settings | None |
| `occlusion` | Occlusion culling bakes | None |
| `package` | Unity Package Manager packages | None |
| `pipeline` | The server's own state, such as command progress and the command list | None |
| `prefab` | Prefab workflows | None |
| `runtime` | Player application control and input simulation | None |
| `scene` | Scene lifecycle, hierarchy, and build list | None |
| `script` | C# source workflows: create, compile, evaluate, and run | `methodreload` |
| `settings` | Project settings | `audio`, `graphics`, `input`, `multiplayer_roles` (Unity 6000.6 or later), `physics`, `player`, `quality`, `runtime_pipeline`, `tags_layers`, `time` |
| `terrain` | Terrain measurement and snapshots. Requires the Terrain module and Unity 7000.0.0a12 or later. | None |
| `test` | Test runner | None |

The package's test fixtures use groups such as `fixture`. Commands in the package's own test assemblies are hidden from `/api/commands` unless the request passes `include_tests=true`, but clients can still run them.

The package declares commands only in the groups listed above, so all other groups are free for other packages to use. If your package ships commands, use a group of its own, or a subgroup of a root group you share with related packages. A command with the same group and name as one of this package's commands doesn't register. For more information, refer to [Naming rules](introduction-custom-commands.md#naming-rules).

## Tag taxonomy

A command belongs to exactly one group, but it can have several tags. Tags let clients browse related commands across groups. For example, `scene add_to_build` is in the `scene` group and is tagged both `scenes` and `build/settings`.

Tags are lowercase paths separated by `/`. Before you create a new top-level tag, check whether one of the following fits. Add a subtag when a set of commands is large enough to browse on its own.

| **Top-level tag** | **Covers** | **Subtags in use** |
| :--- | :--- | :--- |
| `animation` | Animation authoring | `animator`, `clip`, `timeline` |
| `assets` | Creating, reading, updating, deleting, and searching assets | `import`, `text` |
| `authoring` | Authoring-root configuration | None |
| `batch` | Running several commands as one transaction with `job batch` | None |
| `baking` | Bake pipelines | `lighting`, `navmesh`, `occlusion` |
| `build` | Player builds | `settings`, `targets` |
| `capture` | Screenshots and view or element capture | None |
| `editor` | Editor application control | `instances`, `playmode` |
| `gameobjects` | GameObject manipulation in scenes | `components` |
| `materials` | Materials | `shaders` |
| `multiplayer` | Multiplayer roles | `roles` |
| `navigation` | Selection and search | None |
| `networking` | Multiplayer and network state. Networking packages declare these commands, not this package. | `netcode` |
| `observability` | Logs and diagnostics | `analytics`, `audit`, `console`, `logging`, `memory`, `performance`, `profiling` |
| `packages` | Unity Package Manager packages | None |
| `pipeline` | The server's own state and command list | None |
| `prefabs` | Prefab workflows | None |
| `runtime` | Commands that target a running Player | `application`, `input` |
| `scenes` | Scene lifecycle and hierarchy | None |
| `scripts` | C# source workflows | `compile`, `eval`, `methodreload` |
| `settings` | Project settings | `audio`, `graphics`, `input`, `multiplayer_roles`, `physics`, `player`, `quality`, `runtime_pipeline`, `tags_layers`, `time` |
| `terrain` | Terrain measurement and snapshots | None |
| `tests` | Test runner | None |
| `ui` | UI element workflows | None |
| `wait` | Waiting on the server for a condition | None |

## Additional resources

- [Introduction to custom commands](introduction-custom-commands.md)
- [Declare a command](declare-a-command.md)
- [Command attributes reference](command-attributes-reference.md)
- [Command reference](command-reference.md)
