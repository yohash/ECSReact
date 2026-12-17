using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace ECSReact.Core
{
  /// <summary>
  /// Creates and tears down state singletons, running the optional <see cref="IInitializableState"/>
  /// and <see cref="IDisposable"/> hooks.
  ///
  /// A state is built, given its defaults and initialized in one synchronous call, so no system
  /// ever sees it with unallocated collections. Each disposable state is tracked with its world's EntityManager, so
  /// <see cref="StateTeardownSystem"/> can still free it if the world is disposed before the
  /// SceneStateManager (for example when exiting Play Mode).
  ///
  /// The hooks run on a boxed copy of the state: one allocation per state at creation and one at
  /// teardown. That keeps generated registries unchanged; registries generated before these hooks
  /// existed get them without being regenerated.
  /// </summary>
  public static class StateLifecycle
  {
    private struct TrackedState
    {
      public EntityManager entityManager;
      public Entity entity;
      public IStateInfo info;
    }

    private static readonly List<TrackedState> trackedStates = new();

    // Static state survives entering Play Mode when domain reload is disabled.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void resetStatics() => trackedStates.Clear();

    /// <summary>
    /// Create the singleton entity for a state, apply its serialized defaults (if any), then call
    /// <see cref="IInitializableState.Initialize"/> if the state implements it.
    /// </summary>
    public static Entity CreateState(EntityManager entityManager, IStateInfo info,
      FixedString64Bytes name, string defaultsJson = null)
    {
      var entity = info.CreateSingleton(entityManager, name);
      if (entity == Entity.Null)
        return entity;

      try {
        object data = null;

        if (!string.IsNullOrEmpty(defaultsJson)) {
          try {
            data = info.DeserializeJson(defaultsJson);
          } catch (Exception e) {
            Debug.LogWarning($"[StateLifecycle] Failed to apply defaults for {name}: {e.Message}");
          }
        }

        if (typeof(IInitializableState).IsAssignableFrom(info.Type)) {
          data ??= info.GetComponent(entityManager, entity);
          // The interface call mutates the boxed copy, which is written back below.
          ((IInitializableState)data).Initialize();
        }

        if (data != null)
          info.SetComponent(entityManager, entity, data);
      } catch {
        // Don't leave a half-built singleton behind.
        entityManager.DestroyEntity(entity);
        throw;
      }

      if (typeof(IDisposable).IsAssignableFrom(info.Type)) {
        trackedStates.Add(new TrackedState { entityManager = entityManager, entity = entity, info = info });
      }

      return entity;
    }

    /// <summary>
    /// Call <see cref="IDisposable.Dispose"/> on a state, if it implements it, and write the
    /// disposed value back. The entity is kept. Safe to call more than once.
    /// </summary>
    public static void DisposeState(EntityManager entityManager, IStateInfo info, Entity entity)
    {
      untrack(entityManager, entity);

      if (!typeof(IDisposable).IsAssignableFrom(info.Type))
        return;
      if (!entityManager.Exists(entity) || !entityManager.HasComponent(entity, ComponentType.ReadOnly(info.Type)))
        return;

      var data = info.GetComponent(entityManager, entity);
      ((IDisposable)data).Dispose();
      info.SetComponent(entityManager, entity, data);
    }

    /// <summary>
    /// Dispose a state (see <see cref="DisposeState"/>) and destroy its singleton entity.
    /// </summary>
    public static void DestroyState(EntityManager entityManager, IStateInfo info, Entity entity)
    {
      DisposeState(entityManager, info, entity);
      if (entityManager.Exists(entity))
        entityManager.DestroyEntity(entity);
    }

    /// <summary>
    /// Dispose every tracked state that belongs to <paramref name="world"/>. Called by
    /// <see cref="StateTeardownSystem"/> while the world is being disposed.
    /// </summary>
    internal static void DisposeAllInWorld(World world)
    {
      var entityManager = world.EntityManager;

      // DisposeState removes entries, so walk a snapshot.
      foreach (var tracked in trackedStates.ToArray()) {
        if (tracked.entityManager != entityManager)
          continue;

        try {
          DisposeState(entityManager, tracked.info, tracked.entity);
        } catch (Exception e) {
          untrack(entityManager, tracked.entity);
          Debug.LogError($"[StateLifecycle] Failed to dispose {tracked.info.Name}: {e}");
        }
      }
    }

    /// <summary>Number of disposable states still awaiting disposal. For tests and diagnostics.</summary>
    public static int TrackedStateCount => trackedStates.Count;

    private static void untrack(EntityManager entityManager, Entity entity)
    {
      trackedStates.RemoveAll(t => t.entityManager == entityManager && t.entity == entity);
    }
  }
}
