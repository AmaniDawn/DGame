---
uid: command-catalog-reference
---
# Command catalog reference

Find the query parameters and response fields you can use to list, filter, and page through the commands a server can run.

`GET /api/commands` lists the commands a server can run. To keep responses small, start from the group index, list one group's commands with `group=`, then request full detail only for the few commands you intend to run. The tag index and `tag=` do the same across groups.

For the steps to connect and send a request, refer to [Connect your own client to the Pipeline server](connect-custom-client.md). For the request that runs a command, refer to [Command request reference](command-request-reference.md).

## Query parameters

All query parameters are optional. The following table describes them:

| **Parameter** | **Values** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `detail` | `full`, `compact`, `groups`, `tags` | `full` | How much to return. `full` returns each command's complete metadata, including `parameters` and the generated `schema`. `compact` returns a lightweight entry for each command. `groups` and `tags` return a group index or a tag index instead of commands. For more information, refer to [Command entry fields](#command-entry-fields) and [Index row fields](#index-row-fields). |
| `query` | Text | None | Matches a command's full name, description, or any tag that contains the text, ignoring case. |
| `group` | A group name | None | Limits results to a group and its subgroups. The match is by whole name segments, so `group=build` matches `build` and `build.target`, but not `buildx`. |
| `tag` | A tag path | None | Limits results to a tag and its subtags. The match is by whole path segments, so `tag=assets` matches `assets` and `assets/import`, but not `assetsx`. |
| `include_tests` | `true`, `false` | `false` | `true` also lists the commands that test assemblies declare. They can run either way. |
| `group_by` | `flat`, `package`, `tag`, `group` | `flat` | `flat` returns a `commands` array. The other values return a `groups` array instead. For more information, refer to [Grouped results](#grouped-results). |
| `sort` | `name`, `package` | `name` | `name` sorts by full name. `package` sorts by the package that declares the command, then by full name. |
| `order` | `asc`, `desc` | `asc` | The direction of the sort. |
| `offset` | An integer | `0` | The number of matches to skip. |
| `limit` | An integer | No limit | The most matches to return. |

The following rules apply to the query parameters:

- Filters combine with AND. A filter that matches nothing returns an empty result, not an error.
- The server sorts the flat list, then applies `offset` and `limit`, then groups the page. As a result, pages stay the same from one request to the next.
- A client has seen every match once `offset` plus `count` reaches `total`.
- The server rejects `group_by` with `detail=tags` or `detail=groups` with `400`, because those indexes already have one row per tag or group.
- The server rejects `sort=package` with `detail=tags` or `detail=groups` with `400`, because no package owns a tag or a group.
- The server rejects an invalid `detail`, `group_by`, `sort`, `order`, `offset`, or `limit` value with `400`, and the response names the accepted values.

## Response fields

Every response carries the following fields. It carries the commands in exactly one of `commands`, `groups`, or `tags`:

| **Field** | **Type** | **Description** |
| :--- | :--- | :--- |
| `commands` | Array of objects | The page of commands. Present when `group_by` is `flat` and `detail` isn't `tags` or `groups`. For more information, refer to [Command entry fields](#command-entry-fields). |
| `groups` | Array of objects | The grouped page, in place of `commands`, when `group_by` is `package`, `tag`, or `group`. Also the group index, when `detail` is `groups`. |
| `tags` | Array of objects | The tag index, in place of `commands`, when `detail` is `tags`. |
| `count` | Number | The number of rows this page returned: commands, or tags or groups for an index. |
| `total` | Number | The number of rows that matched the filters, before `offset` and `limit`: commands, or distinct tags or groups for an index. |
| `offset` | Number | The requested `offset`, or `0`. |
| `limit` | Number | The requested `limit`, or `null` when there's no limit. |
| `server` | Object | The server's `version`, `port`, and `startTime`. `version` is the com.unity.pipeline package version, or `unknown` in a Player built without the Pipeline build processor, which bakes the version in. |

## Command entry fields

The following table describes the fields of each command entry. A compact entry carries only the fields marked as compact:

| **Field** | **In compact entries** | **Description** |
| :--- | :--- | :--- |
| `command` | Yes | The command's full name, `<group> <name>`. The same field name as in a reply to `POST /api/exec`. |
| `name` | Yes | The command's name within its group. |
| `group` | Yes | The command's group. |
| `description` | Yes | What the command does. |
| `tags` | Yes | The command's tags. |
| `package` | Yes | The assembly that declares the command, such as `Unity.Pipeline.Editor`. |
| `readOnly` | Yes | `true` when the command only reads. |
| `destructive` | Yes | `true` when the command can delete or overwrite work. |
| `idempotent` | Yes | `true` when repeating the command with the same parameters gives the same result. |
| `mayReloadDomain` | Yes | `true` when the command can reload the domain after it replies. For more information, refer to [Waiting across a domain reload](commands/wait.md#waiting-across-a-domain-reload). |
| `parameters` | No | The command's parameters. |
| `schema` | No | The generated JSON schema of the command's parameters. |

`readOnly`, `destructive`, and `idempotent` come from the command's declared effect, and are missing when the command declares none. For more information, refer to [Set a command's effect](declare-a-command.md#set-a-commands-effect). A read-only command also reports `idempotent: true`, which adds nothing, because MCP clients only consider `idempotentHint` when `readOnlyHint` is `false`. `mayReloadDomain` appears only when it's `true`.

## Grouped results

With `group_by`, the response carries a `groups` array of nodes in place of `commands`. The following table describes each node type:

| **`group_by`** | **Node fields** | **Description** |
| :--- | :--- | :--- |
| `tag` | `tag`, `count`, `commands`, `children` | A tree that follows the tag and subtag hierarchy. Untagged commands are in a node whose `tag` is empty. |
| `group` | `group`, `count`, `commands`, `children` | A tree that follows the `group.subgroup` hierarchy, where `group` is the full group name, such as `animation.clip`. A command has exactly one group, so it appears once, in the node of its group. |
| `package` | `package`, `count`, `commands` | One node per package, with no `children`. |

In tree nodes, `commands` holds only the commands that belong exactly to that node, and `count` covers the node's whole subtree. As a result, a node whose commands are all in child nodes has an empty `commands` array. Because the server applies `offset` and `limit` before it groups, the counts describe the returned page, not every match.

## Index row fields

With `detail=tags` or `detail=groups`, the response lists one row per tag or group in place of commands. The following table describes the rows:

| **`detail`** | **Array** | **Row fields** | **Description** |
| :--- | :--- | :--- | :--- |
| `tags` | `tags` | `tag`, `count` | One row per distinct tag path. |
| `groups` | `groups` | `group`, `count` | One row per group, including a parent group that only holds subgroups, such as `animation` for `animation.clip`. |

The following rules apply to index rows:

- A row's `count` is the number of commands in its subtree, which is exactly what a follow-up `tag=<tag>` or `group=<group>` request returns.
- A command with several tags counts under each of them, so the tag counts don't add up to the size of the catalog.
- Rows are sorted by ordinal comparison, and `order=desc` reverses them. `offset` and `limit` page them.
- The other filters still apply. For example, `detail=tags&query=prefab` lists the tags that have commands related to prefabs. Under a `group` filter, the group index lists only that subtree's groups.

## Examples

### Paged compact list

The following example is the response to `GET /api/commands?detail=compact&tag=baking/lighting&limit=2`. `count` is the 2 commands on this page, and `total` is all 6 commands under `baking/lighting`, so the next page starts at `offset=2`:

```json
{
  "commands": [
    {
      "command": "lighting bake",
      "name": "bake",
      "group": "lighting",
      "description": "Trigger an async lightmap bake of the open scene(s) via Lightmapping.BakeAsync(). Returns immediately; poll lighting bake_status until completed.",
      "tags": ["baking/lighting"],
      "package": "Unity.Pipeline.Editor",
      "readOnly": false,
      "destructive": true,
      "idempotent": false
    },
    {
      "command": "lighting bake_status",
      "name": "bake_status",
      "group": "lighting",
      "description": "Get the status of the last lighting bake: idle | baking | completed.",
      "tags": ["baking/lighting"],
      "package": "Unity.Pipeline.Editor",
      "readOnly": true,
      "destructive": false,
      "idempotent": true
    }
  ],
  "count": 2,
  "total": 6,
  "offset": 0,
  "limit": 2,
  "server": {
    "version": "1.0.0",
    "port": 54321,
    "startTime": "2026-07-29T09:14:22.113Z"
  }
}
```

### Results grouped by tag

The following example is the response to `GET /api/commands?detail=compact&tag=baking&group_by=tag&limit=2`. The `baking` node has an empty `commands` array, because all of its commands are in subtags, and its `count` covers its subtree. The groups cover only the 2 commands on this page, while `total` reports all 17 matches under `baking`:

```json
{
  "groups": [
    {
      "tag": "baking",
      "count": 2,
      "commands": [],
      "children": [
        {
          "tag": "baking/lighting",
          "count": 1,
          "commands": [
            {
              "command": "lighting bake",
              "name": "bake",
              "group": "lighting",
              "description": "Trigger an async lightmap bake of the open scene(s) via Lightmapping.BakeAsync(). Returns immediately; poll lighting bake_status until completed.",
              "tags": ["baking/lighting"],
              "package": "Unity.Pipeline.Editor"
            }
          ],
          "children": []
        },
        {
          "tag": "baking/navmesh",
          "count": 1,
          "commands": [
            {
              "command": "navmesh bake",
              "name": "bake",
              "group": "navmesh",
              "description": "Trigger an async legacy NavMesh bake of the open scene(s) via UnityEditor.AI.NavMeshBuilder. Returns immediately; poll navmesh bake_status until completed.",
              "tags": ["baking/navmesh"],
              "package": "Unity.Pipeline.Editor"
            }
          ],
          "children": []
        }
      ]
    }
  ],
  "count": 2,
  "total": 17,
  "offset": 0,
  "limit": 2,
  "server": {
    "version": "1.0.0",
    "port": 54321,
    "startTime": "2026-07-29T09:14:22.113Z"
  }
}
```

### Tag index

The following example is the response to `GET /api/commands?detail=tags`:

```json
{
  "tags": [
    { "tag": "assets", "count": 12 },
    { "tag": "assets/import", "count": 3 },
    { "tag": "assets/text", "count": 2 }
  ],
  "count": 50,
  "total": 50,
  "offset": 0,
  "limit": null,
  "server": { "version": "1.0.0", "port": 7801, "startTime": "..." }
}
```

### Group index

The following example is the response to `GET /api/commands?detail=groups`:

```json
{
  "groups": [
    { "group": "animation", "count": 14 },
    { "group": "animation.animator", "count": 6 },
    { "group": "animation.clip", "count": 4 },
    { "group": "animation.timeline", "count": 4 },
    { "group": "asset", "count": 12 }
  ],
  "count": 37,
  "total": 37,
  "offset": 0,
  "limit": null,
  "server": { "version": "1.0.0", "port": 7801, "startTime": "..." }
}
```

## Additional resources

- [Command request reference](command-request-reference.md)
- [Command groups and tags reference](command-groups-tags-reference.md)
- [Pipeline server endpoints reference](server-endpoints-reference.md)
- [Pipeline commands](commands/pipeline.md)
