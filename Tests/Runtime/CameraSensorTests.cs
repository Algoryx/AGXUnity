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

    private struct Rgb8 { public byte R, G, B; }
    private struct Rgb16 { public ushort R, G, B; }
    private struct Rgb32 { public uint R, G, B; }
    private struct Rgb64 { public ulong R, G, B; }

    [TestCase( agxSensor.CameraColorOutput.ChannelType.U16 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.I16 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.U32 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.I32 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.F32 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.U64 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.I64 )]
    [TestCase( agxSensor.CameraColorOutput.ChannelType.F64 )]
    public void OutputStorageIsRecreatedWhenChannelSizeChanges( agxSensor.CameraColorOutput.ChannelType type )
    {
      var sensor = CreateCameraSensor();
      var output = new ColorOutput { Resolution = new Vector2Int( 3, 1 ), ChannelCount = 3 };
      var otherOutput = new ColorOutput();
      sensor.Outputs.Add( output );
      sensor.Outputs.Add( otherOutput );
      sensor.GetInitialized<CameraSensor>();

      output.Native.View<Rgb8>( out uint count );
      Assert.That( count, Is.EqualTo( 3 ) );
      var initialNative = output.Native;
      var otherNative = otherOutput.Native;
      output.Gamma = 2.2f;
      Assert.That( output.Native, Is.SameAs( initialNative ) );

      output.ChannelType = type;
      Assert.That( output.Native, Is.Not.SameAs( initialNative ) );
      Assert.That( otherOutput.Native, Is.SameAs( otherNative ) );
      Assert.That( sensor.Native.getOutputHandler().getNumChildren(), Is.EqualTo( 2 ) );
      Assert.That( output.Native.getChannelType(), Is.EqualTo( type ) );
      if ( type == agxSensor.CameraColorOutput.ChannelType.U16 || type == agxSensor.CameraColorOutput.ChannelType.I16 )
        output.Native.View<Rgb16>( out count );
      else if ( type == agxSensor.CameraColorOutput.ChannelType.U64 || type == agxSensor.CameraColorOutput.ChannelType.I64 ||
                type == agxSensor.CameraColorOutput.ChannelType.F64 )
        output.Native.View<Rgb64>( out count );
      else
        output.Native.View<Rgb32>( out count );
      Assert.That( count, Is.EqualTo( 3 ) );

      var wideNative = output.Native;
      output.ChannelType = agxSensor.CameraColorOutput.ChannelType.U8;
      Assert.That( output.Native, Is.Not.SameAs( wideNative ) );
      output.Native.View<Rgb8>( out count );
      Assert.That( count, Is.EqualTo( 3 ) );
      Assert.That( sensor.Native.getOutputHandler().getNumChildren(), Is.EqualTo( 2 ) );
    }

    [Test]
    public void OutputStorageHandlesShrinkingAndChannelCountChanges()
    {
      var sensor = CreateCameraSensor();
      var output = new ColorOutput { Resolution = new Vector2Int( 3, 1 ), ChannelCount = 3 };
      sensor.Outputs.Add( output );
      sensor.GetInitialized<CameraSensor>();
      output.Native.View<Rgb8>( out _ );
      var native = output.Native;

      output.Resolution = Vector2Int.one;
      Assert.That( output.Native, Is.Not.SameAs( native ) );
      output.Native.View<Rgb8>( out uint count );
      Assert.That( count, Is.EqualTo( 1 ) );
      native = output.Native;

      output.ChannelCount = 4;
      Assert.That( output.Native, Is.Not.SameAs( native ) );
      output.Native.View<Color32>( out count );
      Assert.That( count, Is.EqualTo( 1 ) );
      Assert.That( sensor.Native.getOutputHandler().getNumChildren(), Is.EqualTo( 1 ) );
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
