// Runs Auto Generate All's discovery and its four generation passes headless, skipping the
// window's modal dialogs, progress bar and AssetDatabase.Refresh. Output goes to
// Assets/_Generated/ (Constants.DEFAULT_OUTPUT_PATH), as the menu command's does.
//
// The passes don't refresh, so nothing compiles yet. Before ANY refresh or Editor focus, diff
// the output against the committed _Generated folders and then delete Assets/_Generated and
// Assets/_Generated.meta: if the samples are imported, a refresh compiles every generated type
// twice. Run with:
//   unity command script eval --file .claude/skills/review-pr/generate-all.cs --timeout 120 --result-only
//
// Set onlyNamespacePrefix to limit the run (e.g. "ECSReact.Samples.BattleSystem"); empty runs
// every namespace Auto Generate All would select by default (everything but ECSReact.Core).
var onlyNamespacePrefix = "";

var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
System.Type windowType = null;
foreach (var a in System.AppDomain.CurrentDomain.GetAssemblies())
  if (a.GetName().Name == "ECSReact.Core.Editor")
    windowType = a.GetType("ECSReact.Editor.CodeGeneration.AutoGenerateAllWindow");
if (windowType == null) return "AutoGenerateAllWindow not found: does ECSReact.Core.Editor compile?";

var sb = new System.Text.StringBuilder();
var window = UnityEngine.ScriptableObject.CreateInstance(windowType);
window.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
try
{
  windowType.GetMethod("discoverNamespaces", flags).Invoke(window, null);
  var discovered = (System.Collections.IDictionary)windowType.GetField("discoveredNamespaces", flags).GetValue(window);

  // List<NamespaceGroup> of the selected namespaces
  System.Type groupType = null;
  foreach (System.Collections.DictionaryEntry e in discovered) { groupType = e.Value.GetType(); break; }
  if (groupType == null) return "No namespaces discovered";
  var listType = typeof(System.Collections.Generic.List<>).MakeGenericType(groupType);
  var selected = (System.Collections.IList)System.Activator.CreateInstance(listType);

  var names = new System.Collections.Generic.List<string>();
  foreach (System.Collections.DictionaryEntry e in discovered) names.Add((string)e.Key);
  names.Sort(System.StringComparer.Ordinal);
  foreach (var n in names)
  {
    var g = discovered[n];
    bool include = (bool)groupType.GetField("includeInGeneration").GetValue(g);
    if (onlyNamespacePrefix.Length > 0) include = n.StartsWith(onlyNamespacePrefix, System.StringComparison.Ordinal);
    sb.AppendLine((include ? "[x] " : "[ ] ") + n + " (" + groupType.GetField("assemblyName").GetValue(g)
      + ", states=" + groupType.GetProperty("StateCount").GetValue(g)
      + ", reducers=" + groupType.GetProperty("IReducerCount").GetValue(g)
      + ", middleware=" + groupType.GetProperty("IMiddlewareCount").GetValue(g) + ")");
    if (include) selected.Add(g);
  }

  foreach (var pass in new[] {
    "generateISystemBridgesForNamespaces",
    "generateStateRegistryForNamespaces",
    "generateUIStateNotifierForNamespaces",
    "generateStateSubscriptionForNamespaces" })
  {
    var result = windowType.GetMethod(pass, flags).Invoke(window, new object[] { selected });
    var rt = result.GetType();
    sb.AppendLine(pass + ": success=" + rt.GetField("success").GetValue(result) + " | " + rt.GetField("summary").GetValue(result));
  }
}
finally
{
  UnityEngine.Object.DestroyImmediate(window);
}
return sb.ToString();
