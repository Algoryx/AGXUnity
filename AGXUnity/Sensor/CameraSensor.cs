using AGXUnity.Util;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

#if HAS_URP
using AGXUnity.Rendering.PostProcessing;
using UnityEngine.Rendering.Universal;
#endif

namespace AGXUnity.Sensor
{
  public interface ILensDistortion { }

  [Serializable]
  public class LensDistortionBrownConrady : Subcomponent<CameraLens, agxSensor.LensDistortionBrownConrady>, ILensDistortion
  {
    [SerializeField]
    private Vector3 m_radialCoefficients = Vector3.zero;
    public Vector3 RadialCoefficients
    {
      get => m_radialCoefficients;
      set => PropertyUtil.Assign( ref m_radialCoefficients, value, this );
    }

    [SerializeField]
    private Vector2 m_tangentialCoefficients = Vector2.zero;
    public Vector2 TangentialCoefficients
    {
      get => m_tangentialCoefficients;
      set => PropertyUtil.Assign( ref m_tangentialCoefficients, value, this );
    }

    protected override agxSensor.LensDistortionBrownConrady InitializeNative()
    {
      return new agxSensor.LensDistortionBrownConrady(
        RadialCoefficients.x, RadialCoefficients.y, RadialCoefficients.z,
        TangentialCoefficients.x, TangentialCoefficients.y
      );
    }

    protected override void NativeSync()
    {
      Native?.setCoefficients(
        RadialCoefficients.x, RadialCoefficients.y, RadialCoefficients.z,
        TangentialCoefficients.x, TangentialCoefficients.y );
    }
  }

  [Serializable]
  public class CameraLens : Subcomponent<CameraSensor, agxSensor.CameraLens>
  {
    [SerializeField]
    [Min( 0.0f )]
    [Tooltip( "Physical focal length in meters." )]
    private float m_focalLength = 0.01f;
    public float FocalLength
    {
      get => m_focalLength;
      set => PropertyUtil.Assign( ref m_focalLength, value, this );
    }

    [SerializeField]
    private bool m_autofocus = true;
    public bool Autofocus
    {
      get => m_autofocus;
      set => PropertyUtil.Assign( ref m_autofocus, value, this );
    }

    [SerializeField]
    [DynamicallyShowInInspector(nameof(Autofocus))]
    private CameraAutofocuser m_autofocuser = new CameraAutofocuser();
    public CameraAutofocuser Autofocuser => m_autofocuser;

    public float MinimumFocusDistance
    {
      get => m_autofocuser.MinimumFocusDistance;
      set => m_autofocuser.MinimumFocusDistance = value;
    }

    [SerializeField]
    [Min( 0.0f )]
    [DynamicallyShowInInspector(nameof(Autofocus), invert: true)]
    [Tooltip( "Manual focus distance. Used when autofocus is disabled." )]
    private float m_focusDistance = 10.0f;

    public float FocusDistance
    {
      get => m_focusDistance;
      set => PropertyUtil.Assign( ref m_focusDistance, value, this );
    }

    [SerializeField]
    [Min( 0.0f )]
    private float m_fStop = 2f;
    public float FStop
    {
      get => m_fStop;
      set => PropertyUtil.Assign( ref m_fStop, value, this );
    }

    [SerializeReference]
    private ILensDistortion m_lensDistortion = null;
    public ILensDistortion LensDistortion
    {
      get => m_lensDistortion;
      set => PropertyUtil.Assign( ref m_lensDistortion, value, this );
    }

    [NonSerialized]
    private ILensDistortion m_configuredDistortion;

    protected override agxSensor.CameraLens InitializeNative()
    {
      return new agxSensor.CameraLensSingleElement();
    }

    protected override void NativeSync()
    {
      m_focalLength = Mathf.Max( 0.0f, m_focalLength );
      MinimumFocusDistance = Mathf.Max( 0.0f, MinimumFocusDistance );
      m_focusDistance = Mathf.Max( 0.0f, m_focusDistance );
      m_fStop = Mathf.Max( 0.0f, m_fStop );

      var camera = Parent?.CameraComponent;
      if ( camera != null ) {
        camera.focalLength = FocalLength * 1000.0f;
        camera.aperture = FStop;
        camera.focusDistance = FocusDistance;
      }

      if ( !Autofocus )
        Autofocuser.Dispose();

      if ( Native is not agxSensor.CameraLensSingleElement lens )
        return;

      lens.setFocalLength( FocalLength );
      lens.setFStop( FStop );
      if ( Autofocus ) {
        Autofocuser.Activate( camera, FocusDistance );
        lens.setAutofocus( MinimumFocusDistance );
      }
      else {
        lens.setFocusDistance( FocusDistance );
      }

      if ( !ReferenceEquals( m_configuredDistortion, LensDistortion ) ) {
        lens.setLensDistortion( null );
        DisconnectDistortion();
        m_configuredDistortion = LensDistortion;
      }

      lens.setLensDistortion( LensDistortion switch {
        LensDistortionBrownConrady brownConrady => SynchronizeDistortion( brownConrady ),
        LensDistortionKannalaBrandt kannalaBrandt => SynchronizeDistortion( kannalaBrandt ),
        LensDistortionUsenkoDemmel usenkoDemmel => SynchronizeDistortion( usenkoDemmel ),
        LensDistortionLookupTable lookupTable => SynchronizeDistortion( lookupTable ),
        _ => null
      } );
    }

    private T SynchronizeDistortion<T>( Subcomponent<CameraLens, T> distortion ) where T : agxSensor.LensDistortion =>
      distortion.InitializeOrSynchronize( this ) ? distortion.Native : null;

    private void DisconnectDistortion()
    {
      switch ( m_configuredDistortion ) {
        case LensDistortionBrownConrady brownConrady: brownConrady.Disconnect(); break;
        case LensDistortionKannalaBrandt kannalaBrandt: kannalaBrandt.Disconnect(); break;
        case LensDistortionUsenkoDemmel usenkoDemmel: usenkoDemmel.Disconnect(); break;
        case LensDistortionLookupTable lookupTable: lookupTable.Disconnect(); break;
      }
      m_configuredDistortion = null;
    }

    protected override void DisposeNative()
    {
      Autofocuser?.Dispose();
      ( Native as agxSensor.CameraLensSingleElement )?.setLensDistortion( null );
      DisconnectDistortion();
      // Lookup maps received from the backend can also exist before native initialization.
      if ( m_lensDistortion is LensDistortionLookupTable lookupTable )
        lookupTable.ReleaseOwnedMaps();
    }

    internal void Update()
    {
      if ( Autofocus ) {
        Autofocuser.MinimumFocusDistance = MinimumFocusDistance;
        Autofocuser.Update();
        m_focusDistance = Autofocuser.FocusDistance;
      }
    }
  }

  [Serializable]
  public class CameraPhotodetector : Subcomponent<CameraSensor, agxSensor.CameraPhotodetector>
  {
    [SerializeField]
    [Tooltip( "Physical sensor size in meters." )]
    private Vector2 m_sensorSize;
    public Vector2 SensorSize
    {
      get => m_sensorSize;
      set => PropertyUtil.Assign( ref m_sensorSize, value, this );
    }

    [SerializeField]
    [Min( 0 )]
    private int m_iso = 200;
    public int ISO
    {
      get => m_iso;
      set => PropertyUtil.Assign( ref m_iso, value, this );
    }

    [SerializeField]
    [Min( 0.0f )]
    private float m_shutterSpeed = 0.005f;
    public float ShutterSpeed
    {
      get => m_shutterSpeed;
      set => PropertyUtil.Assign( ref m_shutterSpeed, value, this );
    }

    [SerializeField]
    private Vector2Int m_resolution = new Vector2Int(128,128);
    public Vector2Int Resolution
    {
      get => m_resolution;
      set => PropertyUtil.Assign( ref m_resolution, value, this );
    }

    protected override agxSensor.CameraPhotodetector InitializeNative()
    {
      return new agxSensor.CameraCMOSSensor();
    }

    protected override void NativeSync()
    {
      m_sensorSize = Vector2.Max( Vector2.zero, m_sensorSize );
      m_iso = Mathf.Max( 0, m_iso );
      m_shutterSpeed = Mathf.Max( 0.0f, m_shutterSpeed );
      m_resolution = new Vector2Int( Mathf.Max( 1, m_resolution.x ),
                                     Mathf.Max( 1, m_resolution.y ) );

      Parent?.EnsureRenderTexture();

      var camera = Parent?.CameraComponent;
      if ( camera != null ) {
        camera.sensorSize = SensorSize * 1000.0f;
        camera.iso = ISO;
        camera.shutterSpeed = ShutterSpeed;
      }

      if ( Native is agxSensor.CameraCMOSSensor cmos ) {
        cmos.setSize( new agx.Vec2( SensorSize.x, SensorSize.y ) );
        cmos.setISO( ISO );
        cmos.setResolution( new agx.Vec2i( Resolution.x, Resolution.y ) );
        cmos.setShutterSpeed( ShutterSpeed );
      }
    }
  }

  [DisallowMultipleComponent]
  [AddComponentMenu( "AGXUnity/Sensors/Camera Sensor" )]
  [HelpURL( "https://us.download.algoryx.se/AGXUnity/documentation/current/editor_interface.html" )]
  [DoNotGenerateCustomEditor]
  [RequireComponent( typeof( Camera ) )]
  public class CameraSensor : ScriptComponent, INativeSynchronizer
  {
    public enum LensDistortionModel
    {
      None = 0,
      BrownConrady = 1,
      KannalaBrandt = 2,
      UsenkoDemmel = 3,
      LookupTable = 4
    }

    [Header("Lens")]
    [SerializeField]
    private CameraLens m_lens = new CameraLens();
    public CameraLens Lens => m_lens;

    [Header( "Photodetector" )]
    [SerializeField]
    private CameraPhotodetector m_photoDetector = new CameraPhotodetector();
    public CameraPhotodetector Photodetector => m_photoDetector;

    [Header( "Active Illumination" )]
    [SerializeField]
    private SubcomponentList<Illuminator, CameraSensor> m_illuminators = new();

    [Header( "Outputs" )]
    [SerializeField]
    private SubcomponentList<ColorOutput, CameraSensor> m_outputs = new();

    [Header( "Synchronization" )]
    [SerializeField]
    [Tooltip( "Pull physical camera changes made on Unity's Camera component into this sensor." )]
    public bool SynchronizeUnityChanges = true;

    [NonSerialized]
    private bool m_isSynchronizingConfiguration = false;

    [NonSerialized]
    private List<Illuminator> m_configuredIlluminators = new List<Illuminator>();

    [NonSerialized]
    private List<ColorOutput> m_configuredOutputs = new List<ColorOutput>();

    [NonSerialized]
    private VolumeProfile m_volumeProfile = null;

#if HAS_URP
    [NonSerialized]
    private Camera m_renderCamera;
    [NonSerialized]
    private UniversalAdditionalCameraData m_cameraData;
    [NonSerialized]
    private VolumeStack m_volumeStack;
    [NonSerialized]
    private VolumeStack m_previousVolumeStack;
    [NonSerialized]
    private VolumeFrameworkUpdateMode m_previousVolumeUpdateMode;
#endif

    public agxSensor.Camera Native { get; private set; }
    public agxSensor.CameraLens NativeLens => Lens.Native;
    public agxSensor.CameraPhotodetector NativePhotodetector => Photodetector.Native;

    public Camera CameraComponent => GetComponent<Camera>();

    public RenderTexture Output { get; private set; }

    public SubcomponentList<Illuminator, CameraSensor> Illuminators => m_illuminators;

    public SubcomponentList<ColorOutput, CameraSensor> Outputs => m_outputs;

    public CameraSensor()
    {
      m_illuminators.OnChange += SynchronizeNative;
      m_outputs.OnChange += SynchronizeNative;
    }

    protected override void OnEnable()
    {
      base.OnEnable();
#if HAS_URP
      m_renderCamera = CameraComponent;
      RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
#endif
    }

    protected override void OnDisable()
    {
#if HAS_URP
      RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
      ReleaseVolumeStack();
      m_renderCamera = null;
#endif
      base.OnDisable();
    }

    public void SynchronizeNative()
    {
      if ( m_isSynchronizingConfiguration )
        return;

      m_isSynchronizingConfiguration = true;
      try {
        Photodetector.Bind( this );
        Lens.Bind( this );
        Photodetector.SynchronizeNative();
        Lens.SynchronizeNative();
        EnsureRenderTexture();
        ReconcileIlluminators();
        ReconcileOutputs();
        SynchronizeIlluminatorVisuals();
        SynchronizeVolumeProfile();
      }
      finally {
        m_isSynchronizingConfiguration = false;
      }
    }

    internal void EnsureRenderTexture()
    {
      if ( Output != null && Output.width == Photodetector.Resolution.x && Output.height == Photodetector.Resolution.y ) {
        if ( CameraComponent.targetTexture != Output )
          CameraComponent.targetTexture = Output;
        return;
      }

      ReleaseRenderTexture();

      Output = new RenderTexture( Photodetector.Resolution.x, Photodetector.Resolution.y, 8, RenderTextureFormat.Default )
      {
        hideFlags = HideFlags.NotEditable,
        name = name + "_Output"
      };
      CameraComponent.targetTexture = Output;
    }

    private void ReleaseRenderTexture()
    {
      if ( Output == null )
        return;
      var camera = CameraComponent;
      if ( camera != null && camera.targetTexture == Output )
        camera.targetTexture = null;
      Output.Release();
      if ( Application.isPlaying )
        Destroy( Output );
      else
        DestroyImmediate( Output );
      Output = null;
    }

    private void SynchronizeCameraFromUnity()
    {
      var camera = CameraComponent;

      if ( !Mathf.Approximately( Lens.FocalLength, camera.focalLength / 1000.0f ) )
        Lens.FocalLength = camera.focalLength / 1000.0f;
      if ( !Mathf.Approximately( Lens.FStop, camera.aperture ) )
        Lens.FStop = camera.aperture;
      if ( !Lens.Autofocus && !Mathf.Approximately( Lens.FocusDistance, camera.focusDistance ) )
        Lens.FocusDistance = camera.focusDistance;

      if ( !Mathf.Approximately( Photodetector.ISO, camera.iso ) )
        Photodetector.ISO = camera.iso;
      if ( !Mathf.Approximately( Photodetector.ShutterSpeed, camera.shutterSpeed ) )
        Photodetector.ShutterSpeed = camera.shutterSpeed;

      var cameraSensorSize = camera.sensorSize / 1000.0f;
      if ( !Mathf.Approximately( Photodetector.SensorSize.x, cameraSensorSize.x ) ||
           !Mathf.Approximately( Photodetector.SensorSize.y, cameraSensorSize.y ) )
        Photodetector.SensorSize = cameraSensorSize;
    }

    private void ReconcileIlluminators()
    {
      var current = m_illuminators.GetAttachedItems( this, "illuminator", this );
      var nativeIlluminators = Native?.getModel().getIlluminators();
      nativeIlluminators?.Clear();

      foreach ( var previous in m_configuredIlluminators )
        if ( !current.Contains( previous ) || !previous.NativeMatchesConfiguration )
          previous.Disconnect();

      if ( Native != null ) {
        foreach ( var illuminator in current ) {
          if ( !illuminator.InitializeOrSynchronize( this ) )
            continue;
          nativeIlluminators.Add( new agxSensor.ICameraActiveIlluminationRef( illuminator.Native ) );
        }
      }
      else {
        foreach ( var illuminator in current )
          illuminator.SynchronizeConfiguration();
      }

      m_configuredIlluminators = current;
    }

    private void ReconcileOutputs()
    {
      var current = m_outputs.GetAttachedItems( this, "color output", this );
      bool orderChanged = !SameOrder( m_configuredOutputs, current );

      foreach ( var previous in m_configuredOutputs )
        if ( !current.Contains( previous ) || !previous.NativeMatchesConfiguration )
          previous.Disconnect();

      if ( Native != null ) {
        bool rebuildHandlerOrder = orderChanged;
        foreach ( var output in current )
          rebuildHandlerOrder |= output.Native == null;

        if ( rebuildHandlerOrder ) {
          foreach ( var output in current )
            if ( output.Native != null )
              Native.getOutputHandler().removeChild( output.Native );
        }

        foreach ( var output in current ) {
          if ( !output.InitializeOrSynchronize( this ) )
            continue;

          if ( rebuildHandlerOrder )
            Native.getOutputHandler().add( output.Native );
        }
      }
      else {
        foreach ( var output in current )
          output.SynchronizeConfiguration();
      }

      m_configuredOutputs = current;
    }

    private static bool SameOrder<T>( List<T> lhs, List<T> rhs )
    {
      if ( lhs.Count != rhs.Count )
        return false;
      for ( int i = 0; i < lhs.Count; ++i )
        if ( !ReferenceEquals( lhs[ i ], rhs[ i ] ) )
          return false;
      return true;
    }

    private void SynchronizeIlluminatorVisuals()
    {
      var illuminationRoot = transform.Find( "Active Illumination" );
      if ( illuminationRoot == null ) {
        illuminationRoot = new GameObject( "Active Illumination" ).transform;
        illuminationRoot.gameObject.hideFlags = HideFlags.DontSave;
        illuminationRoot.SetParent( transform, false );
      }
      illuminationRoot.localPosition = Vector3.zero;
      illuminationRoot.localRotation = Quaternion.identity;
      illuminationRoot.localScale = Vector3.one;

      while ( illuminationRoot.childCount < m_configuredIlluminators.Count ) {
        var light = new GameObject( "Illuminator" );
        light.hideFlags = HideFlags.NotEditable;
        light.transform.SetParent( illuminationRoot, false );
      }

      while ( illuminationRoot.childCount > m_configuredIlluminators.Count ) {
        var child = illuminationRoot.GetChild( illuminationRoot.childCount - 1 );
        child.SetParent( null );
        if ( Application.isPlaying )
          Destroy( child.gameObject );
        else
          DestroyImmediate( child.gameObject );
      }

      for ( int i = 0; i < m_configuredIlluminators.Count; ++i ) {
        var illuminator = m_configuredIlluminators[ i ];
        var light = illuminationRoot.GetChild( i );
        light.name = $"Illuminator {i} - {illuminator.IlluminatorType}";
        if ( !light.TryGetComponent<Light>( out var lightComponent ) )
          lightComponent = light.gameObject.AddComponent<Light>();
        illuminator.UnityLight = lightComponent;
        illuminator.SynchronizeUnityLight();
      }
    }

    private void SynchronizeVolumeProfile()
    {
      if ( m_volumeProfile == null ) {
        m_volumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        m_volumeProfile.name = name + "_VolumeProfile";
        m_volumeProfile.hideFlags = HideFlags.DontSave;
      }

      var profile = m_volumeProfile;
#if HAS_URP
      if ( !profile.TryGet( out DepthOfField depthOfField ) )
        depthOfField = profile.Add<DepthOfField>();

      var camera = CameraComponent;
      var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
      float renderScale = pipeline != null ? pipeline.renderScale : 1.0f;
      // URP's Bokeh pass halves both dimensions without clamping them. A one-pixel
      // render dimension would create a zero-sized intermediate texture.
      bool supportsDepthOfField = camera.pixelWidth * renderScale >= 2.0f &&
                                  camera.pixelHeight * renderScale >= 2.0f;
      depthOfField.active = true;
      depthOfField.mode.Override( supportsDepthOfField ? DepthOfFieldMode.Bokeh : DepthOfFieldMode.Off );
      depthOfField.focusDistance.Override( Lens.FocusDistance );
      depthOfField.focalLength.Override( Lens.FocalLength * 1000.0f );
      depthOfField.aperture.Override( Lens.FStop );

      if ( !profile.TryGet( out AGXLensDistortion distortion ) )
        distortion = profile.Add<AGXLensDistortion>();
      distortion.active = true;
      distortion.hideFlags = HideFlags.NotEditable;
      var projection = camera.projectionMatrix;
      distortion.imagePlane.Override( new Vector4( 2.0f / projection.m00, 2.0f / projection.m11,
                                                  ( projection.m02 - 1.0f ) / projection.m00,
                                                  ( projection.m12 - 1.0f ) / projection.m11 ) );
      distortion.rayEnterDirections.Override( null );
      if ( Lens.LensDistortion is LensDistortionBrownConrady brownConrady ) {
        distortion.type.Override( LensDistortionModel.BrownConrady );
        distortion.radialCoefficients.Override( brownConrady.RadialCoefficients );
        distortion.tangentialCoefficients.Override( brownConrady.TangentialCoefficients );
      }
      else if ( Lens.LensDistortion is LensDistortionKannalaBrandt kannalaBrandt ) {
        distortion.type.Override( LensDistortionModel.KannalaBrandt );
        distortion.fisheyeCoefficients.Override( kannalaBrandt.Coefficients );
      }
      else if ( Lens.LensDistortion is LensDistortionUsenkoDemmel usenkoDemmel ) {
        distortion.type.Override( LensDistortionModel.UsenkoDemmel );
        distortion.doubleSphereCoefficients.Override( new Vector2( usenkoDemmel.Xi, usenkoDemmel.Alpha ) );
      }
      else if ( Lens.LensDistortion is LensDistortionLookupTable lookupTable ) {
        distortion.type.Override( LensDistortionModel.LookupTable );
        distortion.rayEnterDirections.Override( lookupTable.RayEnterDirections );
        var min = lookupTable.ImagePositionDomainMin;
        var max = lookupTable.ImagePositionDomainMax;
        distortion.imagePositionDomain.Override( new Vector4( min.x, min.y, max.x, max.y ) );
      }
      else {
        distortion.type.Override( LensDistortionModel.None );
      }
#endif
    }

#if HAS_URP
    private void OnBeginCameraRendering( ScriptableRenderContext context, Camera camera )
    {
      // URP forces scene-volume evaluation in edit mode, regardless of the
      // camera's update mode. Sensor previews currently render in play mode.
      if ( camera == m_renderCamera && Application.isPlaying )
        PrepareVolumeStack();
    }

    private void PrepareVolumeStack()
    {
      if ( GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset ||
           !VolumeManager.instance.isInitialized )
        return;

      SynchronizeVolumeProfile();
      var camera = CameraComponent;
      if ( m_cameraData == null ) {
        m_cameraData = camera.GetUniversalAdditionalCameraData();
        m_previousVolumeUpdateMode = camera.GetVolumeFrameworkUpdateMode();
        m_previousVolumeStack = m_cameraData.volumeStack;
      }

      if ( m_volumeStack == null || !m_volumeStack.isValid )
        m_volumeStack = VolumeManager.instance.CreateStack();

      m_cameraData.volumeStack = m_volumeStack;
      camera.SetVolumeFrameworkUpdateMode( VolumeFrameworkUpdateMode.ViaScripting );
      // Blend the environment into this camera's stack before applying its lens.
      camera.UpdateVolumeStack( m_cameraData );
      foreach ( var component in m_volumeProfile.components ) {
        var target = m_volumeStack.GetComponent( component.GetType() );
        if ( component.active && target != null )
          component.Override( target, 1.0f );
      }
    }

    private void ReleaseVolumeStack()
    {
      if ( m_volumeStack != null && m_volumeStack.isValid ) {
        var manager = VolumeManager.instance;
        if ( ReferenceEquals( manager.stack, m_volumeStack ) )
          manager.ResetMainStack();
        // Dispose before detaching, so URP does not cache this sensor-owned stack.
        manager.DestroyStack( m_volumeStack );
      }

      if ( m_cameraData != null ) {
        if ( ReferenceEquals( m_cameraData.volumeStack, m_volumeStack ) )
          m_cameraData.volumeStack = m_previousVolumeStack != null && m_previousVolumeStack.isValid ?
            m_previousVolumeStack : null;
        var camera = CameraComponent;
        if ( camera != null && camera.GetVolumeFrameworkUpdateMode() == VolumeFrameworkUpdateMode.ViaScripting )
          camera.SetVolumeFrameworkUpdateMode( m_previousVolumeUpdateMode );
      }
      m_cameraData = null;
      m_volumeStack = null;
      m_previousVolumeStack = null;
    }
#endif

    private void ReleaseVolumeProfile()
    {
      if ( m_volumeProfile == null )
        return;

      foreach ( var component in m_volumeProfile.components )
        CoreUtils.Destroy( component );
      m_volumeProfile.components.Clear();
      CoreUtils.Destroy( m_volumeProfile );
      m_volumeProfile = null;
    }

    public override void EditorUpdate()
    {
      Lens.Bind( this );
      Photodetector.Bind( this );

      if ( SynchronizeUnityChanges )
        SynchronizeCameraFromUnity();

      foreach ( var illuminator in m_configuredIlluminators )
        illuminator.UpdateLightIntensity();
    }

    private void Update()
    {
      foreach ( var output in m_configuredOutputs )
        output.PerformQueuedCapture();

      Lens.Update();

      foreach ( var illuminator in m_configuredIlluminators )
        illuminator.UpdateLightIntensity();
    }

    private void PreStep()
    {
      if ( SynchronizeUnityChanges )
        SynchronizeCameraFromUnity();
    }

    private void PostStep()
    {
      foreach ( var output in m_configuredOutputs )
        output.Update();
    }

    protected override bool Initialize()
    {
      if ( AGXUnity.Utils.RenderingUtils.DetectPipeline() != Utils.RenderingUtils.PipelineType.Universal )
        Debug.LogWarning( "Camera sensors are designed to work with URP, which is not currently selected. Sensor might not work as intended" );

      Lens.InitializeOrSynchronize( this );
      Photodetector.InitializeOrSynchronize( this );

      var model = new agxSensor.CameraModel( NativeLens,
                                             NativePhotodetector,
                                             new agxSensor.ICameraActiveIlluminationRefVector() );
      Native = new agxSensor.Camera( new agx.Frame(), model, CameraBackend.Instance.createBackend() );
      CameraBackend.Instance.MapCamera( Native, this );
      SensorEnvironment.Instance.GetInitialized<SensorEnvironment>().Native.add( Native );

      SynchronizeNative();

      Simulation.Instance.StepCallbacks.PreStepForward += PreStep;
      Simulation.Instance.StepCallbacks.PostStepForward += PostStep;
      return base.Initialize();
    }

    protected override void OnDestroy()
    {
#if HAS_URP
      RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
      ReleaseVolumeStack();
#endif
      m_illuminators.OnChange -= SynchronizeNative;
      m_outputs.OnChange -= SynchronizeNative;
      if ( Simulation.HasInstance ) {
        Simulation.Instance.StepCallbacks.PreStepForward -= PreStep;
        Simulation.Instance.StepCallbacks.PostStepForward -= PostStep;
      }

      if ( SensorEnvironment.HasInstance )
        SensorEnvironment.Instance.Native?.remove( Native );

      foreach ( var output in m_configuredOutputs )
        output.Disconnect();
      m_configuredOutputs.Clear();

      Native?.getModel().getIlluminators().Clear();
      foreach ( var illuminator in m_configuredIlluminators )
        illuminator.Disconnect();
      m_configuredIlluminators.Clear();

      Lens.Disconnect();
      Photodetector.Disconnect();

      ReleaseRenderTexture();
      ReleaseVolumeProfile();

      CameraBackend.Instance.UnmapCamera( Native );
      Native?.Dispose();
      Native = null;
      base.OnDestroy();
    }

    internal void EnsureHasOutput()
    {
      if ( Time.frameCount <= LastRenderedFrame )
        return;

      foreach ( var illuminator in m_configuredIlluminators )
        illuminator.Flash();

      CameraComponent.Render();
      LastRenderedFrame = Time.frameCount;
    }

    public void Capture()
    {
      Native?.capture();
    }

    private int LastRenderedFrame { get; set; } = -1;
  }
}
