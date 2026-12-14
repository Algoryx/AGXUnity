using AGXUnity.Sensor;
using AGXUnity.Utils;
using NUnit.Framework;
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Utils;
using Object = UnityEngine.Object;

namespace AGXUnityTesting.Runtime
{
  public class CameraBackendTests : AGXUnityFixture
  {
    private CameraSensor CreateSensor()
    {
      var sensor = new GameObject( "Camera backend test" ).AddComponent<CameraSensor>();
      sensor.Lens.Autofocus = false;
      sensor.Lens.FocalLength = 0.05f;
      sensor.Photodetector.SensorSize = new Vector2( 0.036f, 0.024f );
      sensor.Photodetector.Resolution = new Vector2Int( 64, 32 );
      return sensor;
    }

    [Test]
    public void CameraPoseUsesTheNativeOpticalAxesAndPreservesUnityPoseOnInitialization()
    {
      var sensor = CreateSensor();
      sensor.transform.SetPositionAndRotation( new Vector3( 1, 2, 3 ), Quaternion.Euler( 12, 25, 40 ) );
      var expectedRotation = sensor.transform.rotation;
      sensor.GetInitialized<CameraSensor>();
      sensor.Native.synchronizeGraphics( AGXUnity.Simulation.Instance.Native.getRenderManager() );
      Assert.That( Vector3.Distance( sensor.transform.position, new Vector3( 1, 2, 3 ) ), Is.LessThan( 1e-5f ) );
      Assert.That( Quaternion.Angle( sensor.transform.rotation, expectedRotation ), Is.LessThan( 0.01f ) );

      sensor.SynchronizeUnityChanges = false;
      sensor.Native.getFrame().setMatrix( agx.AffineMatrix4x4.identity() );
      sensor.Native.synchronizeGraphics( AGXUnity.Simulation.Instance.Native.getRenderManager() );
      Assert.That( sensor.transform.position.magnitude, Is.LessThan( 1e-5f ) );
      Assert.That( Vector3.Angle( sensor.transform.forward, Vector3.left ), Is.LessThan( 0.01f ) );
      Assert.That( Vector3.Angle( sensor.transform.up, Vector3.forward ), Is.LessThan( 0.01f ) );
    }

    [Test]
    public void UnityPoseChangesReachTheNativeCameraBeforeSimulation()
    {
      var sensor = CreateSensor();
      sensor.GetInitialized<CameraSensor>();
      sensor.transform.SetPositionAndRotation( new Vector3( 4, 5, 6 ), Quaternion.Euler( 30, 60, 10 ) );
      AGXUnity.Simulation.Instance.DoStep();
      var frame = sensor.Native.getFrame();
      Assert.That( Vector3.Distance( frame.getTranslate().ToHandedVector3(), sensor.transform.position ), Is.LessThan( 1e-5f ) );
      Assert.That( Vector3.Angle( frame.transformVectorToWorld( new agx.Vec3( 1, 0, 0 ) ).ToHandedVector3(), sensor.transform.forward ), Is.LessThan( 0.01f ) );
      Assert.That( Vector3.Angle( frame.transformVectorToWorld( new agx.Vec3( 0, 0, 1 ) ).ToHandedVector3(), sensor.transform.up ), Is.LessThan( 0.01f ) );
    }

    [TestCase( false )]
    [TestCase( true )]
    public void NativeCameraParentedToMovingBodyKeepsItsLocalPose( bool synchronizeUnityChanges )
    {
      var simulation = AGXUnity.Simulation.Instance;
      var body = new GameObject( "Camera parent" ).AddComponent<AGXUnity.RigidBody>();
      body.GetInitialized<AGXUnity.RigidBody>();
      var sensor = CreateSensor();
      sensor.transform.SetParent( body.transform, false );
      sensor.transform.localPosition = new Vector3( 0, 0, 2 );
      sensor.Illuminators.Add( new Illuminator() );
      sensor.GetInitialized<CameraSensor>();
      sensor.SynchronizeUnityChanges = synchronizeUnityChanges;
      sensor.Native.getFrame().setParent( body.Native.getFrame() );
      body.Native.setVelocity( new agx.Vec3( 1, 0, 0 ) );
      simulation.DoStep();
      var position = sensor.Native.getFrame().getTranslate().ToHandedVector3();
      Assert.That( Vector3.Distance( sensor.transform.position, position ), Is.LessThan( 1e-5f ) );
      Assert.That( Vector3.Distance( sensor.transform.localPosition, new Vector3( 0, 0, 2 ) ), Is.LessThan( 1e-5f ) );
      var light = sensor.transform.Find( "Active Illumination" ).GetChild( 0 );
      Assert.That( Vector3.Distance( light.position, sensor.transform.position ), Is.LessThan( 1e-5f ) );
    }

    [Test]
    public void LightProxiesSynchronizeSettingsAndTheirCameraRelativeTransforms()
    {
      var sensor = CreateSensor();
      var spotlight = new Illuminator();
      var point = new Illuminator { IlluminatorType = Illuminator.Type.Point };
      sensor.Illuminators.Add( spotlight );
      sensor.Illuminators.Add( point );
      sensor.GetInitialized<CameraSensor>();
      Assert.That( sensor.Native.getIlluminators().Count, Is.EqualTo( 2 ) );
      var spotProxy = sensor.Native.getIlluminators()[ 0 ].get();
      var pointProxy = sensor.Native.getIlluminators()[ 1 ].get();
      var nativeSpot = (agxSensor.CameraSpotlight)spotlight.Native;
      nativeSpot.setColor( new agx.Vec3( 0.2, 0.4, 0.8 ) );
      nativeSpot.setIntensity( 50 );
      nativeSpot.setConeAngle( new agx.RangeReal( System.Math.PI / 12, System.Math.PI / 6 ) );
      nativeSpot.setFlashDuration( double.PositiveInfinity );
      var offset = agx.AffineMatrix4x4.identity();
      offset.setTranslate( new agx.Vec3( 1, 0, 0 ) );
      spotProxy.getFrame().setLocalMatrix( offset );
      spotProxy.synchronizeGraphics( AGXUnity.Simulation.Instance.Native.getRenderManager() );

      var unitySpot = sensor.transform.Find( "Active Illumination" ).GetChild( 0 ).GetComponent<Light>();
      Assert.That( unitySpot.type, Is.EqualTo( LightType.Spot ) );
      Assert.That( unitySpot.spotAngle, Is.EqualTo( 60 ).Within( 1e-4 ) );
      Assert.That( unitySpot.innerSpotAngle, Is.EqualTo( 30 ).Within( 1e-4 ) );
      Assert.That( unitySpot.color, Is.EqualTo( new Color( 0.2f, 0.4f, 0.8f ) ) );
      Assert.That( spotlight.Intensity, Is.EqualTo( 50 ) );
      Assert.That( unitySpot.enabled, Is.True );
      Assert.That( Vector3.Distance( unitySpot.transform.position, sensor.transform.position + sensor.transform.forward ), Is.LessThan( 1e-5f ) );

      var nativePoint = (agxSensor.CameraPointLight)point.Native;
      nativePoint.setIntensity( 25 );
      nativePoint.setColor( new agx.Vec3( 0.5, 0.25, 0.75 ) );
      pointProxy.synchronizeGraphics( AGXUnity.Simulation.Instance.Native.getRenderManager() );
      var unityPoint = sensor.transform.Find( "Active Illumination" ).GetChild( 1 ).GetComponent<Light>();
      Assert.That( unityPoint.type, Is.EqualTo( LightType.Point ) );
      Assert.That( point.Color, Is.EqualTo( new Color( 0.5f, 0.25f, 0.75f ) ) );
      Assert.That( point.Intensity, Is.EqualTo( 25 ) );
      Assert.That( unityPoint.intensity, Is.GreaterThan( 0 ) );

      sensor.SynchronizeNative();
      Assert.That( sensor.Native.getIlluminators().Count, Is.EqualTo( 2 ) );
      sensor.Illuminators.Remove( spotlight );
      Assert.That( sensor.Native.getIlluminators().Count, Is.EqualTo( 1 ) );
    }

    [Test]
    public void ExposureCallbacksPreserveNativeSettingsAndRefreshFlashIntensity()
    {
      var sensor = CreateSensor();
      sensor.Lens.FStop = 1;
      var light = new Illuminator { FlashDuration = 0.02f };
      sensor.Illuminators.Add( light );
      sensor.GetInitialized<CameraSensor>();
      light.Flash();
      var unityLight = sensor.transform.Find( "Active Illumination" ).GetChild( 0 ).GetComponent<Light>();
      float previousIntensity = unityLight.intensity;
      var native = (agxSensor.CameraCMOSSensor)sensor.NativePhotodetector;
      native.setISO( 100 );
      native.setShutterSpeed( 1 );
      native.setResolution( new agx.Vec2i( 96, 48 ) );
      native.setManualExposureCompensation( 2 );
      native.synchronizeParameters( sensor.Native, sensor.Native.getCameraBackend() );
      Assert.That( sensor.Photodetector.AutoExposure, Is.False );
      Assert.That( sensor.Photodetector.ExposureCompensation, Is.EqualTo( 2 ) );
      Assert.That( sensor.Photodetector.ShutterSpeed, Is.EqualTo( 1 ) );
      Assert.That( sensor.Photodetector.Resolution, Is.EqualTo( new Vector2Int( 96, 48 ) ) );
      Assert.That( native.getISO(), Is.EqualTo( 100 ) );
      Assert.That( ExposureEV( sensor ), Is.EqualTo( 2 ).Within( 1e-5 ) );
      Assert.That( unityLight.intensity, Is.LessThan( previousIntensity ) );
      native.setAutoExposure( 6 );
      native.synchronizeParameters( sensor.Native, sensor.Native.getCameraBackend() );
      Assert.That( sensor.Photodetector.AutoExposure, Is.True );
      Assert.That( sensor.Photodetector.DynamicRange, Is.EqualTo( 6 ) );
      light.FlashDuration = 0;
      light.Flash();
      Assert.That( unityLight.enabled, Is.False );
      Assert.That( float.IsFinite( unityLight.intensity ), Is.True );
    }

    private static float ExposureEV( CameraSensor sensor ) => (float)typeof( CameraPhotodetector )
      .GetMethod( "GetExposureEV", BindingFlags.Instance | BindingFlags.NonPublic ).Invoke( sensor.Photodetector, new object[] { sensor.Lens } );

    [UnityTest]
    public IEnumerator AutomaticExposureMetersTheImageAndRespectsTheDynamicRange()
    {
      if ( !SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback )
        Assert.Ignore( "Exposure metering requires compute shaders and GPU readback." );
      var sensor = CreateSensor();
      sensor.CameraComponent.enabled = false;
      sensor.Lens.FStop = 1;
      sensor.Photodetector.ISO = 100;
      sensor.Photodetector.ShutterSpeed = 1;
      sensor.Photodetector.DynamicRange = 1;
      sensor.GetInitialized<CameraSensor>();
      var source = new RenderTexture( 16, 16, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear );
      var previous = RenderTexture.active;
      try {
        source.Create();
        RenderTexture.active = source;
        GL.Clear( false, true, new Color( 0.125f, 0.125f, 0.125f ) );
        typeof( CameraPhotodetector ).GetMethod( "MeterExposure", BindingFlags.Instance | BindingFlags.NonPublic )
          .Invoke( sensor.Photodetector, new object[] { source, sensor.Lens } );
        for ( int i = 0; i < 60 && (bool)typeof( CameraPhotodetector ).GetField( "m_meterPending", BindingFlags.Instance | BindingFlags.NonPublic ).GetValue( sensor.Photodetector ); ++i )
          yield return null;
        // The image asks for two stops, while this sensor permits one stop of amplification.
        Assert.That( ExposureEV( sensor ), Is.EqualTo( 1 ).Within( 1e-3 ) );
        sensor.Photodetector.DynamicRange = 4;
        Assert.That( ExposureEV( sensor ), Is.EqualTo( 2 ).Within( 1e-3 ) );
      }
      finally {
        RenderTexture.active = previous;
        source.Release();
        Object.DestroyImmediate( source );
      }
    }

    [Test]
    public void ColorMappingMatrixRoundTripsThroughNativeParameters()
    {
      var sensor = CreateSensor();
      var output = new ColorOutput();
      sensor.Outputs.Add( output );
      sensor.GetInitialized<CameraSensor>();
      using var mapping = new agxSensor.Matrix4x4();
      var values = new double[] { 0, 1, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0.1, 0.2, 0.3, 1 };
      System.Runtime.InteropServices.Marshal.Copy( values, 0, agxSensor.Matrix4x4.getCPtr( mapping ).Handle, 16 );
      output.Native.setColorMappingMatrix( mapping );
      output.Native.synchronizeParameters( sensor.Native, sensor.Native.getCameraBackend() );
      Assert.That( output.ColorMapping.MultiplyPoint3x4( new Vector3( 0.2f, 0.4f, 0.6f ) ),
                   Is.EqualTo( new Vector3( 0.7f, 0.4f, 0.7f ) ).Using( Vector3ComparerWithEqualsOperator.Instance ) );
    }

    [UnityTest]
    public IEnumerator ColorCapturesApplyTheConfiguredMappingMatrix()
    {
      if ( !SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback )
        Assert.Ignore( "Color captures require compute shaders and GPU readback." );
      var sensor = CreateSensor();
      sensor.CameraComponent.enabled = false;
      sensor.CameraComponent.cullingMask = 0;
      sensor.CameraComponent.clearFlags = CameraClearFlags.SolidColor;
      sensor.CameraComponent.backgroundColor = new Color( 0.1f, 0.2f, 0.3f );
      sensor.Lens.FStop = 1;
      sensor.Photodetector.ISO = 100;
      sensor.Photodetector.ShutterSpeed = 1;
      sensor.Photodetector.AutoExposure = false;
      var output = new ColorOutput {
        Resolution = new Vector2Int( 2, 1 ), ChannelType = agxSensor.CameraColorOutput.ChannelType.F32,
        IlluminanceCutoff = new Vector2( float.NegativeInfinity, float.PositiveInfinity )
      };
      sensor.Outputs.Add( output );
      sensor.GetInitialized<CameraSensor>();
      output.Capture();
      float deadline = Time.realtimeSinceStartup + 5;
      while ( !output.LatestFrame.IsValid && Time.realtimeSinceStartup < deadline )
        yield return null;
      Assert.That( output.LatestFrame.IsValid, Is.True,
                   $"Capture queued={typeof( ColorOutput ).GetProperty( "HasQueuedCapture", BindingFlags.Instance | BindingFlags.NonPublic ).GetValue( output )}, " +
                   $"last={typeof( ColorOutput ).GetField( "m_lastCapture", BindingFlags.Instance | BindingFlags.NonPublic ).GetValue( output )}, " +
                   $"generation={typeof( ColorOutput ).GetField( "m_captureGeneration", BindingFlags.Instance | BindingFlags.NonPublic ).GetValue( output )}" );
      var words = output.LatestFrame.Data.ToArray();
      var bytes = new byte[ words.Length * sizeof( uint ) ];
      Buffer.BlockCopy( words, 0, bytes, 0, bytes.Length );
      var original = new Vector4( BitConverter.ToSingle( bytes, 0 ), BitConverter.ToSingle( bytes, 4 ),
                                  BitConverter.ToSingle( bytes, 8 ), 1 );
      double timeStamp = output.LatestFrame.TimeStamp;
      AGXUnity.Simulation.Instance.DoStep();
      var mapping = Matrix4x4.identity;
      mapping.SetRow( 0, new Vector4( 0, 0, 1, 0.1f ) );
      mapping.SetRow( 1, new Vector4( 1, 0, 0, 0.2f ) );
      mapping.SetRow( 2, new Vector4( 0, 1, 0, 0.3f ) );
      output.ColorMapping = mapping;
      output.Capture();
      deadline = Time.realtimeSinceStartup + 5;
      while ( output.LatestFrame.TimeStamp <= timeStamp && Time.realtimeSinceStartup < deadline )
        yield return null;
      Assert.That( output.LatestFrame.TimeStamp, Is.GreaterThan( timeStamp ) );
      words = output.LatestFrame.Data.ToArray();
      Buffer.BlockCopy( words, 0, bytes, 0, bytes.Length );
      var expected = mapping * original;
      Assert.That( BitConverter.ToSingle( bytes, 0 ), Is.EqualTo( expected.x ).Within( 1e-4 ) );
      Assert.That( BitConverter.ToSingle( bytes, 4 ), Is.EqualTo( expected.y ).Within( 1e-4 ) );
      Assert.That( BitConverter.ToSingle( bytes, 8 ), Is.EqualTo( expected.z ).Within( 1e-4 ) );
    }

    [UnityTest]
    public IEnumerator DepthCapturesWriteNativeBuffersAcrossEveryChannelType()
    {
      if ( !SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback )
        Assert.Ignore( "Depth captures require compute shaders and GPU readback." );
      var sensor = CreateSensor();
      sensor.CameraComponent.cullingMask = 1 << 29;
      var cube = GameObject.CreatePrimitive( PrimitiveType.Cube );
      cube.layer = 29;
      cube.transform.position = new Vector3( 0, 0, 5 );
      cube.transform.localScale = new Vector3( 20, 20, 1 );
      var material = new Material( Shader.Find( "Universal Render Pipeline/Unlit" ) );
      cube.GetComponent<Renderer>().sharedMaterial = material;
      var output = new DepthOutput { Resolution = new Vector2Int( 3, 1 ), DepthUnit = 0.1f };
      sensor.DepthOutputs.Add( output );
      sensor.GetInitialized<CameraSensor>();
      try {
        foreach ( agxSensor.CameraDepthOutput.ChannelType type in Enum.GetValues( typeof( agxSensor.CameraDepthOutput.ChannelType ) ) ) {
          output.ChannelType = type;
          output.Native.capture();
          output.Native.synchronizeParameters( sensor.Native, sensor.Native.getCameraBackend() );
          float deadline = Time.realtimeSinceStartup + 5;
          while ( !output.LatestFrame.IsValid && Time.realtimeSinceStartup < deadline )
            yield return null;
          Assert.That( output.LatestFrame.IsValid, Is.True, type.ToString() );
          Assert.That( output.LatestFrame.DepthUnit, Is.EqualTo( 0.1f ) );
          var words = output.LatestFrame.Data.ToArray();
          var bytes = new byte[ words.Length * 4 ];
          Buffer.BlockCopy( words, 0, bytes, 0, bytes.Length );
          for ( int pixel = 0; pixel < 3; ++pixel )
            Assert.That( ReadDepth( type, bytes, pixel * (int)output.Native.getElementSize() ),
                         Is.EqualTo( 45 ).Within( type == agxSensor.CameraDepthOutput.ChannelType.F32 ||
                                                  type == agxSensor.CameraDepthOutput.ChannelType.F64 ? 0.01 : 1 ), type.ToString() );
          AGXUnity.Simulation.Instance.DoStep();
          Assert.That( output.Native.hasUnreadData( false ), Is.True );
          Assert.That( output.Native.hasUnreadData( true ), Is.True );
          Assert.That( output.Native.hasUnreadData( false ), Is.False );
          if ( type == agxSensor.CameraDepthOutput.ChannelType.F32 )
            VerifyNativeDepth( output );
        }
        output.ChannelType = agxSensor.CameraDepthOutput.ChannelType.F32;
        output.DepthUnit = 0.5f;
        output.Native.capture();
        output.Native.synchronizeParameters( sensor.Native, sensor.Native.getCameraBackend() );
        typeof( DepthOutput ).GetMethod( "PerformQueuedCapture", BindingFlags.Instance | BindingFlags.NonPublic ).Invoke( output, null );
        // Change the configuration while the GPU readback for the previous unit is pending.
        output.DepthUnit = 0.25f;
        float unitDeadline = Time.realtimeSinceStartup + 5;
        while ( !output.LatestFrame.IsValid && Time.realtimeSinceStartup < unitDeadline )
          yield return null;
        Assert.That( output.LatestFrame.IsValid, Is.True );
        Assert.That( output.LatestFrame.DepthUnit, Is.EqualTo( 0.5f ) );
        var unitBytes = new byte[ output.LatestFrame.Data.Length * 4 ];
        Buffer.BlockCopy( output.LatestFrame.Data.ToArray(), 0, unitBytes, 0, unitBytes.Length );
        Assert.That( BitConverter.ToSingle( unitBytes, 0 ), Is.EqualTo( 9 ).Within( 0.01 ) );
        double previousStamp = output.LatestFrame.TimeStamp;
        AGXUnity.Simulation.Instance.DoStep();
        sensor.CameraComponent.cullingMask = 0;
        output.Capture();
        float backgroundDeadline = Time.realtimeSinceStartup + 5;
        while ( output.LatestFrame.TimeStamp <= previousStamp && Time.realtimeSinceStartup < backgroundDeadline )
          yield return null;
        Assert.That( output.LatestFrame.TimeStamp, Is.GreaterThan( previousStamp ) );
        Buffer.BlockCopy( output.LatestFrame.Data.ToArray(), 0, unitBytes, 0, unitBytes.Length );
        Assert.That( BitConverter.ToSingle( unitBytes, 0 ), Is.Zero );
        sensor.DepthOutputs.Remove( output );
        Assert.That( output.Native, Is.Null );
        Assert.That( sensor.Native.getOutputHandler().getNumChildren(), Is.EqualTo( 0 ) );
      }
      finally {
        Object.DestroyImmediate( cube );
        Object.DestroyImmediate( material );
      }
    }

    private static void VerifyNativeDepth( DepthOutput output )
    {
      using var values = output.Native.view1F32();
      Assert.That( values.size(), Is.EqualTo( 3 ) );
      for ( uint i = 0; i < values.size(); ++i ) {
        using var value = values.getitem( i );
        Assert.That( value[ 0 ], Is.EqualTo( 45 ).Within( 0.01 ) );
      }
    }

    private static double ReadDepth( agxSensor.CameraDepthOutput.ChannelType type, byte[] bytes, int offset = 0 ) => type switch {
      agxSensor.CameraDepthOutput.ChannelType.I8 => (sbyte)bytes[ offset ],
      agxSensor.CameraDepthOutput.ChannelType.U8 => bytes[ offset ],
      agxSensor.CameraDepthOutput.ChannelType.I16 => BitConverter.ToInt16( bytes, offset ),
      agxSensor.CameraDepthOutput.ChannelType.U16 => BitConverter.ToUInt16( bytes, offset ),
      agxSensor.CameraDepthOutput.ChannelType.I32 => BitConverter.ToInt32( bytes, offset ),
      agxSensor.CameraDepthOutput.ChannelType.U32 => BitConverter.ToUInt32( bytes, offset ),
      agxSensor.CameraDepthOutput.ChannelType.I64 => BitConverter.ToInt64( bytes, offset ),
      agxSensor.CameraDepthOutput.ChannelType.U64 => BitConverter.ToUInt64( bytes, offset ),
      agxSensor.CameraDepthOutput.ChannelType.F32 => BitConverter.ToSingle( bytes, offset ),
      _ => BitConverter.ToDouble( bytes, offset )
    };
  }
}
