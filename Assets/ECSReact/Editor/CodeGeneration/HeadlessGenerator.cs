using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ECSReact.Editor.CodeGeneration
{
  /// <summary>
  /// Creates a generator <see cref="EditorWindow"/> that is never shown, for driving its
  /// generation methods from code (Auto Generate All, tests).
  ///
  /// Generators are ScriptableObjects, so creating one with <c>new</c> makes Unity log
  /// "must be instantiated using the ScriptableObject.CreateInstance method" (issue #22). This
  /// creates it with <see cref="ScriptableObject.CreateInstance{T}"/> instead and destroys it
  /// when the scope is disposed. While it is being created, <see cref="IsCreating"/> is true, so
  /// the generator's <c>OnEnable</c> can skip the type discovery its window needs: the caller
  /// passes the namespaces to generate.
  /// </summary>
  /// <example>
  /// <code>
  /// using (var gen = HeadlessGenerator.Create&lt;StateRegistryGenerator&gt;())
  ///   gen.Instance.GenerateRegistryForNamespace(ns, ref files);
  /// </code>
  /// </example>
  public static class HeadlessGenerator
  {
    /// <summary>
    /// True while <see cref="Create{T}"/> is creating a generator. A generator's <c>OnEnable</c>
    /// returns early when this is set.
    /// </summary>
    public static bool IsCreating { get; private set; }

    /// <summary>Creates a hidden, unsaved instance of <typeparamref name="T"/>.</summary>
    public static Scope<T> Create<T>() where T : EditorWindow
    {
      bool wasCreating = IsCreating;
      IsCreating = true;
      try {
        var instance = ScriptableObject.CreateInstance<T>();
        instance.hideFlags = HideFlags.HideAndDontSave;
        return new Scope<T>(instance);
      } finally {
        IsCreating = wasCreating;
      }
    }

    /// <summary>Owns a headless generator and destroys it when disposed.</summary>
    public sealed class Scope<T> : IDisposable where T : EditorWindow
    {
      /// <summary>The generator. Null once the scope is disposed.</summary>
      public T Instance { get; private set; }

      internal Scope(T instance)
      {
        Instance = instance;
      }

      public void Dispose()
      {
        if (Instance != null)
          Object.DestroyImmediate(Instance);
        Instance = null;
      }
    }
  }
}
