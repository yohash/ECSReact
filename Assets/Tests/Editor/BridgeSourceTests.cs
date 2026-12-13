using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using ECSReact.Editor.CodeGeneration;

namespace ECSReact.Tests.Editor
{
  /// <summary>
  /// Issue #14: the generated source carries [UpdateAfter] for lower Order tiers, and is unchanged
  /// when a system has no predecessors. The golden files are the BattleSystem sample's committed
  /// generated systems.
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
        Reducer("TurnOrderReducer", "BattleState", "InitializeTurnOrderAction"), Array.Empty<string>(), true);

      Assert.AreEqual(Golden("TurnOrderReducer_System"), Normalize(source));
    }

    [Test]
    public void FixedLaneReducer_WithoutPredecessors_MatchesCommittedOutput()
    {
      string source = ISystemBridgeGenerator.BuildReducerSource(
        Reducer("TurnClockReducer", "BattleState", "TurnClockTickAction", fixedLane: true), null, true);

      Assert.AreEqual(Golden("TurnClockReducer_System"), Normalize(source));
    }

    [Test]
    public void Middleware_WithoutPredecessors_MatchesCommittedOutput()
    {
      string source = ISystemBridgeGenerator.BuildMiddlewareSource(
        Middleware("NextTurnMiddleware", "ReadyForNextTurn"), Array.Empty<string>(), true);

      Assert.AreEqual(Golden("NextTurnMiddleware_System"), Normalize(source));
    }

    [Test]
    public void WithoutPredecessors_NoUpdateAfterIsEmitted()
    {
      string reducer = ISystemBridgeGenerator.BuildReducerSource(Reducer("R", "S", "A"), null, true);
      string middleware = ISystemBridgeGenerator.BuildMiddlewareSource(Middleware("M", "A"), null, false);

      StringAssert.DoesNotContain("UpdateAfter", reducer);
      StringAssert.DoesNotContain("UpdateAfter", middleware);
    }

    // ─────────────── Order != 0: the sample's ordered middleware ───────────────

    [Test]
    public void Order10Middleware_MatchesCommittedOutput()
    {
      var predecessors = new[]
      {
        SampleNamespace + ".ActionSelectionLoggingMiddleware_System",
        SampleNamespace + ".AttackLoggingMiddleware_System",
        SampleNamespace + ".EndBattleMiddleware_System",
        SampleNamespace + ".EnemyTurnDetectionMiddleware_System",
        SampleNamespace + ".NextTurnMiddleware_System",
        SampleNamespace + ".SaveBattleMiddleware_System",
        SampleNamespace + ".TurnChangeLoggingMiddleware_System",
      };

      string source = ISystemBridgeGenerator.BuildMiddlewareSource(
        Middleware("AddCharacterMiddleware", "AddCharacterAction", order: 10, disableBurst: true), predecessors, true);

      Assert.AreEqual(Golden("AddCharacterMiddleware_System"), Normalize(source));
    }

    [Test]
    public void Order20Middleware_MatchesCommittedOutput()
    {
      string source = ISystemBridgeGenerator.BuildMiddlewareSource(
        Middleware("AttackEnrichmentMiddleware", "AttackAction", order: 20),
        new[] { SampleNamespace + ".AddCharacterMiddleware_System" }, true);

      Assert.AreEqual(Golden("AttackEnrichmentMiddleware_System"), Normalize(source));
    }

    [Test]
    public void UpdateAfter_IsGlobalQualified_AndFollowsUpdateInGroup()
    {
      string source = Normalize(ISystemBridgeGenerator.BuildReducerSource(
        Reducer("R", "S", "A", fixedLane: true), new[] { "Other.Namespace.Low_System", "Mine.Low_System" }, false));

      string expected =
        "  [UpdateInGroup(typeof(FixedReducerSystemGroup))]\n" +
        "  [UpdateAfter(typeof(global::Other.Namespace.Low_System))]\n" +
        "  [UpdateAfter(typeof(global::Mine.Low_System))]\n" +
        "  [BurstCompile]\n" +
        "  public partial struct R_System : ISystem\n";
      StringAssert.Contains(expected, source);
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

    [Test]
    public void SystemFullName_MatchesTheGeneratedNamespace()
    {
      Assert.AreEqual("ECSReact.Samples.BattleSystem.TurnOrderReducer_System",
        BridgeSystemDiscovery.SystemFullName(Reducer("TurnOrderReducer", "BattleState", "InitializeTurnOrderAction")));
    }
  }
}
