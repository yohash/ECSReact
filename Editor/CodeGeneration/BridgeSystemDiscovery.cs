using System;
using System.Collections.Generic;
using System.Reflection;
using ECSReact.Core;

namespace ECSReact.Editor.CodeGeneration
{
  /// <summary>
  /// Finds [Reducer] / [Middleware] structs and describes the ISystem bridge generated for each.
  /// Shared by ISystemBridgeGenerator and AutoGenerateAll, and used to see every system in every
  /// namespace when ordering by Order value.
  /// </summary>
  public static class BridgeSystemDiscovery
  {
    public const string ReducerGroup = "ReducerSystemGroup";
    public const string FixedReducerGroup = "FixedReducerSystemGroup";
    public const string MiddlewareGroup = "MiddlewareSystemGroup";
    public const string FixedMiddlewareGroup = "FixedMiddlewareSystemGroup";

    /// <summary>Describes <paramref name="type"/> if it is a [Reducer] struct implementing IReducer&lt;,&gt;.</summary>
    public static bool TryCreateReducerInfo(Type type, out ReducerInfo info)
    {
      info = null;
      var attribute = type.GetCustomAttribute<ReducerAttribute>();
      if (attribute == null || !type.IsValueType)
        return false;

      foreach (var iface in type.GetInterfaces()) {
        if (!iface.IsGenericType || iface.GetGenericTypeDefinition() != typeof(IReducer<,>))
          continue;

        var genericArgs = iface.GetGenericArguments();
        info = new ReducerInfo
        {
          structType = type,
          structName = type.Name,
          namespaceName = type.Namespace ?? "Global",
          stateType = genericArgs[0].Name,
          stateNamespaceName = genericArgs[0].Namespace ?? "Global",
          actionType = genericArgs[1].Name,
          actionNamespaceName = genericArgs[1].Namespace ?? "Global",
          disableBurst = attribute.DisableBurst,
          order = attribute.Order,
          isFixedLane = genericArgs[1].GetCustomAttribute<FixedStepActionAttribute>(false) != null,
          systemName = attribute.SystemName ?? $"{type.Name}_System",
          shouldGenerate = true
        };
        return true;
      }

      return false;
    }

    /// <summary>Describes <paramref name="type"/> if it is a [Middleware] struct implementing IMiddleware&lt;&gt;.</summary>
    public static bool TryCreateMiddlewareInfo(Type type, out MiddlewareInfo info)
    {
      info = null;
      var attribute = type.GetCustomAttribute<MiddlewareAttribute>();
      if (attribute == null || !type.IsValueType)
        return false;

      foreach (var iface in type.GetInterfaces()) {
        if (!iface.IsGenericType || iface.GetGenericTypeDefinition() != typeof(IMiddleware<>))
          continue;

        var genericArgs = iface.GetGenericArguments();
        info = new MiddlewareInfo
        {
          structType = type,
          structName = type.Name,
          namespaceName = type.Namespace ?? "Global",
          actionType = genericArgs[0].Name,
          actionNamespaceName = genericArgs[0].Namespace ?? "Global",
          disableBurst = attribute.DisableBurst,
          order = attribute.Order,
          isFixedLane = genericArgs[0].GetCustomAttribute<FixedStepActionAttribute>(false) != null,
          systemName = attribute.SystemName ?? $"{type.Name}_System",
          shouldGenerate = true
        };
        return true;
      }

      return false;
    }

    /// <summary>Every [Reducer] and [Middleware] struct in every loaded assembly, all namespaces included.</summary>
    public static void DiscoverAll(out List<ReducerInfo> reducers, out List<MiddlewareInfo> middleware)
    {
      reducers = new List<ReducerInfo>();
      middleware = new List<MiddlewareInfo>();

      foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies()) {
        Type[] types;
        try {
          types = assembly.GetTypes();
        } catch (ReflectionTypeLoadException e) {
          types = Array.FindAll(e.Types, t => t != null);
        } catch (Exception) {
          continue;
        }

        foreach (var type in types) {
          try {
            if (TryCreateReducerInfo(type, out var reducer))
              reducers.Add(reducer);
            if (TryCreateMiddlewareInfo(type, out var mw))
              middleware.Add(mw);
          } catch (Exception) {
            // A type whose attributes or interfaces can't be loaded is not a system we can generate.
          }
        }
      }
    }

    /// <summary>Fully qualified name of the generated system, matching the namespace the generator writes.</summary>
    public static string SystemFullName(string namespaceName, string systemName) => $"{namespaceName}.{systemName}";

    public static string SystemFullName(ReducerInfo reducer) => SystemFullName(reducer.namespaceName, reducer.systemName);

    public static string SystemFullName(MiddlewareInfo middleware) => SystemFullName(middleware.namespaceName, middleware.systemName);

    /// <summary>
    /// Fully qualified name of the [Reducer] / [Middleware] struct itself, for <c>global::</c> references.
    /// Taken from the struct's type, so a struct in the global namespace is named as such rather than
    /// under the "Global" namespace its bridge is generated into (#20).
    /// </summary>
    public static string LogicTypeName(Type structType, string namespaceName, string structName) =>
      structType?.FullName?.Replace('+', '.') ?? $"{namespaceName}.{structName}";

    public static string LogicTypeName(ReducerInfo reducer) =>
      LogicTypeName(reducer.structType, reducer.namespaceName, reducer.structName);

    public static string LogicTypeName(MiddlewareInfo middleware) =>
      LogicTypeName(middleware.structType, middleware.namespaceName, middleware.structName);

    /// <summary>The update group the generated reducer system is placed in.</summary>
    public static string GroupOf(ReducerInfo reducer) => reducer.isFixedLane ? FixedReducerGroup : ReducerGroup;

    /// <summary>The update group the generated middleware system is placed in.</summary>
    public static string GroupOf(MiddlewareInfo middleware) => middleware.isFixedLane ? FixedMiddlewareGroup : MiddlewareGroup;
  }
}
