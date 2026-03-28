# TERRAFORM
**God-Mode 3D Voxel Sandbox Simulation**
Technical Design Document v2.0
MonoGame | C# | JPES Games

---

## Table of Contents

1. Project Overview & Vision
2. Technical Architecture
3. Voxel Chunk System
4. Particle & Material Definitions
5. Simulation Engine
6. Rendering Pipeline (Marching Cubes)
7. Input & Interaction System
8. Procedural World Generation
9. UI / HUD
10. File & Project Structure
11. Development Phases & Milestones
12. Agent Coding Instructions

---

## 1. Project Overview & Vision

### 1.1 Concept Summary

Terraform is a 3D god-mode voxel sandbox simulation built in MonoGame. The player orbits a procedurally generated terrain with a free camera and interacts with the world using the mouse. Clicking and dragging displaces terrain voxels in 3D space; a water-drop tool pours water that flows, pools, and erodes terrain using gravity. Each material — dirt, sand, water, grass — obeys distinct physical rules simulated via a per-voxel cellular automaton running on a chunk-based active zone system.

### 1.2 Core Pillars

- **Tactile Feel:** Interaction should feel physical and satisfying even with just a mouse cursor.
- **Material Fidelity:** Dirt, sand, grass, and water each behave distinctly in 3D.
- **Emergent Behavior:** Complex terrain states arise from simple per-voxel rules.
- **Performance:** Maintain 60 FPS via aggressive sleep/wake, chunk dirty-flagging, and LOD mesh generation.

### 1.3 Platform

| Property | Value |
|---|---|
| Engine | MonoGame 3.8+ |
| Language | C# (.NET 8) |
| Target Platform | Windows Desktop (PC) |
| Resolution | 1920x1080 (scalable) |
| Renderer | Custom Marching Cubes mesh pipeline via MonoGame BasicEffect/custom shader |
| Physics | Custom 3D cellular automaton — no physics library |
| Camera | Free orbit (arcball) around world center |

### 1.4 Starting World Scale

The initial target is intentionally small to prove the pipeline before scaling up.

| Parameter | Starting Value | Scalable To |
|---|---|---|
| World size | 64 x 64 x 64 voxels | 256 x 128 x 256 |
| Chunk size | 16 x 16 x 16 voxels | Same |
| Total chunks | 64 | 2048+ |
| Voxels per frame simulated | ~5,000 active max | ~50,000+ |

---

## 2. Technical Architecture

### 2.1 High-Level Architecture

```
Game1 (MonoGame entry point)
├── SimulationManager       — owns VoxelWorld, drives physics ticks
│   ├── VoxelWorld          — 3D chunk grid, canonical world state
│   ├── ChunkScheduler      — sleep/wake logic, active chunk queue
│   └── PhysicsEngine       — per-voxel material behavior dispatch
├── RenderManager           — reads VoxelWorld, drives mesh pipeline
│   ├── ChunkMeshBuilder    — Marching Cubes per dirty chunk
│   ├── MeshRenderer        — submits geometry to GPU
│   └── Camera              — free orbit arcball transform
├── InputManager            — mouse/keyboard → world-space actions
│   ├── Raycaster           — mouse ray → voxel surface intersection
│   └── ToolManager         — active tool state
└── WorldGenerator          — procedural noise → initial voxel fill
```

### 2.2 Project Namespace Layout

| Namespace | Responsibility |
|---|---|
| Terraform | Root namespace, Game1.cs entry point |
| Terraform.Simulation | VoxelWorld, SimulationManager, ChunkScheduler, PhysicsEngine |
| Terraform.Voxels | Voxel struct, MaterialType enum, per-material behavior classes |
| Terraform.Rendering | RenderManager, ChunkMeshBuilder, MeshRenderer, Camera |
| Terraform.Input | InputManager, Raycaster, ToolManager |
| Terraform.World | WorldGenerator, NoiseHelper |
| Terraform.UI | HUD, DebugOverlay |
| Terraform.Config | SimConfig — all tunable constants |

### 2.3 Core Data Structures

**Voxel struct** — kept as small as possible for cache efficiency:

```csharp
struct Voxel {
    MaterialType Type;      // byte — Air, Dirt, Sand, Water, Grass
    byte Density;           // 0-255, used for Marching Cubes isovalue
    byte Moisture;          // 0-255, affects dirt cohesion
    byte Flags;             // IsSettled, HasGrass, Updated (bit flags)
}
```

**Chunk** — 16x16x16 voxels, flat 1D array:

```csharp
class Chunk {
    Voxel[] Voxels;         // [x + y*16 + z*16*16], length 4096
    bool IsDirty;           // mesh needs rebuild
    bool IsAwake;           // needs physics simulation this tick
    int ActiveNeighborCount;// wakes chunk if > 0
    Vector3Int ChunkCoord;  // position in chunk grid
}
```

---

## 3. Voxel Chunk System

### 3.1 Chunk Lifecycle

Chunks exist in one of three states:

| State | Description | Cost Per Tick |
|---|---|---|
| **Sleeping** | No active voxels, no active neighbors | ~0 (skipped entirely) |
| **Awake** | Contains active voxels or was recently disturbed | Full simulation |
| **Dirty** | Voxel data changed, mesh needs rebuild | Mesh rebuilt once, then clears |

### 3.2 Sleep / Wake Rules

- A chunk **wakes** when: a voxel inside it changes state, or an adjacent chunk's border voxel changes.
- A chunk **sleeps** when: all voxels have been settled (IsSettled flag set) for 2 consecutive seconds with no neighbor disturbance.
- Wake propagates to the **6 face-adjacent chunks** whenever a border voxel changes. Does not propagate diagonally.
- The **interaction zone** (sphere around raycast hit point) force-wakes all overlapping chunks each frame the tool is active.

### 3.3 Active Zone

Even when the player is not interacting, only chunks within a configurable radius of the last interaction point run full simulation. Chunks outside this radius remain frozen unless woken by cascading neighbor events (e.g. water flowing chunk-to-chunk).

```
SimConfig.ActiveZoneRadius = 3 chunks  (48 voxels radius)
```

### 3.4 Chunk Coordinate System

World voxel position to chunk: `chunkCoord = voxelPos / 16` (integer division).
Local voxel position within chunk: `localPos = voxelPos % 16`.
Flat index within chunk: `index = local.X + local.Y * 16 + local.Z * 256`.

---

## 4. Particle & Material Definitions

### 4.1 Material Properties

| Material | Density | Gravity | Cohesion | Behavior Class |
|---|---|---|---|---|
| Air | 0 | None | None | AirBehavior |
| Dirt | 200 | Weak | High | DirtBehavior |
| Sand | 180 | Strong | None | SandBehavior |
| Water | 100 | Strong | None | WaterBehavior |
| Grass | 190 | None | Binds Dirt | GrassBehavior |

### 4.2 Dirt

- Falls if unsupported AND slope angle in any direction exceeds 45 degrees.
- Cohesion: does not slide if 3+ solid neighbors exist in the horizontal plane.
- Moisture (byte 0-255): as moisture increases, cohesion increases and angle of repose rises toward 60 degrees. At max moisture, slight lateral flow begins (mud behavior).
- Grass flag increases effective cohesion by ~25% and raises angle of repose.
- Wets when adjacent to Water voxels (+2 moisture/tick of contact).

### 4.3 Sand

- Falls straight down if voxel below is Air or Water (lower density).
- If blocked below: checks all 4 diagonal-down neighbors in randomized order, moves to first available lower-density cell.
- Angle of repose ~35 degrees in 3D — evaluated across all horizontal axes.
- No cohesion, no moisture effect, cannot support grass.
- Slow erosion: water flowing over sand has 2% chance per tick to displace a sand voxel downstream.

### 4.4 Water

- Falls with velocity accumulation (terminal velocity: 8 voxels/tick).
- Spreads to all 4 lateral neighbors (randomized order) seeking lowest available cell.
- Pressure: water column height above a cell increases lateral spread rate.
- Displaces only Air. Cannot displace Dirt, Sand, or Grass.
- Wets adjacent Dirt (+2 moisture/tick). Destroys Grass on contact after 3 seconds of flooding (converts to Dirt).
- Leaves world bounds and is removed (simulates drainage).

### 4.5 Grass

- Grass is a **flag on Dirt** (`HasGrass = true`), not a standalone MaterialType.
- Spreads: adjacent Dirt voxels have 0.1% chance per tick to gain Grass flag if exposed to sky (no solid voxel directly above).
- Destroyed by Water flooding (see Water above).
- Rendered as a green density tint + small blade geometry pass on top of the Marching Cubes surface.
- Does not spread to Sand.

---

## 5. Simulation Engine

### 5.1 Per-Tick Update Loop

```
Each tick:
1. ChunkScheduler.GetAwakeChunks() → active chunk list
2. For each awake chunk (bottom-up Y order, alternating X/Z pass direction):
   a. For each voxel in chunk (bottom-up, alternating left-right):
      - Skip if IsSettled and no neighbor changed
      - Dispatch to material behavior: IMaterialBehavior.Update(x,y,z,world)
      - If voxel moved or changed: mark chunk and affected neighbor chunks Dirty + Awake
3. ChunkScheduler.EvaluateSleep() — settle fully stable chunks
4. RenderManager.RebuildDirtyChunks()
```

### 5.2 Double Buffering

Physics reads from the **current frame's voxel array** and writes to a **swap buffer**. After all chunks are processed, buffers are swapped. This prevents read/write order artifacts where a particle in one part of the grid sees the result of another particle that already moved this frame.

### 5.3 Material Behavior Interface

```csharp
interface IMaterialBehavior {
    void Update(int x, int y, int z, VoxelWorld world, SimulationContext ctx);
    bool CanDisplace(MaterialType other);
    int GetDensity();
}
```

### 5.4 Gravity & Velocity

- Sub-voxel velocity accumulation: velocity stored as float, movement occurs when accumulated >= 1.0.
- Gravity constant: `SimConfig.Gravity = 0.4f` voxels/tick² (tunable).
- Terminal velocity: `SimConfig.TerminalVelocity = 8f` voxels/tick.
- Only Sand and Water accumulate velocity. Dirt only moves when cohesion fails (instant, no accumulation).

### 5.5 3D Neighbor Evaluation

Each material checks neighbors in 3D. Priority order for fall checks:

1. Directly below (-Y)
2. Diagonal below in XZ plane (4 directions, randomized)
3. Lateral XZ spread (Water only, 4 directions, randomized)

Cohesion check for Dirt: count solid voxels in all 6 axis-aligned neighbors. If count >= 3, voxel is stable.

---

## 6. Rendering Pipeline (Marching Cubes)

### 6.1 Overview

Voxels are not rendered as cubes. Instead, a **Marching Cubes** algorithm converts the voxel density field into a smooth triangle mesh per chunk. This gives terrain an organic, natural appearance appropriate for dirt, sand, and water.

Each chunk gets its own `VertexBuffer` and `IndexBuffer`. Only chunks flagged `IsDirty` rebuild their mesh each frame.

### 6.2 Density Field

Each voxel's `Density` byte (0-255) is the input to Marching Cubes. The isovalue threshold is `128` — voxels above this are "inside" the surface.

| Material | Density Value |
|---|---|
| Air | 0 |
| Dirt | 220 |
| Sand | 200 |
| Water | 160 |
| Grass (on Dirt) | 220 (same as Dirt) |

### 6.3 Mesh Generation Per Chunk

```
For each voxel in chunk (plus 1-voxel border sampled from neighbors):
1. Sample 8 corner densities of the voxel cube
2. Compute cube index (8-bit, one bit per corner above isovalue)
3. Look up triangle table (256-entry standard MC table)
4. Interpolate vertex positions along edges
5. Compute vertex normals (central difference of density field)
6. Assign vertex color based on dominant material at that voxel
7. Append triangles to mesh buffer
```

Chunk borders sample 1 voxel into adjacent chunks to ensure seamless meshes with no cracks.

### 6.4 LOD

| Distance from Camera | LOD Level | Mesh Resolution |
|---|---|---|
| 0-2 chunks | LOD 0 | Full (16x16x16 samples) |
| 2-4 chunks | LOD 1 | Half (8x8x8 samples, upscaled) |
| 4+ chunks | LOD 2 | Quarter (4x4x4 samples) |

LOD is evaluated per chunk each frame. Mesh is only rebuilt when LOD level changes OR chunk is dirty.

### 6.5 Material Coloring

Vertex colors are assigned during mesh generation based on voxel material:

| Material | Base Color | Per-Voxel Variation |
|---|---|---|
| Dirt | #7B5534 | +/- 12 RGB noise |
| Sand | #D4B483 | +/- 18 RGB noise |
| Water | #3A7BD5 | Alpha 0.75 |
| Grass (on Dirt) | Blend #4A7C59 over Dirt | Top-facing normals only |

### 6.6 Water Rendering

Water uses a separate render pass with alpha blending enabled. Water chunks are rendered after all opaque geometry. A simple sine-wave vertex offset (in the vertex shader) creates a subtle surface ripple effect.

### 6.7 Camera — Free Orbit (Arcball)

- **Orbit:** Left mouse drag rotates camera around world center pivot point.
- **Zoom:** Scroll wheel moves camera toward/away from pivot (min 10 units, max 200 units).
- **Pan:** Middle mouse drag translates the pivot point in the camera's XZ plane.
- **Reset:** R key resets to default position (45° elevation, 80 unit distance).
- Implementation: standard arcball — store (azimuth, elevation, distance, pivot). Compute camera position each frame from spherical coordinates.

---

## 7. Input & Interaction System

### 7.1 Mouse Ray & Surface Hit

On each frame, a ray is cast from the camera through the mouse cursor position into the 3D world:

```csharp
Ray mouseRay = Camera.ScreenPointToRay(mousePosition);
VoxelHit hit = Raycaster.Cast(mouseRay, world, maxDistance: 100f);
// hit.VoxelPosition = the first solid voxel the ray intersects
// hit.SurfaceNormal = face normal of the hit voxel face
// hit.WorldPosition = exact 3D intersection point on surface
```

Raycasting uses **DDA (Digital Differential Analyzer)** voxel traversal — fast and accurate for grid-aligned worlds.

### 7.2 Dig / Displace Tool (Default — Left Click + Drag)

- On mouse button down: record hit position as `fingerPos`.
- Each frame while held: apply radial force to all voxels within `SimConfig.InfluenceRadius` (default: 4 voxels) of `fingerPos`.
- Force vector per voxel:

```csharp
Vector3 toVoxel = voxelPos - fingerPos;
float dist = toVoxel.Length();
float mag = SimConfig.ForceStrength * (1f - dist / SimConfig.InfluenceRadius);
mag *= MaterialResistance[voxel.Type];
voxel.Velocity += Vector3.Normalize(toVoxel) * mag;
voxel.Velocity += mouseDelta3D * SimConfig.TransferCoefficient;
```

- `mouseDelta3D` = mouse screen delta projected onto the plane perpendicular to the camera ray at the hit point.
- Wake all chunks overlapping the influence sphere.

### 7.3 Influence Zone (3D Sphere)

| Zone | Radius | Force Scale |
|---|---|---|
| Core | 0-2 voxels | 1.0x |
| Near | 2-3 voxels | 0.5x |
| Far | 3-4 voxels | 0.2x |

### 7.4 Water Drop Tool (W key or palette)

- Left click: raycast to surface, spawn sphere of Water voxels at hit point (radius 2 voxels).
- Hold: continuously spawn at 15 voxels/frame.
- Cursor changes to crosshair with droplet icon while active.

### 7.5 Additional Tools (Phase 4+)

| Tool | Key | Behavior |
|---|---|---|
| Erase | E | Remove voxels in sphere radius → Air |
| Sand Drop | S | Spawn Sand sphere at hit point |
| Dirt Paint | D | Place Dirt voxels at hit point |

### 7.6 Cursor Visual

For now, a 3D **wireframe sphere** rendered at the raycast hit point indicates the influence radius. Color changes by tool (white = dig, blue = water, yellow = sand). No hand model in Phase 1 — placeholder until a 3D hand mesh is integrated.

---

## 8. Procedural World Generation

### 8.1 Generation Pipeline

1. **Base heightmap:** 2D Perlin noise (3 octaves, frequency 0.025, amplitude = 20 voxels) defines terrain surface height at each X,Z column.
2. **Terrain fill:** For each column, fill voxels below heightmap:
   - Top 1 voxel: Dirt with HasGrass = true
   - Next 4 voxels: Dirt
   - Remainder to world bottom: Dirt (dense, lower erosion)
3. **Sand patches:** Randomly replace terrain sections (radius 8-20 voxels, depth 4-10) with Sand in 30% of surface area.
4. **Water table:** Flood-fill all Air voxels below Y=20 (configurable) with Water.
5. **Density smoothing:** Apply 3x3x3 box blur to the density field to soften sharp voxel edges before first mesh build.
6. **Per-voxel color noise:** Assign TintVariation to each voxel for visual texture.

### 8.2 Noise Configuration

| Parameter | Value |
|---|---|
| Library | FastNoiseLite (NuGet: FastNoiseLite) |
| Seed | Random per session, stored in SimConfig, shown in debug overlay |
| Noise Type | Perlin |
| Base Frequency | 0.025 |
| Octaves | 3 |
| Lacunarity | 2.0 |
| Gain | 0.5 |

---

## 9. UI / HUD

### 9.1 Tool Palette

- Screen-space 2D overlay rendered after 3D world.
- Bottom-center, 5 tool icons.
- Active tool highlighted with colored border.
- Keyboard shortcuts: 1 = Dig, 2 = Water, 3 = Sand, 4 = Dirt, 5 = Erase.

### 9.2 Debug Overlay (F3 toggle)

- FPS and frame time
- Awake chunk count / total chunk count
- Active voxel count
- World seed
- Mouse ray hit position (world coords)
- Material type at hit voxel
- Camera azimuth, elevation, distance

### 9.3 Influence Sphere Indicator

3D wireframe sphere drawn at raycast hit point at all times (not just on click). Scales with active tool radius. Rendered with `BasicEffect` in wireframe/line mode, no depth test (always visible).

---

## 10. File & Project Structure

| Path | Contents |
|---|---|
| Terraform/ | Solution root |
| Terraform/Game1.cs | MonoGame entry point, main game loop |
| Terraform/Simulation/VoxelWorld.cs | 3D chunk grid, voxel get/set, coordinate transforms |
| Terraform/Simulation/SimulationManager.cs | Drives physics ticks, owns VoxelWorld |
| Terraform/Simulation/ChunkScheduler.cs | Sleep/wake logic, active chunk queue |
| Terraform/Simulation/PhysicsEngine.cs | Per-tick update loop, dispatches material behaviors |
| Terraform/Voxels/Voxel.cs | Voxel struct |
| Terraform/Voxels/MaterialType.cs | Enum: Air, Dirt, Sand, Water |
| Terraform/Voxels/Behaviors/DirtBehavior.cs | IMaterialBehavior for Dirt |
| Terraform/Voxels/Behaviors/SandBehavior.cs | IMaterialBehavior for Sand |
| Terraform/Voxels/Behaviors/WaterBehavior.cs | IMaterialBehavior for Water |
| Terraform/Voxels/Behaviors/GrassBehavior.cs | Grass spread/destroy logic |
| Terraform/Rendering/RenderManager.cs | Main draw orchestration |
| Terraform/Rendering/ChunkMeshBuilder.cs | Marching Cubes implementation |
| Terraform/Rendering/MeshRenderer.cs | VertexBuffer/IndexBuffer submission |
| Terraform/Rendering/Camera.cs | Arcball orbit camera |
| Terraform/Rendering/WireframeSphere.cs | Influence radius indicator |
| Terraform/Input/InputManager.cs | Raw input polling |
| Terraform/Input/Raycaster.cs | DDA voxel ray traversal |
| Terraform/Input/ToolManager.cs | Active tool, tool switching |
| Terraform/World/WorldGenerator.cs | Procedural generation pipeline |
| Terraform/World/NoiseHelper.cs | FastNoiseLite wrapper |
| Terraform/UI/HUD.cs | Tool palette, overlays |
| Terraform/Config/SimConfig.cs | All tunable constants |

---

## 11. Development Phases & Milestones

| Phase | Scope | Exit Criteria |
|---|---|---|
| **Phase 1: Voxel Core** | VoxelWorld, Chunk system, flat voxel renderer (colored cubes, no Marching Cubes yet), basic Sand behavior | Sand falls and piles in 3D, camera orbits world |
| **Phase 2: Marching Cubes** | ChunkMeshBuilder, LOD, dirty flagging, smooth terrain render | World renders as smooth mesh, only dirty chunks rebuild |
| **Phase 3: Full Materials** | Dirt cohesion + moisture, Water 3D flow, Grass flag, sleep/wake | All 4 materials behave correctly, sleeping chunks cost near zero |
| **Phase 4: Interaction** | Raycaster, Dig tool force application, Water Drop tool, influence sphere indicator | Player can displace voxels and pour water with mouse |
| **Phase 5: World Gen** | Procedural noise heightmap, sand patches, water table, density smoothing | World generates procedurally on launch with seed |
| **Phase 6: Polish** | LOD tuning, water shader, grass normals, HUD, debug overlay, color variation | Visually complete, stable at 60 FPS on starting world size |

---

## 12. Agent Coding Instructions

### 12.1 Implementation Order

Follow phases strictly. Do not implement Marching Cubes before the voxel grid is correct. Do not implement material behaviors before the chunk lifecycle is proven. Each phase must pass its exit criteria before proceeding.

### 12.2 Critical Implementation Rules

- **VoxelWorld flat array:** `Voxel[width * height * depth]` indexed as `x + y*width + z*width*height`. Never use a 3D array `Voxel[,,]`.
- **Double buffer physics:** Never read and write the same voxel array in one tick. Use a swap buffer; after all chunks process, swap current ↔ next.
- **Chunk border sampling:** ChunkMeshBuilder must sample 1 voxel into adjacent chunks on all 6 faces to avoid mesh cracks at chunk boundaries.
- **Single SetData call:** WorldRenderer writes to a `VertexPositionColorNormal[]` array, then calls `vertexBuffer.SetData()` once per dirty chunk. Never per-voxel.
- **Water direction bias:** Randomize lateral spread direction (left/right, forward/back) per water voxel per tick. Never evaluate in fixed order.
- **Grass is a flag:** `HasGrass` is a bit in `Voxel.Flags`. There is no `MaterialType.Grass`. Grass rendering is a second pass on top-facing Dirt voxel surfaces.
- **DDA raycaster:** Implement using the Amanatides & Woo fast voxel traversal algorithm. Do not use naive ray-AABB per-voxel loop.
- **Arcball camera:** Store (azimuth, elevation, distance, pivot) as floats. Recompute camera position and view matrix each frame from spherical coordinates. Do not accumulate quaternion drift.
- **SimConfig constants:** Every tunable value (gravity, terminal velocity, influence radius, force strength, transfer coefficient, active zone radius, chunk size, world size, isovalue threshold, water table Y) lives in `SimConfig.cs` as `public static` fields. Zero magic numbers in behavior or rendering classes.

### 12.3 Marching Cubes Implementation Notes

- Use the standard 256-entry triangle lookup table (Paulbourke.net reference implementation).
- Interpolate vertex positions linearly along edges based on density values (do not snap to midpoint).
- Compute normals via central difference of the density field, not from triangle face normals, for smooth shading.
- Build the MC table as a `static readonly int[][]` in a `MarchingCubesTable.cs` file, not inline in ChunkMeshBuilder.

### 12.4 Performance Targets

| Metric | Target |
|---|---|
| Frame Rate | 60 FPS on starting 64x64x64 world |
| Active chunk simulation | < 6ms per frame |
| Mesh rebuild (per dirty chunk) | < 2ms per chunk |
| Max dirty chunks rebuilt per frame | 4 (queue remainder to next frames) |
| Memory | < 256MB total working set |
| Startup / world gen | < 5 seconds |

### 12.5 NuGet Dependencies

- `MonoGame.Framework.DesktopGL` 3.8.1+
- `FastNoiseLite` 1.1.1 — procedural noise
- No physics libraries. No voxel engine libraries. Everything is custom per this spec.

### 12.6 Testing Scenarios

- **Sand cone:** Spawn 200 sand voxels from a single point above flat terrain. Expect a stable 3D cone at ~35 degree angle of repose.
- **Water fill:** Dig a bowl in terrain, drop water. Expect water to settle flat, filling from bottom.
- **Chunk sleep:** Pour water, let it settle. Watch awake chunk count drop to zero. Confirm FPS stays high.
- **Mesh seams:** Inspect chunk boundaries closely. No visible cracks or gaps in Marching Cubes mesh.
- **Dig tool:** Hold left mouse, drag across terrain surface. Voxels displaced in drag direction, influence sphere visible.
- **Grass hold:** Terrain with grass flag should resist slow water erosion more than bare dirt.

---

*TERRAFORM — Technical Design Document v2.0*
*JPES Games / TraceWalker Studios — Confidential*
