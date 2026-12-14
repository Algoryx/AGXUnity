using agxSensor;
using AGXUnity.Utils;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace AGXUnity.Sensor
{
  internal sealed class CameraBackend : UnityCameraBackendImplementation
  {
    private Dictionary<agxSensor.Camera, CameraSensor> m_cameraMap = new Dictionary<agxSensor.Camera, CameraSensor>();
    private Dictionary<IntPtr, Illuminator> m_lightMap = new Dictionary<IntPtr, Illuminator>();
    private Dictionary<agxSensor.CameraColorOutput, ColorOutput> m_colorOutputMap = new Dictionary<agxSensor.CameraColorOutput, ColorOutput>();
    private Dictionary<agxSensor.CameraDepthOutput, DepthOutput> m_depthOutputMap = new Dictionary<agxSensor.CameraDepthOutput, DepthOutput>();

    // AGX cameras look along +X, with +Z up; Unity cameras look along +Z, with +Y up.
    internal static readonly UnityEngine.Matrix4x4 CameraAxes = new UnityEngine.Matrix4x4(
      new Vector4( 0, 0, -1, 0 ), new Vector4( -1, 0, 0, 0 ),
      new Vector4( 0, 1, 0, 0 ), new Vector4( 0, 0, 0, 1 ) );
    private static readonly UnityEngine.Matrix4x4 Handedness = UnityEngine.Matrix4x4.Scale( new Vector3( -1, 1, 1 ) );

    private static UnityEngine.Matrix4x4 ReadMatrix( agxSensor.Matrix4x4 matrix )
    {
      var values = new double[ 16 ];
      Marshal.Copy( agxSensor.Matrix4x4.getCPtr( matrix ).Handle, values, 0, values.Length );
      var result = new UnityEngine.Matrix4x4();
      for ( int row = 0; row < 4; ++row )
        for ( int column = 0; column < 4; ++column )
          result[ row, column ] = (float)values[ column * 4 + row ];
      return result;
    }

    internal static agxSensor.Matrix4x4 ToNativeMatrix( UnityEngine.Matrix4x4 matrix )
    {
      var values = new double[ 16 ];
      for ( int row = 0; row < 4; ++row )
        for ( int column = 0; column < 4; ++column )
          values[ column * 4 + row ] = matrix[ row, column ];
      var result = new agxSensor.Matrix4x4();
      Marshal.Copy( values, 0, agxSensor.Matrix4x4.getCPtr( result ).Handle, values.Length );
      return result;
    }

    private static void SetPose( Transform target, UnityEngine.Matrix4x4 nativeWorld )
    {
      var world = Handedness * nativeWorld * Handedness * CameraAxes.inverse;
      target.SetPositionAndRotation( world.GetTranslate(), world.GetRotation() );
    }

    internal static void SetPose( Transform target, agx.AffineMatrix4x4 nativeWorld )
    {
      var world = nativeWorld.ToMatrix4x4() * CameraAxes.inverse;
      target.SetPositionAndRotation( world.GetTranslate(), world.GetRotation() );
    }

    private static Color ReadColor( agxSensor.SWIGTYPE_p_double color )
    {
      var values = new double[ 3 ];
      Marshal.Copy( agxSensor.SWIGTYPE_p_double.getCPtr( color ).Handle, values, 0, values.Length );
      return new Color( (float)values[ 0 ], (float)values[ 1 ], (float)values[ 2 ] );
    }

    public void MapCamera( agxSensor.Camera agxCamera, CameraSensor unityCamera )
    {
      if ( !m_cameraMap.ContainsKey( agxCamera ) )
        m_cameraMap.Add( agxCamera, unityCamera );

      if ( !unityCamera.CameraComponent.usePhysicalProperties )
        unityCamera.CameraComponent.usePhysicalProperties = true;
    }

    public void UnmapCamera( agxSensor.Camera agxCamera )
    {
      if ( agxCamera != null )
        m_cameraMap.Remove( agxCamera );
    }

    public void MapLight( agxSensor.ICameraActiveIllumination agxLight, Illuminator illuminator )
    {
      m_lightMap[ ISystemNodeProxy.getCPtr( agxLight ).Handle ] = illuminator;
    }

    public void UnmapLight( agxSensor.ICameraActiveIllumination agxLight )
    {
      if ( agxLight != null )
        m_lightMap.Remove( ISystemNodeProxy.getCPtr( agxLight ).Handle );
    }

    public void MapDepthOutput( agxSensor.CameraDepthOutput agxOutput, DepthOutput output ) => m_depthOutputMap[ agxOutput ] = output;

    public void UnmapDepthOutput( agxSensor.CameraDepthOutput agxOutput )
    {
      if ( agxOutput != null )
        m_depthOutputMap.Remove( agxOutput );
    }

    public void MapColorOutput( agxSensor.CameraColorOutput agxOutput, ColorOutput output )
    {
      if ( !m_colorOutputMap.ContainsKey( agxOutput ) )
        m_colorOutputMap.Add( agxOutput, output );
    }

    public void UnmapColorOutput( agxSensor.CameraColorOutput agxOutput )
    {
      if ( agxOutput != null )
        m_colorOutputMap.Remove( agxOutput );
    }

    public CameraSensor GetMappedCamera( agxSensor.Camera agxCamera )
    {
      if ( !m_cameraMap.TryGetValue( agxCamera, out CameraSensor uCamera ) ) {
        Debug.LogWarning( "Unity camera backend got an agxSensor camera that has not been registered." );
        return null;
      }

      return uCamera;
    }

    public Illuminator GetMappedLight( agxSensor.ICameraActiveIllumination agxLight )
    {
      return GetMappedLight( (ISystemNodeProxy)agxLight );
    }

    private Illuminator GetMappedLight( ISystemNodeProxy implementation )
    {
      if ( implementation == null || !m_lightMap.TryGetValue( ISystemNodeProxy.getCPtr( implementation ).Handle, out Illuminator illuminator ) ) {
        Debug.LogWarning( "Unity camera backend got an agxSensor light that has not been registered." );
        return null;
      }

      return illuminator;
    }

    #region Singleton 
    static CameraBackend s_instance = null;

    public static CameraBackend Instance
    {
      get
      {
        if ( s_instance == null )
          s_instance = new CameraBackend();
        return s_instance;
      }
    }

    private CameraBackend()
    {
      install( this );
    }

    ~CameraBackend()
    {
      uninstall();
    }
    #endregion

    protected override void synchronize( agxSensor.Camera camera, double dt ) { }

    protected override void execute( agxSensor.Camera camera, double dt ) { }

    protected override void complete( agxSensor.Camera camera ) { }

    protected override void result( agxSensor.Camera camera, double dt ) { }

    protected override void synchronizeGraphics( agxSensor.Camera camera, agxSensor.Matrix4x4 viewMatrix )
    {
      var unityCamera = GetMappedCamera( camera );
      if ( unityCamera != null ) {
        SetPose( unityCamera.transform, ReadMatrix( viewMatrix ).inverse );
        unityCamera.CameraComponent.ResetWorldToCameraMatrix();
      }
    }

    protected override void cleanup( agxSensor.Camera camera )
    {
      if ( m_cameraMap.TryGetValue( camera, out var owner ) ) {
        foreach ( var entry in new List<KeyValuePair<IntPtr, Illuminator>>( m_lightMap ) )
          if ( ReferenceEquals( entry.Value.Parent, owner ) )
            m_lightMap.Remove( entry.Key );
        foreach ( var entry in new List<KeyValuePair<CameraColorOutput, ColorOutput>>( m_colorOutputMap ) )
          if ( ReferenceEquals( entry.Value.Parent, owner ) )
            m_colorOutputMap.Remove( entry.Key );
        foreach ( var entry in new List<KeyValuePair<CameraDepthOutput, DepthOutput>>( m_depthOutputMap ) )
          if ( ReferenceEquals( entry.Value.Parent, owner ) )
            m_depthOutputMap.Remove( entry.Key );
      }
      m_cameraMap.Remove( camera );
    }

    protected override void setCameraLensSingleElement( agxSensor.Camera camera, CameraLensSingleElement lens, CameraLensSingleElementParameters parameters )
    {
      var uCamera = GetMappedCamera( camera );
      if ( uCamera == null )
        return;

      float focalLength = (float)parameters.focalLength;
      float fStop = (float)parameters.fStop;
      bool autofocus = parameters.autofocus;
      float focusDistance = (float)( autofocus ? lens.getMinimumFocusDistance() : lens.getFocusDistance() );
      uCamera.Lens.FocalLength = focalLength;
      uCamera.Lens.FStop = fStop;

      if ( autofocus ) {
        uCamera.Lens.Autofocus = true;
        uCamera.Lens.MinimumFocusDistance = focusDistance;
      }
      else {
        uCamera.Lens.Autofocus = false;
        uCamera.Lens.FocusDistance = focusDistance;
      }
    }

    protected override void setCameraCMOSSensor( agxSensor.Camera camera, CameraCMOSSensor sensor, CameraCMOSSensorParameters parameters )
    {
      var uCamera = GetMappedCamera( camera );
      if ( uCamera == null )
        return;

      // Capture the union value before property setters synchronize the native sensor again.
      bool autoExposure = parameters.autoExposure;
      float exposure = (float)( autoExposure ? sensor.getDynamicRangeReplacement() : sensor.getExposureCompensationReplacement() );
      var size = new Vector2( (float)parameters.sizeX, (float)parameters.sizeY );
      int iso = (int)parameters.iso;
      float shutterSpeed = (float)parameters.shutterSpeed;
      var resolution = new Vector2Int( parameters.resolutionX, parameters.resolutionY );

      uCamera.Photodetector.SensorSize = size;
      uCamera.Photodetector.ISO = iso;
      uCamera.Photodetector.ShutterSpeed = shutterSpeed;
      uCamera.Photodetector.Resolution = resolution;

      uCamera.Photodetector.SetExposure( autoExposure, exposure );
      foreach ( var illuminator in uCamera.Illuminators )
        illuminator.UpdateLightIntensity();
    }

    protected override void setCameraLensDistortionNone( agxSensor.Camera camera, agxSensor.CameraLens lens )
    {
      var unityCamera = GetMappedCamera( camera );
      if ( unityCamera != null )
        unityCamera.Lens.LensDistortion = null;
    }

    protected override void setCameraLensDistortionBrownConrady( agxSensor.Camera camera, agxSensor.CameraLens lens, LensDistortionBrownConradyCoefficients coefficients )
    {
      var unityCamera = GetMappedCamera( camera );
      if ( unityCamera == null )
        return;

      LensDistortionBrownConrady distortion;
      if ( unityCamera.Lens.LensDistortion is LensDistortionBrownConrady dist )
        distortion = dist;
      else {
        distortion = new LensDistortionBrownConrady();
        unityCamera.Lens.LensDistortion = distortion;
      }

      distortion.RadialCoefficients = new Vector3( (float)coefficients.k1,
                                                   (float)coefficients.k2,
                                                   (float)coefficients.k3 );
      distortion.TangentialCoefficients = new Vector2( (float)coefficients.p1,
                                                       (float)coefficients.p2 );
    }

    protected override void setCameraLensDistortionKannalaBrandt( agxSensor.Camera camera, agxSensor.CameraLens lens, LensDistortionKannalaBrandtCoefficients coefficients )
    {
      var unityCamera = GetMappedCamera( camera );
      if ( unityCamera == null )
        return;

      var distortion = unityCamera.Lens.LensDistortion as LensDistortionKannalaBrandt ?? new LensDistortionKannalaBrandt();
      distortion.Coefficients = new Vector4( (float)coefficients.k1, (float)coefficients.k2,
                                             (float)coefficients.k3, (float)coefficients.k4 );
      unityCamera.Lens.LensDistortion = distortion;
    }

    protected override void setCameraLensDistortionUsenkoDemmel( agxSensor.Camera camera, agxSensor.CameraLens lens, LensDistortionUsenkoDemmelCoefficients coefficients )
    {
      var unityCamera = GetMappedCamera( camera );
      if ( unityCamera == null )
        return;

      var distortion = unityCamera.Lens.LensDistortion as LensDistortionUsenkoDemmel ?? new LensDistortionUsenkoDemmel();
      distortion.Xi = (float)coefficients.xi;
      distortion.Alpha = (float)coefficients.alpha;
      unityCamera.Lens.LensDistortion = distortion;
    }

    protected override void setCameraLensDistortionLookupTable( agxSensor.Camera camera, agxSensor.CameraLens lens, LensDistortionLookupTableMaps maps )
    {
      var unityCamera = GetMappedCamera( camera );
      if ( unityCamera == null )
        return;

      var distortion = unityCamera.Lens.LensDistortion as LensDistortionLookupTable ?? new LensDistortionLookupTable();
      distortion.SetMaps( maps );
      unityCamera.Lens.LensDistortion = distortion;
    }

    protected override void synhronizeGraphicsActiveIllumination( agxSensor.Camera camera, CameraActiveIllumination illumination, agxSensor.Matrix4x4 transform )
    {
      var light = GetMappedLight( illumination.getImplementation() );
      if ( light?.UnityLight == null )
        return;
      SetPose( light.UnityLight.transform, ReadMatrix( transform ) );
      light.UpdateLightIntensity();
    }

    protected override void setPointLightActiveIllumination( agxSensor.Camera camera, CameraActiveIllumination illumination, CameraPointLightParameters parameters )
    {
      var light = GetMappedLight( illumination.getImplementation() );
      if ( light == null )
        return;
      var color = ReadColor( parameters.color );
      float intensity = (float)parameters.intensity;
      float duration = (float)parameters.flashDuration;
      light.IlluminatorType = Illuminator.Type.Point;
      light.Color = color;
      light.Intensity = intensity;
      light.FlashDuration = duration;
      light.SynchronizeUnityLight();
    }

    protected override void setSpotlightActiveIllumination( agxSensor.Camera camera, CameraActiveIllumination illumination, CameraSpotlightParameters parameters )
    {
      var light = GetMappedLight( illumination.getImplementation() );
      if ( light == null )
        return;
      // Native cone half-angles follow the intensity and RGB values in this ABI struct.
      var angles = new double[ 2 ];
      Marshal.Copy( IntPtr.Add( CameraSpotlightParameters.getCPtr( parameters ).Handle, 4 * sizeof( double ) ), angles, 0, 2 );
      var color = ReadColor( parameters.color );
      float intensity = (float)parameters.intensity;
      float duration = (float)parameters.flashDuration;
      light.IlluminatorType = Illuminator.Type.Spot;
      light.ConeAngles = new Vector2( (float)angles[ 0 ], (float)angles[ 1 ] ) * ( 2 * Mathf.Rad2Deg );
      light.Color = color;
      light.Intensity = intensity;
      light.FlashDuration = duration;
      light.SynchronizeUnityLight();
    }

    protected override void setCameraColorOutputAddress( agxSensor.Camera camera, CameraColorOutput agxOutput, ByteSpan outputAddress )
    {
      if ( !m_colorOutputMap.TryGetValue( agxOutput, out var output ) )
        return;

      output.NativeOutputSpan = outputAddress;
    }

    internal static agxSensor.CameraColorOutput.ChannelType ConvertChannelType( agxSensor.CameraOutputChannelType src )
    {
      return src switch
      {
        CameraOutputChannelType.I8 => CameraColorOutput.ChannelType.I8,
        CameraOutputChannelType.U8 => CameraColorOutput.ChannelType.U8,
        CameraOutputChannelType.I16 => CameraColorOutput.ChannelType.I16,
        CameraOutputChannelType.U16 => CameraColorOutput.ChannelType.U16,
        CameraOutputChannelType.I32 => CameraColorOutput.ChannelType.I32,
        CameraOutputChannelType.U32 => CameraColorOutput.ChannelType.U32,
        CameraOutputChannelType.F32 => CameraColorOutput.ChannelType.F32,
        CameraOutputChannelType.I64 => CameraColorOutput.ChannelType.I64,
        CameraOutputChannelType.U64 => CameraColorOutput.ChannelType.U64,
        CameraOutputChannelType.F64 => CameraColorOutput.ChannelType.F64,
        _ => CameraColorOutput.ChannelType.U8
      };
    }

    protected override void setCameraColorOutput( agxSensor.Camera camera, CameraColorOutput agxOutput, CameraColorOutputParameters parameters )
    {
      if ( !m_colorOutputMap.TryGetValue( agxOutput, out var output ) )
        return;

      var mapping = ReadMatrix( parameters.colorMappingMatrix );
      output.ChannelCount = parameters.channelCount;
      output.ChannelType = ConvertChannelType( parameters.channelType );
      output.Resolution = new Vector2Int( parameters.resolutionX, parameters.resolutionY );
      output.Gamma = (float)parameters.gamma;
      output.IlluminanceCutoff = new Vector2( (float)parameters.relativeIlluminanceCutoff.lower, (float)parameters.relativeIlluminanceCutoff.upper );
      output.Framerate = (float)parameters.framerate;
      output.ColorMapping = mapping;
    }

    protected override void captureCameraColorOutput( agxSensor.Camera camera, CameraColorOutput agxOutput )
    {
      if ( !m_colorOutputMap.TryGetValue( agxOutput, out var output ) )
        return;

      output.Capture();
    }

    protected override bool hasCameraColorOutputUnreadData( agxSensor.Camera camera, CameraColorOutput agxOutput, bool markAsRead )
    {
      if ( !m_colorOutputMap.TryGetValue( agxOutput, out var output ) )
        return false;
      return output.HasUnreadData( markAsRead );
    }

    protected override void setCameraDepthOutput( agxSensor.Camera camera, CameraDepthOutput agxOutput, CameraDepthOutputParameters parameters )
    {
      if ( m_depthOutputMap.TryGetValue( agxOutput, out var output ) )
        output.ApplyNativeParameters( parameters );
    }

    protected override void setCameraDepthOutputAddress( agxSensor.Camera camera, CameraDepthOutput agxOutput, ByteSpan address )
    {
      if ( m_depthOutputMap.TryGetValue( agxOutput, out var output ) )
        output.NativeOutputSpan = address;
    }

    protected override void captureCameraDepthOutput( agxSensor.Camera camera, CameraDepthOutput agxOutput )
    {
      if ( m_depthOutputMap.TryGetValue( agxOutput, out var output ) )
        output.Capture();
    }

    protected override bool hasCameraDepthOutputUnreadData( agxSensor.Camera camera, CameraDepthOutput agxOutput, bool markAsRead )
    {
      return m_depthOutputMap.TryGetValue( agxOutput, out var output ) && output.HasUnreadData( markAsRead );
    }
  }
}
