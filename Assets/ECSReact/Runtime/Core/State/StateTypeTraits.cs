using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Collections.LowLevel.Unsafe;

namespace ECSReact.Core
{
  /// <summary>
  /// Facts about state types that change detection depends on. Each answer is computed once per
  /// type, by reflection, and cached.
  /// </summary>
  public static class StateTypeTraits
  {
    private static readonly Dictionary<Type, bool> holdsNativeContainersCache = new();

    /// <summary>
    /// True if <paramref name="type"/> has a field, directly or inside a nested struct, that is a
    /// handle to memory a copy of the struct would share: a native container (any type marked
    /// [NativeContainer], e.g. NativeArray, NativeList, NativeHashMap), an Unsafe* collection from
    /// Unity.Collections.LowLevel.Unsafe, or a pointer. BlobAssetReference fields don't count: blob
    /// data is immutable. Copies of such a state share those
    /// contents, so Equals can't detect changes made inside them.
    /// </summary>
    public static bool HoldsNativeContainers(Type type)
    {
      lock (holdsNativeContainersCache) {
        if (!holdsNativeContainersCache.TryGetValue(type, out bool holds)) {
          holds = scan(type, new HashSet<Type>());
          holdsNativeContainersCache[type] = holds;
        }
        return holds;
      }
    }

    private static bool scan(Type type, HashSet<Type> visited)
    {
      if (!visited.Add(type))
        return false;

      const BindingFlags instanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
      foreach (var field in type.GetFields(instanceFields)) {
        var fieldType = field.FieldType;
        if (isImmutableHandle(fieldType))
          continue;
        if (isSharedMemoryHandle(fieldType))
          return true;
        // Look inside nested structs the user defined; primitives and enums hold no handles.
        if (fieldType.IsValueType && !fieldType.IsPrimitive && !fieldType.IsEnum && scan(fieldType, visited))
          return true;
      }
      return false;
    }

    // Blob assets are immutable, so a shared handle to one doesn't hide changes from Equals.
    private static bool isImmutableHandle(Type type)
    {
      return type.Namespace == "Unity.Entities" && type.Name.StartsWith("BlobAssetReference", StringComparison.Ordinal);
    }

    private static bool isSharedMemoryHandle(Type type)
    {
      if (type.IsPointer)
        return true;
      if (type.IsDefined(typeof(NativeContainerAttribute), inherit: false))
        return true;
      // UnsafeList<T>, UnsafeHashMap<K,V>, UnsafeText, ...: unchecked containers, still handles.
      return type.Namespace == "Unity.Collections.LowLevel.Unsafe" && type.Name.StartsWith("Unsafe", StringComparison.Ordinal);
    }
  }
}
