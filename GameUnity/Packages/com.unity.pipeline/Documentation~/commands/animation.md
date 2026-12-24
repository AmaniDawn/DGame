---
uid: animation
---
# Animation commands

Explore commands to author animation assets, such as animation clips, Animator Controllers, and Timeline assets.

Author animation assets: AnimationClips (and their float curves), AnimatorControllers (parameters, layers, states, transitions), and Timeline assets. Create commands write under the authoring root and follow the shared `confirm`/`dry-run` convention.

Each command writes one JSON object to stdout and its errors to stderr. A reference (`clip`, `controller`, `timeline`, `motion`, `asset`) that doesn't resolve exits `NotFound`; a reference to the wrong kind of asset, a path outside the authoring root, an invalid argument, or overwriting an existing asset without `confirm=true` exits `InvalidUsage`. A dry-run writes the same object the real call would, without the `guid`/`globalId` a real write fills in.

## AnimationClips

### `animation.clip create`
Create an empty .anim AnimationClip asset under the authoring root, with an optional frame rate and loop flag.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | `–` | Asset path ending in .anim, relative to the authoring root. The Assets/ prefix is optional. |
| `frame-rate` | No | `60` | Sampling frame rate of the clip. |
| `loop` | No | `false` | If true, set the clip's loop-time flag in its AnimationClipSettings. |
| `confirm` | no | `false` | Required (true) only when overwriting an existing asset at the path. |
| `dry-run` | no | `false` | If true, validate inputs and report what would be created without writing anything. |

**Returns:** `AuthoringResult` of the created clip.

### `animation.clip set_curve`
Add or replace a single float curve binding on an AnimationClip (via AnimationUtility.SetEditorCurve). Replacing an existing binding overwrites it rather than duplicating.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `clip` | Yes | `–` | Reference to the AnimationClip to edit (path / guid / globalId). |
| `path` | No | `""` | GameObject path relative to the animated root the property lives on. Empty string targets the root. |
| `type` | Yes | `–` | Component type the property lives on, for example, "Transform", "UnityEngine.Light". Resolved via the component TypeResolver. |
| `property` | Yes | `–` | Curve property name, for example, "m_LocalPosition.x", "m_LocalScale.y", "localEulerAnglesRaw.z". |
| `keys` | Yes | `–` | Keyframes: `[{ time, value, inTangent?, outTangent?, weightedMode?: "None"\|"In"\|"Out"\|"Both" }]`. Omitted tangents default to 0 (flat); this is NOT Unity's Auto tangent mode. |
| `dry-run` | No | `false` | If true, validate type/property/keys without writing the curve. |

**Returns:** `SetAnimationCurveResult`: the clip's `AuthoringResult` plus `binding` (`path`, `type`, `property`) and `keyCount`.
**Fails:** `InvalidUsage` for an unknown component `type`, a missing `property`, or malformed `keys`.

### `animation.clip get`
Read an AnimationClip's metadata and all float curve bindings (optionally with keyframes).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `clip` | Yes | `–` | Reference to the AnimationClip to read (path / guid / globalId). |
| `include-keys` | No | `false` | If true, include each binding's keyframes. |

**Returns:** `AnimationClipInfo`: `assetPath`, `frameRate`, `length`, `loop`, and `bindings` (`path`, `type`, `property`, `keyCount`, and `keys` with `include-keys`).

### `animation.clip remove_curve`
Remove a float curve binding from an AnimationClip (SetEditorCurve(clip, binding, null)). Destructive: requires confirm=true.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `clip` | Yes | `–` | Reference to the AnimationClip to edit (path / guid / globalId). |
| `path` | No | `""` | GameObject path relative to the animated root the binding lives on. Empty string targets the root. |
| `type` | Yes | `–` | Component type of the binding to remove, for example, "Transform". Resolved via the component TypeResolver. |
| `property` | Yes | `–` | Curve property name to remove, for example, "m_LocalPosition.x". |
| `confirm` | No | `false` | Must be true to actually remove the binding (destructive guard). |
| `dry-run` | No | `false` | If true, report the binding that would be removed without removing it. |

**Returns:** `SetAnimationCurveResult` of the removed binding.
**Fails:** `NotFound` when the clip has no such binding; `InvalidUsage` without `confirm=true` (checked after `dry-run`).

## AnimatorControllers

### `animation.animator create_controller`
Create an .controller AnimatorController asset (with a default Base Layer) under the authoring root.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | `–` | Asset path ending in .controller, relative to the authoring root. The Assets/ prefix is optional. |
| `confirm` | No | `false` | Required (true) only when overwriting an existing asset at the path. |
| `dry-run` | No | `false` | If true, validate inputs and report what would be created without writing anything. |

**Returns:** `AuthoringResult` of the created controller.

### `animation.animator add_parameter`
Add a parameter (Float | Int | Bool | Trigger) to an AnimatorController. A duplicate name fails.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `controller` | Yes | `–` | Reference to the AnimatorController to edit (path / guid / globalId). |
| `name` | Yes | `–` | Parameter name. |
| `type` | Yes | `–` | Parameter type: Float \| Int \| Bool \| Trigger. |
| `default-value` | no | `–` | Default value for Float/Int/Bool (ignored for Trigger). |
| `dry-run` | no | `false` | If true, validate inputs without writing the parameter. |

**Returns:** `AddParameterResult`: the controller's `AuthoringResult` plus `parameter` (`name`, `type`, `defaultValue`).
**Fails:** `Failed` when a parameter of that name already exists; `InvalidUsage` for an unknown `type`.

### `animation.animator add_layer`
Add a layer to an AnimatorController.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `controller` | Yes | `–` | Reference to the AnimatorController to edit (path / guid / globalId). |
| `name` | Yes | `–` | Layer name. |
| `weight` | No | `1` | Layer weight. |
| `blending-mode` | no | `Override` | Blending mode: Override \| Additive. |
| `dry-run` | no | `false` | If true, validate inputs without writing the layer. |

**Returns:** `AddLayerResult`: the controller's `AuthoringResult` plus `layer` (`name`, `index`, `weight`).
**Fails:** `InvalidUsage` for an unknown `blending-mode`.

### `animation.animator add_state`
Add a state to a layer, optionally with a motion (AnimationClip or BlendTree) and as the layer default. A layer that doesn't exist fails with not-found.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `controller` | Yes | `–` | Reference to the AnimatorController to edit (path / guid / globalId). |
| `layer` | No | `0` | Layer index (int) or name (string). Default 0 (Base Layer). |
| `name` | Yes | `–` | State name. |
| `motion` | no | `–` | Optional AnimationClip or BlendTree asset to assign as the state's motion. |
| `is-default` | no | `false` | If true, set this state as the layer's default state. |
| `position` | no | `–` | Optional [x, y] node position in the graph (cosmetic). |
| `dry-run` | no | `false` | If true, validate inputs without writing the state. |

**Returns:** `AddStateResult`: the controller's `AuthoringResult` plus `state` (`name`, `layer`, `hasMotion`, `isDefault`).
**Fails:** `NotFound` when `layer` names no layer or its index is out of range (or not an integer); `InvalidUsage` when `motion` isn't an AnimationClip or BlendTree.

### `animation.animator add_transition`
Add a transition between two states (or from AnyState/Entry, to Exit) on a layer, with optional conditions. Validates that the states exist and each condition's parameter exists and its mode matches the parameter type.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `controller` | Yes | `–` | Reference to the AnimatorController to edit (path / guid / globalId). |
| `layer` | No | `0` | Layer index (int) or name (string). Default 0 (Base Layer). |
| `from-state` | Yes | `–` | Source state name, or the special "AnyState" / "Entry". |
| `to-state` | yes | `–` | Destination state name, or the special "Exit". |
| `conditions` | no | `–` | Optional conditions: `[{ parameter, mode: "If"\|"IfNot"\|"Greater"\|"Less"\|"Equals"\|"NotEqual", threshold? }]`. |
| `has-exit-time` | no | `false` | If true, the transition uses exit time. |
| `exit-time` | no | `0` | Normalized exit time (0..1) when hasExitTime is set. |
| `duration` | no | `0.25` | Transition duration in seconds. |
| `has-fixed-duration` | no | `true` | If true, duration is in seconds; otherwise normalized. |
| `dry-run` | no | `false` | If true, validate everything (states, parameters, mode/type) without writing the transition. |

**Returns:** `AddTransitionResult`: the controller's `AuthoringResult` plus `transition` (`from`, `to`, `conditionCount`).
**Fails:** `NotFound` for an unknown layer or state; `InvalidUsage` for Entry→Exit or AnyState→Exit, an out-of-range `exit-time` or `duration`, or a condition whose parameter doesn't exist or whose mode doesn't match the parameter type. Nothing is written on failure.

### `animation.animator get_controller`
Read an AnimatorController's full structure: parameters, layers, states (with motion / default), and transitions (with conditions).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `controller` | Yes | `–` | Reference to the AnimatorController to read (path / guid / globalId). |

**Returns:** `AnimatorControllerInfo`: `assetPath`, `parameters`, and `layers` (each with `name`, `index`, `defaultState`, `states`, `transitions`).

## Timeline

The Timeline commands require the `com.unity.timeline` package; without it they exit `Failed` with `com.unity.timeline is not installed` on stderr.

### `animation.timeline create`
Create a .playable TimelineAsset under the authoring root (optional frame rate).

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `path` | Yes | `–` | Asset path ending in .playable, relative to the authoring root. The Assets/ prefix is optional. |
| `frame-rate` | No | `60` | Timeline frame rate. |
| `confirm` | No | `false` | Required (true) only when overwriting an existing asset at the path. |
| `dry-run` | no | `false` | If true, validate inputs and report what would be created without writing anything. |

**Returns:** `AuthoringResult` of the created timeline.

### `animation.timeline add_track`
Add a track (Animation | Audio | Activation | Control | Playable | Signal | Marker) to a TimelineAsset, optionally nested under a parent group/track.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `timeline` | Yes | `–` | Reference to the TimelineAsset to edit (path / guid / globalId). |
| `track-type` | Yes | `–` | Track type: Animation \| Audio \| Activation \| Control \| Playable \| Signal \| Marker. |
| `name` | No | `–` | Optional track display name. |
| `parent-track` | no | `–` | Optional name of an existing group/track to nest the new track under. |
| `dry-run` | no | `false` | If true, validate inputs without writing the track. |

**Returns:** `AddTimelineTrackResult`: the timeline's `AuthoringResult` plus `track` (`name`, `type`).
**Fails:** `NotFound` when `parent-track` names no track; `InvalidUsage` for an unknown `track-type`.

### `animation.timeline add_clip`
Add a clip to a named track on a TimelineAsset. For Animation tracks pass an AnimationClip asset; for Audio tracks an AudioClip.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `timeline` | Yes | `–` | Reference to the TimelineAsset to edit (path / guid / globalId). |
| `track` | Yes | `–` | Target track name. |
| `start` | Yes | `–` | Clip start time in seconds. |
| `duration` | yes | `–` | Clip duration in seconds. |
| `asset` | no | `–` | Source asset: for Animation tracks an AnimationClip; for Audio tracks an AudioClip. Required for those track types. |
| `dry-run` | no | `false` | If true, validate inputs without writing the clip. |

**Returns:** `AddTimelineClipResult`: the timeline's `AuthoringResult` plus `clip` (`track`, `start`, `duration`).
**Fails:** `NotFound` when `track` names no track; `InvalidUsage` for a non-positive `duration`, a negative `start`, or an Animation/Audio track without a matching `asset`.

### `animation.timeline get`
Read a TimelineAsset's structure: frame rate, duration, and its tracks with their clips.

| **Parameter** | **Required** | **Default** | **Description** |
| :--- | :--- | :--- | :--- |
| `timeline` | Yes | `–` | Reference to the TimelineAsset to read (path / guid / globalId). |

**Returns:** `TimelineInfo`: `assetPath`, `frameRate`, `duration`, and `tracks` (each with `name`, `type`, and `clips` with `start`, `duration`, `asset`).

## Additional resources

- [Command reference](../command-reference.md)
- [Connectivity](../connectivity.md)
- [Introduction to the runtime Pipeline](../runtime-setup.md)
