using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;
using ECSReact.Core;

namespace ECSReact.Editor.CodeGeneration
{
  /// <summary>
  /// Generates ISystem bridges for:
  /// - IReducer: Sequential with SystemState access
  /// - IMiddleware: Sequential with filtering capability, dispatching through ActionWriter
  /// Systems whose action type is marked [FixedStepAction] are emitted into the
  /// fixed-lane groups (FixedReducerSystemGroup / FixedMiddlewareSystemGroup).
  /// </summary>
  public class ISystemBridgeGenerator : EditorWindow
  {
    private Dictionary<string, NamespaceGroup> namespaceGroups = new();
    private Vector2 scrollPosition;
    private bool generateXmlDocs = true;
    private bool verboseLogging = false;
    private string outputPath = Constants.DEFAULT_OUTPUT_PATH;

    [MenuItem("ECS React/ISystem Bridge Generator", priority = 204)]
    public static void ShowWindow()
    {
      var window = GetWindow<ISystemBridgeGenerator>("ISystem Code Generator");
    }

    private void OnEnable()
    {
      // Created by Auto Generate All: it passes the namespaces in, so skip the window's discovery.
      if (HeadlessGenerator.IsCreating)
        return;
      RefreshSystemList();
    }

    private void OnGUI()
    {
      DrawHeader();
      DrawSettings();
      DrawDiscoveredSystems();
      DrawGenerateButton();
    }

    private void DrawHeader()
    {
      EditorGUILayout.LabelField("ECSReact ISystem Generator", EditorStyles.boldLabel);
    }

    private void DrawSettings()
    {
      EditorGUILayout.BeginVertical();

      EditorGUILayout.BeginHorizontal();
      EditorGUILayout.LabelField("Output Path:", GUILayout.Width(80));
      outputPath = EditorGUILayout.TextField(outputPath);
      if (GUILayout.Button("Browse", GUILayout.Width(60))) {
        string selectedPath = EditorUtility.OpenFolderPanel("Select Output Folder", outputPath, "");
        if (!string.IsNullOrEmpty(selectedPath)) {
          outputPath = "Assets" + selectedPath.Substring(Application.dataPath.Length) + "/";
        }
      }
      EditorGUILayout.EndHorizontal();

      generateXmlDocs = EditorGUILayout.Toggle("Generate XML Documentation", generateXmlDocs);
      verboseLogging = EditorGUILayout.Toggle("Verbose Logging", verboseLogging);

      EditorGUILayout.EndVertical();
      EditorGUILayout.Space();
    }

    private void DrawDiscoveredSystems()
    {
      EditorGUILayout.LabelField("Discovered Systems", EditorStyles.boldLabel);

      if (namespaceGroups.Count == 0) {
        EditorGUILayout.HelpBox("No systems discovered. Click 'Refresh List' to scan for [Reducer] and [Middleware] types.", MessageType.Info);
        return;
      }

      int totalReducers = namespaceGroups.Values.Sum(g => g.reducers.Count);
      int totalMiddleware = namespaceGroups.Values.Sum(g => g.middleware.Count);
      EditorGUILayout.LabelField($"Found {totalReducers} reducers and {totalMiddleware} middleware across {namespaceGroups.Count} namespaces", EditorStyles.miniLabel);
      EditorGUILayout.Space();

      EditorGUILayout.BeginVertical(EditorStyles.helpBox);
      scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition, GUILayout.ExpandHeight(true));

      foreach (var kvp in namespaceGroups.OrderBy(n => n.Key)) {
        DrawNamespaceGroup(kvp.Key, kvp.Value);
        EditorGUILayout.Space(5);
      }

      EditorGUILayout.EndScrollView();
      EditorGUILayout.EndVertical();
    }

    private void DrawNamespaceGroup(string namespaceName, NamespaceGroup group)
    {
      EditorGUILayout.BeginVertical(EditorStyles.helpBox);

      // Namespace header with checkbox and expand/collapse
      EditorGUILayout.BeginHorizontal();

      // Namespace-level checkbox
      bool newIncludeNamespace = EditorGUILayout.Toggle(group.includeInGeneration, GUILayout.Width(20));
      if (newIncludeNamespace != group.includeInGeneration) {
        group.includeInGeneration = newIncludeNamespace;
        // Update all systems in this namespace
        foreach (var reducer in group.reducers) {
          reducer.shouldGenerate = newIncludeNamespace;
        }
        foreach (var middleware in group.middleware) {
          middleware.shouldGenerate = newIncludeNamespace;
        }
      }

      group.isExpanded = EditorGUILayout.Foldout(group.isExpanded, $"  {namespaceName}", true);

      // Summary
      int totalSystems = group.reducers.Count + group.middleware.Count;
      string summary = $"({totalSystems} systems: {group.reducers.Count} reducers, {group.middleware.Count} middleware)";
      EditorGUILayout.LabelField(summary, EditorStyles.miniLabel, GUILayout.Width(350));

      EditorGUILayout.EndHorizontal();

      // Show systems in this namespace if expanded
      if (group.isExpanded) {
        EditorGUI.indentLevel++;

        string label = "";
        string state = "State";
        string action = "Action";
        string burstLabel = "Burst";

        // Draw reducers
        if (group.reducers.Count > 0) {
          EditorGUILayout.BeginHorizontal();
          label = "Reducers:";
          EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
          EditorGUILayout.LabelField("", GUILayout.Width(40)); // fill the checkbox column
          EditorGUILayout.LabelField(state, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
          EditorGUILayout.LabelField(action, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
          EditorGUILayout.LabelField(burstLabel, EditorStyles.miniBoldLabel, GUILayout.Width(100));
          EditorGUILayout.EndHorizontal();

          foreach (var reducer in group.reducers) {
            DrawReducerInfo(reducer);
          }
          EditorGUILayout.Space(5);
        }

        // Draw middleware
        if (group.middleware.Count > 0) {
          EditorGUILayout.BeginHorizontal();
          label = "Middleware:";
          EditorGUILayout.LabelField(label, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
          EditorGUILayout.LabelField("", GUILayout.Width(40)); // fill the checkbox column
          EditorGUILayout.LabelField(state, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
          EditorGUILayout.LabelField(action, EditorStyles.miniBoldLabel, GUILayout.ExpandWidth(true));
          EditorGUILayout.LabelField(burstLabel, EditorStyles.miniBoldLabel, GUILayout.Width(100));
          EditorGUILayout.EndHorizontal();
          foreach (var middleware in group.middleware) {
            DrawMiddlewareInfo(middleware);
          }
        }

        EditorGUI.indentLevel--;
      }

      EditorGUILayout.EndVertical();
    }

    private void DrawReducerInfo(ReducerInfo reducer)
    {
      EditorGUILayout.BeginHorizontal();
      reducer.shouldGenerate = EditorGUILayout.Toggle(reducer.shouldGenerate, GUILayout.Width(40));

      string label = $"{reducer.structName}";
      string state = $"→ {reducer.stateType} ";
      string action = $"→ {reducer.actionType}";
      string burstLabel = reducer.disableBurst ? "[No Burst]" : "[Burst]";

      EditorGUILayout.LabelField(label, GUILayout.ExpandWidth(true));
      EditorGUILayout.LabelField(state, GUILayout.ExpandWidth(true));
      EditorGUILayout.LabelField(action, GUILayout.ExpandWidth(true));
      EditorGUILayout.LabelField(burstLabel, GUILayout.Width(100));

      EditorGUILayout.EndHorizontal();
    }

    private void DrawMiddlewareInfo(MiddlewareInfo middleware)
    {
      EditorGUILayout.BeginHorizontal();
      middleware.shouldGenerate = EditorGUILayout.Toggle(middleware.shouldGenerate, GUILayout.Width(40));

      string label = $"{middleware.structName}";
      string state = "";
      string action = $"→ {middleware.actionType}";
      string burstLabel = middleware.disableBurst ? "[No Burst]" : "[Burst]";

      EditorGUILayout.LabelField(label, GUILayout.ExpandWidth(true));
      EditorGUILayout.LabelField(state, GUILayout.ExpandWidth(true));
      EditorGUILayout.LabelField(action, GUILayout.ExpandWidth(true));
      EditorGUILayout.LabelField(burstLabel, GUILayout.Width(100));

      EditorGUILayout.EndHorizontal();
    }

    private void DrawGenerateButton()
    {
      EditorGUILayout.Space();

      EditorGUILayout.BeginHorizontal();

      if (GUILayout.Button("Refresh List", GUILayout.Height(30))) {
        RefreshSystemList();
      }

      GUI.enabled = HasSystemsToGenerate();
      if (GUILayout.Button("Generate Selected Systems", GUILayout.Height(30))) {
        GenerateSystems();
      }
      GUI.enabled = true;

      EditorGUILayout.EndHorizontal();

      if (!HasSystemsToGenerate()) {
        EditorGUILayout.HelpBox("No systems selected for generation.", MessageType.Info);
      }
    }

    private void RefreshSystemList()
    {
      // Preserve previous selections
      var previousGroups = new Dictionary<string, NamespaceGroup>(namespaceGroups);
      namespaceGroups.Clear();

      BridgeSystemDiscovery.DiscoverAll(out var reducers, out var middleware);

      foreach (var reducerInfo in reducers) {
        var group = GetOrCreateGroup(reducerInfo.namespaceName, previousGroups, out var previousGroup);
        var previousReducer = previousGroup?.reducers.FirstOrDefault(r => r.structName == reducerInfo.structName);
        if (previousReducer != null)
          reducerInfo.shouldGenerate = previousReducer.shouldGenerate;
        group.reducers.Add(reducerInfo);
      }

      foreach (var middlewareInfo in middleware) {
        var group = GetOrCreateGroup(middlewareInfo.namespaceName, previousGroups, out var previousGroup);
        var previousMiddleware = previousGroup?.middleware.FirstOrDefault(m => m.structName == middlewareInfo.structName);
        if (previousMiddleware != null)
          middlewareInfo.shouldGenerate = previousMiddleware.shouldGenerate;
        group.middleware.Add(middlewareInfo);
      }

      // Sort systems within each namespace
      foreach (var group in namespaceGroups.Values) {
        group.reducers = group.reducers.OrderBy(r => r.structName).ToList();
        group.middleware = group.middleware.OrderBy(m => m.structName).ToList();
      }

      int totalReducers = namespaceGroups.Values.Sum(g => g.reducers.Count);
      int totalMiddleware = namespaceGroups.Values.Sum(g => g.middleware.Count);

      if (verboseLogging)
        Debug.Log($"Found {totalReducers} reducers and {totalMiddleware} middleware across {namespaceGroups.Count} namespaces");
    }

    private NamespaceGroup GetOrCreateGroup(
      string namespaceName,
      Dictionary<string, NamespaceGroup> previousGroups,
      out NamespaceGroup previousGroup)
    {
      previousGroups.TryGetValue(namespaceName, out previousGroup);

      if (!namespaceGroups.TryGetValue(namespaceName, out var group)) {
        bool isCore = namespaceName == "ECSReact.Core";
        group = new NamespaceGroup
        {
          namespaceName = namespaceName,
          includeInGeneration = previousGroup?.includeInGeneration ?? !isCore,
          isExpanded = previousGroup?.isExpanded ?? !isCore,
          reducers = new List<ReducerInfo>(),
          middleware = new List<MiddlewareInfo>()
        };
        namespaceGroups[namespaceName] = group;
      }

      return group;
    }

    private bool HasSystemsToGenerate()
    {
      return namespaceGroups.Values.Any(g =>
        g.includeInGeneration &&
        (g.reducers.Any(r => r.shouldGenerate) || g.middleware.Any(m => m.shouldGenerate)));
    }

    private void GenerateSystems()
    {
      var selectedNamespaces = namespaceGroups.Values
        .Where(g => g.includeInGeneration &&
          (g.reducers.Any(r => r.shouldGenerate) || g.middleware.Any(m => m.shouldGenerate)))
        .ToList();

      if (selectedNamespaces.Count == 0) {
        EditorUtility.DisplayDialog("No Systems Selected", "Please select at least one system to generate.", "OK");
        return;
      }

      List<string> generatedFiles = new List<string>();
      bool generated = GenerateISystemBridgeCode(selectedNamespaces, ref generatedFiles);
      AssetDatabase.Refresh();

      if (!generated) {
        EditorUtility.DisplayDialog("Nothing Generated",
          "Scripts don't compile, so nothing was generated. Ordering files under the output path were removed " +
          "(see the Console). If you removed or renamed a [Reducer] / [Middleware], also delete its generated " +
          "*_System.cs. Fix the remaining errors, then generate again.", "OK");
        return;
      }

      int generatedCount = generatedFiles.Count(f => !f.EndsWith(OrderingFileName + ".cs"));

      string fileList = string.Join("\n• ", generatedFiles.Select(f => f.Replace(Application.dataPath, "Assets")));

      Debug.Log($"[ECSReact] Generated {generatedCount} ISystem implementations");

      EditorUtility.DisplayDialog("Generation Complete",
        $"Successfully generated {generatedCount} ISystem implementations across {selectedNamespaces.Count} namespaces.\n\n" +
        $"Files created:\n• {fileList}", "OK");
    }

    /// <summary>File, per namespace, that holds the [UpdateAfter] attributes planned from Order values.</summary>
    public const string OrderingFileName = "SystemOrdering.Generated";

    /// <summary>
    /// Generates the ISystem bridges for the selected systems of every given namespace in one run,
    /// plus one ordering file per namespace with the [UpdateAfter] attributes planned from Order
    /// values. Ordering is planned across every discovered system in every namespace, so call this
    /// once with all namespaces rather than once per namespace.
    ///
    /// When scripts don't compile, the loaded types may describe systems that no longer exist, so
    /// nothing is generated: the ordering files under the output path are removed instead. That
    /// clears a compile error caused by an ordering reference to a removed or renamed system; the
    /// next generation after a successful compile restores the order. A removed system's own
    /// generated bridge still has to be deleted by hand.
    /// </summary>
    /// <returns>False if nothing was generated because scripts don't compile.</returns>
    public bool GenerateISystemBridgeCode(IEnumerable<NamespaceGroup> namespaces, ref List<string> generatedFiles)
    {
      if (EditorUtility.scriptCompilationFailed) {
        int removed = RemoveOrderingFiles(outputPath);
        Debug.LogWarning(
          $"[ECSReact] Scripts don't compile, so the loaded types may be out of date. Generated nothing and removed " +
          $"{removed} ordering file(s) ({OrderingFileName}.cs) under {outputPath}. If you removed or renamed a " +
          "[Reducer] / [Middleware], also delete its generated *_System.cs. Fix any other errors, then generate " +
          "again to restore execution order.");
        return false;
      }

      var namespaceList = namespaces.Where(n => n != null).ToList();
      var run = PlanOrdering(namespaceList);
      foreach (var warning in run.Plan.Warnings)
        Debug.LogWarning(warning);

      foreach (var namespaceGroup in namespaceList) {
        if (GenerateNamespace(namespaceGroup, ref generatedFiles))
          WriteOrderingFile(namespaceGroup.namespaceName, run, ref generatedFiles);
      }

      RemoveOrphanedOrderingFiles(run);
      return true;
    }

    /// <summary>
    /// Generates the ISystem bridges for one namespace. Ordering is still planned against every
    /// discovered system; systems in other namespaces count as present only if already compiled.
    /// Prefer <see cref="GenerateISystemBridgeCode"/> when generating several namespaces.
    /// </summary>
    public void GenerateISystemBridgeCodeForNamespace(NamespaceGroup namespaceGroup, ref List<string> generatedFiles)
    {
      GenerateISystemBridgeCode(new[] { namespaceGroup }, ref generatedFiles);
    }

    private bool GenerateNamespace(NamespaceGroup namespaceGroup, ref List<string> generatedFiles)
    {
      var selectedReducers = namespaceGroup.reducers.Where(r => r.shouldGenerate).ToList();
      var selectedMiddleware = namespaceGroup.middleware.Where(m => m.shouldGenerate).ToList();

      if (selectedReducers.Count == 0 && selectedMiddleware.Count == 0) {
        Debug.LogWarning($"No systems selected for generation in namespace {namespaceGroup.namespaceName}");
        return false;
      }

      foreach (var reducer in selectedReducers) {
        WriteGeneratedFile(reducer.namespaceName, reducer.systemName, BuildReducerSource(reducer, generateXmlDocs));
        generatedFiles.Add(GetOutputFilePath(outputPath, reducer.namespaceName, reducer.systemName));
      }

      foreach (var middleware in selectedMiddleware) {
        WriteGeneratedFile(middleware.namespaceName, middleware.systemName, BuildMiddlewareSource(middleware, generateXmlDocs));
        generatedFiles.Add(GetOutputFilePath(outputPath, middleware.namespaceName, middleware.systemName));
      }

      return true;
    }

    /// <summary>
    /// Writes the namespace's ordering file: planned edges for the systems generated in this run, and
    /// the compiled edges of its other compiled systems, which the rewrite must keep. A namespace
    /// with no edges gets no file (an existing one is deleted), so all-Order-0 output is unchanged.
    /// </summary>
    private void WriteOrderingFile(string namespaceName, OrderingRun run, ref List<string> generatedFiles)
    {
      var entries = new List<OrderingEntry>();
      foreach (var system in run.Systems) {
        var info = run.Infos[system.FullName];
        if (info.ns != namespaceName)
          continue;

        IReadOnlyList<string> after = system.Generated
          ? run.Plan.PredecessorsOf(system.FullName)
          : system.Available ? system.ExistingAfter : null;
        if (after == null || after.Count == 0)
          continue;

        entries.Add(new OrderingEntry
        {
          SystemName = info.systemName,
          LogicType = info.logicType,
          Group = system.Group,
          Order = system.Order,
          After = after
        });
      }

      string filePath = GetOutputFilePath(outputPath, namespaceName, OrderingFileName);
      if (entries.Count == 0) {
        DeleteWithMeta(filePath);
        return;
      }

      WriteGeneratedFile(namespaceName, OrderingFileName, BuildOrderingSource(namespaceName, entries));
      generatedFiles.Add(filePath);
    }

    /// <summary>Deletes every ordering file under <paramref name="root"/>. Returns how many were deleted.</summary>
    private static int RemoveOrderingFiles(string root)
    {
      if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        return 0;

      int count = 0;
      foreach (var file in Directory.GetFiles(root, OrderingFileName + ".cs", SearchOption.AllDirectories)) {
        DeleteWithMeta(file);
        count++;
      }
      return count;
    }

    /// <summary>
    /// Deletes ordering files under the output path whose declared namespace no longer has any
    /// [Reducer] / [Middleware]. That namespace is never generated again, so nothing else would.
    /// Files are matched by the namespace they declare, not by path, so an output path that is a
    /// parent of another generated folder never deletes live files.
    /// </summary>
    private void RemoveOrphanedOrderingFiles(OrderingRun run)
    {
      if (string.IsNullOrEmpty(outputPath) || !Directory.Exists(outputPath))
        return;

      var namespacesWithSystems = new HashSet<string>(run.Infos.Values.Select(i => i.ns), StringComparer.Ordinal);

      foreach (var file in Directory.GetFiles(outputPath, OrderingFileName + ".cs", SearchOption.AllDirectories)) {
        string source;
        try {
          source = File.ReadAllText(file);
        } catch (Exception) {
          continue;
        }
        if (!IsOrphanedOrderingSource(source, namespacesWithSystems))
          continue;
        DeleteWithMeta(file);
        Debug.Log($"[ECSReact] Removed {file}: its namespace no longer has any [Reducer] / [Middleware].");
      }
    }

    /// <summary>
    /// True if <paramref name="source"/> is a generated ordering file whose namespace has no
    /// discovered systems. Anything else (not generated by this tool, or no namespace found) is kept.
    /// </summary>
    public static bool IsOrphanedOrderingSource(string source, ICollection<string> namespacesWithSystems)
    {
      if (string.IsNullOrEmpty(source) || !source.Contains("Generated by ECSReact ISystem Bridge Generator"))
        return false;

      string ns = DeclaredNamespace(source);
      return ns != null && !namespacesWithSystems.Contains(ns);
    }

    /// <summary>The first <c>namespace X</c> declared in <paramref name="source"/>, or null.</summary>
    public static string DeclaredNamespace(string source)
    {
      var match = System.Text.RegularExpressions.Regex.Match(
        source ?? string.Empty, @"^\s*namespace\s+([A-Za-z_][\w.]*)", System.Text.RegularExpressions.RegexOptions.Multiline);
      return match.Success ? match.Groups[1].Value : null;
    }

    private static void DeleteWithMeta(string filePath)
    {
      if (File.Exists(filePath))
        File.Delete(filePath);
      if (File.Exists(filePath + ".meta"))
        File.Delete(filePath + ".meta");
    }

    // ───────────────────────────── Ordering (issue #14) ─────────────────────────────

    /// <summary>
    /// Plans [UpdateAfter] edges from Order values across every discovered [Reducer] / [Middleware]
    /// in every namespace. A system counts as available if it is generated in this run or its
    /// generated system type is already compiled. Systems are only ordered against systems that
    /// compile into the same assembly.
    /// </summary>
    private sealed class OrderingRun
    {
      public OrderingPlan Plan;
      public List<OrderedSystem> Systems;
      public Dictionary<string, (string ns, string systemName, string logicType, string group, int order)> Infos;
    }

    private OrderingRun PlanOrdering(List<NamespaceGroup> toGenerate)
    {
      var generatedNow = new HashSet<string>(StringComparer.Ordinal);
      var infos = new Dictionary<string, (string ns, string systemName, string logicType, string group, int order)>(StringComparer.Ordinal);

      void Add(string ns, string systemName, string logicType, string group, int order, bool generate)
      {
        string fullName = BridgeSystemDiscovery.SystemFullName(ns, systemName);
        if (generate)
          generatedNow.Add(fullName);
        if (!infos.ContainsKey(fullName))
          infos[fullName] = (ns, systemName, logicType, group, order);
      }

      // The systems selected for this run come first: they reflect the caller's view.
      foreach (var ns in toGenerate) {
        foreach (var r in ns.reducers)
          Add(r.namespaceName, r.systemName, BridgeSystemDiscovery.LogicTypeName(r), BridgeSystemDiscovery.GroupOf(r), r.order, r.shouldGenerate);
        foreach (var m in ns.middleware)
          Add(m.namespaceName, m.systemName, BridgeSystemDiscovery.LogicTypeName(m), BridgeSystemDiscovery.GroupOf(m), m.order, m.shouldGenerate);
      }

      // Then every other system in every namespace (unticked, excluded, ECSReact.Core, ...).
      BridgeSystemDiscovery.DiscoverAll(out var allReducers, out var allMiddleware);
      foreach (var r in allReducers)
        Add(r.namespaceName, r.systemName, BridgeSystemDiscovery.LogicTypeName(r), BridgeSystemDiscovery.GroupOf(r), r.order, false);
      foreach (var m in allMiddleware)
        Add(m.namespaceName, m.systemName, BridgeSystemDiscovery.LogicTypeName(m), BridgeSystemDiscovery.GroupOf(m), m.order, false);

      // Only systems with a non-default ordering need the assembly lookups below.
      bool anyOrder = infos.Values.Select(i => i.order).Distinct().Count() > 1;

      var systems = new List<OrderedSystem>();
      foreach (var kvp in infos) {
        bool generated = generatedNow.Contains(kvp.Key);
        bool available = generated;
        IReadOnlyList<string> existingAfter = null;
        string assembly = null;

        var compiled = FindCompiledType(kvp.Key);
        if (compiled != null) {
          available = true;
          // A system kept as it is keeps the [UpdateAfter] edges it was compiled with.
          if (!generated) {
            existingAfter = CompiledUpdateAfterTargets(compiled);
            assembly = compiled.Assembly.GetName().Name;
          }
        }

        // Systems written in this run, and missing ones, land where their file is (or will be).
        // If Unity can't say, fall back to where the system is compiled now, then to the default
        // assembly for scripts outside any assembly definition.
        if (anyOrder && assembly == null) {
          assembly = AssemblyForScriptPath(GetOutputFilePath(outputPath, kvp.Value.ns, kvp.Value.systemName))
            ?? compiled?.Assembly.GetName().Name
            ?? DefaultScriptAssembly;
        }

        systems.Add(new OrderedSystem
        {
          FullName = kvp.Key,
          Group = kvp.Value.group,
          Assembly = assembly,
          Order = kvp.Value.order,
          Available = available,
          Generated = generated,
          ExistingAfter = existingAfter
        });
      }

      // Order only applies within one assembly: the plan never names a type in another assembly.
      return new OrderingRun { Plan = SystemOrderPlanner.Plan(systems), Systems = systems, Infos = infos };
    }

    /// <summary>Fully qualified names of the systems in <paramref name="system"/>'s [UpdateAfter] attributes.</summary>
    public static IReadOnlyList<string> CompiledUpdateAfterTargets(Type system)
    {
      try {
        return system
          .GetCustomAttributes(typeof(Unity.Entities.UpdateAfterAttribute), inherit: false)
          .Cast<Unity.Entities.UpdateAfterAttribute>()
          .Select(a => a.SystemType?.FullName)
          .Where(n => !string.IsNullOrEmpty(n))
          .Distinct(StringComparer.Ordinal)
          .ToList();
      } catch (Exception) {
        return Array.Empty<string>();
      }
    }

    private static Type FindCompiledType(string fullName)
    {
      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        try {
          var type = assembly.GetType(fullName, throwOnError: false);
          if (type != null)
            return type;
        } catch (Exception) {
          // Dynamic or unloadable assemblies: skip.
        }
      }
      return null;
    }

    private const string DefaultScriptAssembly = "Assembly-CSharp";

    /// <summary>Assembly name (without .dll) that Unity compiles a script at <paramref name="path"/> into.</summary>
    private static string AssemblyForScriptPath(string path)
    {
      try {
        string name = CompilationPipeline.GetAssemblyNameFromScriptPath(path.Replace('\\', '/'));
        if (string.IsNullOrEmpty(name))
          return null;
        return name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
      } catch (Exception) {
        return null;
      }
    }

    // ───────────────────────────── Source generation ─────────────────────────────

    public static string GetOutputFilePath(string outputPath, string namespaceName, string systemName)
    {
      string namespacePath = namespaceName.Replace('.', Path.DirectorySeparatorChar);
      return Path.Combine(outputPath, namespacePath, "Generated", $"{systemName}.cs");
    }

    /// <summary>
    /// Source of a namespace's ordering file: a partial declaration of each generated system that
    /// carries only its [UpdateAfter] attributes (issue #14). The bridges themselves carry no
    /// ordering, so a broken reference here is fixed by deleting this one file.
    /// </summary>
    public static string BuildOrderingSource(string namespaceName, IEnumerable<OrderingEntry> entries)
    {
      var sb = new StringBuilder();
      sb.AppendLine("// <auto-generated>");
      sb.AppendLine("// Generated by ECSReact ISystem Bridge Generator");
      sb.AppendLine("// Execution order from [Reducer(Order = ...)] / [Middleware(Order = ...)]");
      sb.AppendLine("// Do not modify this file directly - changes will be lost on regeneration");
      sb.AppendLine("// If a system was removed or renamed and scripts stop compiling, delete this file and that system's *_System.cs, then generate again");
      sb.AppendLine("// </auto-generated>");
      sb.AppendLine();
      sb.AppendLine("using Unity.Entities;");
      sb.AppendLine();
      sb.AppendLine($"namespace {namespaceName}");
      sb.AppendLine("{");

      bool first = true;
      foreach (var entry in entries
        .OrderBy(e => e.Group, StringComparer.Ordinal)
        .ThenBy(e => e.Order)
        .ThenBy(e => e.SystemName, StringComparer.Ordinal)) {
        if (!first)
          sb.AppendLine();
        first = false;

        sb.AppendLine($"  // {entry.Group}, Order = {entry.Order}");
        foreach (var predecessor in entry.After.OrderBy(a => a, StringComparer.Ordinal))
          sb.AppendLine($"  [UpdateAfter(typeof(global::{predecessor}))]");
        if (string.IsNullOrEmpty(entry.LogicType)) {
          sb.AppendLine($"  public partial struct {entry.SystemName} {{ }}");
          continue;
        }

        // Names the [Reducer] / [Middleware] struct, so once it is removed or renamed this file
        // fails to compile (and the generator's guard can clear it) instead of declaring an empty
        // struct that the [UpdateAfter] attributes would silently bind to.
        sb.AppendLine($"  public partial struct {entry.SystemName}");
        sb.AppendLine("  {");
        sb.AppendLine($"    private static void RequiresLogic(global::{entry.LogicType} logic) {{ }}");
        sb.AppendLine("  }");
      }

      sb.AppendLine("}");
      return sb.ToString();
    }

    /// <summary>Tag component that action entities carry in the given lane.</summary>
    private static string LaneTag(bool isFixedLane) => isFixedLane ? "FixedActionTag" : "ActionTag";

    /// <summary>Source of the ISystem bridge for <paramref name="reducer"/>.</summary>
    public static string BuildReducerSource(ReducerInfo reducer, bool generateXmlDocs)
    {
      var sb = new StringBuilder();

      // Header
      GenerateFileHeader(sb, reducer.structName, "IReducer");

      // Usings
      sb.AppendLine("using Unity.Entities;");
      sb.AppendLine("using Unity.Burst;");
      sb.AppendLine("using Unity.Collections;");
      sb.AppendLine("using ECSReact.Core;");
      if (reducer.namespaceName != "ECSReact.Core")
        sb.AppendLine($"using {reducer.namespaceName};");
      sb.AppendLine();

      // Namespace
      sb.AppendLine($"namespace {reducer.namespaceName}");
      sb.AppendLine("{");

      if (generateXmlDocs) {
        sb.AppendLine("  /// <summary>");
        sb.AppendLine($"  /// Generated ISystem implementation for {reducer.structName}.");
        sb.AppendLine($"  /// State: {reducer.stateNamespaceName}.{reducer.stateType}");
        sb.AppendLine($"  /// Action: {reducer.actionNamespaceName}.{reducer.actionType}");
        if (reducer.isFixedLane)
          sb.AppendLine("  /// Lane: fixed step ([FixedStepAction])");
        sb.AppendLine("  /// </summary>");
      }

      // System declaration
      sb.AppendLine(reducer.isFixedLane
        ? "  [UpdateInGroup(typeof(FixedReducerSystemGroup))]"
        : "  [UpdateInGroup(typeof(ReducerSystemGroup))]");
      if (!reducer.disableBurst)
        sb.AppendLine("  [BurstCompile]");
      sb.AppendLine($"  public partial struct {reducer.systemName} : ISystem");
      sb.AppendLine("  {");
      sb.AppendLine($"    private {reducer.structName} logic;");
      sb.AppendLine("    private EntityQuery actionQuery;");

      // reducers need ComponentLookup field
      sb.AppendLine($"    private ComponentLookup<{reducer.actionNamespaceName}.{reducer.actionType}> actionLookup;");
      sb.AppendLine();

      // OnCreate
      if (!reducer.disableBurst)
        sb.AppendLine("    [BurstCompile]");
      sb.AppendLine("    public void OnCreate(ref SystemState state)");
      sb.AppendLine("    {");
      sb.AppendLine($"      logic = new {reducer.structName}();");
      sb.AppendLine();
      sb.AppendLine("      // Use EntityQueryBuilder for Burst compatibility");
      sb.AppendLine("      var queryBuilder = new EntityQueryBuilder(Allocator.Temp)");
      sb.AppendLine($"        .WithAll<{reducer.actionNamespaceName}.{reducer.actionType}, {LaneTag(reducer.isFixedLane)}>();");
      sb.AppendLine("      actionQuery = state.GetEntityQuery(queryBuilder);");
      sb.AppendLine("      queryBuilder.Dispose();");
      sb.AppendLine();

      // create ComponentLookup once in OnCreate
      sb.AppendLine("      // Create ComponentLookup once for reuse");
      sb.AppendLine($"      actionLookup = state.GetComponentLookup<{reducer.actionNamespaceName}.{reducer.actionType}>(isReadOnly: true);");
      sb.AppendLine();

      sb.AppendLine($"      state.RequireForUpdate<{reducer.stateNamespaceName}.{reducer.stateType}>();");
      sb.AppendLine($"      state.RequireForUpdate(actionQuery);");
      sb.AppendLine("    }");
      sb.AppendLine();

      // OnUpdate
      sb.AppendLine("    public void OnUpdate(ref SystemState state)");
      sb.AppendLine("    {");
      sb.AppendLine($"      var gameState = SystemAPI.GetSingletonRW<{reducer.stateNamespaceName}.{reducer.stateType}>();");
      sb.AppendLine();

      // Sequential processing with ComponentLookup
      sb.AppendLine("      // Update ComponentLookup to latest data");
      sb.AppendLine("      actionLookup.Update(ref state);");
      sb.AppendLine("      ");
      sb.AppendLine("      // Call Burst-compiled processing");
      sb.AppendLine("      ProcessActions(ref state, gameState, actionLookup);");
      sb.AppendLine("    }");
      sb.AppendLine();

      // Add Burst-compiled helper method
      if (!reducer.disableBurst)
        sb.AppendLine("    [BurstCompile]");
      sb.AppendLine("    private void ProcessActions(");
      sb.AppendLine("      ref SystemState state,");
      sb.AppendLine($"      RefRW<{reducer.stateNamespaceName}.{reducer.stateType}> gameState,");
      sb.AppendLine($"      ComponentLookup<{reducer.actionNamespaceName}.{reducer.actionType}> actionLookup)");
      sb.AppendLine("    {");
      sb.AppendLine("      // Process all actions sequentially - uses cached query");
      sb.AppendLine("      var entities = actionQuery.ToEntityArray(Allocator.Temp);");
      sb.AppendLine();
      sb.AppendLine("      // ✅ Check once per frame if component is zero-sized");
      sb.AppendLine($"      var type = new ComponentType(typeof({reducer.actionNamespaceName}.{reducer.actionType}));");
      sb.AppendLine("      bool isZeroSized = type.IsZeroSized;");
      sb.AppendLine();
      sb.AppendLine("      foreach (var entity in entities)");
      sb.AppendLine("      {");
      sb.AppendLine("        if (isZeroSized) {");
      sb.AppendLine("          // ✅ Zero-sized: use default value");
      sb.AppendLine($"          var action = default({reducer.actionNamespaceName}.{reducer.actionType});");
      sb.AppendLine("          logic.Execute(ref gameState.ValueRW, in action, ref state);");
      sb.AppendLine("        } else {");
      sb.AppendLine("          var action =  actionLookup.GetRefRO(entity);");
      sb.AppendLine("          logic.Execute(ref gameState.ValueRW, in action.ValueRO, ref state);");
      sb.AppendLine("        }");
      sb.AppendLine("      }");
      sb.AppendLine("      ");
      sb.AppendLine("      entities.Dispose();");
      sb.AppendLine("    }");
      sb.AppendLine();
      sb.AppendLine("  }");
      sb.AppendLine("}");

      return sb.ToString();
    }

    /// <summary>Source of the ISystem bridge for <paramref name="middleware"/>.</summary>
    public static string BuildMiddlewareSource(MiddlewareInfo middleware, bool generateXmlDocs)
    {
      var sb = new StringBuilder();

      // Header
      GenerateFileHeader(sb, middleware.structName, "IMiddleware");

      // Usings
      sb.AppendLine("using Unity.Entities;");
      sb.AppendLine("using Unity.Burst;");
      sb.AppendLine("using Unity.Collections;");
      sb.AppendLine("using ECSReact.Core;");
      if (middleware.namespaceName != "ECSReact.Core")
        sb.AppendLine($"using {middleware.namespaceName};");
      sb.AppendLine();

      // Namespace
      sb.AppendLine($"namespace {middleware.namespaceName}");
      sb.AppendLine("{");

      if (generateXmlDocs) {
        sb.AppendLine("  /// <summary>");
        sb.AppendLine($"  /// Generated ISystem implementation for {middleware.structName}.");
        sb.AppendLine($"  /// Action: {middleware.actionNamespaceName}.{middleware.actionType}");
        if (middleware.isFixedLane)
          sb.AppendLine("  /// Lane: fixed step ([FixedStepAction])");
        sb.AppendLine("  /// </summary>");
      }

      // System declaration
      sb.AppendLine(middleware.isFixedLane
        ? "  [UpdateInGroup(typeof(FixedMiddlewareSystemGroup))]"
        : "  [UpdateInGroup(typeof(MiddlewareSystemGroup))]");
      if (!middleware.disableBurst)
        sb.AppendLine("  [BurstCompile]");  // System-level Burst (for OnCreate)
      sb.AppendLine($"  public partial struct {middleware.systemName} : ISystem");
      sb.AppendLine("  {");
      sb.AppendLine($"    private {middleware.structName} logic;");
      sb.AppendLine("    private EntityQuery actionQuery;");

      sb.AppendLine();
      sb.AppendLine("    // Lane-routing writer for Burst-compatible action dispatching");
      sb.AppendLine("    private ActionWriter dispatch;");
      sb.AppendLine();

      // OnCreate
      if (!middleware.disableBurst)
        sb.AppendLine("    [BurstCompile]");
      sb.AppendLine("    public void OnCreate(ref SystemState state)");
      sb.AppendLine("    {");
      sb.AppendLine($"      logic = new {middleware.structName}();");
      sb.AppendLine("      logic.OnCreate(ref state);");
      sb.AppendLine();
      sb.AppendLine("      // Use EntityQueryBuilder for Burst compatibility");
      sb.AppendLine("      var queryBuilder = new EntityQueryBuilder(Allocator.Temp)");
      sb.AppendLine($"        .WithAll<{middleware.actionNamespaceName}.{middleware.actionType}, {LaneTag(middleware.isFixedLane)}>();");
      sb.AppendLine("      actionQuery = state.GetEntityQuery(queryBuilder);");
      sb.AppendLine("      queryBuilder.Dispose();");
      sb.AppendLine();
      sb.AppendLine($"      state.RequireForUpdate(actionQuery);");
      sb.AppendLine($"      state.RequireForUpdate<{middleware.actionNamespaceName}.{middleware.actionType}>();");
      sb.AppendLine("    }");
      sb.AppendLine();

      // OnUpdate
      sb.AppendLine("    public void OnUpdate(ref SystemState state)");
      sb.AppendLine("    {");
      sb.AppendLine("      // Pre-fetch the action writer on main thread (fresh sort keys each update)");
      sb.AppendLine($"      dispatch = ECSActionDispatcher.GetActionWriter(state.World, isFixedLane: {(middleware.isFixedLane ? "true" : "false")});");
      sb.AppendLine();
      sb.AppendLine("      // Call middleware processing");
      sb.AppendLine("      ProcessMiddleware(ref state);");
      sb.AppendLine();
      sb.AppendLine("      // Register job handle for proper synchronization");
      sb.AppendLine("      ECSActionDispatcher.RegisterJobHandle(state.Dependency, state.World);");
      sb.AppendLine("    }");
      sb.AppendLine();

      // ProcessMiddleware - Burst compiled helper
      if (!middleware.disableBurst)
        sb.AppendLine("    [BurstCompile]");
      sb.AppendLine("    private void ProcessMiddleware(ref SystemState state)");
      sb.AppendLine("    {");
      sb.AppendLine("      // ECB for filtering actions (destroy entity if filtered)");
      sb.AppendLine("      var ecb = new EntityCommandBuffer(Allocator.TempJob);");
      sb.AppendLine();
      sb.AppendLine("      // Bulk-read all action data and entities before the loop.");
      sb.AppendLine("      // This prevents structural changes inside Process() from");
      sb.AppendLine("      // invalidating a ComponentLookup mid-iteration.");
      sb.AppendLine("      var entities = actionQuery.ToEntityArray(Allocator.Temp);");
      sb.AppendLine();
      sb.AppendLine("      // Check if action is zero-sized (no fields)");
      sb.AppendLine($"      var type = new ComponentType(typeof({middleware.actionNamespaceName}.{middleware.actionType}));");
      sb.AppendLine($"      bool isZeroSized = type.IsZeroSized;");
      sb.AppendLine();
      sb.AppendLine("      if (isZeroSized)");
      sb.AppendLine("      {");
      sb.AppendLine("        // Zero-sized: no data to read, use default");
      sb.AppendLine($"        var action = default({middleware.actionNamespaceName}.{middleware.actionType});");
      sb.AppendLine("        foreach (var entity in entities)");
      sb.AppendLine("        {");
      sb.AppendLine("          if (!logic.Process(in action, ref state, ref dispatch))");
      sb.AppendLine("          {");
      sb.AppendLine("            ecb.DestroyEntity(entity);");
      sb.AppendLine("          }");
      sb.AppendLine("        }");
      sb.AppendLine("      }");
      sb.AppendLine("      else");
      sb.AppendLine("      {");
      sb.AppendLine("        // Bulk-read action data into a NativeArray before iteration");
      sb.AppendLine($"        var actions = actionQuery.ToComponentDataArray<{middleware.actionNamespaceName}.{middleware.actionType}>(Allocator.Temp);");
      sb.AppendLine();
      sb.AppendLine("        for (int i = 0; i < entities.Length; i++)");
      sb.AppendLine("        {");
      sb.AppendLine("          var action = actions[i];");
      sb.AppendLine("          if (!logic.Process(in action, ref state, ref dispatch))");
      sb.AppendLine("          {");
      sb.AppendLine("            ecb.DestroyEntity(entities[i]);");
      sb.AppendLine("          }");
      sb.AppendLine("        }");
      sb.AppendLine();
      sb.AppendLine("        actions.Dispose();");
      sb.AppendLine("      }");
      sb.AppendLine();
      sb.AppendLine("      entities.Dispose();");
      sb.AppendLine("      ecb.Playback(state.EntityManager);");
      sb.AppendLine("      ecb.Dispose();");
      sb.AppendLine("    }");

      sb.AppendLine();

      // OnDestroy
      sb.AppendLine("    public void OnDestroy(ref SystemState state) { }");
      sb.AppendLine();
      sb.AppendLine("  }");
      sb.AppendLine("}");

      return sb.ToString();
    }

    private static void GenerateFileHeader(StringBuilder sb, string sourceName, string systemType)
    {
      sb.AppendLine("// <auto-generated>");
      sb.AppendLine($"// Generated by ECSReact ISystem Bridge Generator");
      sb.AppendLine($"// Source: {sourceName}");
      sb.AppendLine($"// Type: {systemType}");
      sb.AppendLine("// Do not modify this file directly - changes will be lost on regeneration");
      sb.AppendLine("// </auto-generated>");
      sb.AppendLine();
    }

    private void WriteGeneratedFile(string namespaceName, string systemName, string content)
    {
      string filePath = GetOutputFilePath(outputPath, namespaceName, systemName);
      string fullPath = Path.GetDirectoryName(filePath);

      if (!Directory.Exists(fullPath)) {
        Directory.CreateDirectory(fullPath);
      }

      File.WriteAllText(filePath, content);

      if (verboseLogging)
        Debug.Log($"Generated: {filePath}");
    }
  }
}