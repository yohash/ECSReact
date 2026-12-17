namespace ECSReact.Core
{
  /// <summary>
  /// Optional interface for an <see cref="IGameState"/> that must set itself up when it is created,
  /// such as allocating NativeList / NativeHashMap fields with Allocator.Persistent.
  ///
  /// SceneStateManager calls <see cref="Initialize"/> once per state, after the inspector defaults
  /// are applied and before any system, reducer or middleware can see the state. Allocate collections
  /// here; leave fields set by the defaults alone.
  ///
  /// Pair it with <see cref="System.IDisposable"/> to free what Initialize allocated. Dispose is
  /// called when the SceneStateManager is destroyed, or when the world is torn down, whichever comes
  /// first. Make Dispose safe to call more than once: check IsCreated before disposing a collection.
  /// </summary>
  public interface IInitializableState
  {
    void Initialize();
  }
}
