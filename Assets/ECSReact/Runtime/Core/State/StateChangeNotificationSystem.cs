using Unity.Entities;
using System;

namespace ECSReact.Core
{
  /// <summary>
  /// ECS system that detects state changes and queues UI events.
  /// This system compares current state with previous frame state and dispatches events.
  /// Runs in UINotificationSystemGroup (PresentationSystemGroup), after every reducer and
  /// fixed step of the frame. Subclasses should declare the same plain attribute: Entities
  /// ignores subclasses of UpdateInGroupAttribute.
  /// </summary>
  [UpdateInGroup(typeof(UINotificationSystemGroup))]
  public abstract partial class StateChangeNotificationSystem<T> : SystemBase
      where T : unmanaged, IGameState, IEquatable<T>
  {
    private T lastState;
    private bool hasLastState = false;
    private Entity lastEntity;

    protected override void OnCreate()
    {
      base.OnCreate();

      // Only run this system when the state singleton exists
      RequireForUpdate<T>();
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

      var currentState = SystemAPI.GetSingleton<T>();

      // Compare with last frame's state
      if (!hasLastState || !currentState.Equals(lastState)) {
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
    /// </summary>
    protected abstract UIEvent CreateStateChangeEvent(T newState, T oldState, bool hasOldState);
  }
}
