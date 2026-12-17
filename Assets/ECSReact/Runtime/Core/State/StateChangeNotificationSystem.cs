using Unity.Entities;
using System;

namespace ECSReact.Core
{
  /// <summary>
  /// ECS system that detects state changes and queues UI events.
  /// Runs in UINotificationSystemGroup (PresentationSystemGroup), after every reducer and
  /// fixed step of the frame. Subclasses should declare the same plain attribute: Entities
  /// ignores subclasses of UpdateInGroupAttribute.
  ///
  /// Change detection has two stages:
  /// 1. Was the state written since this system last ran? Generated reducers take write access to
  ///    the singleton (SystemAPI.GetSingletonRW) whenever they process an action, which bumps the
  ///    chunk's change version. A state nobody wrote is skipped without calling Equals.
  /// 2. If it was written, did it change? For plain states, Equals decides. For states that hold
  ///    native containers (see <see cref="CompareWithEquals"/>), every write counts as a change:
  ///    the copy kept for comparison shares its collections with the live state, so Equals can't
  ///    see changes made inside them (#25).
  /// </summary>
  [UpdateInGroup(typeof(UINotificationSystemGroup))]
  public abstract partial class StateChangeNotificationSystem<T> : SystemBase
      where T : unmanaged, IGameState, IEquatable<T>
  {
    private T lastState;
    private bool hasLastState = false;
    private Entity lastEntity;

    private EntityQuery writtenStateQuery;
    private bool compareWithEquals;

    /// <summary>
    /// Whether a written state is compared with <see cref="IEquatable{T}.Equals(T)"/> before it
    /// notifies. True for plain states. False for a state that holds native containers: one with
    /// a native container, Unsafe* collection or pointer field (see
    /// <see cref="StateTypeTraits.HoldsNativeContainers"/>), or one that implements
    /// <see cref="IInitializableState"/> or <see cref="IDisposable"/>. Equals can't detect changes
    /// inside those, so every write notifies. Override to force either behaviour.
    /// </summary>
    protected virtual bool CompareWithEquals =>
      !typeof(IInitializableState).IsAssignableFrom(typeof(T)) &&
      !typeof(IDisposable).IsAssignableFrom(typeof(T)) &&
      !StateTypeTraits.HoldsNativeContainers(typeof(T));

    protected override void OnCreate()
    {
      base.OnCreate();

      // Only run this system when the state singleton exists
      RequireForUpdate<T>();

      // Matches the singleton only in updates where something wrote it since this system last ran.
      writtenStateQuery = GetEntityQuery(ComponentType.ReadOnly<T>());
      writtenStateQuery.SetChangedVersionFilter(ComponentType.ReadOnly<T>());

      compareWithEquals = CompareWithEquals;
    }

    /// <summary>
    /// The state singleton is gone (e.g. its SceneStateManager was destroyed). Forget the last
    /// value: it may hold handles to native collections that were disposed with the state, and a
    /// recreated state should notify as new.
    /// </summary>
    protected override void OnStopRunning()
    {
      forgetLastState();
      base.OnStopRunning();
    }

    protected override void OnUpdate()
    {
      // A different singleton entity means the state was destroyed and recreated, possibly with
      // no update in between (so OnStopRunning never ran): never compare against the old value.
      var entity = SystemAPI.GetSingletonEntity<T>();
      if (entity != lastEntity) {
        forgetLastState();
        lastEntity = entity;
      }

      // Nothing wrote the state since the last update: it can't have changed.
      if (hasLastState && writtenStateQuery.IsEmpty)
        return;

      var currentState = SystemAPI.GetSingleton<T>();

      bool changed = !hasLastState || !compareWithEquals || !currentState.Equals(lastState);
      if (changed) {
        var stateEvent = CreateStateChangeEvent(currentState, lastState, hasLastState);
        UIEventQueue.QueueEvent(stateEvent);

        lastState = currentState;
        hasLastState = true;
      }
    }

    private void forgetLastState()
    {
      hasLastState = false;
      lastState = default;
      lastEntity = Entity.Null;
    }

    /// <summary>
    /// Override this method to create the appropriate UI event for your state type.
    /// For a state that holds native collections, <paramref name="oldState"/>'s collections are the
    /// same ones as <paramref name="newState"/>'s (they are handles), so they can't be diffed.
    /// </summary>
    protected abstract UIEvent CreateStateChangeEvent(T newState, T oldState, bool hasOldState);
  }
}
