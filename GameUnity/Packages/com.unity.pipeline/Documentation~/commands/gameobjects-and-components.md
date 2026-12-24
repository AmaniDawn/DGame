---
uid: gameobjects-and-components
---
# GameObject and component commands

Explore commands to create, find, modify, and transform GameObjects and their components.

Commands for creating GameObjects, querying the scene hierarchy, mutating the core GameObject/Transform surface, and adding/removing components and editing their serialized properties. Scene mutations are wrapped in Unity's Undo system (so a multi-step action reverts as one collapsible step). They also work in Play Mode, where they change the playing scene until Play Mode ends (refer to [Changes in Play mode](../safety-and-mutations.md#changes-in-play-mode)). Objects are referenced by an `ObjectRef` handle (globalId/path/guid/instanceId/hierarchyPath), and results come back as `AuthoringResult` identities you can chain into a follow-up call.

Every command writes its result to stdout and its errors to stderr. A handle that resolves to nothing, or a component type, tag, layer or property name that doesn't exist, exits `NotFound`; an empty handle, a handle to the wrong kind of object, or arguments that don't fit together exit `InvalidUsage`. A failed command changes nothing.

### `gameobject create`
Create an empty GameObject or a built-in primitive (cube/sphere/capsule/cylinder/plane/quad) in the active scene.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `name` | No | `–` | Name for the new GameObject. Defaults to 'GameObject' (or the primitive name). |
| `primitive` | No | `–` | Optional primitive type: cube, sphere, capsule, cylinder, plane, quad. Omit for an empty GameObject. |
| `parent` | No | `–` | Optional parent handle (globalId/path/guid/instanceId/hierarchyPath). The new object becomes a child of it. |

**Returns:** `AuthoringResult` of the new GameObject.
**Fails:** `InvalidUsage` for an unknown `primitive`, or when `parent` is a GameObject in a prefab or model asset: only [`prefab save_contents`](prefabs.md#prefab-save_contents) changes a prefab's hierarchy, and a model's comes from its import; `NotFound` when `parent` doesn't resolve.
**Notes:** Undo-able.

### `gameobject create_many`
Batch-create N empty GameObjects or primitives in one call. Optional positions/rotations/scales are arrays of [x,y,z] (length must equal count). Returns the created identities.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `name` | No | `–` | Base name. With count>1 and no explicit names, objects are suffixed Name1..NameN. |
| `primitive` | No | `–` | Optional primitive type: cube, sphere, capsule, cylinder, plane, quad. Omit for empty GameObjects. |
| `parent` | No | `–` | Optional parent handle. Every created object becomes a child of it. |
| `count` | no | `1` | How many GameObjects to create. Default 1. |
| `positions` | no | `–` | Local positions, one [x,y,z] per object. Length must equal count when supplied. |
| `rotations` | no | `–` | Local Euler rotations (degrees), one [x,y,z] per object. Length must equal count when supplied. |
| `scales` | no | `–` | Local scales, one [x,y,z] per object. Length must equal count when supplied. |

**Returns:** One `AuthoringResult` record per created GameObject, in creation order.
**Fails:** `InvalidUsage` when `count` is below 1, a `positions`/`rotations`/`scales` array doesn't have `count` entries of `[x,y,z]` (the error names the offending index), or `primitive` is unknown, or when `parent` is a GameObject in a prefab or model asset: only [`prefab save_contents`](prefabs.md#prefab-save_contents) changes a prefab's hierarchy, and a model's comes from its import; `NotFound` when `parent` doesn't resolve. Validation runs before anything is created, so a rejected batch creates nothing.
**Notes:** Undo-able (the whole batch reverts as one step).

### `gameobject find`
Find GameObjects in loaded scenes and the prefab open in Prefab Mode by name, tag, component type, and/or hierarchy path (filters are combined). Returns structured identities.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `name` | No | `–` | Exact name to match. |
| `tag` | No | `–` | Tag to match, such as `Player`. |
| `type` | No | `–` | Component type name to match, such as `Rigidbody` or `UnityEngine.Camera`. |
| `hierarchy-path` | No | `–` | Exact hierarchy path to match, such as `/Root/Child`. |
| `include-inactive` | No | `true` | Include inactive GameObjects. Default true. |

**Returns:** One `AuthoringResult` record per matching GameObject. Nothing when no GameObject matches (including a `tag` that isn't defined in the project).
**Fails:** `NotFound` when `type` names no component type.

### `gameobject set_transform`
Set a GameObject's local position/rotation(euler)/scale. Omitted channels are left unchanged. A GameObject in a prefab asset is saved to the prefab file; Ctrl+Z reverts it in memory, not the saved file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject to modify. |
| `position` | No | `–` | Local position as [x,y,z]. |
| `rotation` | No | `–` | Local rotation as Euler angles [x,y,z] in degrees. |
| `scale` | no | `–` | Local scale as [x,y,z]. |

**Returns:** `AuthoringResult` of the GameObject.
**Fails:** `InvalidUsage` when a channel isn't an `[x,y,z]` array; every channel is checked before any is applied. `InvalidUsage` for a GameObject in a prefab asset outside the authoring root, or inside a transactional `job batch` (`not_batchable_transactional`; run the command standalone or with `transactional: false`).
**Notes:** Undo-able. A GameObject in a prefab asset is saved to the `.prefab` file, the same way as a component in [`component set_properties`](#component-set_properties).

### `gameobject set_parent`
Reparent a GameObject under a new parent, or detach it to scene root when no parent is given.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject to reparent. |
| `parent` | No | `–` | Handle of the new parent. Omit (or empty) to move the object to the scene root. |
| `world-position-stays` | No | `true` | Keep the object's world position when reparenting. Default true. |

**Returns:** `AuthoringResult` of the reparented GameObject.
**Fails:** `Failed` when the target is inside a prefab instance but isn't its outermost root, as the Editor refuses that move (unpack the instance or edit the prefab asset instead), or when the parent is the target itself or one of its children. `InvalidUsage` when the target or the parent is a GameObject in a prefab or model asset: only [`prefab save_contents`](prefabs.md#prefab-save_contents) changes a prefab's hierarchy, and a model's comes from its import.
**Notes:** Undo-able.

### `gameobject set_active`
Set a GameObject's active self-state (activeSelf). A GameObject in a prefab asset is saved to the prefab file; Ctrl+Z reverts it in memory, not the saved file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject. |
| `active` | Yes | None | Desired active state. |

**Returns:** `AuthoringResult` of the GameObject.
**Fails:** `InvalidUsage` for a GameObject in a prefab asset outside the authoring root, or inside a transactional `job batch` (`not_batchable_transactional`; run the command standalone or with `transactional: false`).
**Notes:** Undo-able. A GameObject in a prefab asset is saved to the `.prefab` file, the same way as a component in [`component set_properties`](#component-set_properties).

### `gameobject set_tag`
Set a GameObject's tag (the tag must already exist in the project). A GameObject in a prefab asset is saved to the prefab file; Ctrl+Z reverts it in memory, not the saved file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject. |
| `tag` | Yes | None | Tag to assign (must exist in the Tag Manager). |

**Returns:** `AuthoringResult` of the GameObject.
**Fails:** `NotFound` when the tag isn't defined in the Tag Manager. `InvalidUsage` for a GameObject in a prefab asset outside the authoring root, or inside a transactional `job batch` (`not_batchable_transactional`; run the command standalone or with `transactional: false`).
**Notes:** Undo-able. A GameObject in a prefab asset is saved to the `.prefab` file, the same way as a component in [`component set_properties`](#component-set_properties).

### `gameobject set_layer`
Set a GameObject's layer by name or numeric index (0-31). A GameObject in a prefab asset is saved to the prefab file; Ctrl+Z reverts it in memory, not the saved file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject. |
| `layer` | Yes | None | Layer name, such as `UI`, or numeric index 0-31. |

**Returns:** `AuthoringResult` of the GameObject.
**Fails:** `InvalidUsage` for an index outside 0-31; `NotFound` for a layer name the project doesn't define. `InvalidUsage` for a GameObject in a prefab asset outside the authoring root, or inside a transactional `job batch` (`not_batchable_transactional`; run the command standalone or with `transactional: false`).
**Notes:** Undo-able. A GameObject in a prefab asset is saved to the `.prefab` file, the same way as a component in [`component set_properties`](#component-set_properties).

### `gameobject rename`
Rename a GameObject. A GameObject in a prefab asset is saved to the prefab file; Ctrl+Z reverts it in memory, not the saved file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject. |
| `name` | Yes | None | New name. |

**Returns:** `AuthoringResult` of the renamed GameObject.
**Fails:** `InvalidUsage` for an empty name. `InvalidUsage` for a GameObject in a prefab asset outside the authoring root, or inside a transactional `job batch` (`not_batchable_transactional`; run the command standalone or with `transactional: false`).
**Notes:** Undo-able. A GameObject in a prefab asset is saved to the `.prefab` file, the same way as a component in [`component set_properties`](#component-set_properties).

### `gameobject delete`
Delete a GameObject from the scene (reversible via Undo).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject to delete. |

**Returns:** `AuthoringResult` of the deleted GameObject.
**Notes:** Undo-able. The result describes the object's identity captured before destruction.

### `component add`
Add a component (by type name) to a GameObject.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the GameObject. |
| `type` | Yes | None | Component type name, such as `Rigidbody` or `UnityEngine.Camera`. |

**Returns:** `AuthoringResult` of the new component.
**Fails:** `NotFound` when `type` names no component type; `Failed` when Unity refuses the component on this GameObject.
**Notes:** Undo-able.

### `component remove`
Remove a component from a GameObject. Provide either a component handle (target) or a GameObject handle (target) plus a type name.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the component to remove, OR of the GameObject when 'type' is given. |
| `type` | No | `–` | Component type name to remove from the target GameObject (omit when 'target' already points at a component). |

**Returns:** `AuthoringResult` of the removed component, captured before removal.
**Fails:** `InvalidUsage` when `target` is a GameObject and `type` is omitted, or `target` is a component that isn't a `type`; `NotFound` when the GameObject has no such component.
**Notes:** Undo-able.

### `component get_properties`
Get a component's serialized properties as a JSON map. Address the component by handle, or by GameObject handle + type.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the component, OR of the GameObject when 'type' is given. |
| `type` | No | `–` | Component type name on the target GameObject (omit when 'target' is a component handle). |

**Returns:** `ComponentPropertiesResult`: `{ component: AuthoringResult, properties: { name: value } }`. A property that can't be read has the value `"<error:…>"` and logs a warning.

### `component set_properties`
Set serialized properties on a component (one Undo step). 'properties' maps property name -> value; object references accept an ObjectRef handle. A component on a prefab asset is saved to the prefab file; Ctrl+Z reverts the value in memory, not the saved file.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `target` | Yes | None | Handle of the component, OR of the GameObject when 'type' is given. |
| `properties` | Yes | None | Map of serialized property name to value. Vectors/colors are arrays; object refs are handle objects. |
| `type` | No | `–` | Component type name on the target GameObject (omit when 'target' is a component handle). |

**Returns:** `ComponentPropertiesResult` with the committed values, re-read after the write.
**Fails:** `InvalidUsage` for an empty `properties`, for a component on a prefab asset outside the authoring root, or for one inside a transactional `job batch` (`not_batchable_transactional`); `NotFound` for an unknown property name, which fails the whole batch (no partial apply); `InvalidUsage` when an object reference doesn't resolve or its type doesn't fit the property (the error names both types), which also fails the whole batch.
**Notes:** Undo-able (one Undo step). A component on a prefab asset is saved to the `.prefab` file (only that file); a scene object's scene is marked dirty and left for you to save. On a prefab asset, Ctrl+Z restores the previous value in memory only: the file keeps the edited value until the prefab is saved again. Object references take a sub-asset the same way as [`component set_field`](scripts.md#component-set_field): a texture's path fills a Sprite property with its one Sprite.

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
