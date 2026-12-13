using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ECSReact.Editor.CodeGeneration;

namespace ECSReact.Tests.Editor
{
  /// <summary>
  /// Issue #14: Order on [Reducer] / [Middleware] becomes [UpdateAfter] edges between Order tiers.
  /// </summary>
  public class SystemOrderPlannerTests
  {
    private const string Middleware = BridgeSystemDiscovery.MiddlewareGroup;
    private const string FixedMiddleware = BridgeSystemDiscovery.FixedMiddlewareGroup;
    private const string Reducers = BridgeSystemDiscovery.ReducerGroup;

    private static OrderedSystem S(string fullName, int order, string group = Middleware, bool available = true) =>
      new OrderedSystem { FullName = fullName, Order = order, Group = group, Available = available };

    [Test]
    public void AllOrderZero_EmitsNothing()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.One_System", 0), S("A.Two_System", 0), S("B.Three_System", 0, Reducers),
      });

      CollectionAssert.IsEmpty(plan.PredecessorsByFullName);
      CollectionAssert.IsEmpty(plan.Warnings);
    }

    [Test]
    public void SingleNonZeroOrder_EmitsNothing()
    {
      var plan = SystemOrderPlanner.Plan(new[] { S("A.One_System", 5), S("A.Two_System", 5) });

      CollectionAssert.IsEmpty(plan.PredecessorsByFullName);
    }

    [Test]
    public void LowestTier_GetsNoAttributes()
    {
      var plan = SystemOrderPlanner.Plan(new[] { S("A.Low_System", 0), S("A.High_System", 10) });

      CollectionAssert.IsEmpty(plan.PredecessorsOf("A.Low_System"));
      CollectionAssert.AreEqual(new[] { "A.Low_System" }, plan.PredecessorsOf("A.High_System"));
    }

    [Test]
    public void ThreeTiers_ChainToTheNextLowerTierOnly()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Zero_System", 0), S("A.Ten_System", 10), S("A.Twenty_System", 20),
      });

      CollectionAssert.AreEqual(new[] { "A.Zero_System" }, plan.PredecessorsOf("A.Ten_System"));
      CollectionAssert.AreEqual(new[] { "A.Ten_System" }, plan.PredecessorsOf("A.Twenty_System"),
        "a system must only reference the next lower tier; the rest of the order is transitive");
    }

    [Test]
    public void Tier_DependsOnEverySystemInTheLowerTier_SortedOrdinally()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("Z.Last_System", 0), S("A.First_System", 0), S("M.Mid_System", 0),
        S("A.High_System", 1), S("B.High_System", 1),
      });

      var expected = new[] { "A.First_System", "M.Mid_System", "Z.Last_System" };
      CollectionAssert.AreEqual(expected, plan.PredecessorsOf("A.High_System"));
      CollectionAssert.AreEqual(expected, plan.PredecessorsOf("B.High_System"));
    }

    [Test]
    public void SystemsInTheSameTier_AreNotOrderedAgainstEachOther()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Zero_System", 0), S("A.TenA_System", 10), S("A.TenB_System", 10),
      });

      Assert.That(plan.PredecessorsOf("A.TenA_System"), Has.No.Member("A.TenB_System"));
      Assert.That(plan.PredecessorsOf("A.TenB_System"), Has.No.Member("A.TenA_System"));
    }

    [Test]
    public void NegativeOrders_RunBeforeZero()
    {
      var plan = SystemOrderPlanner.Plan(new[] { S("A.Zero_System", 0), S("A.Early_System", -5) });

      CollectionAssert.AreEqual(new[] { "A.Early_System" }, plan.PredecessorsOf("A.Zero_System"));
      CollectionAssert.IsEmpty(plan.PredecessorsOf("A.Early_System"));
    }

    [Test]
    public void Groups_AreNeverMixed()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.FrameLow_System", 0, Middleware),
        S("A.FixedLow_System", 0, FixedMiddleware),
        S("A.ReducerLow_System", 0, Reducers),
        S("A.FrameHigh_System", 10, Middleware),
        S("A.FixedHigh_System", 10, FixedMiddleware),
        S("A.ReducerHigh_System", 10, Reducers),
      });

      CollectionAssert.AreEqual(new[] { "A.FrameLow_System" }, plan.PredecessorsOf("A.FrameHigh_System"));
      CollectionAssert.AreEqual(new[] { "A.FixedLow_System" }, plan.PredecessorsOf("A.FixedHigh_System"));
      CollectionAssert.AreEqual(new[] { "A.ReducerLow_System" }, plan.PredecessorsOf("A.ReducerHigh_System"));
    }

    [Test]
    public void OrderValuesInOtherGroups_DoNotCreateTiers()
    {
      // Only the fixed lane uses Order = 10; the frame lane is all zeros and stays untouched.
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Frame1_System", 0, Middleware),
        S("A.Frame2_System", 0, Middleware),
        S("A.Fixed_System", 10, FixedMiddleware),
      });

      CollectionAssert.IsEmpty(plan.PredecessorsByFullName);
    }

    [Test]
    public void MissingPredecessor_IsSkippedWithAWarning()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Present_System", 0), S("B.Missing_System", 0, available: false), S("A.High_System", 10),
      });

      CollectionAssert.AreEqual(new[] { "A.Present_System" }, plan.PredecessorsOf("A.High_System"));
      Assert.That(plan.Warnings.Count, Is.EqualTo(1));
      StringAssert.Contains("B.Missing_System", plan.Warnings[0]);
    }

    [Test]
    public void WholeTierMissing_FallsBackToTheNextLowerTier()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Zero_System", 0),
        S("B.TenA_System", 10, available: false),
        S("B.TenB_System", 10, available: false),
        S("A.Twenty_System", 20),
      });

      CollectionAssert.AreEqual(new[] { "A.Zero_System" }, plan.PredecessorsOf("A.Twenty_System"),
        "with every Order = 10 system missing, Order = 20 must still run after Order = 0");
      Assert.That(plan.PredecessorsOf("A.Twenty_System"), Has.No.Member("B.TenA_System"));
      Assert.That(plan.Warnings.Count, Is.EqualTo(2));
    }

    [Test]
    public void EveryLowerSystemMissing_EmitsNothing()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("B.Missing_System", 0, available: false), S("A.High_System", 10),
      });

      CollectionAssert.IsEmpty(plan.PredecessorsOf("A.High_System"));
      Assert.That(plan.Warnings.Count, Is.EqualTo(1));
    }

    [Test]
    public void MissingSystem_IsWarnedAboutOnce()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("B.Missing_System", 0, available: false),
        S("A.TenA_System", 10, available: false),
        S("A.Twenty_System", 20),
        S("A.Thirty_System", 30),
      });

      Assert.That(plan.Warnings.Count(w => w.Contains("B.Missing_System")), Is.EqualTo(1));
    }

    [Test]
    public void UnreferenceableAssembly_DropsTheEdgeWithAWarning()
    {
      var plan = SystemOrderPlanner.Plan(
        new[] { S("Other.Low_System", 0), S("Mine.Low_System", 0), S("Mine.High_System", 10) },
        canReference: (dependent, predecessor) => !predecessor.FullName.StartsWith("Other."));

      CollectionAssert.AreEqual(new[] { "Mine.Low_System" }, plan.PredecessorsOf("Mine.High_System"));
      Assert.That(plan.Warnings.Count, Is.EqualTo(1));
      StringAssert.Contains("Other.Low_System", plan.Warnings[0]);
    }

    [Test]
    public void DuplicateFullNames_AreCollapsed()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Low_System", 0), S("A.Low_System", 0), S("A.High_System", 10),
      });

      CollectionAssert.AreEqual(new[] { "A.Low_System" }, plan.PredecessorsOf("A.High_System"));
    }

    [Test]
    public void PredecessorsOf_UnknownSystem_IsEmpty()
    {
      var plan = SystemOrderPlanner.Plan(new List<OrderedSystem>());

      CollectionAssert.IsEmpty(plan.PredecessorsOf("Nope.Nothing_System"));
      CollectionAssert.IsEmpty(plan.PredecessorsOf(null));
    }
  }
}
