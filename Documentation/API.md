# API Reference

## Store Dispatch

```csharp
Store.Instance.Dispatch<T>(T action)                 // Dispatch action to ECS (from UI / MonoBehaviours)

ECSActionDispatcher
├── Dispatch<T>(T action)                            // Main thread: dispatch from systems; routed by T's lane
├── Dispatch<T>(T action, World world)               // Main thread: dispatch into a specific world
├── GetJobCommandBuffer(World world = null)          // Jobs: ParallelWriter for frame-lane dispatches
├── GetFixedJobCommandBuffer(World world = null)     // Jobs: ParallelWriter for [FixedStepAction] dispatches
├── RegisterJobHandle(JobHandle handle, World world = null)
│                                                    // Jobs: call after scheduling; playback waits for the job
└── GetActionWriter(World world, bool isFixedLane)   // Middleware: lane-routing writer (generated code calls this)

ECBActionExtensions                                  // Burst-compatible; the tag follows T's lane
├── ParallelWriter.DispatchAction<T>(int sortKey, T action)
└── EntityCommandBuffer.DispatchAction<T>(T action)
```

Every dispatch is deferred. Where it is processed depends on the action type's lane, see [Action Lanes](#action-lanes).

## Action Lanes

Each action type belongs to exactly one lane:

* **Frame lane** (default): processed once per rendered frame by `MiddlewareSystemGroup` and `ReducerSystemGroup`.
* **Fixed-step lane** (`[FixedStepAction]`): processed at the end of every fixed step by `FixedActionSystemGroup`, which runs last in `FixedStepSimulationSystemGroup`: after physics and after `EndFixedStepSimulationEntityCommandBufferSystem` plays back. Fixed reducers therefore see the structural changes gameplay systems queued into that ECB in the same step. Commands that fixed middleware or reducers queue into it play back in the next step.

```csharp
[FixedStepAction]
public struct TakeDamageAction : IGameAction { public Entity target; public int amount; }
```

Timing is counted in steps for the fixed lane, never in frames:

| Dispatched by | Action lane | Processed |
| --- | --- | --- |
| A fixed-step system, before the phase | fixed | **the same step (N)** |
| Fixed-lane middleware in step N (a chain) | fixed | step N+1, one step per hop |
| Fixed-lane middleware | frame | next frame |
| Frame-rate code (UI, input, frame-lane middleware) | fixed | the next fixed step; kept across frames that run no step |
| Frame-rate code | frame | next frame |

Fixed-lane action entities carry `FixedActionTag` instead of `ActionTag`, and only exist inside `FixedActionSystemGroup`. Hand-written systems that handle them should use `[UpdateInGroup(typeof(FixedReducerSystemGroup))]` / `[UpdateInGroup(typeof(FixedMiddlewareSystemGroup))]` and query `FixedActionTag`. Use the plain `UpdateInGroup` attribute: Entities matches it by exact type, so subclasses of it are ignored.

`ActionLane<T>.IsFixed` reports the lane of `T` and can be read from Burst code.

Playback order of dispatched actions is deterministic but is not dispatch order across systems: every middleware's `ActionWriter` starts at sort key 0 in the same lane buffer, so dispatches from systems A and B play back as A0, B0, A1, B1, … Don't rely on the relative order of actions dispatched by different systems.

Note: frame-dispatched fixed-lane actions are deterministic on one machine, but which step they land on depends on frame timing. Cross-machine lockstep input needs step-stamped input, which ECSReact doesn't provide.

## UI Components

```csharp
ReactiveUIComponent
├── SubscribeToStateChanges()                        // Override: define subscriptions
├── UnsubscribeFromStateChanges()                    // Override: cleanup subscriptions    
├── DispatchAction<T>(T action)                      // Helper: dispatch from UI
├── DeclareElements()                                // Override: define child elements
└── UpdateElements()                                 // Call: trigger element reconciliation

ReactiveUIComponent<T>
└── OnStateChanged(T newState)                       // Override: handle state updates

ReactiveUIComponent<T1,T2>
├── OnStateChanged(T1 newState)                      // Override: handle state1 updates
└── OnStateChanged(T2 newState)                      // Override: handle state2 updates

ReactiveUIComponent<T1,T2,T3>
├── OnStateChanged(T1 newState)                      // Override: handle state1 updates
├── OnStateChanged(T2 newState)                      // Override: handle state2 updates
└── OnStateChanged(T3 newState)                      // Override: handle state3 updates

ReactiveUIComponent<T1,T2,T3,T4>
├── OnStateChanged(T1 newState)                      // Override: handle state1 updates
├── OnStateChanged(T2 newState)                      // Override: handle state2 updates
├── OnStateChanged(T3 newState)                      // Override: handle state3 updates
└── OnStateChanged(T4 newState)                      // Override: handle state4 updates

ReactiveUIComponent<T1,T2,T3,T4,T5>
├── OnStateChanged(T1 newState)                      // Override: handle state1 updates
├── OnStateChanged(T2 newState)                      // Override: handle state2 updates
├── OnStateChanged(T3 newState)                      // Override: handle state3 updates
├── OnStateChanged(T4 newState)                      // Override: handle state4 updates
└── OnStateChanged(T5 newState)                      // Override: handle state5 updates

IStateSubscriber<T>
└── OnStateChanged(T newState)                       // Implement: type-safe state handling
```

## Element Composition

```csharp
UIElement
├── FromPrefab(key, prefabPath, props, index)        // Static: create from prefab resource
├── FromComponent<T>(key, props, index)              // Static: create component instance
├── Key                                              // Property: unique identifier
├── Index                                            // Property: sibling index in parent
├── Props                                            // Property: data passed to child
├── Component                                        // Property: mounted ReactiveUIComponent
└── GameObject                                       // Property: mounted GameObject

UIProps
├── Clone()                                          // Virtual: create copy for updates
└── Empty                                            // Static: default empty props

IElement
├── InitializeWithProps(UIProps props)               // Implement: receive initial props
└── UpdateProps(UIProps props)                       // Implement: receive updated props
```

## State Management

```csharp
StateSubscriptionHelper
├── Subscribe<T>(IStateSubscriber<T> subscriber)     // Subscribe to state changes
├── Unsubscribe<T>(IStateSubscriber<T> subscriber)   // Unsubscribe from changes
└── RegisterStateSubscriptionHandlers<T>()           // Generated: register handlers

SceneStateManager
├── GetStateEntity<T>()                              // Helper: Return the state's Entity or Entity.Null
├── GetState<T>()                                    // Helper: Get the state type from the retrieved Entity
├── SetState<T>(T state)                             // Helper: Set the entities component data via Entity Manager
├── GetStateEntity(Type stateType)                   // Helper: Return the state's Entity or Entity.Null
├── GetState(Type stateType)                         // Helper: Get the state type from the State Registry
├── SetState(Type stateType, object state)           // Helper: Set the state using the State Registry
├── HasState<T>()                                    // Query: Check the state entities for a contained Type
├── HasState(Type stateType)                         // Query: Check the state entities for a contained Type
└── GetAllStateEntities()                            // Query: Returns the IReadOnlyDictionary<Type, Entity> of entities
```

### State Lifecycle: Native Collections

`SceneStateManager` creates each state as a zeroed struct, so `NativeList` / `NativeHashMap` fields start unallocated. A state that holds native collections can opt in to two hooks:

```csharp
public struct InventoryState : IGameState, IInitializableState, IDisposable, IEquatable<InventoryState>
{
  public int capacity;                    // can come from the inspector defaults
  public NativeList<ItemData> items;

  // Called once, after inspector defaults are applied and before any system sees the state.
  public void Initialize()
  {
    items = new NativeList<ItemData>(capacity, Allocator.Persistent);
  }

  // Called when the SceneStateManager is destroyed or the world is torn down.
  // Must be safe to call more than once.
  public void Dispose()
  {
    if (items.IsCreated)
      items.Dispose();
    items = default;
  }

  // Required by the notifier, but not used for change detection: see "State Change Detection".
  public bool Equals(InventoryState other) => capacity == other.capacity;
}
```

Order of operations:

1. `SceneStateManager.Start()` creates the singleton entity, applies the inspector defaults and calls `Initialize()`, all in one call. No reducer, middleware or UI ever sees the state unallocated.
2. `SceneStateManager.OnDestroy()` calls `Dispose()` and destroys the state's singleton entity.
3. If the world is torn down first (e.g. exiting Play Mode), `StateTeardownSystem` calls `Dispose()` while the world's entities still exist.

Both hooks are optional and independent, and work with existing generated registries; no regeneration needed. System `OnCreate()` runs before any state exists, so use `RequireForUpdate<T>()` rather than reading state there.

**Destroy states through `SceneStateManager` or `StateLifecycle`, never with `EntityManager.DestroyEntity`.** The collections' handles live in the component, so once the entity is gone nothing can dispose them. `StateLifecycle` logs a warning when it finds a state it was tracking already destroyed.

To create a state from your own code, use `StateLifecycle.CreateState(entityManager, initialState, name)`. It calls `Initialize()` on `initialState` before storing it. Destroy the state with `StateLifecycle.DestroyState<T>(entityManager, entity)`.

### State Change Detection

Each state's generated `StateChangeNotificationSystem<T>` runs in `UINotificationSystemGroup`, after every reducer of the frame. It queues a `{State}ChangedEvent` when the state changed since its last update:

1. **Was the state written?** Generated reducers take write access to the state singleton (`SystemAPI.GetSingletonRW<T>()`) whenever they process an action. That bumps the state's change version. If nothing wrote the state, no event is queued and `Equals` isn't called.
2. **Did it change?**
   - **Plain states:** `Equals` decides, so a reducer that runs but changes nothing doesn't notify.
   - **States holding native containers** notify on every write. The copy the notifier keeps shares its containers with the live state (they're handles), so `Equals` can't see changes made inside them ([#25](https://github.com/yohash/ECSReact/issues/25)). A state counts as holding containers if either:
     - it implements `IInitializableState` or `IDisposable`; or
     - it has a field, directly or in a nested struct, that is a native container (`NativeArray`, `NativeList`, `NativeHashMap`, … anything marked `[NativeContainer]`), an `Unsafe*` collection, or a pointer. `BlobAssetReference` doesn't count: blobs are immutable.

     `StateTypeTraits.HoldsNativeContainers(type)` runs the field check; it's computed once per type.
   - To choose the behaviour yourself in a hand-written notifier, override `protected virtual bool CompareWithEquals`.

Consequences:

- **Collection states can over-notify.** A reducer that takes write access but changes nothing (e.g. one that returns early for some actions) still queues an event.
- **Change state through write access to the singleton**: in a reducer, or in a system using `SystemAPI.GetSingletonRW<T>()` / `SetSingleton`. A change made through a collection handle copied out of the state, e.g. `state.items.Add(…)` on a copy from `SceneStateManager.GetState`, bumps no version and isn't noticed.
- **In change events for collection states, `oldState`'s collections are the same as `newState`'s**, so the two can't be diffed. Read the current contents from `newState`.
- **Events hold live collection handles.** `UIEventQueue` may process an event in a later frame. If the state was destroyed by then, its collections are disposed and reading them throws.

## System Base Classes

```csharp
IReducer<TState, TAction>
└── Execute(ref TState state, in TAction action, ref SystemState systemState)
                                                     // Implement: mutate state with SystemAPI access via SystemState

IMiddleware<TAction>
├── OnCreate(ref SystemState state)                   // Implement: cache queries, lookups, or other one-time setup
└── bool Process(in TAction action, ref SystemState systemState, ref ActionWriter dispatch)
                                                     // Implement: Sequential processing, inspect or filter actions (read-only)
                                                     // Return false to prevent action from reaching reducers

ActionWriter                                         // Passed to middleware; Burst-compatible
├── Dispatch<T>(T action)                            // Dispatch into T's own lane (frame or fixed)
├── Ecb                                              // Raw ParallelWriter for this middleware's own lane
├── NextSortKey()                                    // Unused sort key for commands written to Ecb
└── IsFixedLane                                      // True when this middleware runs in the fixed lane

StateChangeNotificationSystem<T>
└── CreateStateChangeEvent(T new, T old, bool hasOld) // Override: create UI events
```

## Attributes

```csharp
[Reducer(
    Order = 100,                                      // Execution order (lower runs first)
    SystemName = "CustomName",                        // Optional: override generated system name
    DisableBurst = false                              // Optional: disable Burst compilation
)]

[Middleware(
    Order = 50,                                       // Execution order (lower runs first)
    SystemName = "CustomName",                        // Optional: override generated system name  
    DisableBurst = false                              // Optional: disable Burst compilation
)]

[FixedStepAction]                                     // On an IGameAction struct: process it on the fixed step
```

### Execution order: `Order`

`Order` on `[Reducer]` and `[Middleware]` sets the order of the generated systems inside their update group. Lower values run first; the default is `0` and negative values are allowed.

- **Scope:** systems are only ordered against systems in the same group, so middleware against middleware and reducers against reducers, in the same lane. Middleware always runs before reducers, and the fixed lane (`FixedMiddlewareSystemGroup`, `FixedReducerSystemGroup`) is ordered separately from the frame lane. Namespaces don't matter: `Order = 10` in one namespace runs after `Order = 0` in another.
- **Same assembly only:** `Order` applies among generated systems that compile into the same assembly (`Assembly-CSharp`, or one assembly definition). Systems in different assemblies are not ordered against each other, whatever their `Order`, so generated code never references a type in another assembly. For example, the samples have their own assembly definitions, so their systems are not ordered against yours. To order systems against each other, generate them into the same assembly; otherwise use `[UpdateBefore]` / `[UpdateAfter]` on a hand-written system.
- **How:** the ISystem bridge generator writes one `SystemOrdering.Generated.cs` per namespace, next to that namespace's generated systems. It holds a `partial` declaration of each ordered system that carries only `[UpdateAfter(typeof(global::...))]` attributes; the generated systems themselves are the same as in 0.3.0. Each system runs after every lower-`Order` system in its group and assembly. Usually that means one attribute per system with the next lower `Order` value, since the rest follows through them. A direct attribute is added to a lower system that isn't reached that way, for example when the middle system is missing. A namespace with no ordering gets no file, so when every system uses `Order = 0` the generated code is the same as before.
- **Same value:** systems with the same `Order` are not ordered against each other. Entities decides their relative order, as it does for any unordered systems; don't depend on it.
- **Missing systems:** a system that isn't generated in this run and isn't compiled yet is skipped with a console warning; higher-`Order` systems are still ordered after the lower ones that do exist.
- **Ordering files depend on other namespaces:** an ordering file names lower-`Order` systems in other namespaces of the same assembly. So:
  - **After changing an `Order` value**, regenerate every namespace together (*ECS React > Auto Generate All Code*). Ordering files you don't regenerate keep their old attributes, and those can contradict the new order. The generator warns about every out-of-date system it finds ("… is out of date: … Regenerate its namespace"). It never emits an attribute that would close an update cycle with one; it warns instead. A cycle makes Entities throw when it sorts the group.
  - **After removing or renaming a `[Reducer]` / `[Middleware]`**, scripts stop compiling. Its own generated `*_System.cs` names the removed struct, and ordering files can name it or its system. To recover:
    1. Delete the removed system's generated `*_System.cs` (or the whole generated folder). The generator can't do this for you.
    2. Run the generator once. While scripts don't compile it generates nothing and deletes every `SystemOrdering.Generated.cs` under **its own** output path, which clears the ordering errors. (You can also delete those files by hand.) *Auto Generate All* always uses `Assets/_Generated/`. If you generated into another folder with the ISystem Bridge Generator window, run that window with the same output path, or delete the files there by hand.
    3. Generate again after the next successful compile to restore the order. Ordering files of namespaces that no longer have any `[Reducer]` / `[Middleware]` are deleted then.

```csharp
[Middleware(Order = -10)] public struct ValidateMiddleware : IMiddleware<AttackAction> { ... }  // runs first
[Middleware]              public struct LoggingMiddleware  : IMiddleware<AttackAction> { ... }  // Order = 0
[Middleware(Order = 10)]  public struct EnrichMiddleware   : IMiddleware<AttackAction> { ... }  // runs last
```

### Placing hand-written systems

Put hand-written systems into ECSReact's groups with Unity's plain `UpdateInGroup` attribute:

```csharp
[UpdateInGroup(typeof(MiddlewareSystemGroup))]        // frame-lane middleware
[UpdateInGroup(typeof(ReducerSystemGroup))]           // frame-lane reducers
[UpdateInGroup(typeof(FixedMiddlewareSystemGroup))]   // fixed-lane middleware (query FixedActionTag)
[UpdateInGroup(typeof(FixedReducerSystemGroup))]      // fixed-lane reducers (query FixedActionTag)
[UpdateInGroup(typeof(UINotificationSystemGroup))]    // state change notification systems
```

Don't wrap these in your own attribute: Entities matches `UpdateInGroup`, `UpdateBefore` and `UpdateAfter` by exact type and silently ignores subclasses, so a system marked with one lands at the root of `SimulationSystemGroup`. This is why ECSReact no longer ships `[ReducerUpdateGroup]`, `[MiddlewareUpdateGroup]`, `[ValidationMiddleware]`, `[AsyncMiddleware]` or `[UINotificationSystem]`.

## UI Events

```csharp
UIEventQueue
├── QueueEvent(UIEvent uiEvent)                      // Queue UI event for processing
├── GetQueueStats()                                  // Debug: queue performance stats
└── Instance                                         // Static: singleton access

UIStateNotifier    
├── ProcessEvent(UIEvent uiEvent)                    // Process queued UI events
└── RegisterEventProcessor<T>(Action<T> processor)   // Register event handlers

UIEvent
├── priority                                         // Property: Normal/High/Critical
└── timestamp                                        // Property: creation time

UIEventPriority
├── Normal                                           // Enum: standard priority
├── High                                             // Enum: processed first
└── Critical                                         // Enum: no time budget limit
```

## Generated Extensions (Code Generation)

```csharp
// Generated Store Extensions (per action type)
Store.ActionName(param1, param2, ...)               // Typed dispatch methods

// Generated State Events (per state type)  
StateNotificationEvents.OnStateNameChanged          // C# events for state changes
StateNotificationEvents.InitializeEvents();         // Initialize all events

// Generated Subscription Registration
StateSubscriptionRegistration.InitializeSubscriptions() // Initialize all state subscriptions
```

## Element Lifecycle

```csharp
// Element Creation
UIElement.FromPrefab("unique_key", "UI/PrefabPath", props, index)
UIElement.FromComponent<ComponentType>("unique_key", props, index)

// Element Mounting (automatic)
element.mount(parentTransform)                       // Internal: async mounting
element.Component                                    // Access: mounted component reference
element.GameObject                                   // Access: mounted GameObject

// Element Updates (automatic)
element.updateProps(newProps)                       // Internal: props change handling
IElement.UpdateProps(newProps)                      // Implement: receive prop updates

// Element Unmounting (automatic)
element.unmount()                                    // Internal: cleanup and destroy
```

## Next

1. [Overview](Overview.md)
2. [Architecture](Architecture.md)
3. [Setup](Setup.md)
4. API
5. [Debugging Tools](Debugging.md)
6. [Examples & Patterns](Examples.md)
7. [Best Practices](BestPractices.md)
8. [Performance Optimization Guide](Performance.md)
