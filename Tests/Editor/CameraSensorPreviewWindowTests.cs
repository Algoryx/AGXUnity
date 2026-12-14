using AGXUnity.Sensor;
using AGXUnityEditor.Windows;
using NUnit.Framework;
using System.Collections;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace AGXUnityTesting.Editor
{
  public class CameraSensorPreviewWindowTests
  {
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const string SensorName = "CameraSensorPreviewWindowTest";
    private CameraSensorPreviewWindow m_window;
    private bool m_previousOptionsEnabled;
    private EnterPlayModeOptions m_previousOptions;

    [SetUp]
    public void SetUp()
    {
      m_previousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
      m_previousOptions = EditorSettings.enterPlayModeOptions;
      m_window = ScriptableObject.CreateInstance<CameraSensorPreviewWindow>();
      var sensor = CreateSensor( SensorName );
      sensor.Outputs.Add( new ColorOutput() );
      SetSensor( sensor );
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
      if ( EditorApplication.isPlaying )
        yield return new ExitPlayMode();
      EditorSettings.enterPlayModeOptionsEnabled = m_previousOptionsEnabled;
      EditorSettings.enterPlayModeOptions = m_previousOptions;
      Object.DestroyImmediate( m_window );
      foreach ( var sensor in Resources.FindObjectsOfTypeAll<CameraSensor>() )
        if ( sensor.name == SensorName || sensor.name == SensorName + "Other" )
          Object.DestroyImmediate( sensor.gameObject );
    }

    [Test]
    public void ClearingSensorDoesNotRestoreThePreviousSelection()
    {
      SetSensor( null );
      Invoke( "OnPlayModeStateChanged", PlayModeStateChange.EnteredEditMode );
      Assert.That( SelectedSensor, Is.Null );
    }

    [Test]
    public void SelectingDifferentSensorResetsOutputSelection()
    {
      Invoke( "SelectOutput", 0 );
      var other = CreateSensor( SensorName + "Other" );

      SetSensor( other );

      Assert.That( SelectedSensor, Is.SameAs( other ) );
      Assert.That( Field( "m_selectedOutputIndex" ).GetValue( m_window ), Is.EqualTo( -1 ) );
      Assert.That( Field( "m_selectedOutput" ).GetValue( m_window ), Is.Null );
    }

    [UnityTest]
    public IEnumerator SceneReloadRestoresSelectionAndAcceptsTheLiveSensorWrapper()
    {
      EditorSettings.enterPlayModeOptionsEnabled = true;
      EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
      var original = SelectedSensor;
      Invoke( "SelectOutput", 0 );

      yield return new EnterPlayMode( expectDomainReload: false );

      var live = Resources.FindObjectsOfTypeAll<CameraSensor>().Single( sensor => sensor.name == SensorName );
      Assert.That( original == null, Is.True );
      Assert.That( original.GetInstanceID(), Is.EqualTo( live.GetInstanceID() ) );
      Assert.That( SelectedSensor != null, Is.True );
      Assert.That( SelectedSensor, Is.SameAs( live ) );
      Assert.That( Field( "m_selectedOutput" ).GetValue( m_window ), Is.SameAs( live.Outputs[ 0 ] ) );

      // The destroyed and live wrappers compare equal in Unity. Reselecting the
      // live wrapper must replace the stale one rather than ignore the selection.
      Field( "m_sensor" ).SetValue( m_window, original );
      SetSensor( live );
      Assert.That( SelectedSensor != null, Is.True );
      Assert.That( SelectedSensor, Is.SameAs( live ) );

      var other = CreateSensor( SensorName + "Other" );
      SetSensor( other );
      Assert.That( SelectedSensor, Is.SameAs( other ) );
      SetSensor( live );
      Invoke( "SelectOutput", 0 );

      yield return new ExitPlayMode();

      var restored = Resources.FindObjectsOfTypeAll<CameraSensor>().Single( sensor => sensor.name == SensorName );
      Assert.That( SelectedSensor != null, Is.True );
      Assert.That( SelectedSensor, Is.SameAs( restored ) );
      Assert.That( Field( "m_selectedOutput" ).GetValue( m_window ), Is.SameAs( restored.Outputs[ 0 ] ) );
    }

    private static CameraSensor CreateSensor( string name )
    {
      var gameObject = new GameObject( name );
      // Selection does not require the native camera backend to initialize.
      gameObject.SetActive( false );
      return gameObject.AddComponent<CameraSensor>();
    }

    private CameraSensor SelectedSensor => (CameraSensor)Field( "m_sensor" ).GetValue( m_window );

    private static FieldInfo Field( string name ) => typeof( CameraSensorPreviewWindow ).GetField( name, PrivateInstance );

    private void Invoke( string name, object value ) =>
      typeof( CameraSensorPreviewWindow ).GetMethod( name, PrivateInstance ).Invoke( m_window, new[] { value } );

    private void SetSensor( CameraSensor sensor ) => Invoke( "SetSensor", sensor );
  }
}
