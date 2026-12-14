using AGXUnity.Sensor;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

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

    [Test]
    public void FisheyeModelsSynchronizeAndReleaseReplacedNativeDistortions()
    {
      var sensor = CreateCameraSensor();
      var kannalaBrandt = new LensDistortionKannalaBrandt { Coefficients = new Vector4( 0.1f, 0.02f, 0.003f, 0.0004f ) };
      sensor.Lens.LensDistortion = kannalaBrandt;
      sensor.GetInitialized<CameraSensor>();
      var native = kannalaBrandt.Native;
      Assert.That( native.getK4(), Is.EqualTo( 0.0004 ).Within( 1e-7 ) );
      kannalaBrandt.Coefficients = new Vector4( 0.2f, 0.03f, 0.004f, 0.0005f );
      sensor.SynchronizeNative();
      Assert.That( kannalaBrandt.Native, Is.SameAs( native ) );
      Assert.That( native.getK1(), Is.EqualTo( 0.2 ).Within( 1e-7 ) );
      Assert.That( native.getK4(), Is.EqualTo( 0.0005 ).Within( 1e-7 ) );

      var doubleSphere = new LensDistortionUsenkoDemmel { Xi = 0.4f, Alpha = 0.6f };
      sensor.Lens.LensDistortion = doubleSphere;
      Assert.That( kannalaBrandt.Native, Is.Null );
      Assert.That( doubleSphere.Native.getXi(), Is.EqualTo( 0.4 ).Within( 1e-7 ) );
      doubleSphere.Alpha = 0.7f;
      Assert.That( doubleSphere.Native.getAlpha(), Is.EqualTo( 0.7 ).Within( 1e-7 ) );
      sensor.Lens.LensDistortion = null;
      Assert.That( doubleSphere.Native, Is.Null );
    }

    [Test]
    public void NativeFisheyeCallbacksUpdateTheExistingUnityConfiguration()
    {
      var sensor = CreateCameraSensor();
      sensor.GetInitialized<CameraSensor>();
      using var kannalaBrandt = new agxSensor.LensDistortionKannalaBrandt( 0.1, 0.02, 0.003, 0.0004 );
      kannalaBrandt.synchronizeParameters( sensor.Native, sensor.NativeLens, sensor.Native.getCameraBackend() );
      var configuration = sensor.Lens.LensDistortion as LensDistortionKannalaBrandt;
      Assert.That( configuration, Is.Not.Null );
      Assert.That( configuration.Coefficients.w, Is.EqualTo( 0.0004f ) );
      kannalaBrandt.setK4( 0.5 );
      kannalaBrandt.synchronizeParameters( sensor.Native, sensor.NativeLens, sensor.Native.getCameraBackend() );
      Assert.That( sensor.Lens.LensDistortion, Is.SameAs( configuration ) );
      Assert.That( configuration.Coefficients.w, Is.EqualTo( 0.5f ) );

      using var doubleSphere = new agxSensor.LensDistortionUsenkoDemmel( 0.4, 0.6 );
      doubleSphere.synchronizeParameters( sensor.Native, sensor.NativeLens, sensor.Native.getCameraBackend() );
      Assert.That( ( sensor.Lens.LensDistortion as LensDistortionUsenkoDemmel ).Xi, Is.EqualTo( 0.4f ) );
      Assert.That( configuration.Native, Is.Null );
    }

    [Test]
    public void LookupMapsSynchronizeBothDirectionsAndCopyBackendBuffers()
    {
      var sensor = CreateCameraSensor();
      var map = new Texture2D( 2, 1, TextureFormat.RGBAFloat, false, true );
      try {
        map.SetPixels( new[] { new Color( -0.2f, 0.1f, -1, 1 ), new Color( 0.2f, 0.1f, -1, 1 ) } );
        map.Apply();
        var lookup = new LensDistortionLookupTable { RayEnterDirections = map, RayExitPositions = map };
        sensor.Lens.LensDistortion = lookup;
        sensor.GetInitialized<CameraSensor>();
        var native = lookup.Native;
        Assert.That( native.getRayEnterDirectionResolution().x, Is.EqualTo( 2 ) );
        Assert.That( native.getRayEnterDirections()[ 1 ].z, Is.EqualTo( -1 ) );
        Assert.That( native.getRayExitPositions()[ 1 ].x, Is.EqualTo( 0.2 ).Within( 1e-7 ) );

        map.SetPixel( 1, 0, new Color( 0.3f, 0.4f, -1, 1 ) );
        map.Apply();
        sensor.SynchronizeNative();
        Assert.That( lookup.Native, Is.SameAs( native ) );
        Assert.That( native.getRayEnterDirections()[ 1 ].y, Is.EqualTo( 0.4 ).Within( 1e-7 ) );

        native.synchronizeParameters( sensor.Native, sensor.NativeLens, sensor.Native.getCameraBackend() );
        var copiedMap = lookup.RayEnterDirections;
        Assert.That( copiedMap, Is.Not.SameAs( map ) );
        Assert.That( copiedMap.GetPixel( 1, 0 ).b, Is.EqualTo( -1 ) );
        Assert.That( lookup.RayExitPositions.GetPixel( 1, 0 ).g, Is.EqualTo( 0.4f ) );
        sensor.Lens.LensDistortion = null;
        Assert.That( lookup.Native, Is.Null );
        Assert.That( map != null, Is.True );
      }
      finally {
        Object.DestroyImmediate( map );
      }
    }

    [TestCase( CameraSensor.LensDistortionModel.KannalaBrandt, false )]
    [TestCase( CameraSensor.LensDistortionModel.KannalaBrandt, true )]
    [TestCase( CameraSensor.LensDistortionModel.UsenkoDemmel, false )]
    [TestCase( CameraSensor.LensDistortionModel.UsenkoDemmel, true )]
    [TestCase( CameraSensor.LensDistortionModel.LookupTable, false )]
    [TestCase( CameraSensor.LensDistortionModel.LookupTable, true )]
    public void DistortionShaderMatchesNativeInverseMapping( CameraSensor.LensDistortionModel model, bool alternate )
    {
      if ( SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ||
           !SystemInfo.SupportsRenderTextureFormat( RenderTextureFormat.ARGBFloat ) )
        Assert.Ignore( "This test requires floating point GPU rendering." );

      // The otherwise empty test scene has not rendered a camera yet. Initialize URP
      // before selecting the fullscreen shader's render-pipeline-specific subshader.
      CreateCameraSensor().CameraComponent.Render();

      const int size = 16;
      const int sourceSize = 512;
      var source = new Texture2D( sourceSize, sourceSize, TextureFormat.RGBAFloat, false, true );
      var directions = new Texture2D( 2, 2, TextureFormat.RGBAFloat, false, true );
      var output = new RenderTexture( size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear );
      var readback = new Texture2D( size, size, TextureFormat.RGBAFloat, false, true );
      var material = new Material( Shader.Find( "AGXUnity/Shader Graph/CameraLensDistortion" ) );
      var previous = RenderTexture.active;
      agxSensor.LensDistortion native = null;
      try {
        output.Create();
#if UNITY_EDITOR
        UnityEditor.ShaderUtil.CompilePass( material, 0, true );
#endif
        // A dense point-sampled ramp measures UVs without a filtered footprint at image edges.
        source.filterMode = FilterMode.Point;
        source.wrapMode = TextureWrapMode.Clamp;
        var sourcePixels = new Color[ sourceSize * sourceSize ];
        for ( int y = 0; y < sourceSize; ++y )
          for ( int x = 0; x < sourceSize; ++x )
            sourcePixels[ y * sourceSize + x ] = new Color( ( x + 0.5f ) / sourceSize, ( y + 0.5f ) / sourceSize, 0, 1 );
        source.SetPixels( sourcePixels );
        source.Apply();
        var coefficients = alternate ? new Vector4( -0.3f, 0.02f, 0.003f, 0.0004f ) : Vector4.zero;
        var sphere = alternate ? new Vector2( 0.4f, 0.7f ) : Vector2.zero;
        if ( model == CameraSensor.LensDistortionModel.KannalaBrandt )
          native = new agxSensor.LensDistortionKannalaBrandt( coefficients.x, coefficients.y, coefficients.z, coefficients.w );
        else if ( model == CameraSensor.LensDistortionModel.UsenkoDemmel )
          native = new agxSensor.LensDistortionUsenkoDemmel( sphere.x, sphere.y );
        else {
          var pixels = new[] { new Color( -0.3f, -0.2f, -1, 1 ), new Color( 0.3f, -0.2f, -1, 1 ),
                               new Color( -0.3f, 0.2f, -1, 1 ), new Color( 0.3f, 0.2f, -1, 1 ) };
          if ( alternate )
            pixels[ 3 ] = new Color( 0, 0, 1, 1 );
          directions.SetPixels( pixels );
          directions.Apply();
          using var entries = new agx.Vec3Vector();
          foreach ( var pixel in pixels )
            entries.Add( new agx.Vec3( pixel.r, pixel.g, pixel.b ) );
          using var positions = new agx.Vec2Vector();
          native = new agxSensor.LensDistortionLookupTable( entries, new agx.Vec2i( 2, 2 ), positions,
            new agx.Vec2i( 0, 0 ), new agx.Bound2( new agx.Vec2( -0.8, -0.6 ), new agx.Vec2( 0.8, 0.6 ) ) );
        }

        var properties = new MaterialPropertyBlock();
        properties.SetTexture( "_SourceTexture", source );
        properties.SetFloat( "_AGXDistortionModel", (int)model );
        properties.SetVector( "_AGXFisheyeCoefficients", coefficients );
        properties.SetVector( "_AGXDoubleSphereCoefficients", sphere );
        properties.SetVector( "_AGXImagePlane", new Vector4( 2, 1.5f, -1, -0.75f ) );
        properties.SetVector( "_AGXImagePositionDomain", new Vector4( -0.8f, -0.6f, 0.8f, 0.6f ) );
        properties.SetFloat( "_AGXHasRayEnterDirections", 1 );
        properties.SetTexture( "_AGXRayEnterDirections", directions );
        using ( var commands = new CommandBuffer() ) {
          commands.SetRenderTarget( output );
          commands.SetViewport( new Rect( 0, 0, size, size ) );
          commands.DrawProcedural( Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1, properties );
          Graphics.ExecuteCommandBuffer( commands );
        }
        RenderTexture.active = output;
        readback.ReadPixels( new Rect( 0, 0, size, size ), 0, 0 );
        var actual = readback.GetPixels();
        for ( int y = 0; y < size; ++y ) {
          for ( int x = 0; x < size; ++x ) {
            var image = new agx.Vec3( 1, 2.0 * ( x + 0.5 ) / size - 1, 1.5 * ( y + 0.5 ) / size - 0.75 );
            var ray = native.getUndistortedDirection( image );
            float u = (float)( ray.y / ray.x + 1 ) / 2;
            float v = (float)( ray.z / ray.x + 0.75 ) / 1.5f;
            bool valid = ray.x > 1e-7 && u >= 0 && u <= 1 && v >= 0 && v <= 1;
            var pixel = actual[ y * size + x ];
            Assert.That( pixel.r, Is.EqualTo( valid ? Mathf.Clamp( u, 0.5f / sourceSize, 1 - 0.5f / sourceSize ) : 0 ).Within( 2e-3 ), $"Red at {x}, {y}" );
            Assert.That( pixel.g, Is.EqualTo( valid ? Mathf.Clamp( v, 0.5f / sourceSize, 1 - 0.5f / sourceSize ) : 0 ).Within( 2e-3 ), $"Green at {x}, {y}" );
          }
        }
      }
      finally {
        RenderTexture.active = previous;
        native?.Dispose();
        output.Release();
        Object.DestroyImmediate( source );
        Object.DestroyImmediate( directions );
        Object.DestroyImmediate( output );
        Object.DestroyImmediate( readback );
        Object.DestroyImmediate( material );
      }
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
