using NUnit.Framework;
using Unity.Entities;
using ECSReact.Editor.CodeGeneration;

namespace ECSReact.Tests.Editor
{
  public class CompiledEdgeTargetA { }
  public class CompiledEdgeTargetB { }

  // Not a system: only the attributes are read, by reflection.
  [UpdateAfter(typeof(CompiledEdgeTargetB))]
  [UpdateAfter(typeof(CompiledEdgeTargetA))]
  public class CompiledEdgeSource { }

  /// <summary>
  /// Review of #18: the generator reads the [UpdateAfter] edges of compiled systems it does not
  /// regenerate, to avoid redundant edges and cycles with out-of-date files.
  /// </summary>
  public class CompiledEdgeTests
  {
    [Test]
    public void CompiledUpdateAfterTargets_ReturnsFullNames()
    {
      var targets = ISystemBridgeGenerator.CompiledUpdateAfterTargets(typeof(CompiledEdgeSource));

      CollectionAssert.AreEquivalent(new[]
      {
        typeof(CompiledEdgeTargetA).FullName,
        typeof(CompiledEdgeTargetB).FullName,
      }, targets);
    }

    [Test]
    public void CompiledUpdateAfterTargets_NoAttributes_IsEmpty()
    {
      CollectionAssert.IsEmpty(ISystemBridgeGenerator.CompiledUpdateAfterTargets(typeof(CompiledEdgeTargetA)));
    }
  }
}
