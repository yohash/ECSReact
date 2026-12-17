using System;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using UnityEngine;
using ECSReact.Core;

namespace ECSReact.Tests
{
  // ───────────────────────────── Fixtures ─────────────────────────────

  /// <summary>A plain state: its Equals is trusted for change detection.</summary>
  public struct PlainNotifyTestState : IGameState, IEquatable<PlainNotifyTestState>
  {
    public int value;
    public bool Equals(PlainNotifyTestState other) => value == other.value;
  }

  public class PlainNotifyTestStateChangedEvent : UIEvent { }

  [DisableAutoCreation]
  [UpdateInGroup(typeof(UINotificationSystemGroup))]
  public partial class PlainNotifyTestNotificationSystem : StateChangeNotificationSystem<PlainNotifyTestState>
  {
    public static int eventCount;

    protected override UIEvent CreateStateChangeEvent(
      PlainNotifyTestState newState, PlainNotifyTestState oldState, bool hasOldState)
    {
      eventCount++;
      return new PlainNotifyTestStateChangedEvent();
    }
  }

  /// <summary>
  /// A collection state written before 0.5.0: it holds a NativeList but implements no lifecycle
  /// interface, so only the field scan identifies it.
  /// </summary>
  public struct LegacyCollectionTestState : IGameState, IEquatable<LegacyCollectionTestState>
  {
    public NativeList<int> items;

    public bool Equals(LegacyCollectionTestState other)
    {
      if (items.IsCreated != other.items.IsCreated)
        return false;
      return !items.IsCreated || items.Length == other.items.Length;
    }
  }

  public class LegacyCollectionTestStateChangedEvent : UIEvent { }

  [DisableAutoCreation]
  [UpdateInGroup(typeof(UINotificationSystemGroup))]
  public partial class LegacyCollectionTestNotificationSystem : StateChangeNotificationSystem<LegacyCollectionTestState>
  {
    public static int eventCount;

    protected override UIEvent CreateStateChangeEvent(
      LegacyCollectionTestState newState, LegacyCollectionTestState oldState, bool hasOldState)
    {
      eventCount++;
      return new LegacyCollectionTestStateChangedEvent();
    }
  }

  [DisableAutoCreation]
  public partial class LegacyCollectionTestWriterSystem : SystemBase
  {
    protected override void OnUpdate()
    {
      SystemAPI.GetSingletonRW<LegacyCollectionTestState>().ValueRW.items.Add(1);
    }
  }

  // Types for the StateTypeTraits field scan.
  public struct NestedHandleHolder { public NativeHashMap<int, int> map; }
  public struct NestedCollectionTraitState : IGameState { public int value; public NestedHandleHolder inner; }
  public struct UnsafeCollectionTraitState : IGameState { public UnsafeList<int> list; }
  public struct BlobRefTraitState : IGameState { public BlobAssetReference<int> blob; public int value; }
  public struct ValueOnlyTraitState : IGameState { public Entity entity; public FixedString64Bytes name; public int count; }

  /// <summary>
  /// Writes NotifyTestState the way a generated reducer does: write access through
  /// SystemAPI.GetSingletonRW, whether or not it then changes anything.
  /// </summary>
  [DisableAutoCreation]
  public partial class NotifyTestWriterSystem : SystemBase
  {
    public bool addItem;

    protected override void OnUpdate()
    {
      var state = SystemAPI.GetSingletonRW<NotifyTestState>();
      if (addItem)
        state.ValueRW.items.Add(1);
    }
  }

  /// <summary>Writes PlainNotifyTestState through SystemAPI.GetSingletonRW, as a reducer would.</summary>
  [DisableAutoCreation]
  public partial class PlainNotifyTestWriterSystem : SystemBase
  {
    public int value;

    protected override void OnUpdate()
    {
      SystemAPI.GetSingletonRW<PlainNotifyTestState>().ValueRW.value = value;
    }
  }

  /// <summary>
  /// Issue #25: a state is only compared when something wrote it, and a state holding native
  /// collections notifies on every write, because Equals can't see changes inside a collection
  /// shared with the notifier's copy.
  /// </summary>
  public class StateChangeDetectionTests
  {
    private World world;
    private GameObject queueObject;

    [SetUp]
    public void SetUp()
    {
      NotifyTestNotificationSystem.eventCount = 0;
      NotifyTestNotificationSystem.forceEquals = false;
      PlainNotifyTestNotificationSystem.eventCount = 0;
      LegacyCollectionTestNotificationSystem.eventCount = 0;
      world = new World("ECSReact Change Detection Test World");

      // The notifiers queue their events here; without an instance it logs an error.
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
    }

    private EntityManager em => world.EntityManager;

    // ── States holding native collections ──

    [Test]
    public void CollectionState_ContentChangedThroughWriteAccess_Notifies()
    {
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      var notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();
      var writer = world.CreateSystemManaged<NotifyTestWriterSystem>();

      notifier.Update();
      writer.addItem = true;
      writer.Update();
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(2),
        "a change inside the state's collection was not detected");
    }

    [Test]
    public void CollectionState_ChangedTwice_NotifiesEachTime()
    {
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      var notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();
      var writer = world.CreateSystemManaged<NotifyTestWriterSystem>();
      writer.addItem = true;

      notifier.Update();
      writer.Update();
      notifier.Update();
      writer.Update();
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(3));
    }

    [Test]
    public void CollectionState_NotWritten_DoesNotNotify()
    {
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      var notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();

      notifier.Update();
      notifier.Update();
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(1));
    }

    [Test]
    public void CollectionState_ReadOnlyAccess_DoesNotNotify()
    {
      var entity = StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      var notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();

      notifier.Update();
      em.GetComponentData<NotifyTestState>(entity);
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(1));
    }

    [Test]
    public void CollectionState_NoOpWrite_StillNotifies()
    {
      // Documented over-notification: for a collection state, any write counts as a change.
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      var notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();
      var writer = world.CreateSystemManaged<NotifyTestWriterSystem>();

      notifier.Update();
      writer.addItem = false;
      writer.Update();
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(2));
    }

    [Test]
    public void CollectionState_ForcedEquals_MissesContentChange()
    {
      // Why collection states don't trust Equals (#25): the notifier's copy shares the list with
      // the live state, so Equals compares the list with itself.
      NotifyTestNotificationSystem.forceEquals = true;
      StateLifecycle.CreateState(em, default(NotifyTestState), "Notify");
      var notifier = world.CreateSystemManaged<NotifyTestNotificationSystem>();
      var writer = world.CreateSystemManaged<NotifyTestWriterSystem>();

      notifier.Update();
      writer.addItem = true;
      writer.Update();
      notifier.Update();

      Assert.That(NotifyTestNotificationSystem.eventCount, Is.EqualTo(1));
    }

    [Test]
    public void CollectionStateWithoutLifecycleInterfaces_ContentChanged_Notifies()
    {
      // The pre-0.5.0 pattern: a NativeList field, no IInitializableState / IDisposable.
      var entity = em.CreateSingleton(
        new LegacyCollectionTestState { items = new NativeList<int>(4, Allocator.Persistent) }, "Legacy");
      try {
        var notifier = world.CreateSystemManaged<LegacyCollectionTestNotificationSystem>();
        var writer = world.CreateSystemManaged<LegacyCollectionTestWriterSystem>();

        notifier.Update();
        writer.Update();
        notifier.Update();

        Assert.That(LegacyCollectionTestNotificationSystem.eventCount, Is.EqualTo(2),
          "a state found to hold a native container by the field scan still went through Equals");
      } finally {
        em.GetComponentData<LegacyCollectionTestState>(entity).items.Dispose();
      }
    }

    // ── StateTypeTraits field scan ──

    [Test]
    public void HoldsNativeContainers_DetectsHandleFields()
    {
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(NotifyTestState)), Is.True, "NativeList");
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(LegacyCollectionTestState)), Is.True, "NativeList, no lifecycle interfaces");
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(NestedCollectionTraitState)), Is.True, "NativeHashMap in a nested struct");
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(UnsafeCollectionTraitState)), Is.True, "UnsafeList");
    }

    [Test]
    public void HoldsNativeContainers_IgnoresValuesAndBlobs()
    {
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(PlainNotifyTestState)), Is.False, "int");
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(ValueOnlyTraitState)), Is.False, "Entity, FixedString, int");
      Assert.That(StateTypeTraits.HoldsNativeContainers(typeof(BlobRefTraitState)), Is.False, "BlobAssetReference is immutable");
    }

    // ── Plain states ──

    [Test]
    public void PlainState_ValueChanged_Notifies()
    {
      StateLifecycle.CreateState(em, new PlainNotifyTestState { value = 1 }, "Plain");
      var notifier = world.CreateSystemManaged<PlainNotifyTestNotificationSystem>();
      var writer = world.CreateSystemManaged<PlainNotifyTestWriterSystem>();

      notifier.Update();
      writer.value = 2;
      writer.Update();
      notifier.Update();

      Assert.That(PlainNotifyTestNotificationSystem.eventCount, Is.EqualTo(2));
    }

    [Test]
    public void PlainState_NoOpWrite_DoesNotNotify()
    {
      StateLifecycle.CreateState(em, new PlainNotifyTestState { value = 1 }, "Plain");
      var notifier = world.CreateSystemManaged<PlainNotifyTestNotificationSystem>();
      var writer = world.CreateSystemManaged<PlainNotifyTestWriterSystem>();

      notifier.Update();
      writer.value = 1;
      writer.Update();
      notifier.Update();

      Assert.That(PlainNotifyTestNotificationSystem.eventCount, Is.EqualTo(1),
        "Equals should filter out a write that changed nothing");
    }

    [Test]
    public void PlainState_NotWritten_DoesNotNotify()
    {
      StateLifecycle.CreateState(em, new PlainNotifyTestState { value = 1 }, "Plain");
      var notifier = world.CreateSystemManaged<PlainNotifyTestNotificationSystem>();

      notifier.Update();
      notifier.Update();

      Assert.That(PlainNotifyTestNotificationSystem.eventCount, Is.EqualTo(1));
    }
  }
}
