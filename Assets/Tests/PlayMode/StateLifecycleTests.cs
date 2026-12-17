using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.TestTools;
using ECSReact.Core;

namespace ECSReact.Tests
{
  // ───────────────────────────── Fixtures ─────────────────────────────

  public static class LifecycleTestCounters
  {
    public static int initializeCount;
    public static int disposeCount;

    public static void Reset()
    {
      initializeCount = 0;
      disposeCount = 0;
    }
  }

  /// <summary>A state holding a native collection, using both lifecycle hooks.</summary>
  [Serializable]
  public struct LifecycleTestState : IGameState, IInitializableState, IDisposable
  {
    public int value;
    public NativeList<int> items;

    public void Initialize()
    {
      items = new NativeList<int>(4, Allocator.Persistent);
      LifecycleTestCounters.initializeCount++;
    }

    public void Dispose()
    {
      if (!items.IsCreated)
        return;
      items.Dispose();
      items = default;
      LifecycleTestCounters.disposeCount++;
    }
  }

  /// <summary>A plain state with no lifecycle hooks.</summary>
  [Serializable]
  public struct PlainLifecycleTestState : IGameState
  {
    public int value;
  }

  /// <summary>Allocates one collection, then fails, as a buggy Initialize might.</summary>
  [Serializable]
  public struct FailingInitTestState : IGameState, IInitializableState, IDisposable
  {
    public NativeList<int> first;

    public void Initialize()
    {
      first = new NativeList<int>(4, Allocator.Persistent);
      throw new InvalidOperationException("FailingInitTestState.Initialize failed on purpose");
    }

    public void Dispose()
    {
      if (!first.IsCreated)
        return;
      first.Dispose();
      first = default;
      LifecycleTestCounters.disposeCount++;
    }
  }

  /// <summary>
  /// Issue #8: states with native collections are initialized when SceneStateManager creates them
  /// and disposed when it is destroyed or the world is torn down.
  /// </summary>
  public class StateLifecycleTests
  {
    private World world;

    // Built exactly as StateRegistryGenerator emits an entry.
    private static readonly IStateInfo lifecycleInfo = new StateInfoBase
    {
      Type = typeof(LifecycleTestState),
      Name = "LifecycleTestState",
      Namespace = "ECSReact.Tests",
      CreateSingletonFunc = (em, name) => em.CreateSingleton(default(LifecycleTestState), name),
      GetComponentFunc = (em, entity) => em.GetComponentData<LifecycleTestState>(entity),
      SetComponentAction = (em, entity, data) => em.SetComponentData(entity, (LifecycleTestState)data),
      DeserializeJsonFunc = (json) => string.IsNullOrEmpty(json) ? default(LifecycleTestState) : JsonUtility.FromJson<LifecycleTestState>(json)
    };

    private static readonly IStateInfo plainInfo = new StateInfoBase
    {
      Type = typeof(PlainLifecycleTestState),
      Name = "PlainLifecycleTestState",
      Namespace = "ECSReact.Tests",
      CreateSingletonFunc = (em, name) => em.CreateSingleton(default(PlainLifecycleTestState), name),
      GetComponentFunc = (em, entity) => em.GetComponentData<PlainLifecycleTestState>(entity),
      SetComponentAction = (em, entity, data) => em.SetComponentData(entity, (PlainLifecycleTestState)data),
      DeserializeJsonFunc = (json) => string.IsNullOrEmpty(json) ? default(PlainLifecycleTestState) : JsonUtility.FromJson<PlainLifecycleTestState>(json)
    };

    private static readonly IStateInfo failingInfo = new StateInfoBase
    {
      Type = typeof(FailingInitTestState),
      Name = "FailingInitTestState",
      Namespace = "ECSReact.Tests",
      CreateSingletonFunc = (em, name) => em.CreateSingleton(default(FailingInitTestState), name),
      GetComponentFunc = (em, entity) => em.GetComponentData<FailingInitTestState>(entity),
      SetComponentAction = (em, entity, data) => em.SetComponentData(entity, (FailingInitTestState)data),
      DeserializeJsonFunc = (json) => string.IsNullOrEmpty(json) ? default(FailingInitTestState) : JsonUtility.FromJson<FailingInitTestState>(json)
    };

    [SetUp]
    public void SetUp()
    {
      LifecycleTestCounters.Reset();
      world = new World("ECSReact State Lifecycle Test World");
      world.CreateSystemManaged<StateTeardownSystem>();
    }

    [TearDown]
    public void TearDown()
    {
      if (world != null && world.IsCreated)
        world.Dispose();
      world = null;
    }

    private EntityManager em => world.EntityManager;

    [Test]
    public void CreateState_CallsInitialize_SoCollectionsAreAllocated()
    {
      var entity = StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle");

      var state = em.GetComponentData<LifecycleTestState>(entity);
      Assert.That(state.items.IsCreated, Is.True, "Initialize did not run before the state was stored");
      Assert.That(LifecycleTestCounters.initializeCount, Is.EqualTo(1));
    }

    [Test]
    public void CreateState_AppliesDefaults_ThenInitializes()
    {
      var entity = StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle", "{\"value\":7}");

      var state = em.GetComponentData<LifecycleTestState>(entity);
      Assert.That(state.value, Is.EqualTo(7), "the serialized defaults were lost");
      Assert.That(state.items.IsCreated, Is.True, "the defaults overwrote the allocated collection");
    }

    [Test]
    public void CreateState_PlainState_GetsDefaults_AndIsNotTracked()
    {
      int trackedBefore = StateLifecycle.TrackedStateCount;
      var entity = StateLifecycle.CreateState(em, plainInfo, "Plain", "{\"value\":3}");

      Assert.That(em.GetComponentData<PlainLifecycleTestState>(entity).value, Is.EqualTo(3));
      Assert.That(StateLifecycle.TrackedStateCount, Is.EqualTo(trackedBefore));
    }

    [Test]
    public void DestroyState_DisposesAndDestroysTheEntity()
    {
      var entity = StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle");

      StateLifecycle.DestroyState(em, lifecycleInfo, entity);

      Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(1));
      Assert.That(em.Exists(entity), Is.False);
    }

    [Test]
    public void DisposeState_KeepsTheEntity_AndIsSafeToRepeat()
    {
      var entity = StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle");

      StateLifecycle.DisposeState(em, lifecycleInfo, entity);
      StateLifecycle.DisposeState(em, lifecycleInfo, entity);

      Assert.That(em.Exists(entity), Is.True);
      Assert.That(em.GetComponentData<LifecycleTestState>(entity).items.IsCreated, Is.False,
        "the disposed value was not written back");
      Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(1));
    }

    [Test]
    public void WorldDispose_DisposesStatesStillAlive()
    {
      StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle");

      world.Dispose();

      Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(1),
        "StateTeardownSystem did not dispose the state when the world was torn down");
    }

    [Test]
    public void WorldDispose_AfterDestroyState_DoesNotDisposeTwice()
    {
      var entity = StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle");
      StateLifecycle.DestroyState(em, lifecycleInfo, entity);

      world.Dispose();

      Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(1));
    }

    [Test]
    public void WorldDispose_OnlyDisposesStatesOfThatWorld()
    {
      var other = new World("ECSReact State Lifecycle Other World");
      try {
        StateLifecycle.CreateState(other.EntityManager, lifecycleInfo, "Other");

        world.Dispose();
        Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(0),
          "a state from another world was disposed");
      } finally {
        // The other world has no StateTeardownSystem: free its state by hand.
        var query = other.EntityManager.CreateEntityQuery(typeof(LifecycleTestState));
        StateLifecycle.DestroyState(other.EntityManager, lifecycleInfo, query.GetSingletonEntity());
        other.Dispose();
      }
    }

    [Test]
    public void CreateState_InitializeThrows_DisposesWhatItAllocated_AndDestroysTheEntity()
    {
      int trackedBefore = StateLifecycle.TrackedStateCount;

      Assert.Throws<InvalidOperationException>(() => StateLifecycle.CreateState(em, failingInfo, "Failing"));

      Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(1),
        "the collection Initialize allocated before failing was not disposed");
      Assert.That(em.CreateEntityQuery(typeof(FailingInitTestState)).CalculateEntityCount(), Is.EqualTo(0),
        "the half-built singleton was left behind");
      Assert.That(StateLifecycle.TrackedStateCount, Is.EqualTo(trackedBefore));
    }

    [Test]
    public void DisposeState_WarnsWhenATrackedStateWasDestroyedDirectly()
    {
      var entity = StateLifecycle.CreateState(em, lifecycleInfo, "Lifecycle");
      // Keep the handle so the test can free the collection the warning is about.
      var orphan = em.GetComponentData<LifecycleTestState>(entity);
      em.DestroyEntity(entity);

      LogAssert.Expect(LogType.Warning, new Regex("destroyed without being disposed"));
      StateLifecycle.DestroyState(em, lifecycleInfo, entity);

      orphan.Dispose();
    }

    [Test]
    public void CreateStateT_InitializesTheGivenValue_AndDestroyStateT_DisposesIt()
    {
      var entity = StateLifecycle.CreateState(em, new LifecycleTestState { value = 5 }, "Lifecycle");

      var state = em.GetComponentData<LifecycleTestState>(entity);
      Assert.That(state.value, Is.EqualTo(5), "the initial value was lost");
      Assert.That(state.items.IsCreated, Is.True, "Initialize did not run");

      StateLifecycle.DestroyState<LifecycleTestState>(em, entity);

      Assert.That(LifecycleTestCounters.disposeCount, Is.EqualTo(1));
      Assert.That(em.Exists(entity), Is.False);
    }
  }

  // ─────────────────── State-change notifications across recreation ───────────────────

  /// <summary>A state whose Equals reads its collection, so comparing against a disposed one throws.</summary>
  public struct NotifyTestState : IGameState, IInitializableState, IDisposable, IEquatable<NotifyTestState>
  {
    public NativeList<int> items;

    public void Initialize() => items = new NativeList<int>(4, Allocator.Persistent);

    public void Dispose()
    {
      if (items.IsCreated)
        items.Dispose();
      items = default;
    }

    public bool Equals(NotifyTestState other)
    {
      if (items.IsCreated != other.items.IsCreated)
        return false;
      return !items.IsCreated || items.Length == other.items.Length;
    }
  }

  public class NotifyTestStateChangedEvent : UIEvent { }

  [DisableAutoCreation]
  [UpdateInGroup(typeof(UINotificationSystemGroup))]
  public partial class NotifyTestNotificationSystem : StateChangeNotificationSystem<NotifyTestState>
  {
    public static int eventCount;

    /// <summary>Set before the system is created: compare with Equals even though the state holds a collection.</summary>
    public static bool forceEquals;

    protected override bool CompareWithEquals => forceEquals || base.CompareWithEquals;

    protected override UIEvent CreateStateChangeEvent(NotifyTestState newState, NotifyTestState oldState, bool hasOldState)
    {
      eventCount++;
      return new NotifyTestStateChangedEvent();
    }
  }

  /// <summary>
  /// A destroyed and recreated state notifies again, and the notifier never compares against the
  /// disposed collections of the old state.
  /// </summary>
  public class StateChangeNotificationRecreateTests
  {
    private World world;
    private GameObject queueObject;
    private NotifyTestNotificationSystem notifier;

    [SetUp]
    public void SetUp()
    {
      NotifyTestNotificationSystem.eventCount = 0;
      // Force the Equals path, which reads the collection: comparing against the disposed state
      // of a destroyed singleton would then throw.
      NotifyTestNotificationSystem.forceEquals = true;
      world = new World("ECSReact Notification Recreate Test World");
      notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();

      // The notifier queues its events here; without an instance it logs an error.
      if (UIEventQueue.Instance == null) {
        queueObject = new GameObject("UIEventQueue (test)");
        queueObject.AddComponent<UIEventQueue>();
      }
    }

    [TearDown]
    public void TearDown()
    {
      if (world != null && world.IsCreated) {
        var query = world.EntityManager.CreateEntityQuery(typeof(NotifyTestState));
        if (query.CalculateEntityCount() == 1)
          StateLifecycle.DestroyState<NotifyTestState>(world.EntityManager, query.GetSingletonEntity());
        world.Dispose();
      }
      world = null;

      if (queueObject != null)
        UnityEngine.Object.DestroyImmediate(queueObject);
      queueObject = null;

      NotifyTestNotificationSystem.forceEquals = false;
    }

    private EntityManager em => world.EntityManager;

    [Test]
    public void Recreated_WithAnUpdateWhileMissing_NotifiesAgain()
    {
      var entity = StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      notifier.Update();

      StateLifecycle.DestroyState<NotifyTestState>(em, entity);
      notifier.Update(); // the singleton is missing: OnStopRunning

      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      Assert.DoesNotThrow(() => notifier.Update());

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(2));
    }

    [Test]
    public void Recreated_WithNoUpdateInBetween_NotifiesAgain_WithoutReadingTheDisposedState()
    {
      var entity = StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      notifier.Update();

      StateLifecycle.DestroyState<NotifyTestState>(em, entity);
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      Assert.DoesNotThrow(() => notifier.Update(),
        "the notifier compared the new state against the disposed one");

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(2));
    }

    [Test]
    public void UnchangedState_DoesNotNotifyTwice()
    {
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      notifier.Update();
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(1));
    }
  }
}
