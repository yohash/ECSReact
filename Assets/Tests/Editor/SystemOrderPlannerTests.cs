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

    /// <summary>A system generated in this run (or missing, with available: false).</summary>
    private static OrderedSystem S(string fullName, int order, string group = Middleware, bool available = true) =>
      new OrderedSystem { FullName = fullName, Order = order, Group = group, Available = available, Generated = available };

    /// <summary>A compiled system not regenerated in this run, with the [UpdateAfter] edges it was compiled with.</summary>
    private static OrderedSystem Compiled(string fullName, int order, params string[] existingAfter) =>
      new OrderedSystem
      {
        FullName = fullName, Order = order, Group = Middleware, Available = true, Generated = false, ExistingAfter = existingAfter
      };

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

    // ─────────────── Review of #18: chain broken across assemblies ───────────────

    [Test]
    public void MiddleTierCannotReferenceBottom_TopGetsADirectEdgeToBottom()
    {
      // Mid lives in an assembly that can't reference Bottom, so Mid -> Bottom is dropped and
      // Top -> Mid alone would leave Top unordered against Bottom.
      var plan = SystemOrderPlanner.Plan(
        new[] { S("App.Bottom_System", 0), S("Lib.Mid_System", 10), S("App.Top_System", 20) },
        canReference: (dependent, predecessor) =>
          !(dependent.FullName == "Lib.Mid_System" && predecessor.FullName == "App.Bottom_System"));

      CollectionAssert.IsEmpty(plan.PredecessorsOf("Lib.Mid_System"));
      CollectionAssert.AreEqual(new[] { "App.Bottom_System", "Lib.Mid_System" }, plan.PredecessorsOf("App.Top_System"));
      Assert.That(plan.Warnings.Count, Is.EqualTo(1), string.Join("\n", plan.Warnings));
      StringAssert.Contains("Lib.Mid_System", plan.Warnings[0]);
    }

    [Test]
    public void CompiledMiddleWithoutEdgeToBottom_TopGetsADirectEdgeToBottom()
    {
      // The reviewer's case: the Order = 10 system is compiled in a sample assembly and only runs
      // after the sample's own Order = 0 systems, not after the game's.
      var plan = SystemOrderPlanner.Plan(new[]
      {
        Compiled("Sample.Zero_System", 0),
        S("Game.Zero_System", 0),
        Compiled("Sample.Ten_System", 10, "Sample.Zero_System"),
        S("Game.Twenty_System", 20),
      });

      CollectionAssert.AreEqual(new[] { "Game.Zero_System", "Sample.Ten_System" }, plan.PredecessorsOf("Game.Twenty_System"),
        "Sample.Zero_System is reachable through Sample.Ten_System; Game.Zero_System is not");
    }

    [Test]
    public void CompiledMiddleWithEdgeToBottom_NoRedundantEdge()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Zero_System", 0),
        Compiled("A.Ten_System", 10, "A.Zero_System"),
        S("A.Twenty_System", 20),
      });

      CollectionAssert.AreEqual(new[] { "A.Ten_System" }, plan.PredecessorsOf("A.Twenty_System"));
      CollectionAssert.IsEmpty(plan.Warnings);
    }

    [Test]
    public void SystemsNotGenerated_GetNoPlannedEdges()
    {
      var plan = SystemOrderPlanner.Plan(new[] { S("A.Zero_System", 0), Compiled("A.Ten_System", 10) });

      CollectionAssert.IsEmpty(plan.PredecessorsOf("A.Ten_System"),
        "only files written in this run get attributes");
    }

    // ─────────────── Review of #18: stale files after an Order change ───────────────

    [Test]
    public void OrderChangedAndOnlyOneNamespaceRegenerated_NoCycleIsEmitted()
    {
      // Generation 1: Ten after X, Z; Twenty after Ten. Then X moves from 0 to 30 and only X is
      // regenerated. "X after Twenty" would close X -> Twenty -> Ten -> X.
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.X_System", 30),
        Compiled("A.Z_System", 0),
        Compiled("B.Ten_System", 10, "A.X_System", "A.Z_System"),
        Compiled("C.Twenty_System", 20, "B.Ten_System"),
      });

      var after = plan.PredecessorsOf("A.X_System");
      Assert.That(after, Has.No.Member("C.Twenty_System"));
      Assert.That(after, Has.No.Member("B.Ten_System"));
      CollectionAssert.AreEqual(new[] { "A.Z_System" }, after);

      Assert.That(plan.Warnings.Any(w => w.Contains("B.Ten_System") && w.Contains("out of date")),
        "the stale system must be named: " + string.Join("\n", plan.Warnings));
      Assert.That(plan.Warnings.Any(w => w.Contains("cycle")),
        "the skipped edges must be reported: " + string.Join("\n", plan.Warnings));
    }

    [Test]
    public void StaleEdge_ToEqualOrder_IsReported()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Other_System", 10),
        Compiled("A.Kept_System", 10, "A.Other_System"),
      });

      Assert.That(plan.Warnings.Count(w => w.Contains("A.Kept_System") && w.Contains("out of date")), Is.EqualTo(1));
    }

    [Test]
    public void KeptSystemMissingAnEdgeToALowerOrder_IsReported()
    {
      // B.Mid was compiled before A.Zero existed, or before its Order was raised to 15.
      var plan = SystemOrderPlanner.Plan(new[] { S("A.Zero_System", 0), Compiled("B.Mid_System", 15) });

      Assert.That(plan.Warnings.Count(w => w.Contains("B.Mid_System") && w.Contains("out of date") && w.Contains("A.Zero_System")),
        Is.EqualTo(1), string.Join("\n", plan.Warnings));
    }

    [Test]
    public void KeptSystemThatCannotReferenceTheLowerSystem_IsNotReported()
    {
      var plan = SystemOrderPlanner.Plan(
        new[] { S("App.Zero_System", 0), Compiled("Lib.Mid_System", 15) },
        canReference: (dependent, predecessor) => dependent.FullName != "Lib.Mid_System");

      Assert.That(plan.Warnings, Has.None.Contains("Lib.Mid_System"));
    }

    [Test]
    public void UpToDateCompiledEdges_AreNotReported()
    {
      var plan = SystemOrderPlanner.Plan(new[]
      {
        S("A.Zero_System", 0),
        Compiled("A.Ten_System", 10, "A.Zero_System"),
        S("A.Twenty_System", 20),
      });

      CollectionAssert.IsEmpty(plan.Warnings);
    }

    [Test]
    public void PlannedEdges_NeverFormACycle()
    {
      var systems = new[]
      {
        S("A.A_System", 0), S("A.B_System", 5), S("B.C_System", 5), S("A.D_System", 10),
        Compiled("C.E_System", 10, "A.D_System"), S("A.F_System", 20),
      };
      var plan = SystemOrderPlanner.Plan(systems);

      var edges = new Dictionary<string, List<string>>();
      foreach (var s in systems)
        edges[s.FullName] = new List<string>(s.Generated ? plan.PredecessorsOf(s.FullName) : s.ExistingAfter ?? new string[0]);

      foreach (var start in edges.Keys) {
        var seen = new HashSet<string>();
        var stack = new Stack<string>(edges[start]);
        while (stack.Count > 0) {
          var n = stack.Pop();
          Assert.AreNotEqual(start, n, $"cycle through {start}");
          if (seen.Add(n) && edges.TryGetValue(n, out var next))
            foreach (var t in next) stack.Push(t);
        }
      }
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
