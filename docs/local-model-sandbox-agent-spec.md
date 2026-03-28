# Terraform Local Model Agent Spec

## Purpose

This document defines how a local model should interact with Terraform, a 3D voxel sandbox simulation described in `DESIGN (1).md`.

The goal is not to have an LLM drive raw mouse input every frame. The goal is to expose Terraform's simulation core through a stable local agent interface so a model can:

- observe 3D voxel state
- issue tool-aligned actions
- learn repeatable terrain and fluid tasks
- graduate from headless training to in-game control without changing the underlying simulation rules

This spec replaces the earlier generic sandbox assumptions. Terraform is the source of truth.

## Guiding Decisions

- Train on a structured internal API first.
- Add gameplay parity later through an adapter that maps agent actions onto the real camera, raycast, tool, and command flow.
- Keep simulation state symbolic for v1. Rendered frames are optional debug outputs, not the primary learning signal.
- Treat `VoxelWorld` as the canonical state. Rendering, UI, input, and agent tooling are adapters.

## North-Star Alignment

This spec assumes the current Terraform design:

- world size: `64 x 64 x 64` voxels by default
- chunk size: `16 x 16 x 16`
- simulation: fixed-step 3D cellular automaton with chunk sleep and wake
- player interaction: dig and displace via force-based dragging, water-drop tool, later erase and material placement tools
- grass representation: a flag on dirt, not a standalone `MaterialType`

If the root design changes, this document should follow the root design rather than preserve backward compatibility with the earlier agent draft.

## Goals

- Run fully local with no cloud dependency.
- Support deterministic headless stepping for training and replay.
- Preserve a clean path from scripted baselines to imitation learning and RL.
- Stay faithful to Terraform's real tool semantics.
- Keep the first controller small enough to run on consumer hardware.

## Non-Goals

- raw-pixel-only learning for v1
- direct per-frame mouse and camera imitation as the primary control loop
- embedding training logic inside the main MonoGame executable

## Shared-Core Architecture

Use one simulation core with two front ends.

### 1. Headless Environment Adapter

Wrap the same `SimulationManager`, `VoxelWorld`, `ChunkScheduler`, and physics behaviors used by the game.

Responsibilities:

- reset world state from `taskId` and `seed`
- step the simulation in fixed ticks
- expose structured observations
- apply internal agent actions
- export metrics, replay logs, and optional debug renders

### 2. Gameplay Input Adapter

Add a second adapter that maps internal agent actions onto the real gameplay path:

- `Camera`
- `Raycaster`
- `InputManager`
- `ToolManager`
- simulation command queue

This preserves parity with the shipped game without forcing the model to learn raw mouse control first.

### 3. Agent Stack

Use a two-level stack:

- `planner` optional: converts a text request into a structured task definition
- `controller` required: maps observations to `AgentActionInternal`

The controller should be a compact spatial policy model, not a general LLM called every frame.

## Canonical World Representation

Terraform is a 3D chunked voxel world. The agent interface should expose canonical voxel state instead of a painter-style abstraction.

### Voxel State

Expose these canonical fields per voxel:

- `type`: `air`, `dirt`, `sand`, `water`
- `density`: `0-255`
- `moisture`: `0-255`
- `flags`: includes `IsSettled`, `HasGrass`, and any future debug-safe state bits
- `velocity_x`
- `velocity_y`
- `velocity_z`

Important:

- `grass` is not a standalone material in the agent schema
- grass is represented as `type = dirt` plus `HasGrass = true`
- tools and tasks may still refer to grass in user-facing language, but the controller sees it as dirt-with-grass-state

### Chunk State

Expose chunk-level summary state for the scheduler:

- `is_awake`
- `is_dirty`
- `active_neighbor_count`
- per-material voxel counts
- occupancy ratio

## Observation Contract

Each environment step should return an `AgentObservation`.

```json
{
  "tick": 120,
  "task_id": "fill_bowl_with_water",
  "seed": 3912,
  "local_voxel_crop": "17x17x17 tensor bundle",
  "global_chunk_summary": "4x4x4 tensor bundle",
  "camera_state": {
    "azimuth": 0.8,
    "elevation": 0.6,
    "distance": 80.0,
    "pivot": [32.0, 18.0, 32.0]
  },
  "tool_state": {
    "active_tool": "water_drop",
    "tool_radius": 2.0,
    "is_holding": true
  },
  "ray_hit": {
    "is_valid": true,
    "voxel_position": [28, 19, 31],
    "world_position": [28.4, 19.0, 31.6],
    "surface_normal": [0, 1, 0]
  },
  "last_reward": 0.18,
  "recent_action_history": "optional fixed-length summary"
}
```

### Local Voxel Crop

Default shape:

```text
17 x 17 x 17
```

Center the crop on the current interaction anchor:

- current ray hit when valid
- otherwise the last valid ray hit
- otherwise the task-defined spawn or focus point

Recommended channel groups:

- one-hot `air`, `dirt`, `sand`, `water`
- normalized density
- normalized moisture
- `has_grass`
- `is_settled`
- normalized `velocity_x`
- normalized `velocity_y`
- normalized `velocity_z`

### Global Chunk Summary

Terraform's default world is exactly `4 x 4 x 4` chunks, so the first summary can cover the full world at chunk granularity.

Recommended chunk-summary channels:

- occupancy ratio
- dirt ratio
- sand ratio
- water ratio
- grass-covered dirt ratio
- `is_awake`
- `is_dirty`

### Camera State

Expose camera state even in headless mode so the same policy can later be evaluated through the gameplay adapter.

Required fields:

- `azimuth`
- `elevation`
- `distance`
- `pivot`

### Tool State

Required fields:

- `active_tool`
- `tool_radius`
- `is_holding`

Optional later fields:

- placement validity
- per-tool cooldown or rate limit state

### Ray Hit

Required fields:

- valid hit flag
- hit voxel position
- exact world hit point
- surface normal

This mirrors Terraform's DDA-based raycast result and gives the controller a gameplay-faithful anchor without exposing raw screen-space input.

## Action Contract

The controller emits `AgentActionInternal`.

```json
{
  "tool": "dig_displace",
  "hit_point_world": [31.5, 22.0, 28.5],
  "drag_vector_world": [1.2, -0.4, 0.8],
  "hold_ticks": 4,
  "radius_scale": 1.0,
  "wait_ticks": 0
}
```

### Tool Enum

Initial support:

- `dig_displace`
- `water_drop`
- `wait`

Later support:

- `erase`
- `sand_drop`
- `dirt_paint`

### Field Semantics

- `tool`: which Terraform tool contract to invoke
- `hit_point_world`: world-space target point for ray hit or direct tool application
- `drag_vector_world`: world-space displacement intent for dig and displace; ignored for tools that do not drag
- `hold_ticks`: number of fixed simulation ticks to sustain the tool
- `radius_scale`: multiplier over the current tool's configured default radius
- `wait_ticks`: simulation ticks to advance without tool activity

Rules:

- exactly one of `hold_ticks` or `wait_ticks` should be greater than zero
- `drag_vector_world` is required for `dig_displace` and ignored by other tools
- tool semantics must match the real Terraform command contracts; do not invent agent-only powers

### Action Masking

The environment may expose an action mask or validity helper derived from:

- current tool availability
- valid world bounds
- ray hit validity
- blocked placement zones

Masking is a training convenience. It must not create behaviors that cannot happen in gameplay.

## Gameplay Parity Adapter

The headless environment is the primary training surface, but the same high-level task must later be solvable through gameplay-compatible controls.

Recommended flow:

```text
AgentActionInternal
-> GameplayInputAdapter
-> tool command objects
-> simulation command queue
-> SimulationManager step
```

Adapter responsibilities:

- map `hit_point_world` to the same ray hit and placement semantics used by gameplay
- convert `drag_vector_world` into dig and displace command data
- set active tool state in the same way `ToolManager` would
- honor tool radius, spawn rates, and validity checks from Terraform config

Do not require the controller to output:

- raw mouse deltas
- screen coordinates
- scroll wheel events
- camera orbit gestures

Those controls belong to the interactive client, not the first controller policy.

## Environment API

The primary environment contract is:

```text
Reset(taskId: string, seed: int) -> AgentObservation
Step(action: AgentActionInternal) -> StepResult
Render(mode: "none" | "rgb" | "debug") -> Frame
```

Recommended helper methods:

```text
GetMetrics() -> MetricSnapshot
GetActionMask() -> ActionMask
ExportReplay() -> ReplayArtifact
```

`StepResult` should include:

```json
{
  "observation": "AgentObservation",
  "reward": 0.24,
  "done": false,
  "truncated": false,
  "info": {
    "success": false,
    "metrics": {
      "target_volume_ratio": 0.61,
      "water_contained_ratio": 0.75,
      "grass_preserved_ratio": 0.92
    }
  }
}
```

Required properties:

- deterministic reset from seed
- fixed tick stepping with no frame-time dependency
- episode recording with config hash or environment version
- faster-than-real-time stepping when rendering is disabled

## Task Representation

Each episode should be driven by a structured task rather than open-ended free play.

```json
{
  "task_id": "build_dirt_berm",
  "description": "Build a dirt berm to keep water out of the protected grass patch.",
  "max_steps": 250,
  "spawn_seed": 8821,
  "focus_region": {
    "min": [20, 12, 20],
    "max": [44, 28, 44]
  },
  "success_metrics": {
    "water_in_protected_zone_max": 0.05,
    "grass_preserved_ratio_min": 0.9
  }
}
```

The `description` field is optional for the controller. If a planner is later added, the planner converts text into this structured task object.

## Curriculum

Use Terraform-aligned 3D tasks in this order.

### Phase 1-Compatible Tasks

- `build_sand_cone`
- `stabilize_sand_slope`

These should work before water, grass, and full interaction tooling are available.

### Phase 3-Compatible Tasks

- `dig_bowl`
- `fill_bowl_with_water`
- `cut_drainage_channel`
- `build_dirt_berm`
- `protect_grass_patch_from_flood`
- `redirect_water_off_map`

### Phase 4 Parity Tasks

Repeat at least one completed headless task through the gameplay adapter and verify equivalent outcome metrics.

## Reward Design

Use mixed dense and sparse rewards tied to Terraform's actual terrain outcomes.

Dense reward examples:

- increase in target volume occupancy
- increase in water contained inside the intended basin
- increase in terrain moved along the intended displacement direction
- increase in grass-preserved ratio for protected regions
- decrease in water remaining inside a drainage danger zone

Sparse reward examples:

- task success threshold reached
- bowl filled within tolerance
- protected zone remains dry for the full evaluation window

Penalties:

- disturbing already-correct terrain
- spilling water into protected regions
- destroying grass that should be preserved
- excessive steps or idle holds
- placing or displacing mass outside the relevant play area

Do not reward abstract edit-style success such as "material painted in target cells" unless that directly corresponds to Terraform tool outcomes.

## Learning Strategy

Use a staged local-first approach.

### Stage 0: Scripted Baselines

Write scripted policies against the headless environment first.

Examples:

- drop sand from a point until a cone forms
- apply dig and displace in one direction to carve a bowl
- repeatedly spawn water into a prepared basin
- dig a downhill channel from a flooded area toward world bounds

These baselines validate task metrics and generate expert trajectories.

### Stage 1: Imitation Learning

Train the controller on scripted rollouts:

- input: `AgentObservation` plus structured task
- target: `AgentActionInternal`

This bootstraps competence before exploration-heavy RL.

### Stage 2: Reinforcement Learning

Fine-tune the controller with RL once scripted behavior is reliable.

Reasonable starting points:

- PPO over factorized action heads
- offline RL on logged replay buffers if online exploration is too unstable

Factorize policy outputs over:

- tool id
- world-space target point or target voxel anchor
- drag vector
- hold duration
- radius scale

### Stage 3: Optional Planner

Add a local planner only after headless tasks and gameplay parity are stable.

The planner should:

- interpret natural-language requests
- choose a known task template
- fill task parameters and success metrics

The planner should not operate the tool loop every frame.

## Phase Alignment With Terraform

Follow the game roadmap rather than racing ahead with agent-only features.

### After Phase 1

- support sand-only headless tasks
- validate deterministic reset and step behavior
- verify scripted sand scenarios such as cone formation

### After Phase 3

- add dirt, water, moisture, and grass-aware observations
- expand tasks to containment, flooding, and terrain shaping
- measure sleep and wake behavior as part of environment metrics

### After Phase 4

- add `GameplayInputAdapter`
- run parity evaluations between headless and gameplay-driven command paths

Do not depend on gameplay tools before those systems exist in the main game roadmap.

## Logging, Determinism, And Replay

Every episode record should include:

- task id
- seed
- simulation version
- config hash
- action sequence
- reward sequence
- terminal metrics

Recommended debug artifacts:

- replay file for deterministic re-run
- optional rendered clip or GIF
- action timeline overlaid with metric changes

Determinism requirements:

- identical seeds plus identical command streams must produce identical world states
- randomized material update order must be derived from seed, tick, and voxel coordinate
- headless stepping must not depend on render frame time

## Evaluation And Acceptance

Track more than cumulative reward.

Core metrics:

- task success rate
- average steps to completion
- target volume occupancy ratio
- water containment or drainage ratio
- grass-preserved ratio
- terrain disturbance outside the task region
- generalization across unseen seeds

Acceptance scenarios:

- `build_sand_cone`: stable 3D cone with expected repose behavior
- `fill_bowl_with_water`: water settles inside the carved basin
- `cut_drainage_channel`: water leaves the danger region and drains toward bounds
- `dig_bowl`: terrain volume moves in the intended displacement direction
- `protect_grass_patch_from_flood`: protected grass remains intact under nearby water pressure

Parity check:

- at least one high-level task must be solvable in both headless mode and through `GameplayInputAdapter`
- equivalent success metrics should stay within an agreed tolerance band for both modes

## Model Recommendations

Start small and spatial.

Good first controller options:

- compact 3D CNN with policy and value heads
- hybrid voxel encoder plus MLP heads
- sparse voxel transformer only if the simpler encoder underperforms

Default recommendation:

- symbolic observations
- compact spatial controller
- no per-frame language model in the control loop

## Minimal V1 Scope

Keep v1 intentionally narrow:

- world: `64 x 64 x 64`
- chunks: `16 x 16 x 16`
- tools: `dig_displace`, `water_drop`, `wait`
- observations: local crop, chunk summary, ray hit, tool state
- tasks: `build_sand_cone`, `dig_bowl`, `fill_bowl_with_water`
- training: scripted baselines plus PPO or imitation-first PPO

Then expand to `build_dirt_berm`, `protect_grass_patch_from_flood`, and gameplay parity after the core loop proves stable.

## Assumptions

- `DESIGN (1).md` is the active north-star design document.
- `DESIGN.md` is not currently present in the repository root.
- The agent interface must remain local-first and model-agnostic.
- All tunable world and tool constants should continue to live in Terraform config, not be duplicated inside agent-specific logic.

## Summary

Terraform should expose one deterministic simulation core to both the interactive game and a future local agent.

Recommended path:

- keep the first learning loop symbolic and headless
- align actions with Terraform's real tools
- represent grass as dirt plus a flag
- train against `AgentObservation` and `AgentActionInternal`
- add gameplay parity later through `GameplayInputAdapter`

This keeps the agent path faithful to the actual game while still making local training practical.
