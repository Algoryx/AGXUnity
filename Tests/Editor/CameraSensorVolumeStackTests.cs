#if HAS_URP
using AGXUnity.Rendering.PostProcessing;
using AGXUnity.Sensor;
using NUnit.Framework;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AGXUnityTesting.Editor
{
  public class CameraSensorVolumeStackTests
  {
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private const int VolumeLayer = 30;
    private readonly List<GameObject> m_objects = new();
    private VolumeProfile m_sceneProfile;
    private bool m_initializedVolumeManager;

    [SetUp]
    public void SetUp()
    {
      if ( GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset )
        Assert.Ignore( "This test requires the Universal Render Pipeline." );

      m_initializedVolumeManager = !VolumeManager.instance.isInitialized;
      if ( m_initializedVolumeManager )
        VolumeManager.instance.Initialize();

      m_sceneProfile = ScriptableObject.CreateInstance<VolumeProfile>();
      var depthOfField = m_sceneProfile.Add<DepthOfField>();
      depthOfField.focusDistance.Override( 42.0f );
      m_sceneProfile.Add<Bloom>().intensity.Override( 1.75f );
      m_sceneProfile.Add<AGXLensDistortion>().type.Override( CameraSensor.LensDistortionModel.None );
      var volumeObject = CreateObject( "Scene volume" );
      volumeObject.layer = VolumeLayer;
      var volume = volumeObject.AddComponent<Volume>();
      volume.isGlobal = true;
      volume.priority = float.MaxValue;
      volume.sharedProfile = m_sceneProfile;
    }

    [TearDown]
    public void TearDown()
    {
      foreach ( var obj in m_objects ) {
        if ( obj.TryGetComponent<CameraSensor>( out var sensor ) ) {
          Invoke( sensor, "OnDisable" );
          Invoke( sensor, "ReleaseVolumeProfile" );
        }
        Object.DestroyImmediate( obj );
      }
      m_objects.Clear();
      if ( m_sceneProfile != null ) {
        foreach ( var component in m_sceneProfile.components )
          Object.DestroyImmediate( component );
        Object.DestroyImmediate( m_sceneProfile );
      }
      if ( m_initializedVolumeManager )
        VolumeManager.instance.Deinitialize();
    }

    [Test]
    public void ColocatedSensorsKeepTheirLensSettingsAndSceneEffectsSeparate()
    {
      var first = CreateSensor( 3.0f, 0.1f );
      var second = CreateSensor( 7.0f, -0.2f );
      var activeStack = VolumeManager.instance.stack;

      Prepare( first );
      var firstStack = Stack( first );
      Prepare( second );
      var secondStack = Stack( second );
      Prepare( first );

      Assert.That( first.transform.position, Is.EqualTo( second.transform.position ) );
      Assert.That( firstStack, Is.Not.SameAs( secondStack ) );
      Assert.That( Stack( first ), Is.SameAs( firstStack ) );
      Assert.That( firstStack.GetComponent<DepthOfField>().focusDistance.value, Is.EqualTo( 3.0f ) );
      Assert.That( secondStack.GetComponent<DepthOfField>().focusDistance.value, Is.EqualTo( 7.0f ) );
      Assert.That( firstStack.GetComponent<AGXLensDistortion>().radialCoefficients.value.x, Is.EqualTo( 0.1f ) );
      Assert.That( secondStack.GetComponent<AGXLensDistortion>().radialCoefficients.value.x, Is.EqualTo( -0.2f ) );
      Assert.That( firstStack.GetComponent<Bloom>().intensity.value, Is.EqualTo( 1.75f ) );
      Assert.That( secondStack.GetComponent<Bloom>().intensity.value, Is.EqualTo( 1.75f ) );
      Assert.That( VolumeManager.instance.stack, Is.SameAs( activeStack ) );

      var ordinaryStack = VolumeManager.instance.CreateStack();
      try {
        VolumeManager.instance.Update( ordinaryStack, first.transform, 1 << VolumeLayer );
        Assert.That( ordinaryStack.GetComponent<DepthOfField>().focusDistance.value, Is.EqualTo( 42.0f ) );
        Assert.That( ordinaryStack.GetComponent<AGXLensDistortion>().type.value, Is.EqualTo( CameraSensor.LensDistortionModel.None ) );
        Assert.That( ordinaryStack.GetComponent<Bloom>().intensity.value, Is.EqualTo( 1.75f ) );
      }
      finally {
        VolumeManager.instance.DestroyStack( ordinaryStack );
      }
    }

    [Test]
    public void SceneChangesAndLensChangesReachTheNextPreparedStack()
    {
      var sensor = CreateSensor( 3.0f, 0.1f );
      Prepare( sensor );
      sensor.Lens.FocusDistance = 11.0f;
      sensor.Lens.LensDistortion = null;
      m_sceneProfile.TryGet( out Bloom bloom );
      bloom.intensity.Override( 2.5f );

      Prepare( sensor );

      Assert.That( Stack( sensor ).GetComponent<DepthOfField>().focusDistance.value, Is.EqualTo( 11.0f ) );
      Assert.That( Stack( sensor ).GetComponent<AGXLensDistortion>().type.value, Is.EqualTo( CameraSensor.LensDistortionModel.None ) );
      Assert.That( Stack( sensor ).GetComponent<Bloom>().intensity.value, Is.EqualTo( 2.5f ) );
    }

    [Test]
    public void DisablingRestoresCameraSettingsAndDisposesOnlyTheSensorStack()
    {
      var sensor = CreateSensor( 3.0f, 0.1f );
      var camera = sensor.CameraComponent;
      var data = camera.GetUniversalAdditionalCameraData();
      camera.SetVolumeFrameworkUpdateMode( VolumeFrameworkUpdateMode.EveryFrame );
      var previousStack = VolumeManager.instance.CreateStack();
      data.volumeStack = previousStack;
      try {
        Prepare( sensor );
        var ownedStack = Stack( sensor );
        VolumeManager.instance.stack = ownedStack;

        Invoke( sensor, "OnDisable" );

        Assert.That( ownedStack.isValid, Is.False );
        Assert.That( previousStack.isValid, Is.True );
        Assert.That( data.volumeStack, Is.SameAs( previousStack ) );
        Assert.That( camera.GetVolumeFrameworkUpdateMode(), Is.EqualTo( VolumeFrameworkUpdateMode.EveryFrame ) );
        Assert.That( VolumeManager.instance.stack, Is.Not.SameAs( ownedStack ) );

        Prepare( sensor );
        Assert.That( Stack( sensor ), Is.Not.SameAs( ownedStack ) );
        Assert.That( Stack( sensor ).isValid, Is.True );
      }
      finally {
        Invoke( sensor, "OnDisable" );
        VolumeManager.instance.DestroyStack( previousStack );
        data.volumeStack = null;
      }
    }

    [Test]
    public void InvalidatedStacksAreRecreated()
    {
      var sensor = CreateSensor( 3.0f, 0.1f );
      Prepare( sensor );
      var invalidated = Stack( sensor );
      VolumeManager.instance.DestroyStack( invalidated );

      Prepare( sensor );

      Assert.That( Stack( sensor ), Is.Not.SameAs( invalidated ) );
      Assert.That( Stack( sensor ).isValid, Is.True );
      Assert.That( Stack( sensor ).GetComponent<DepthOfField>().focusDistance.value, Is.EqualTo( 3.0f ) );
    }

    private GameObject CreateObject( string name )
    {
      var obj = new GameObject( name );
      m_objects.Add( obj );
      return obj;
    }

    private CameraSensor CreateSensor( float focusDistance, float radialCoefficient )
    {
      var obj = CreateObject( "Camera sensor" );
      // These tests exercise rendering configuration without initializing AGX.
      obj.SetActive( false );
      var sensor = obj.AddComponent<CameraSensor>();
      sensor.Lens.Autofocus = false;
      sensor.Lens.FocusDistance = focusDistance;
      sensor.Lens.LensDistortion = new LensDistortionBrownConrady {
        RadialCoefficients = new Vector3( radialCoefficient, 0.0f, 0.0f )
      };
      sensor.CameraComponent.GetUniversalAdditionalCameraData().volumeLayerMask = 1 << VolumeLayer;
      return sensor;
    }

    private static void Invoke( CameraSensor sensor, string method ) =>
      typeof( CameraSensor ).GetMethod( method, PrivateInstance ).Invoke( sensor, null );

    private static void Prepare( CameraSensor sensor ) => Invoke( sensor, "PrepareVolumeStack" );
    private static VolumeStack Stack( CameraSensor sensor ) => sensor.CameraComponent.GetUniversalAdditionalCameraData().volumeStack;
  }
}
#endif
