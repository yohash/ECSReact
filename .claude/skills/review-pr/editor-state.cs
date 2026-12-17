// Compile gate and Editor state for an ECSReact PR review. Reports whether scripts compile,
// whether Burst compilation is on, the Entities version Unity resolved, the package.json
// version on disk, whether the samples are imported in place, leaked headless generator
// windows, and every type in the loaded ECSReact.* assemblies, so you can check that the PR's
// new types resolve and its deleted ones don't. Run with:
//   unity command script eval --file .claude/skills/review-pr/editor-state.cs --timeout 60 --result-only
var sb = new System.Text.StringBuilder();
sb.AppendLine("scriptCompilationFailed=" + UnityEditor.EditorUtility.scriptCompilationFailed);
sb.AppendLine("isCompiling=" + UnityEditor.EditorApplication.isCompiling);
sb.AppendLine("isPlaying=" + UnityEditor.EditorApplication.isPlaying);
sb.AppendLine("unity=" + UnityEngine.Application.unityVersion);

// Burst is a hard dependency of ECSReact, but look it up by name so this script still runs
// if a PR breaks the reference
var burst = System.Type.GetType("Unity.Burst.BurstCompiler, Unity.Burst");
sb.AppendLine(burst == null
  ? "burst=not loaded"
  : "burst.IsEnabled=" + burst.GetProperty("IsEnabled").GetValue(null));

foreach (var p in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
  if (p.name == "com.unity.entities" || p.name == "com.unity.burst" || p.name == "com.unity.collections"
      || p.name == "com.unity.mathematics" || p.name == "com.unity.physics" || p.name == "com.unity.test-framework")
    sb.AppendLine("package " + p.name + " " + p.version);

// ECSReact is embedded under Assets/, so Package Manager doesn't register it: read package.json
var pkgPath = "Assets/ECSReact/package.json";
if (System.IO.File.Exists(pkgPath))
{
  var m = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(pkgPath), "\"version\"\\s*:\\s*\"([^\"]+)\"");
  sb.AppendLine("ecsreact.package.json.version=" + (m.Success ? m.Groups[1].Value : "?"));
}

// Samples imported in place (Samples~ renamed to Samples) and stray generator output
sb.AppendLine("samplesImported=" + System.IO.Directory.Exists("Assets/ECSReact/Samples"));
sb.AppendLine("samplesTildeExists=" + System.IO.Directory.Exists("Assets/ECSReact/Samples~"));
sb.AppendLine("assetsGeneratedExists=" + System.IO.Directory.Exists("Assets/_Generated"));
sb.AppendLine("prVerificationExists=" + System.IO.Directory.Exists("Assets/_PRVerification"));

// Generator windows alive. Docked windows (m_Parent set) are the user's; the others leaked
var windowTypes = new[] {
  "ECSReact.Editor.CodeGeneration.ISystemBridgeGenerator",
  "ECSReact.Editor.CodeGeneration.StateRegistryGenerator",
  "ECSReact.Editor.CodeGeneration.UIStateNotifierGenerator",
  "ECSReact.Editor.CodeGeneration.StateSubscriptionHelperGenerator",
  "ECSReact.Editor.CodeGeneration.AutoGenerateAllWindow" };
var parentField = typeof(UnityEditor.EditorWindow).GetField("m_Parent",
  System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
foreach (var a in System.AppDomain.CurrentDomain.GetAssemblies())
{
  if (a.GetName().Name != "ECSReact.Core.Editor") continue;
  foreach (var tn in windowTypes)
  {
    var t = a.GetType(tn);
    if (t == null) { sb.AppendLine("window " + tn + " missing"); continue; }
    int docked = 0, orphaned = 0;
    foreach (var o in UnityEngine.Resources.FindObjectsOfTypeAll(t))
    {
      if (parentField != null && parentField.GetValue(o) != null) docked++; else orphaned++;
    }
    sb.AppendLine("window " + t.Name + " docked=" + docked + " orphaned=" + orphaned);
  }
}

var assemblies = new System.Collections.Generic.List<System.Reflection.Assembly>();
foreach (var a in System.AppDomain.CurrentDomain.GetAssemblies())
  if (a.GetName().Name.StartsWith("ECSReact.", System.StringComparison.Ordinal))
    assemblies.Add(a);
assemblies.Sort((x, y) => string.CompareOrdinal(x.GetName().Name, y.GetName().Name));

foreach (var a in assemblies)
{
  System.Type[] types;
  try { types = a.GetTypes(); }
  catch (System.Reflection.ReflectionTypeLoadException e) { types = e.Types; }
  var names = new System.Collections.Generic.List<string>();
  foreach (var t in types)
    if (t != null && !t.FullName.StartsWith("<") && !t.FullName.Contains("+<")
        && !t.FullName.StartsWith("UnitySourceGenerated") && !t.FullName.Contains("__codegen")
        && !t.FullName.StartsWith("__"))
      names.Add(t.FullName);
  names.Sort(System.StringComparer.Ordinal);
  sb.AppendLine("assembly " + a.GetName().Name + " (" + names.Count + " types)");
  foreach (var n in names)
    sb.AppendLine("  " + n);
}
return sb.ToString();
