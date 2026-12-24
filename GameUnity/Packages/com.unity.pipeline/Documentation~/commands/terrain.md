---
uid: terrain
---
# Terrain commands

Measure a terrain, store snapshots of it, and put all or part of a snapshot back. These are the operations the Terrain module's editing API (`UnityEditor.TerrainTools.TerrainEditUtility`) does not have: it edits heights, textures, trees and details, but it cannot read statistics back, and a change can only be taken back with the Editor's linear Undo. An agent that edits a terrain through that API, or through its own script, uses these commands to check the edit and to take part of it back later.

A terrain is a scene GameObject (`Terrain` + `TerrainCollider`) backed by a `TerrainData` asset. Either one, or the asset, can be used as the `terrain` handle, and every result carries the identity of the GameObject (or of the asset when no terrain in the open scenes uses it), so it can be passed back as the handle of a follow-up command.

## Availability

**The `terrain` commands require the built-in Terrain module (`com.unity.modules.terrain`) and Unity 7000.0.0a12 or newer.** They use the module's editing API, which earlier versions do not have. The package does not add the module as a dependency.

When either is missing, the commands are **absent from `/api/commands`** and calling one fails as an unknown command. Probe `/api/commands` rather than branching on an `available` field.

## Conventions

- **Shapes**: a rectangle `region` (two corners), a disc `circle`, or a `path` (polyline) with a `width` in meters, the corridor along it. They are exclusive with each other, except that `terrain restore` intersects a `region` with a `circle`. With no shape a command covers the whole terrain.
- **Units**: meters by default. Positions are terrain-local, `x` from the terrain's west edge and `z` from its south edge; heights are meters above the terrain's base. With `units=normalized` positions are 0..1 of the terrain's size (`u` along x, `v` along z). Normalized values above 1 are rejected with a hint that meters are the default; a shape lying entirely within 1 m of the south-west corner of a larger terrain gets a note, since that is usually fractions passed without `units=normalized`.
- **The engine's coverage**: which heightmap samples and alphamap texels a shape covers comes from the engine (`TerrainEditUtility.GetHeightmapWeights` and `GetAlphamapWeights`), so `terrain measure` and `terrain restore` cover the same samples and texels as an edit of the same shape through the editing API. A shape narrower than a cell is widened by the engine to cover every cell it crosses; `terrain restore` says so in its `notes`. Trees and detail cells are not on those grids, and go by the shape as given.
- **Snapshots** are stored in the project's Library (`Library/Pipeline/TerrainSnapshots/<TerrainData GUID>/`), outside the assets and version control. `terrain snapshot` names a snapshot after the time it was taken and returns the name; a name can be given instead. A name is never reused: a name the terrain already has a snapshot under is refused. `terrain list_snapshots` lists them. They stay until deleted with `terrain delete_snapshots`; `terrain snapshot` reports how many the terrain has and the space they take, with a note once that passes 1 GB (a snapshot of a 4097 heightmap is roughly 70 MB of heights plus the alphamaps and detail layers).
- **Undo and saving**: `terrain restore` is one Undo group, and saves the TerrainData asset unless `save=false`; `saved` is false for a TerrainData that is not an asset, which has no file to write. `dry-run=true` reports what it would change without writing. A restore that changes nothing writes nothing and saves nothing; its result has `applied: false`. Because they write or delete files, `terrain restore`, `terrain snapshot` and `terrain delete_snapshots` are rejected in a transactional `job batch` (run them standalone or with `transactional: false`); see [Batch](batch.md).
- **Timeouts**: `terrain measure` and `terrain restore` default to 120 s. Whole-terrain calls on a 4097 heightmap take seconds, and a call along a long diagonal path costs about as much as the whole terrain, since it reads the path's bounding box. Pass `--timeout` for long calls on large terrains.

## Commands

### `terrain measure`
Read-only statistics of a terrain inside a rectangle, a disc or a path corridor (default the whole terrain): heights (meters above the terrain's base, histogram), slopes (degrees, histogram), dominant-layer coverage (optionally per height band), trees and grass details. For a path also the grade along it, the cross slope and the layers along the centre line. With against=<snapshot name> also what changed since that snapshot inside the shape and outside it (largest height change, changed texels, trees added, removed and changed, changed detail cells), to check that an edit stayed where it should. Positions in meters from the terrain's south-west corner, or 0..1 of the terrain with units=normalized. Changes nothing.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `terrain` | Yes | `–` | Reference to the Terrain GameObject, the Terrain component, or the TerrainData asset. |
| `region` | No | `–` | Rectangle, two corners [x0, z0, x1, z1] in meters from the terrain's south-west corner (or [u0, v0, u1, v1] with units=normalized). Exclusive with circle and path. |
| `circle` | No | `–` | Disc [x, z, radius] in meters (or [u, v, radius] with units=normalized, the radius as a fraction of the terrain width). Exclusive with region and path. |
| `path` | No | `–` | Polyline [[x, z], ...] in meters (or [[u, v], ...] with units=normalized), at least two points; the shape is the corridor of 'width' meters along it. Exclusive with region and circle. |
| `width` | No | `0` | Full width of the path corridor in meters. Required with path. |
| `units` | No | `–` | meters (default) or normalized (0..1 of the terrain size and height) for the shape. Heights and distances in the result are always meters. |
| `against` | No | `–` | Snapshot name (terrain snapshot) to compare with: reports changes inside the shape and outside it. |
| `height-bands` | No | `–` | Height breakpoints in meters above the terrain's base, e.g. [2200, 2450]: dominant-layer coverage is also reported per band. |
| `bins` | No | `10` | Number of height histogram bins. Default 10. |
| `timeout` | No | `120` | Timeout in seconds (default 120). |

**Returns:** `MeasureTerrainResult`

Inside a shape, against a snapshot, means the samples and texels an edit of that shape writes (see [Conventions](#conventions)); detail cells count by their centers and trees by their positions. A narrow shape is measured as given, not widened.

### `terrain snapshot`
Store the terrain's current state (heights, textures, trees, grass details) and return the snapshot's name, to restore all or part of it later with terrain restore or compare with it in terrain measure, even after other edits. Named after the time it was taken unless a name is given; a name the terrain already has a snapshot under is refused, so an earlier snapshot is never lost. Stored in the project's Library, per TerrainData, until deleted with terrain delete_snapshots; the result says how many the terrain has and how much space they take. terrain list_snapshots lists them.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `terrain` | Yes | `–` | Reference to the Terrain GameObject, the Terrain component, or the TerrainData asset. |
| `name` | No | `–` | Optional snapshot name (letters, digits, '-', '_', '.'), not yet used for this terrain. Default: the time, e.g. 2026-11-05_13-43-12. |

**Returns:** `TerrainSnapshotResult`

### `terrain list_snapshots`
List the terrain's snapshots, oldest first, one record each: name, when it was taken, size, and whether it still matches the terrain (the same resolutions and terrain layers), which terrain restore and terrain measure need. Changes nothing.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `terrain` | Yes | `–` | Reference to the Terrain GameObject, the Terrain component, or the TerrainData asset. |

**Returns:** one record per snapshot: `{ name, takenAt, bytes, matches, note? }`. A terrain without snapshots writes nothing.

### `terrain delete_snapshots`
Delete snapshots of the terrain taken with terrain snapshot, by name or all of them, to free the space they take in the project's Library. A deleted snapshot cannot be brought back: requires confirm=true, and dry-run reports what would be deleted. terrain list_snapshots lists them with their sizes.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `terrain` | Yes | `–` | Reference to the Terrain GameObject, the Terrain component, or the TerrainData asset. |
| `names` | No | `–` | Names of the snapshots to delete. Exclusive with all. |
| `all` | No | `false` | Delete every snapshot of the terrain. Exclusive with names. |
| `confirm` | No | `false` | Delete the snapshots. Without it the call is refused. |
| `dry-run` | No | `false` | Report what would be deleted without deleting anything. |

**Returns:** `TerrainSnapshotDeleteResult` (`{ deleted, bytes, remaining, remainingBytes, applied }`). A name the terrain has no snapshot under exits `NotFound` and deletes nothing.

### `terrain restore`
Restore a snapshot taken with terrain snapshot, whole or inside region / circle / path (region and circle together = their intersection), for the chosen parts (heights, textures, trees, details). Heights and textures cover the same samples and texels as an edit of the same shape through the engine's terrain editing API, which widens a shape narrower than a cell; trees and detail cells go by the shape as given. Trees inside the shape are replaced by the snapshot's trees there, of the same prefabs even if the tree prototypes moved to other slots. Outside the shape nothing changes; with falloff, heights and textures blend at the edge. Without a shape the whole terrain is restored. When the chosen parts already match the snapshot nothing is written (applied: false). Undoable; saved unless save=false.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `terrain` | Yes | `–` | Reference to the Terrain GameObject, the Terrain component, or the TerrainData asset. |
| `name` | Yes | `–` | Snapshot name given to terrain snapshot. |
| `parts` | No | `–` | Which parts to restore: any of heights, textures, trees, details. Default all four. |
| `region` | No | `–` | Rectangle, two corners [x0, z0, x1, z1] in meters from the terrain's south-west corner (or [u0, v0, u1, v1] with units=normalized). Default the whole terrain. |
| `circle` | No | `–` | Disc [x, z, radius] in meters (or [u, v, radius] with units=normalized, the radius as a fraction of the terrain width). With region, only their intersection is restored. |
| `path` | No | `–` | Polyline [[x, z], ...] in meters (or [[u, v], ...] with units=normalized); with width, the corridor along it. Exclusive with region and circle. |
| `width` | No | `0` | Full corridor width in meters for path. |
| `units` | No | `–` | meters (default): positions in meters from the terrain's south-west corner, heights in meters above its base. normalized: 0..1 of the terrain size and height. |
| `falloff` | No | `0` | 0..1: fraction of the shape over which heights and textures blend at its edge. Default 0 = hard edge. |
| `save` | No | `true` | Persist the TerrainData asset after the restore. Default true. |
| `dry-run` | No | `false` | If true, validate and report what would be restored (samples, texels, cells and trees that would change) without writing anything. |
| `timeout` | No | `120` | Timeout in seconds (default 120). |

**Returns:** `TerrainSnapshotResult`

A snapshot is refused, with a message, when the terrain's resolutions or its terrain layers (the same assets in the same slots) changed since it was taken; `terrain restore` with `details` also needs the same detail prototypes (likewise the same assets in the same slots), and `terrain measure` then skips the details with a note. Trees of a prefab the terrain no longer has are left out of a restore, with a note.

For more information, refer to [Custom commands](../creating-commands.md) and [Connectivity](../connectivity.md).
