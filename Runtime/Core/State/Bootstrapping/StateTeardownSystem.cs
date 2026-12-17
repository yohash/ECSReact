using Unity.Entities;

namespace ECSReact.Core
{
  /// <summary>
  /// Disposes state singletons when their world is torn down (e.g. exiting Play Mode), in case
  /// the world goes before the SceneStateManager that created them. Without this, native
  /// collections allocated in <see cref="IInitializableState.Initialize"/> would leak on every
  /// Play Mode cycle.
  ///
  /// The system never updates: all of its work happens in OnDestroy, which runs while the world's
  /// entities still exist.
  /// </summary>
  [UpdateInGroup(typeof(InitializationSystemGroup))]
  public partial class StateTeardownSystem : SystemBase
  {
    protected override void OnCreate()
    {
      base.OnCreate();
      Enabled = false;
    }

    protected override void OnUpdate() { }

    protected override void OnDestroy()
    {
      StateLifecycle.DisposeAllInWorld(World);
      base.OnDestroy();
    }
  }
}
