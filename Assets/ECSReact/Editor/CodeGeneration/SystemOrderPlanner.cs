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

    public override string ToString() => $"{FullName} ({Group}, Order = {Order})";
  }

  /// <summary>
  /// The result of planning: the UpdateAfter targets for each system, and warnings for edges that
  /// could not be emitted.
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
  /// Within one update group, systems are grouped into tiers by Order value. Each system gets an
  /// UpdateAfter for every system in the nearest lower tier that has an available system, so lower
  /// Order values run first. Systems with the same Order value are not ordered against each other;
  /// Unity's sorter settles those as before. The lowest tier gets no attributes, so when every
  /// system uses the default Order = 0 nothing is emitted.
  ///
  /// The planner is pure: whether a system exists and whether one system's assembly can reference
  /// another's are supplied by the caller.
  /// </summary>
  public static class SystemOrderPlanner
  {
    /// <param name="systems">Every discovered system in every namespace, generated in this run or not.</param>
    /// <param name="canReference">
    /// Optional: whether the generated code for <c>dependent</c> can name the type <c>predecessor</c>
    /// (same assembly, or an assembly it references). Edges that fail this check are dropped with a warning.
    /// </param>
    public static OrderingPlan Plan(
      IEnumerable<OrderedSystem> systems,
      Func<OrderedSystem, OrderedSystem, bool> canReference = null)
    {
      if (systems == null)
        throw new ArgumentNullException(nameof(systems));

      var plan = new OrderingPlan();
      var warnedMissing = new HashSet<string>(StringComparer.Ordinal);

      // Duplicate FullNames would be a compile error in the generated code anyway; keep the first.
      var distinct = systems
        .Where(s => s != null && !string.IsNullOrEmpty(s.FullName) && !string.IsNullOrEmpty(s.Group))
        .GroupBy(s => s.FullName, StringComparer.Ordinal)
        .Select(g => g.First());

      foreach (var group in distinct.GroupBy(s => s.Group, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)) {
        var tiers = group
          .GroupBy(s => s.Order)
          .OrderBy(t => t.Key)
          .Select(t => t.OrderBy(s => s.FullName, StringComparer.Ordinal).ToList())
          .ToList();

        for (int tierIndex = 1; tierIndex < tiers.Count; tierIndex++) {
          // Nearest lower tier with at least one available system. Tiers skipped on the way (every
          // system missing) are reported so the user knows that part of the order is lost.
          List<OrderedSystem> predecessors = null;
          for (int lower = tierIndex - 1; lower >= 0; lower--) {
            foreach (var missing in tiers[lower].Where(s => !s.Available)) {
              if (warnedMissing.Add(missing.FullName)) {
                plan.Warnings.Add(
                  $"[ECSReact] {missing} is not generated in this run and is not compiled yet, so systems with a " +
                  $"higher Order in {group.Key} cannot be ordered after it. Generate it too, or regenerate every namespace.");
              }
            }

            var available = tiers[lower].Where(s => s.Available).ToList();
            if (available.Count > 0) {
              predecessors = available;
              break;
            }
          }

          if (predecessors == null)
            continue;

          foreach (var dependent in tiers[tierIndex]) {
            var targets = new List<string>();
            foreach (var predecessor in predecessors) {
              if (canReference != null && !canReference(dependent, predecessor)) {
                plan.Warnings.Add(
                  $"[ECSReact] {dependent.FullName} (Order = {dependent.Order}) cannot be ordered after " +
                  $"{predecessor.FullName} (Order = {predecessor.Order}): its generated code cannot reference that " +
                  "system's assembly. Generate both into the same assembly, or add an assembly definition reference.");
                continue;
              }
              targets.Add(predecessor.FullName);
            }

            if (targets.Count > 0)
              plan.PredecessorsByFullName[dependent.FullName] = targets;
          }
        }
      }

      return plan;
    }
  }
}
