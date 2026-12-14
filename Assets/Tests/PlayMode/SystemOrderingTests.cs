using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using ECSReact.Core;

// Issue #14 fixtures, in the shape ISystemBridgeGenerator emits for [Middleware(Order = ...)] /
// [Reducer(Order = ...)]: each bridge carries only [UpdateInGroup], and a separate partial
// declaration (as in SystemOrdering.Generated.cs) carries the global::-qualified [UpdateAfter]
// attributes. This checks that Entities merges attributes across the partial declarations.
// Names are chosen so that sorting by name would give the wrong order, and one Order = 0 system
// lives in another namespace. Every system is [DisableAutoCreation] so it only runs in the test world.
namespace ECSReact.Tests.OrderingOther
{
  /// <summary>Order = 0, frame-lane middleware, in another namespace.</summary>
  [DisableAutoCreation]
  [UpdateInGroup(typeof(MiddlewareSystemGroup))]
  public partial struct ZzzOrderZeroMiddleware_System : ISystem
  {
    public void OnUpdate(ref SystemState state) => ECSReact.Tests.OrderingLog.Record(nameof(ZzzOrderZeroMiddleware_System));
  }
}

namespace ECSReact.Tests
{
  /// <summary>Records the order in which the ordering fixtures update. Reset per test.</summary>
  public static class OrderingLog
  {
    public static readonly List<string> Updates = new List<string>();
    public static void Record(string system) => Updates.Add(system);
  }

  // ─────────────── Frame lane: MiddlewareSystemGroup, Order 0 / 10 / 20 ───────────────

  /// <summary>Order = 0.</summary>
  [DisableAutoCreation]
  [UpdateInGroup(typeof(MiddlewareSystemGroup))]
  public partial struct MmmOrderZeroMiddleware_System : ISystem
  {
    public void OnUpdate(ref SystemState state) => OrderingLog.Record(nameof(MmmOrderZeroMiddleware_System));
  }

  /// <summary>Order = 10: after every Order = 0 system, in both namespaces (see the ordering partials below).</summary>
  [DisableAutoCreation]
  [UpdateInGroup(typeof(MiddlewareSystemGroup))]
  public partial struct BbbOrderTenMiddleware_System : ISystem
  {
    public void OnUpdate(ref SystemState state) => OrderingLog.Record(nameof(BbbOrderTenMiddleware_System));
  }

  /// <summary>Order = 20: after the Order = 10 tier only.</summary>
  [DisableAutoCreation]
  [UpdateInGroup(typeof(MiddlewareSystemGroup))]
  public partial struct AaaOrderTwentyMiddleware_System : ISystem
  {
    public void OnUpdate(ref SystemState state) => OrderingLog.Record(nameof(AaaOrderTwentyMiddleware_System));
  }

  // ─────────────── Fixed lane: FixedReducerSystemGroup, Order 0 / 5 ───────────────

  /// <summary>Order = 0, fixed-lane reducer.</summary>
  [DisableAutoCreation]
  [UpdateInGroup(typeof(FixedReducerSystemGroup))]
  public partial struct ZzzOrderZeroFixedReducer_System : ISystem
  {
    public void OnUpdate(ref SystemState state) => OrderingLog.Record(nameof(ZzzOrderZeroFixedReducer_System));
  }

  /// <summary>Order = 5, fixed-lane reducer.</summary>
  [DisableAutoCreation]
  [UpdateInGroup(typeof(FixedReducerSystemGroup))]
  public partial struct AaaOrderFiveFixedReducer_System : ISystem
  {
    public void OnUpdate(ref SystemState state) => OrderingLog.Record(nameof(AaaOrderFiveFixedReducer_System));
  }

  // ───────────── Ordering partials, as in SystemOrdering.Generated.cs ─────────────

  // MiddlewareSystemGroup, Order = 10
  [UpdateAfter(typeof(global::ECSReact.Tests.MmmOrderZeroMiddleware_System))]
  [UpdateAfter(typeof(global::ECSReact.Tests.OrderingOther.ZzzOrderZeroMiddleware_System))]
  public partial struct BbbOrderTenMiddleware_System { }

  // MiddlewareSystemGroup, Order = 20
  [UpdateAfter(typeof(global::ECSReact.Tests.BbbOrderTenMiddleware_System))]
  public partial struct AaaOrderTwentyMiddleware_System { }

  // FixedReducerSystemGroup, Order = 5
  [UpdateAfter(typeof(global::ECSReact.Tests.ZzzOrderZeroFixedReducer_System))]
  public partial struct AaaOrderFiveFixedReducer_System { }

  /// <summary>
  /// Issue #14: the [UpdateAfter] attributes ISystemBridgeGenerator emits from Order values make
  /// Entities run lower Order values first, across namespaces, in both lanes.
  /// </summary>
  public class SystemOrderingTests
  {
    private static readonly Type[] PipelineTypes =
    {
      typeof(BeginInitializationEntityCommandBufferSystem),
      // FixedStepSimulationSystemGroup is [UpdateAfter] this system; without it Entities logs
      // "Ignoring invalid [UpdateAfter]" for every world these tests create.
      typeof(BeginSimulationEntityCommandBufferSystem),
      typeof(FixedStepSimulationSystemGroup),
      typeof(EndFixedStepSimulationEntityCommandBufferSystem),

      typeof(ECSActionDispatcherInitSystem),
      typeof(JobActionCollectorSystem),
      typeof(MiddlewareSystemGroup),
      typeof(ReducerSystemGroup),
      typeof(ActionCleanupSystemGroup),
      typeof(ActionCleanupSystem),

      typeof(FixedActionSystemGroup),
      typeof(FixedActionCommandBufferSystem),
      typeof(FixedMiddlewareSystemGroup),
      typeof(FixedReducerSystemGroup),
      typeof(FixedActionCleanupSystem),
    };

    // Listed highest Order first, so creation order cannot produce the expected update order.
    private static readonly Type[] FixtureTypes =
    {
      typeof(AaaOrderTwentyMiddleware_System),
      typeof(BbbOrderTenMiddleware_System),
      typeof(MmmOrderZeroMiddleware_System),
      typeof(ECSReact.Tests.OrderingOther.ZzzOrderZeroMiddleware_System),
      typeof(AaaOrderFiveFixedReducer_System),
      typeof(ZzzOrderZeroFixedReducer_System),
    };

    private World world;

    [SetUp]
    public void SetUp()
    {
      OrderingLog.Updates.Clear();
      world = new World("ECSReact Ordering Test World");
      var types = new List<Type>(PipelineTypes);
      types.AddRange(FixtureTypes);
      DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, types);
    }

    [TearDown]
    public void TearDown()
    {
      if (world != null && world.IsCreated)
        world.Dispose();
      world = null;
      OrderingLog.Updates.Clear();
    }

    private List<string> UpdateOrderOf<TGroup>() where TGroup : ComponentSystemGroup
    {
      OrderingLog.Updates.Clear();
      var group = world.GetExistingSystemManaged<TGroup>();
      group.SortSystems();
      group.Update();
      return new List<string>(OrderingLog.Updates);
    }

    [Test]
    public void FrameLane_LowerOrderRunsFirst_AcrossNamespaces()
    {
      var order = UpdateOrderOf<MiddlewareSystemGroup>();

      Assert.That(order, Has.Count.EqualTo(4), "every middleware fixture should update once: " + string.Join(", ", order));

      int zeroA = order.IndexOf(nameof(MmmOrderZeroMiddleware_System));
      int zeroB = order.IndexOf(nameof(ECSReact.Tests.OrderingOther.ZzzOrderZeroMiddleware_System));
      int ten = order.IndexOf(nameof(BbbOrderTenMiddleware_System));
      int twenty = order.IndexOf(nameof(AaaOrderTwentyMiddleware_System));

      Assert.That(ten, Is.GreaterThan(zeroA), "Order = 10 must run after Order = 0 (same namespace)");
      Assert.That(ten, Is.GreaterThan(zeroB), "Order = 10 must run after Order = 0 (other namespace)");
      Assert.That(twenty, Is.GreaterThan(ten), "Order = 20 must run after Order = 10");
    }

    [Test]
    public void FixedLane_LowerOrderRunsFirst()
    {
      var order = UpdateOrderOf<FixedReducerSystemGroup>();

      int zero = order.IndexOf(nameof(ZzzOrderZeroFixedReducer_System));
      int five = order.IndexOf(nameof(AaaOrderFiveFixedReducer_System));

      Assert.That(zero, Is.GreaterThanOrEqualTo(0), "Order = 0 fixed reducer did not update");
      Assert.That(five, Is.GreaterThan(zero), "Order = 5 must run after Order = 0 in the fixed lane");
    }

    [Test]
    public void OrderedSystems_StayInTheirGroups()
    {
      // UpdateAfter must not pull a system out of its UpdateInGroup group.
      var middlewareOrder = UpdateOrderOf<MiddlewareSystemGroup>();
      var fixedOrder = UpdateOrderOf<FixedReducerSystemGroup>();

      CollectionAssert.AreEquivalent(new[]
      {
        nameof(MmmOrderZeroMiddleware_System),
        nameof(ECSReact.Tests.OrderingOther.ZzzOrderZeroMiddleware_System),
        nameof(BbbOrderTenMiddleware_System),
        nameof(AaaOrderTwentyMiddleware_System),
      }, middlewareOrder);
      CollectionAssert.AreEquivalent(new[]
      {
        nameof(ZzzOrderZeroFixedReducer_System),
        nameof(AaaOrderFiveFixedReducer_System),
      }, fixedOrder);
    }
  }
}
