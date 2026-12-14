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

    [TestCase( false )]
    [TestCase( true )]
    public void SelectingDifferentSensorResetsOutputSelection( bool isDepth )
    {
      SelectedSensor.DepthOutputs.Add( new DepthOutput() );
      Invoke( isDepth ? "SelectDepthOutput" : "SelectOutput", 0 );
      var other = CreateSensor( SensorName + "Other" );

      SetSensor( other );

      Assert.That( SelectedSensor, Is.SameAs( other ) );
      Assert.That( Field( "m_selectedOutputIndex" ).GetValue( m_window ), Is.EqualTo( -1 ) );
      Assert.That( Field( "m_selectedOutput" ).GetValue( m_window ), Is.Null );
      Assert.That( Field( "m_selectedDepthOutput" ).GetValue( m_window ), Is.Null );
      Assert.That( Field( "m_selectedIsDepth" ).GetValue( m_window ), Is.False );
    }

    [UnityTest]
    public IEnumerator SceneReloadRestoresSelectionAndAcceptsTheLiveSensorWrapper() => SceneReloadSelection( false );

    [UnityTest]
    public IEnumerator SceneReloadRestoresTheSelectedDepthOutput() => SceneReloadSelection( true );

    private IEnumerator SceneReloadSelection( bool isDepth )
    {
      EditorSettings.enterPlayModeOptionsEnabled = true;
      EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
      var original = SelectedSensor;
      original.DepthOutputs.Add( new DepthOutput() );
      Invoke( isDepth ? "SelectDepthOutput" : "SelectOutput", 0 );

      yield return new EnterPlayMode( expectDomainReload: false );

      var live = Resources.FindObjectsOfTypeAll<CameraSensor>().Single( sensor => sensor.name == SensorName );
      Assert.That( original == null, Is.True );
      Assert.That( original.GetInstanceID(), Is.EqualTo( live.GetInstanceID() ) );
      Assert.That( SelectedSensor != null, Is.True );
      Assert.That( SelectedSensor, Is.SameAs( live ) );
      AssertSelectedOutput( live, isDepth );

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
      Invoke( isDepth ? "SelectDepthOutput" : "SelectOutput", 0 );

      yield return new ExitPlayMode();

      var restored = Resources.FindObjectsOfTypeAll<CameraSensor>().Single( sensor => sensor.name == SensorName );
      Assert.That( SelectedSensor != null, Is.True );
      Assert.That( SelectedSensor, Is.SameAs( restored ) );
      AssertSelectedOutput( restored, isDepth );
    }

    [Test]
    public void DepthSelectionSurvivesColorAdditionsAndDepthReordering()
    {
      var sensor = SelectedSensor;
      var first = new DepthOutput();
      var second = new DepthOutput();
      sensor.DepthOutputs.Add( first );
      sensor.DepthOutputs.Add( second );
      Invoke( "SelectDepthOutput", 1 );
      sensor.Outputs.Add( new ColorOutput() );
      sensor.DepthOutputs.Move( 1, 0 );
      Invoke( "ValidateOutputSelection" );
      Assert.That( Field( "m_selectedDepthOutput" ).GetValue( m_window ), Is.SameAs( second ) );
      Assert.That( Field( "m_selectedOutputIndex" ).GetValue( m_window ), Is.EqualTo( 0 ) );
      var names = (string[])typeof( CameraSensorPreviewWindow ).GetMethod( "GetOutputNames", PrivateInstance ).Invoke( m_window, null );
      Assert.That( names.Length, Is.EqualTo( 5 ) );
      Assert.That( names[ 1 ], Does.StartWith( "Color output 0" ) );
      Assert.That( names[ 3 ], Does.StartWith( "Depth output 0" ) );
      sensor.DepthOutputs.Remove( second );
      Invoke( "ValidateOutputSelection" );
      Assert.That( Field( "m_selectedOutputIndex" ).GetValue( m_window ), Is.EqualTo( -1 ) );
      Assert.That( Field( "m_selectedDepthOutput" ).GetValue( m_window ), Is.Null );
    }

    [Test]
    public void DepthPreviewUsesCapturedUnitsAndRefreshesWhenItsRangeChanges()
    {
      var output = new DepthOutput();
      SelectedSensor.DepthOutputs.Add( output );
      var frame = new DepthOutput.CapturedFrame( new uint[] { 4 }, Vector2Int.one, 1,
                                               agxSensor.CameraDepthOutput.ChannelType.U32, 1.0, 0.5f );
      typeof( DepthOutput ).GetProperty( nameof( DepthOutput.LatestFrame ) ).GetSetMethod( true )
                          .Invoke( output, new object[] { frame } );
      typeof( DepthOutput ).GetField( "m_hasUnreadData", PrivateInstance ).SetValue( output, true );
      output.DepthUnit = 0.01f;
      Invoke( "SelectDepthOutput", 0 );
      Field( "m_depthPreviewRange" ).SetValue( m_window, 4.0f );
      Invoke( "UpdateOutputPreview" );
      var texture = (Texture2D)Field( "m_previewTexture" ).GetValue( m_window );
      Assert.That( texture.GetPixels32()[ 0 ], Is.EqualTo( new Color32( 128, 128, 128, 255 ) ) );
      Assert.That( output.HasUnreadData(), Is.True );
      Field( "m_depthPreviewRange" ).SetValue( m_window, 8.0f );
      Field( "m_nextPreviewUpdate" ).SetValue( m_window, 0.0 );
      Invoke( "UpdateOutputPreview" );
      Assert.That( Field( "m_previewTexture" ).GetValue( m_window ), Is.SameAs( texture ) );
      Assert.That( texture.GetPixels32()[ 0 ], Is.EqualTo( new Color32( 191, 191, 191, 255 ) ) );
      Assert.That( Field( "m_previewTimeStamp" ).GetValue( m_window ), Is.EqualTo( 1.0 ) );
      Assert.That( output.HasUnreadData(), Is.True );
      Invoke( "SelectOutput", 0 );
      Assert.That( texture == null, Is.True );
      Assert.That( Field( "m_selectedDepthOutput" ).GetValue( m_window ), Is.Null );
    }

    private void AssertSelectedOutput( CameraSensor sensor, bool isDepth )
    {
      object expected = isDepth ? (object)sensor.DepthOutputs[ 0 ] : sensor.Outputs[ 0 ];
      Assert.That( Field( isDepth ? "m_selectedDepthOutput" : "m_selectedOutput" ).GetValue( m_window ), Is.SameAs( expected ) );
      Assert.That( Field( "m_selectedIsDepth" ).GetValue( m_window ), Is.EqualTo( isDepth ) );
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

    private void Invoke( string name ) => typeof( CameraSensorPreviewWindow ).GetMethod( name, PrivateInstance ).Invoke( m_window, null );

    private void SetSensor( CameraSensor sensor ) => Invoke( "SetSensor", sensor );
  }
}
