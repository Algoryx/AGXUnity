using AGXUnity;
using NUnit.Framework;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace AGXUnityTesting.Editor
{
  public class NativeSynchronizationTests
  {
    private NativeSynchronizationTestComponent m_component;

    [SetUp]
    public void SetUp()
    {
      m_component = new GameObject( "NativeSynchronizationTest" ).AddComponent<NativeSynchronizationTestComponent>();
      ScriptComponent.SynchronizePendingNativeChanges();
    }

    [TearDown]
    public void TearDown()
    {
      if ( m_component != null )
        Object.DestroyImmediate( m_component.gameObject );
      ScriptComponent.SynchronizePendingNativeChanges();
    }

    [Test]
    public void SerializedEditsAreDeferredAndCoalesced()
    {
      int initialCount = m_component.SynchronizationCount;
      var serialized = new SerializedObject( m_component );
      serialized.FindProperty( "m_value" ).floatValue = 1.0f;
      serialized.ApplyModifiedPropertiesWithoutUndo();
      serialized.FindProperty( "m_value" ).floatValue = 2.0f;
      serialized.ApplyModifiedPropertiesWithoutUndo();

      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount ) );
      Assert.That( m_component.AppliedValue, Is.EqualTo( 0.0f ) );

      ScriptComponent.SynchronizePendingNativeChanges();
      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount + 1 ) );
      Assert.That( m_component.AppliedValue, Is.EqualTo( 2.0f ) );

      ScriptComponent.SynchronizePendingNativeChanges();
      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount + 1 ) );
    }

    [Test]
    public void ValidationFromWorkerThreadsSynchronizesOnMainThread()
    {
      int initialCount = m_component.SynchronizationCount;
      int mainThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
      int synchronizationThread = -1;
      m_component.OnSynchronize = () => synchronizationThread = System.Threading.Thread.CurrentThread.ManagedThreadId;

      Task.WaitAll( Task.Run( m_component.RequestSynchronization ),
                    Task.Run( m_component.RequestSynchronization ) );
      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount ) );

      ScriptComponent.SynchronizePendingNativeChanges();
      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount + 1 ) );
      Assert.That( synchronizationThread, Is.EqualTo( mainThread ) );
    }

    [Test]
    public void ChangesRequestedDuringSynchronizationAreKeptForNextUpdate()
    {
      int initialCount = m_component.SynchronizationCount;
      m_component.OnSynchronize = m_component.RequestSynchronization;
      m_component.RequestSynchronization();

      ScriptComponent.SynchronizePendingNativeChanges();
      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount + 1 ) );

      m_component.OnSynchronize = null;
      ScriptComponent.SynchronizePendingNativeChanges();
      Assert.That( m_component.SynchronizationCount, Is.EqualTo( initialCount + 2 ) );
    }

    [Test]
    public void DestroyedComponentsAreSkipped()
    {
      bool synchronized = false;
      m_component.OnSynchronize = () => synchronized = true;
      m_component.RequestSynchronization();
      Object.DestroyImmediate( m_component.gameObject );

      Assert.DoesNotThrow( ScriptComponent.SynchronizePendingNativeChanges );
      Assert.That( synchronized, Is.False );
    }
  }
}
