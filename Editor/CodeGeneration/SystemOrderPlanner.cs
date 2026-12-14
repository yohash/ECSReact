using System;
using System.Collections.Generic;
using System.Linq;

namespace ECSReact.Editor.CodeGeneration
{
  /// <summary>
  /// One generated reducer or middleware system, as the ordering planner sees it.
  /// </summary>
  public sealed class OrderedSystem
  {
    /// <summary>Fully qualified name of the generated system, e.g. "MyGame.Foo_System".</summary>
    public string FullName;

    /// <summary>
    /// The update group the system is generated into, e.g. "MiddlewareSystemGroup". Systems are
    /// only ordered against systems in the same group: Entities ignores UpdateAfter across groups.
    /// </summary>
    public string Group;

    /// <summary>The Order value from [Reducer] / [Middleware].</summary>
    public int Order;

    /// <summary>
    /// True when the system will exist once this generation run finishes: it is generated in this
    /// run, or an earlier run's system is already compiled.
    /// </summary>
    public bool Available;

    /// <summary>
    /// True when this run writes the system's file. Only generated systems get planned
    /// [UpdateAfter] targets; the others keep the attributes they were compiled with.
    /// </summary>
    public bool Generated;

    /// <summary>
    /// For an available system that is not generated in this run: the fully qualified names in the
    /// [UpdateAfter] attributes it was compiled with. These edges stay in the build, so the planner
    /// counts them when deciding what is already ordered and what would form a cycle.
    /// </summary>
    public IReadOnlyList<string> ExistingAfter;

    public override string ToString() => $"{FullName} ({Group}, Order = {Order})";
  }

  /// <summary>One system's entry in a namespace's ordering file.</summary>
  public sealed class OrderingEntry
  {
    /// <summary>Generated system name, without namespace, e.g. "Foo_System".</summary>
    public string SystemName;
    public string Group;
    public int Order;
    /// <summary>Fully qualified systems to emit [UpdateAfter] for.</summary>
    public IReadOnlyList<string> After;
  }

  /// <summary>
  /// The result of planning: the UpdateAfter targets for each generated system, and warnings.
  /// </summary>
  public sealed class OrderingPlan
  {
    private static readonly IReadOnlyList<string> None = Array.Empty<string>();

    /// <summary>Systems to emit [UpdateAfter] for, keyed by the dependent system's FullName.</summary>
    public readonly Dictionary<string, List<string>> PredecessorsByFullName = new Dictionary<string, List<string>>(StringComparer.Ordinal);

    public readonly List<string> Warnings = new List<string>();

    /// <summary>Fully qualified names of the systems <paramref name="fullName"/> must update after, sorted.</summary>
    public IReadOnlyList<string> PredecessorsOf(string fullName) =>
      fullName != null && PredecessorsByFullName.TryGetValue(fullName, out var list) ? list : None;
  }

  /// <summary>
  /// Turns the Order values on [Reducer] / [Middleware] into UpdateAfter edges (issue #14).
  ///
  /// Within one update group, every generated system must run after every available system with a
  /// lower Order. Edges are only emitted where that isn't already implied: candidates are tried
  /// nearest Order first, and a candidate already reachable through the edges chosen so far (this
  /// run's planned edges, or the compiled edges of systems not regenerated) is skipped. In the usual
  /// case that is the same as "after every system in the next lower Order value", but the order still
  /// holds when a middle system can't reference the bottom one (another assembly) or is missing.
  ///
  /// An edge that would close a cycle with an out-of-date compiled system is not emitted, and the
  /// out-of-date system is reported. Systems with the same Order are not ordered against each other.
  /// The lowest Order gets no attributes, so when every system uses Order = 0 nothing is emitted.
  ///
  /// The planner is pure: availability, compiled edges and whether one system's assembly can
  /// reference another's are supplied by the caller.
  /// </summary>
  public static class SystemOrderPlanner
  {
    /// <param name="systems">Every discovered system in every namespace, generated in this run or not.</param>
    /// <param name="canReference">
    /// Optional: whether the generated code for <c>dependent</c> can name the type <c>predecessor</c>
    /// (same assembly, or an assembly it references). A needed edge that fails this check is dropped
    /// with a warning.
    /// </param>
    public static OrderingPlan Plan(
      IEnumerable<OrderedSystem> systems,
      Func<OrderedSystem, OrderedSystem, bool> canReference = null)
    {
      if (systems == null)
        throw new ArgumentNullException(nameof(systems));

      var plan = new OrderingPlan();

      // Duplicate FullNames would be a compile error in the generated code anyway; keep the first.
      var distinct = systems
        .Where(s => s != null && !string.IsNullOrEmpty(s.FullName) && !string.IsNullOrEmpty(s.Group))
        .GroupBy(s => s.FullName, StringComparer.Ordinal)
        .Select(g => g.First())
        .ToList();

      foreach (var group in distinct.GroupBy(s => s.Group, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        PlanGroup(group.Key, group.ToList(), canReference, plan);

      return plan;
    }

    private static void PlanGroup(
      string groupName,
      List<OrderedSystem> members,
      Func<OrderedSystem, OrderedSystem, bool> canReference,
      OrderingPlan plan)
    {
      var byName = members.ToDictionary(s => s.FullName, StringComparer.Ordinal);

      // Edges as they will be in the build, restricted to available systems in this group:
      // compiled edges for systems kept as they are, planned edges (filled in below) for the rest.
      var edges = new Dictionary<string, List<string>>(StringComparer.Ordinal);
      foreach (var s in members.Where(s => s.Available)) {
        edges[s.FullName] = s.Generated
          ? new List<string>()
          : (s.ExistingAfter ?? Array.Empty<string>())
              .Where(t => byName.TryGetValue(t, out var target) && target.Available)
              .Distinct(StringComparer.Ordinal)
              .ToList();
      }

      ReportStaleSystems(groupName, members, byName, plan);
      ReportMissingSystems(groupName, members, plan);

      // Lowest Order first, so a lower system's planned edges are known before it is used as a hop.
      var dependents = members
        .Where(s => s.Available && s.Generated)
        .OrderBy(s => s.Order)
        .ThenBy(s => s.FullName, StringComparer.Ordinal);

      foreach (var dependent in dependents) {
        var candidates = members
          .Where(s => s.Available && s.Order < dependent.Order)
          .OrderByDescending(s => s.Order)
          .ThenBy(s => s.FullName, StringComparer.Ordinal);

        var targets = edges[dependent.FullName];
        foreach (var candidate in candidates) {
          if (Reaches(edges, dependent.FullName, candidate.FullName))
            continue; // already ordered through another system

          if (Reaches(edges, candidate.FullName, dependent.FullName)) {
            plan.Warnings.Add(
              $"[ECSReact] {dependent.FullName} (Order = {dependent.Order}) cannot be ordered after " +
              $"{candidate.FullName} (Order = {candidate.Order}) in {groupName}: that would form an update " +
              "cycle with an out-of-date generated system. Regenerate every namespace.");
            continue;
          }

          if (canReference != null && !canReference(dependent, candidate)) {
            plan.Warnings.Add(
              $"[ECSReact] {dependent.FullName} (Order = {dependent.Order}) cannot be ordered after " +
              $"{candidate.FullName} (Order = {candidate.Order}): its generated code cannot reference that " +
              "system's assembly. Generate both into the same assembly, or add an assembly definition reference.");
            continue;
          }

          targets.Add(candidate.FullName);
        }

        if (targets.Count > 0)
          plan.PredecessorsByFullName[dependent.FullName] = targets.OrderBy(t => t, StringComparer.Ordinal).ToList();
      }

      ReportUnderOrderedKeptSystems(groupName, members, edges, canReference, plan);
    }

    /// <summary>
    /// A compiled system kept as it is that doesn't run after some lower-Order system it could
    /// reference: its Order was raised, or a lower system was added, since it was generated. Not a
    /// cycle risk, but the Order is not honoured until its namespace is regenerated.
    /// </summary>
    private static void ReportUnderOrderedKeptSystems(
      string groupName,
      List<OrderedSystem> members,
      Dictionary<string, List<string>> edges,
      Func<OrderedSystem, OrderedSystem, bool> canReference,
      OrderingPlan plan)
    {
      foreach (var kept in members.Where(s => s.Available && !s.Generated).OrderBy(s => s.FullName, StringComparer.Ordinal)) {
        var missed = members
          .Where(s => s.Available && s.Order < kept.Order)
          .Where(s => !Reaches(edges, kept.FullName, s.FullName))
          .Where(s => canReference == null || canReference(kept, s))
          .OrderBy(s => s.FullName, StringComparer.Ordinal)
          .Select(s => s.FullName)
          .ToList();
        if (missed.Count == 0)
          continue;

        plan.Warnings.Add(
          $"[ECSReact] {kept.FullName} (Order = {kept.Order}) is out of date: it does not run after " +
          $"{string.Join(", ", missed)} (lower Order in {groupName}). Regenerate its namespace (or every namespace) to update it.");
      }
    }

    /// <summary>True if <paramref name="to"/> is reachable from <paramref name="from"/> along UpdateAfter edges.</summary>
    private static bool Reaches(Dictionary<string, List<string>> edges, string from, string to)
    {
      var visited = new HashSet<string>(StringComparer.Ordinal);
      var stack = new Stack<string>();
      stack.Push(from);
      while (stack.Count > 0) {
        var current = stack.Pop();
        if (!edges.TryGetValue(current, out var next))
          continue;
        foreach (var target in next) {
          if (string.Equals(target, to, StringComparison.Ordinal))
            return true;
          if (visited.Add(target))
            stack.Push(target);
        }
      }
      return false;
    }

    /// <summary>
    /// A compiled system that is kept as it is but runs after a system whose Order is now equal or
    /// higher was generated before an Order change. Its edge contradicts Order and can form a cycle.
    /// </summary>
    private static void ReportStaleSystems(
      string groupName,
      List<OrderedSystem> members,
      Dictionary<string, OrderedSystem> byName,
      OrderingPlan plan)
    {
      foreach (var s in members.Where(s => s.Available && !s.Generated && s.ExistingAfter != null).OrderBy(s => s.FullName, StringComparer.Ordinal)) {
        foreach (var targetName in s.ExistingAfter.Distinct(StringComparer.Ordinal).OrderBy(t => t, StringComparer.Ordinal)) {
          if (!byName.TryGetValue(targetName, out var target) || !target.Available || target.Order < s.Order)
            continue;
          plan.Warnings.Add(
            $"[ECSReact] {s.FullName} (Order = {s.Order}) is out of date: it was generated to run after " +
            $"{target.FullName}, which now has Order = {target.Order} in {groupName}. Regenerate its namespace " +
            "(or every namespace) to update it.");
        }
      }
    }

    /// <summary>
    /// A system that is neither generated in this run nor compiled can't be referenced, so generated
    /// systems with a higher Order in its group can't be ordered after it.
    /// </summary>
    private static void ReportMissingSystems(string groupName, List<OrderedSystem> members, OrderingPlan plan)
    {
      var generatedOrders = members.Where(s => s.Available && s.Generated).Select(s => s.Order).ToList();
      if (generatedOrders.Count == 0)
        return;
      int highestGenerated = generatedOrders.Max();

      foreach (var missing in members.Where(s => !s.Available && s.Order < highestGenerated).OrderBy(s => s.FullName, StringComparer.Ordinal)) {
        plan.Warnings.Add(
          $"[ECSReact] {missing} is not generated in this run and is not compiled yet, so systems with a " +
          $"higher Order in {groupName} cannot be ordered after it. Generate it too, or regenerate every namespace.");
      }
    }
  }
}
