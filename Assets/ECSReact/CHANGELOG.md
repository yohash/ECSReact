# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## \[0.5.1] - 2026-12-17

### Fixed

###### Changes inside a state's native collections sent no state-change event (#25)

`StateChangeNotificationSystem<T>` compared the state against a copy of last frame's value. For a `NativeList` / `NativeHashMap` field the copy is a handle to the same memory, so `Equals` compared the collection with itself. A change inside it was only noticed if a plain field changed in the same frame. In the BattleSystem sample, for example, `CharacterStatusState` holds only a map, so the code shows that choosing *Defend* changes it without notifying. States that hold native containers now notify whenever something writes them. A state counts if it implements `IInitializableState` or `IDisposable`, or if it has a native container, `Unsafe*` collection or pointer field, directly or in a nested struct. The field check covers states written before 0.5.0. `BlobAssetReference` fields don't count. Override `CompareWithEquals` in a hand-written notifier to choose the behaviour yourself. See *State Change Detection* in `Documentation/API.md`.

### Added

###### `StateTypeTraits.HoldsNativeContainers(Type)`

Reports whether a state type holds native containers, by the field check described above. The result is cached per type.

### Changed

###### State-change detection skips states nobody wrote

A notifier now checks the state's change version first, and calls `Equals` only in updates where something wrote the state. Generated reducers take write access whenever they process an action. Plain states notify exactly as before; their `Equals`, often a deep comparison, no longer runs every frame. Generated code is unchanged: no regeneration needed.

## \[0.5.0] - 2026-12-17

### Added

###### State initialization and teardown for native collections (#8)

States were created as zeroed structs, so `NativeList` / `NativeHashMap` fields started unallocated, had to be allocated lazily (usually in a reducer) and were never disposed. A state can now implement the optional `IInitializableState.Initialize()` to allocate its collections and `IDisposable.Dispose()` to free them. `SceneStateManager` calls `Initialize()` once, after the inspector defaults are applied and before any system, reducer, middleware or UI can see the state. `Dispose()` is called when the `SceneStateManager` is destroyed, or by the new `StateTeardownSystem` if the world is torn down first (e.g. exiting Play Mode). Existing generated state registries work without being regenerated. See *State Lifecycle* in `Documentation/API.md`.

###### `StateLifecycle`

`CreateState`, `DisposeState` and `DestroyState` run the same steps for state singletons you create yourself. `CreateState(entityManager, initialState, name)` and `DestroyState<T>(entityManager, entity)` do it from code, without a state registry. If `Initialize()` throws, whatever it allocated is disposed and the entity is destroyed. A tracked state found already destroyed (e.g. by `EntityManager.DestroyEntity`) logs a warning, since its collections have leaked.

### Changed

###### `SceneStateManager` destroys its state entities when it is destroyed

Before, the state singletons stayed in the world after their `SceneStateManager` was destroyed, so loading a scene with another `SceneStateManager` created a second copy of each state. `SceneStateManager.Instance` is also cleared when its instance is destroyed.

### Fixed

###### State-change notifications after a state is recreated

`StateChangeNotificationSystem<T>` now forgets the last value it saw when its state singleton goes away or is replaced by a new entity, even with no update in between. A recreated state notifies as new, and is never compared against collections that were disposed with the old one.

## \[0.4.2] - 2026-12-15

### Fixed

###### Auto Generate All logged a `CreateInstance` warning for every generator it ran (#22)

*Auto Generate All* created its four generators (`ISystemBridgeGenerator`, `StateRegistryGenerator`, `UIStateNotifierGenerator`, `StateSubscriptionHelperGenerator`) with `new`. They are `EditorWindow`s, so Unity logged "must be instantiated using the ScriptableObject.CreateInstance method" for each one, up to one per namespace per generator, which buried real `[ECSReact]` warnings. It now creates one hidden instance of each generator per run with `ScriptableObject.CreateInstance` and destroys it when the pass ends, even if the pass throws. These instances skip the type discovery the generator windows run when they open, so the run also no longer logs "Discovered N state types" lines. Generated code is unchanged.

### Added

###### `HeadlessGenerator.Create<T>()`

Creates a hidden generator window for calling its generation methods from code, for example in tooling or tests. Dispose the returned scope to destroy it: `using (var gen = HeadlessGenerator.Create<StateRegistryGenerator>()) gen.Instance.GenerateRegistryForNamespace(ns, ref files);`

## \[0.4.1] - 2026-12-15

### Fixed

###### Ordering file failed to compile for `[Reducer]` / `[Middleware]` structs in the global namespace (#20)

`SystemOrdering.Generated.cs` named a global-namespace struct `Foo` as `global::Global.Foo`, after the `Global` namespace its bridge is generated into, so scripts stopped compiling once that system had a lower-`Order` system in its group. The struct is now named from its type (`global::Foo`). Regenerate after upgrading if you have such systems.

## \[0.4.0] - 2026-12-13

### Added

###### `ISystemBridgeGenerator.GenerateISystemBridgeCode(namespaces, ref files)`

Generates the ISystem bridges for several namespaces in one run, planning `Order` across all of them. It returns `false` when it generated nothing because scripts don't compile. `Auto Generate All` uses it. `GenerateISystemBridgeCodeForNamespace` still works. `BuildReducerSource` / `BuildMiddlewareSource` (now `public static`, returning the source), `BuildOrderingSource`, `OrderingFileName` and `CompiledUpdateAfterTargets` are public for tooling and tests.

### Fixed

###### `Order` on `[Reducer]` and `[Middleware]` now sets execution order (#14)

`Order` was documented as "lower values execute first" but the ISystem bridge generator never emitted any ordering, so systems in a group ran in whatever order Entities picked. Each generated system now runs after every lower-`Order` system in the same update group (frame and fixed lanes, middleware and reducers, ordered separately), across all namespaces in the same assembly. Systems in different assemblies (for example, the samples' assembly definitions and your game) are not ordered against each other, so generated code never references another assembly.

The `[UpdateAfter(typeof(global::...))]` attributes go into one new file per namespace, `SystemOrdering.Generated.cs`, as `partial` declarations of the generated systems; the generated systems themselves are unchanged from 0.3.0. Projects that leave every system at `Order = 0` get no ordering file and no change in generated code.

- **Audit existing `Order` values before regenerating.** They had no effect in 0.3.x; now they order systems across unrelated actions in the same group.
- Systems that aren't generated in this run and aren't compiled yet are skipped with a console warning.
- Generated systems kept from an earlier run are checked: an out-of-date system is reported, and no attribute that would close an update cycle with it is emitted.
- Each ordering entry names the `[Reducer]` / `[Middleware]` struct it belongs to. A leftover entry for a removed system therefore fails to compile, instead of silently declaring an empty struct.
- If scripts don't compile, the generator generates nothing and deletes the ordering files under its output path instead. After removing or renaming a system, delete its generated `*_System.cs` too, run the generator once, then generate again after the next successful compile. Ordering files for namespaces with no systems left are deleted on the next successful generation.

Regenerate every namespace after upgrading if you use `Order`, and after changing an `Order` value or removing a system. See *API: Execution order* and *Setup: Upgrading to 0.4.0*.

## \[0.3.0] - 2026-11-13

### Fixed

###### State change notification systems now run in `UINotificationSystemGroup`

`StateChangeNotificationSystem<T>` and every notification system generated by `StateSubscriptionHelperGenerator` were marked `[UINotificationSystem]`, which Entities ignored, so they ran at the root of `SimulationSystemGroup` with no order relative to `ReducerSystemGroup`. A state change could be detected a frame late. They now use `[UpdateInGroup(typeof(UINotificationSystemGroup))]` and run in `PresentationSystemGroup`, after every reducer and fixed step. Regenerate after upgrading.

### Removed

###### **Breaking:** `[ReducerUpdateGroup]`, `[MiddlewareUpdateGroup]`, `[ValidationMiddleware]`, `[AsyncMiddleware]`, `[UINotificationSystem]`

These subclasses of `UpdateInGroupAttribute` never placed systems in their groups: Entities matches the attribute by exact type and ignores subclasses. Use `[UpdateInGroup(typeof(...))]` directly. See *Setup: Upgrading to 0.3.0*.

## \[0.2.0] - 2026-11-12

### Added

###### Fixed-step action lane: `[FixedStepAction]`

Action types marked `[FixedStepAction]` are processed at the end of every fixed step instead of once per rendered frame, so gameplay actions resolve a fixed number of steps after dispatch whatever the render rate. A new `FixedActionSystemGroup` runs last in `FixedStepSimulationSystemGroup` (after `EndFixedStepSimulationEntityCommandBufferSystem`) and contains `FixedActionCommandBufferSystem`, `FixedMiddlewareSystemGroup`, `FixedReducerSystemGroup` and `FixedActionCleanupSystem`. Fixed-lane entities carry `FixedActionTag` instead of `ActionTag`. `ECSActionDispatcher.Dispatch` and `Store.Dispatch` route by lane automatically; jobs use the new `ECSActionDispatcher.GetFixedJobCommandBuffer()`. `ActionLane<T>.IsFixed` exposes the lane to Burst code. See *API: Action Lanes* for the timing rules.

###### The debug dashboard now captures fixed-lane actions (`FixedLaneDebugActionInterceptorSystem`)

###### `BattleSystemDemo` sample: a fixed-step turn clock (`TurnClockSystem`, `TurnClockTickAction`, `TurnClockReducer`)

### Changed

###### **Breaking:** `IMiddleware.Process` takes `ref ActionWriter dispatch`

The `(EntityCommandBuffer.ParallelWriter ecb, int sortKey)` parameters are replaced by a lane-routing `ActionWriter`. Replace `ecb.DispatchAction(sortKey, x)` with `dispatch.Dispatch(x)`; use `dispatch.Ecb` with `dispatch.NextSortKey()` for non-action command buffer work. See *Setup: Upgrading to 0.2.0*.

###### **Breaking:** generated code changed; regenerate after upgrading

###### `Store.Dispatch` now delegates to `ECSActionDispatcher.Dispatch`

### Fixed

###### Dispatching while paused (`Time.timeScale = 0`) reused an already played-back command buffer

The dispatcher cached its command buffer until `World.Time.ElapsedTime` advanced, which never happens while paused, so the next frame's dispatches went into a buffer that had already been played back and disposed. Buffers are now replaced whenever their command buffer system updates, in both lanes. `Store`'s own `Time.frameCount`-based cache is removed.

###### Action buffers could be played back while a registered job was still writing to them

`ECSActionDispatcher.RegisterJobHandle` only completed handles after `JobActionCollectorSystem` had already played the buffer back. Handles are now registered with each command buffer system via `AddJobHandleForProducer`, so playback waits for the job. This raised a safety exception in the Editor and was a data race in builds.

###### Middleware dispatching more than one action reused sort keys (`sortKey + 1` collided with the next action's key)

### Removed

###### Stale `IParallelReducer` / `IParallelMiddleware` and `PhysicsMiddlewareSystemGroup` references from the docs

## \[0.1.6] - 2026-05-23

### Fixed

###### `StateRegistryGenerator` now discovers all `IGameState` types across all assemblies

The editor tool was silently missing state types that `UIStateNotifierGenerator` found correctly. Two bugs in `discoverStateTypes()`: an assembly name filter that could exclude valid user assemblies, and a broken reflection-based `IsUnmanaged()` check that incorrectly rejected states containing Unity structs with internal pointer fields (e.g. `BlobAssetReference<T>`). Discovery logic is now fully aligned with `UIStateNotifierGenerator`.

## \[0.1.5] - 2026-03-18

### Changed

###### Removed timestamps from generated code

###### Sort state containers in ECSReactDashboard in alphabetical order

## \[0.1.4] - 2026-03-06

### Added

###### Added a new method `IMiddleware.OnCreate()` for initialization

### Removed

###### Actions in middleware are no longer mutable using `in Action action`

## \[0.1.3] - 2026-02-11

### Changed

###### Moved the `Store.Start()` method contents into `Awake()`

### Removed

###### Removed an irrelevant entry in `SystemUpdateGroups.cs`


## \[0.1.2] - 2025-11-12

### Added

###### Added a new sample scene "SimpleSetup"


### Fixed

###### Added cross-namespace support to the ISystemCodeGeneration

### Removed

###### Removed `IParallelReducer` and `IParallelMiddleware`

## \[0.1.1] - 2025-11-5

### Removed

###### Removed the store extensions code generator



## \[0.1.0] - 2025-10-23

### Added

###### Created project

