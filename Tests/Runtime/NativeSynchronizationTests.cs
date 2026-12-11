using AGXUnity;
using NUnit.Framework;
using UnityEngine;

namespace AGXUnityTesting.Runtime
{
  public class NativeSynchronizationTests : AGXUnityFixture
  {
    [Test]
    public void QueuedChangesWaitForSuccessfulInitialization()
    {
      var component = new GameObject( "NativeSynchronizationTest" ).AddComponent<NativeSynchronizationTestComponent>();
      component.RequestSynchronization();

      Simulation.Instance.DoStep();
      Assert.That( component.SynchronizationCount, Is.EqualTo( 0 ) );

      Assert.That( component.GetInitialized(), Is.SameAs( component ) );
      Simulation.Instance.DoStep();
      Assert.That( component.SynchronizationCount, Is.EqualTo( 1 ) );

      Simulation.Instance.DoStep();
      Assert.That( component.SynchronizationCount, Is.EqualTo( 1 ) );
    }
  }
}
