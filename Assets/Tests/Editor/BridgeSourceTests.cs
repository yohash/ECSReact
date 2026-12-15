using System;
using System.IO;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using ECSReact.Editor.CodeGeneration;

namespace ECSReact.Tests.Editor
{
  /// <summary>
  /// Issue #14: bridges are unchanged from 0.3.0 whatever their Order; the [UpdateAfter] attributes
  /// go into one ordering file per namespace. The golden files are the BattleSystem sample's
  /// committed generated code.
  /// </summary>
  public class BridgeSourceTests
  {
    private const string SampleNamespace = "ECSReact.Samples.BattleSystem";

    private static readonly string SampleGeneratedFolder = Path.Combine(
      Application.dataPath, "ECSReact", "Samples~", "BattleSystemDemo", "_Generated",
      "ECSReact", "Samples", "BattleSystem", "Generated");

    private static string Golden(string systemName)
    {
      string path = Path.Combine(SampleGeneratedFolder, systemName + ".cs");
      if (!File.Exists(path))
        Assert.Ignore($"Golden file not found (tests must run in the ECSReact development project): {path}");
      return Normalize(File.ReadAllText(path));
    }

    private static string Normalize(string source) => source.Replace("\r\n", "\n");

    private static ReducerInfo Reducer(string name, string state, string action, bool fixedLane = false, bool disableBurst = false) =>
      new ReducerInfo
      {
        structName = name,
        namespaceName = SampleNamespace,
        stateType = state,
        stateNamespaceName = SampleNamespace,
        actionType = action,
        actionNamespaceName = SampleNamespace,
        disableBurst = disableBurst,
        isFixedLane = fixedLane,
        systemName = name + "_System",
        shouldGenerate = true
      };

    private static MiddlewareInfo Middleware(string name, string action, int order = 0, bool disableBurst = false, bool fixedLane = false) =>
      new MiddlewareInfo
      {
        structName = name,
        namespaceName = SampleNamespace,
        actionType = action,
        actionNamespaceName = SampleNamespace,
        disableBurst = disableBurst,
        order = order,
        isFixedLane = fixedLane,
        systemName = name + "_System",
        shouldGenerate = true
      };

    // ─────────────── Order = 0: output unchanged ───────────────

    [Test]
    public void Reducer_WithoutPredecessors_MatchesCommittedOutput()
    {
      string source = ISystemBridgeGenerator.BuildReducerSource(
        Reducer("TurnOrderReducer", "BattleState", "InitializeTurnOrderAction"), true);

      Assert.AreEqual(Golden("TurnOrderReducer_System"), Normalize(source));
    }

    [Test]
    public void FixedLaneReducer_WithoutPredecessors_MatchesCommittedOutput()
    {
      string source = ISystemBridgeGenerator.BuildReducerSource(
        Reducer("TurnClockReducer", "BattleState", "TurnClockTickAction", fixedLane: true), true);

      Assert.AreEqual(Golden("TurnClockReducer_System"), Normalize(source));
    }

    [Test]
    public void Middleware_WithoutPredecessors_MatchesCommittedOutput()
    {
      string source = ISystemBridgeGenerator.BuildMiddlewareSource(
        Middleware("NextTurnMiddleware", "ReadyForNextTurn"), true);

      Assert.AreEqual(Golden("NextTurnMiddleware_System"), Normalize(source));
    }

    [Test]
    public void Bridges_NeverCarryOrdering()
    {
      string reducer = ISystemBridgeGenerator.BuildReducerSource(Reducer("R", "S", "A"), true);
      string middleware = ISystemBridgeGenerator.BuildMiddlewareSource(Middleware("M", "A", order: 20), false);

      StringAssert.DoesNotContain("UpdateAfter", reducer);
      StringAssert.DoesNotContain("UpdateAfter", middleware);
    }

    // ─────────────── Order != 0: bridges unchanged, ordering file ───────────────

    [Test]
    public void Order10And20Middleware_BridgesMatchCommittedOutput()
    {
      Assert.AreEqual(Golden("AddCharacterMiddleware_System"), Normalize(ISystemBridgeGenerator.BuildMiddlewareSource(
        Middleware("AddCharacterMiddleware", "AddCharacterAction", order: 10, disableBurst: true), true)));
      Assert.AreEqual(Golden("AttackEnrichmentMiddleware_System"), Normalize(ISystemBridgeGenerator.BuildMiddlewareSource(
        Middleware("AttackEnrichmentMiddleware", "AttackAction", order: 20), true)));
    }

    [Test]
    public void OrderingFile_MatchesCommittedOutput()
    {
      var entries = new[]
      {
        // Deliberately out of order: the builder sorts by group, Order, name and predecessor.
        new OrderingEntry
        {
          SystemName = "AttackEnrichmentMiddleware_System", LogicType = SampleNamespace + ".AttackEnrichmentMiddleware",
          Group = BridgeSystemDiscovery.MiddlewareGroup, Order = 20,
          After = new[] { SampleNamespace + ".AddCharacterMiddleware_System" }
        },
        new OrderingEntry
        {
          SystemName = "AddCharacterMiddleware_System", LogicType = SampleNamespace + ".AddCharacterMiddleware",
          Group = BridgeSystemDiscovery.MiddlewareGroup, Order = 10,
          After = new[]
          {
            SampleNamespace + ".TurnChangeLoggingMiddleware_System",
            SampleNamespace + ".ActionSelectionLoggingMiddleware_System",
            SampleNamespace + ".AttackLoggingMiddleware_System",
            SampleNamespace + ".EndBattleMiddleware_System",
            SampleNamespace + ".EnemyTurnDetectionMiddleware_System",
            SampleNamespace + ".NextTurnMiddleware_System",
            SampleNamespace + ".SaveBattleMiddleware_System",
          }
        },
      };

      Assert.AreEqual(Golden(ISystemBridgeGenerator.OrderingFileName),
        Normalize(ISystemBridgeGenerator.BuildOrderingSource(SampleNamespace, entries)));
    }

    [Test]
    public void OrderingFile_DeclaresGlobalQualifiedPartials()
    {
      string source = Normalize(ISystemBridgeGenerator.BuildOrderingSource("Mine", new[]
      {
        new OrderingEntry
        {
          SystemName = "R_System", LogicType = "Mine.R", Group = BridgeSystemDiscovery.FixedReducerGroup, Order = 3,
          After = new[] { "Other.Namespace.Low_System", "Mine.Low_System" }
        },
      }));

      string expected =
        "  // FixedReducerSystemGroup, Order = 3\n" +
        "  [UpdateAfter(typeof(global::Mine.Low_System))]\n" +
        "  [UpdateAfter(typeof(global::Other.Namespace.Low_System))]\n" +
        "  public partial struct R_System\n" +
        "  {\n" +
        "    private static void RequiresLogic(global::Mine.R logic) { }\n" +
        "  }\n";
      StringAssert.Contains(expected, source);
      StringAssert.Contains("namespace Mine\n", source);
    }

    [Test]
    public void OrderingPartial_NamesTheLogicStruct_SoARemovedSystemFailsToCompile()
    {
      // Without a member naming the [Reducer] / [Middleware] struct, a partial left behind after
      // the struct and its bridge are deleted compiles as a new empty struct, and [UpdateAfter]
      // attributes pointing at it bind to a type that isn't a system (review of #18).
      string source = Normalize(ISystemBridgeGenerator.BuildOrderingSource("Mine", new[]
      {
        new OrderingEntry
        {
          SystemName = "Foo_System", LogicType = "Mine.Foo", Group = BridgeSystemDiscovery.MiddlewareGroup, Order = 10,
          After = new[] { "Mine.Low_System" }
        },
      }));

      StringAssert.Contains("global::Mine.Foo", source);
      StringAssert.DoesNotContain("public partial struct Foo_System { }", source);
    }

    // ─────────────── Orphaned ordering files ───────────────

    private static string OrderingFileFor(string ns) => ISystemBridgeGenerator.BuildOrderingSource(ns, new[]
    {
      new OrderingEntry
      {
        SystemName = "Foo_System", LogicType = ns + ".Foo", Group = BridgeSystemDiscovery.MiddlewareGroup, Order = 10,
        After = new[] { ns + ".Low_System" }
      },
    });

    [Test]
    public void DeclaredNamespace_IsReadFromTheGeneratedFile()
    {
      Assert.AreEqual("Verify14.B", ISystemBridgeGenerator.DeclaredNamespace(OrderingFileFor("Verify14.B")));
      Assert.IsNull(ISystemBridgeGenerator.DeclaredNamespace("// no namespace here\n"));
    }

    [Test]
    public void OrderingFile_WhoseNamespaceStillHasSystems_IsNotOrphaned_WhereverItLives()
    {
      // Review of #18: matching by path deleted live files when the output path was a parent of
      // the folder they were generated into. Matching by declared namespace doesn't.
      var withSystems = new HashSet<string> { "Verify14.A", "Verify14.B" };
      Assert.IsFalse(ISystemBridgeGenerator.IsOrphanedOrderingSource(OrderingFileFor("Verify14.B"), withSystems));
    }

    [Test]
    public void OrderingFile_WhoseNamespaceHasNoSystems_IsOrphaned()
    {
      var withSystems = new HashSet<string> { "Verify14.A" };
      Assert.IsTrue(ISystemBridgeGenerator.IsOrphanedOrderingSource(OrderingFileFor("Verify14.B"), withSystems));
    }

    [Test]
    public void FilesNotWrittenByTheGenerator_AreNeverOrphaned()
    {
      var none = new HashSet<string>();
      Assert.IsFalse(ISystemBridgeGenerator.IsOrphanedOrderingSource("namespace Mine { }\n", none));
      Assert.IsFalse(ISystemBridgeGenerator.IsOrphanedOrderingSource("", none));
      Assert.IsFalse(ISystemBridgeGenerator.IsOrphanedOrderingSource(
        "// Generated by ECSReact ISystem Bridge Generator\n// no namespace\n", none));
    }

    // ─────────────── Lanes and groups ───────────────

    [Test]
    public void GroupOf_FollowsTheLane()
    {
      Assert.AreEqual(BridgeSystemDiscovery.ReducerGroup, BridgeSystemDiscovery.GroupOf(Reducer("R", "S", "A")));
      Assert.AreEqual(BridgeSystemDiscovery.FixedReducerGroup, BridgeSystemDiscovery.GroupOf(Reducer("R", "S", "A", fixedLane: true)));
      Assert.AreEqual(BridgeSystemDiscovery.MiddlewareGroup, BridgeSystemDiscovery.GroupOf(Middleware("M", "A")));
      Assert.AreEqual(BridgeSystemDiscovery.FixedMiddlewareGroup, BridgeSystemDiscovery.GroupOf(Middleware("M", "A", fixedLane: true)));
    }

    // ─────────────── Logic struct names (#20) ───────────────

    [Test]
    public void LogicTypeName_OfAGlobalNamespaceStruct_HasNoNamespace()
    {
      // Discovery files a global-namespace struct under "Global", and its bridge is generated
      // into `namespace Global`, but the struct itself is `global::GlobalNamespaceLogic`.
      var info = Middleware("GlobalNamespaceLogic", "A");
      info.structType = typeof(GlobalNamespaceLogic);
      info.namespaceName = "Global";

      Assert.AreEqual("GlobalNamespaceLogic", BridgeSystemDiscovery.LogicTypeName(info));
      Assert.AreEqual("Global.GlobalNamespaceLogic_System", BridgeSystemDiscovery.SystemFullName(info));
    }

    [Test]
    public void LogicTypeName_OfANamespacedStruct_IsItsFullName()
    {
      var info = Middleware("NamespacedLogic", "A");
      info.structType = typeof(NamespacedLogic);
      info.namespaceName = typeof(NamespacedLogic).Namespace;

      Assert.AreEqual("ECSReact.Tests.Editor.NamespacedLogic", BridgeSystemDiscovery.LogicTypeName(info));
    }

    [Test]
    public void LogicTypeName_WithoutAType_FallsBackToTheNamespace()
    {
      Assert.AreEqual(SampleNamespace + ".TurnOrderReducer",
        BridgeSystemDiscovery.LogicTypeName(Reducer("TurnOrderReducer", "BattleState", "InitializeTurnOrderAction")));
    }

    [Test]
    public void OrderingFile_ForAGlobalNamespaceStruct_NamesItAtTheGlobalRoot()
    {
      var info = Middleware("GlobalNamespaceLogic", "A", order: 10);
      info.structType = typeof(GlobalNamespaceLogic);
      info.namespaceName = "Global";

      string source = Normalize(ISystemBridgeGenerator.BuildOrderingSource("Global", new[]
      {
        new OrderingEntry
        {
          SystemName = info.systemName, LogicType = BridgeSystemDiscovery.LogicTypeName(info),
          Group = BridgeSystemDiscovery.MiddlewareGroup, Order = 10, After = new[] { "Mine.Low_System" }
        },
      }));

      StringAssert.Contains("    private static void RequiresLogic(global::GlobalNamespaceLogic logic) { }\n", source);
      StringAssert.DoesNotContain("global::Global.GlobalNamespaceLogic", source);
    }

    [Test]
    public void SystemFullName_MatchesTheGeneratedNamespace()
    {
      Assert.AreEqual("ECSReact.Samples.BattleSystem.TurnOrderReducer_System",
        BridgeSystemDiscovery.SystemFullName(Reducer("TurnOrderReducer", "BattleState", "InitializeTurnOrderAction")));
    }
  }

  /// <summary>Plain struct (no [Middleware], so never generated) whose full name the tests check.</summary>
  internal struct NamespacedLogic { }
}

/// <summary>
/// Plain struct in the global namespace (no [Middleware], so never generated): the case in #20.
/// </summary>
internal struct GlobalNamespaceLogic { }
