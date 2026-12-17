using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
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
  }
}
