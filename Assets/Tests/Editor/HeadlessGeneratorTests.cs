using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using ECSReact.Editor.CodeGeneration;

namespace ECSReact.Tests.Editor
{
  /// <summary>
  /// Issue #22: Auto Generate All created its generators with <c>new</c>, and Unity logged a
  /// "must be instantiated using the ScriptableObject.CreateInstance method" warning for each.
  /// <see cref="HeadlessGenerator"/> creates them with CreateInstance, skips the window's type
  /// discovery (and its "Discovered N state types" log), and destroys them afterwards.
  /// </summary>
  public class HeadlessGeneratorTests
  {
    private static void AssertQuietLifecycle<T>() where T : EditorWindow
    {
      T instance;
      using (var scope = HeadlessGenerator.Create<T>()) {
        instance = scope.Instance;
        Assert.That(instance != null, $"{typeof(T).Name} was not created");
        Assert.That(instance.hideFlags, Is.EqualTo(HideFlags.HideAndDontSave));
        Assert.That(HeadlessGenerator.IsCreating, Is.False, "IsCreating must be reset once creation returns");
      }

      Assert.That(instance == null, $"{typeof(T).Name} was not destroyed when the scope was disposed");
      LogAssert.NoUnexpectedReceived();
    }

    [Test] public void ISystemBridgeGenerator_CreatesAndDestroysWithoutLogging() => AssertQuietLifecycle<ISystemBridgeGenerator>();
    [Test] public void StateRegistryGenerator_CreatesAndDestroysWithoutLogging() => AssertQuietLifecycle<StateRegistryGenerator>();
    [Test] public void UIStateNotifierGenerator_CreatesAndDestroysWithoutLogging() => AssertQuietLifecycle<UIStateNotifierGenerator>();
    [Test] public void StateSubscriptionHelperGenerator_CreatesAndDestroysWithoutLogging() => AssertQuietLifecycle<StateSubscriptionHelperGenerator>();

    [Test]
    public void Dispose_IsIdempotent()
    {
      var scope = HeadlessGenerator.Create<StateRegistryGenerator>();
      scope.Dispose();
      Assert.DoesNotThrow(scope.Dispose);
      Assert.That(scope.Instance, Is.Null);
    }
  }
}
