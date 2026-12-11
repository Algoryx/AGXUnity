using AGXUnity.Sensor;
using NUnit.Framework;
using UnityEngine;

namespace AGXUnityTesting.Runtime
{
  public class CameraSensorTests : AGXUnityFixture
  {
    private CameraSensor CreateCameraSensor()
    {
      var gameObject = new GameObject( "CameraSensorTest" );
      var sensor = gameObject.AddComponent<CameraSensor>();
      sensor.Lens.FocalLength = 0.05f;
      sensor.Lens.Autofocus = false;
      sensor.Lens.MinimumFocusDistance = 0.2f;
      sensor.Lens.FocusDistance = 4.0f;
      sensor.Lens.FStop = 2.8f;
      sensor.Photodetector.SensorSize = new Vector2( 0.036f, 0.024f );
      sensor.Photodetector.ISO = 200;
      sensor.Photodetector.ShutterSpeed = 0.01f;
      sensor.Photodetector.Resolution = new Vector2Int( 64, 32 );
      return sensor;
    }

    [Test]
    public void ScalarPropertiesSynchronizeNativeCamera()
    {
      var sensor = CreateCameraSensor();
      sensor.GetInitialized<CameraSensor>();

      var lens = sensor.NativeLens as agxSensor.CameraLensSingleElement;
      var detector = sensor.NativePhotodetector as agxSensor.CameraCMOSSensor;

      Assert.That( lens.getFocalLength(), Is.EqualTo( 0.05 ).Within( 1.0e-6 ) );
      Assert.That( lens.getFocusDistance(), Is.EqualTo( 4.0 ).Within( 1.0e-6 ) );
      Assert.That( lens.getFStop(), Is.EqualTo( 2.8 ).Within( 1.0e-6 ) );
      Assert.That( lens.isAutofocusEnabled(), Is.False );
      Assert.That( detector.getSize().x, Is.EqualTo( 0.036 ).Within( 1.0e-6 ) );
      Assert.That( detector.getSize().y, Is.EqualTo( 0.024 ).Within( 1.0e-6 ) );
      Assert.That( detector.getISO(), Is.EqualTo( 200.0 ).Within( 1.0e-6 ) );
      Assert.That( detector.getShutterSpeed(), Is.EqualTo( 0.01 ).Within( 1.0e-6 ) );
      Assert.That( detector.getResolution().x, Is.EqualTo( 64 ) );
      Assert.That( detector.getResolution().y, Is.EqualTo( 32 ) );
    }

    [Test]
    public void RepeatedSynchronizationReusesNativeSubcomponents()
    {
      var sensor = CreateCameraSensor();
      var spotlight = new Illuminator();
      var pointLight = new Illuminator { IlluminatorType = Illuminator.Type.Point };
      var distortion = new LensDistortionBrownConrady();
      sensor.Illuminators.Add( spotlight );
      sensor.Illuminators.Add( pointLight );
      sensor.Lens.LensDistortion = distortion;
      sensor.GetInitialized<CameraSensor>();

      var nativeSpotlight = spotlight.Native;
      var nativePointLight = pointLight.Native;
      var nativeDistortion = distortion.Native;

      spotlight.Intensity = 25.0f;
      sensor.Lens.FStop = 4.0f;
      sensor.SynchronizeNative();
      sensor.SynchronizeNative();

      Assert.That( spotlight.Native, Is.SameAs( nativeSpotlight ) );
      Assert.That( pointLight.Native, Is.SameAs( nativePointLight ) );
      Assert.That( distortion.Native, Is.SameAs( nativeDistortion ) );
      Assert.That( sensor.Native.getModel().getIlluminators().Count, Is.EqualTo( 2 ) );
      Assert.That( ( spotlight.Native as agxSensor.CameraSpotlight ).getIntensity(), Is.EqualTo( 25.0 ) );
      Assert.That( ( sensor.NativeLens as agxSensor.CameraLensSingleElement ).getFStop(), Is.EqualTo( 4.0 ) );
    }

    [Test]
    public void CollectionsHotSynchronizeAfterInitialization()
    {
      var sensor = CreateCameraSensor();
      sensor.GetInitialized<CameraSensor>();

      var outputA = new ColorOutput();
      var outputB = new ColorOutput();
      var illuminatorA = new Illuminator();
      var illuminatorB = new Illuminator { IlluminatorType = Illuminator.Type.Point };

      sensor.Outputs.Add( outputA );
      sensor.Outputs.Add( outputB );
      sensor.Illuminators.Add( illuminatorA );
      sensor.Illuminators.Add( illuminatorB );

      Assert.That( outputA.Native, Is.Not.Null );
      Assert.That( outputB.Native, Is.Not.Null );
      Assert.That( sensor.Native.getOutputHandler().getNumChildren(), Is.EqualTo( 2 ) );
      Assert.That( sensor.Native.getModel().getIlluminators().Count, Is.EqualTo( 2 ) );

      sensor.Outputs.Move( 1, 0 );
      sensor.Illuminators.Move( 1, 0 );
      Assert.That( sensor.Outputs[ 0 ], Is.SameAs( outputB ) );
      Assert.That( sensor.Illuminators[ 0 ], Is.SameAs( illuminatorB ) );

      illuminatorA.IlluminatorType = Illuminator.Type.Point;
      Assert.That( illuminatorA.Native, Is.TypeOf<agxSensor.CameraPointLight>() );

      Assert.That( sensor.Outputs.Remove( outputA ), Is.True );
      Assert.That( sensor.Illuminators.Remove( illuminatorA ), Is.True );
      Assert.That( outputA.Native, Is.Null );
      Assert.That( illuminatorA.Native, Is.Null );
      Assert.That( sensor.Native.getOutputHandler().getNumChildren(), Is.EqualTo( 1 ) );
      Assert.That( sensor.Native.getModel().getIlluminators().Count, Is.EqualTo( 1 ) );
    }

#if UNITY_EDITOR
    [Test]
    public void SerializedChangesReachNativeBeforePreStepCallbacks()
    {
      var sensor = CreateCameraSensor();
      var illuminator = new Illuminator();
      var distortion = new LensDistortionBrownConrady();
      sensor.Illuminators.Add( illuminator );
      sensor.Lens.LensDistortion = distortion;
      sensor.GetInitialized<CameraSensor>();
      var nativeIlluminator = illuminator.Native;
      var nativeDistortion = distortion.Native;

      var serialized = new UnityEditor.SerializedObject( sensor );
      serialized.FindProperty( "m_lens.m_focalLength" ).floatValue = 0.08f;
      serialized.FindProperty( "m_photoDetector.m_iso" ).intValue = 400;
      serialized.FindProperty( "m_illuminators.m_backing.Array.data[0].m_intensity" ).floatValue = 35.0f;
      serialized.ApplyModifiedPropertiesWithoutUndo();

      bool callbackInvoked = false;
      AGXUnity.StepCallbackFunctions.StepCallbackDef callback = () => {
        callbackInvoked = true;
        Assert.That( ( sensor.NativeLens as agxSensor.CameraLensSingleElement ).getFocalLength(),
                     Is.EqualTo( 0.08 ).Within( 1.0e-6 ) );
        Assert.That( ( sensor.NativePhotodetector as agxSensor.CameraCMOSSensor ).getISO(), Is.EqualTo( 400 ) );
        Assert.That( sensor.CameraComponent.focalLength, Is.EqualTo( 80.0f ).Within( 1.0e-4f ) );
        Assert.That( illuminator.Native, Is.SameAs( nativeIlluminator ) );
        Assert.That( distortion.Native, Is.SameAs( nativeDistortion ) );
        Assert.That( sensor.Native.getModel().getIlluminators().Count, Is.EqualTo( 1 ) );
        Assert.That( ( illuminator.Native as agxSensor.CameraSpotlight ).getIntensity(), Is.EqualTo( 35.0 ) );
      };

      AGXUnity.Simulation.Instance.StepCallbacks.PreStepForward += callback;
      try {
        AGXUnity.Simulation.Instance.DoStep();
        Assert.That( callbackInvoked, Is.True );
      }
      finally {
        AGXUnity.Simulation.Instance.StepCallbacks.PreStepForward -= callback;
      }
    }
#endif
  }
}
