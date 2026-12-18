using AGXUnity.Util;
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Experimental.Rendering;
#if HAS_URP
using UnityEngine.Rendering.Universal;
#endif

namespace AGXUnity.Sensor
{
  [System.Serializable]
  public class DepthOutput : Subcomponent<CameraSensor, agxSensor.CameraDepthOutput>
  {
    /// <summary>
    /// Read-only view of a completed capture. Data may be overwritten by the next
    /// capture. Reading this view does not mark the output's data as read.
    /// </summary>
    public readonly struct CapturedFrame
    {
      /// <summary>Read-only packed 32-bit words. Channel data may span words and may be overwritten by the next capture.</summary>
      public ReadOnlyMemory<uint> Data { get; }
      /// <summary>Image width and height in pixels, each clamped to at least one. Changing dimensions may replace owned buffers.</summary>
      public Vector2Int Resolution { get; }
      /// <summary>Number of output channels; color outputs clamp to [1, 4], depth outputs always have one.</summary>
      public uint ChannelCount { get; }
      /// <summary>Storage type of each output channel. Changes can replace the native output and invalidate previously captured data.</summary>
      public agxSensor.CameraDepthOutput.ChannelType ChannelType { get; }
      /// <summary>Capture time in simulation seconds.</summary>
      public double TimeStamp { get; }
      /// <summary>Distance in meters represented by one captured depth unit.</summary>
      public float DepthUnit { get; }
      /// <summary>Whether this view contains a completed capture.</summary>
      public bool IsValid => !Data.IsEmpty;

      public CapturedFrame( ReadOnlyMemory<uint> data, Vector2Int resolution, uint channelCount,
                            agxSensor.CameraDepthOutput.ChannelType channelType, double timeStamp )
        : this( data, resolution, channelCount, channelType, timeStamp, 1.0f )
      {
      }

      public CapturedFrame( ReadOnlyMemory<uint> data, Vector2Int resolution, uint channelCount,
                            agxSensor.CameraDepthOutput.ChannelType channelType, double timeStamp, float depthUnit )
      {
        Data = data;
        Resolution = resolution;
        ChannelCount = channelCount;
        ChannelType = channelType;
        TimeStamp = timeStamp;
        DepthUnit = depthUnit;
      }
    }

    /// <summary>Most recent completed capture; invalid before the first capture or after reconfiguration/disposal. Copy data that must outlive the next capture.</summary>
    public CapturedFrame LatestFrame { get; private set; }

    private ComputeBuffer OutputBuffer;

    private uint[] m_stagingBuffer;
    private double m_currentDataStamp = -1.0f;
    private double m_lastCapture = -1.0f;
    private bool m_stagingBufferDirty = false;

    private static ComputeShader s_conversionCompute;
    private static int s_conversionKernel;
    private static uint s_groupSizeX;
    private static uint s_groupSizeY;

    private uint ChannelTypeSize => ChannelType switch
    {
      agxSensor.CameraDepthOutput.ChannelType.U8 or
      agxSensor.CameraDepthOutput.ChannelType.I8 => 1,
      agxSensor.CameraDepthOutput.ChannelType.U16 or
      agxSensor.CameraDepthOutput.ChannelType.I16 => 2,
      agxSensor.CameraDepthOutput.ChannelType.U32 or
      agxSensor.CameraDepthOutput.ChannelType.I32 or
      agxSensor.CameraDepthOutput.ChannelType.F32 => 4,
      agxSensor.CameraDepthOutput.ChannelType.U64 or
      agxSensor.CameraDepthOutput.ChannelType.I64 or
      agxSensor.CameraDepthOutput.ChannelType.F64 => 8,
      _ => 1
    };

    private uint OutputSize => (uint)Resolution.x * (uint)Resolution.y * ChannelCount * ChannelTypeSize;
    private uint NumBytesToNumUints( uint byteCount ) => ( byteCount + ( sizeof( uint )-1 ) ) / sizeof( uint );
    private uint OutputSize32 => NumBytesToNumUints( OutputSize );

    private bool m_hasUnreadData = false;
    private double m_accumulatedCaptureTime = 0.0f;
    private bool m_disposed = false;
    private uint m_allocatedOutputSize32 = 0;
    private int m_captureGeneration = 0;
    private Vector2Int m_captureResolution;
    private uint m_captureChannelCount;
    private agxSensor.CameraDepthOutput.ChannelType m_captureChannelType;
    private long m_nativePixelCount;
    private uint m_nativeElementSize;

    // Recreate Unity-owned native outputs when their storage layout changes.
    internal bool NativeMatchesConfiguration => Native == null ||
      m_nativePixelCount == (long)Mathf.Max( 1, Resolution.x ) * Mathf.Max( 1, Resolution.y ) &&
      m_nativeElementSize == System.Math.Clamp( ChannelCount, 1u, 4u ) * ChannelTypeSize;

    private bool CaptureLayoutMatchesConfiguration =>
      m_captureResolution == Resolution && m_captureChannelCount == ChannelCount && m_captureChannelType == ChannelType;

    private agxSensor.ByteSpan m_nativeOutputSpan;
    internal agxSensor.ByteSpan NativeOutputSpan
    {
      get => m_nativeOutputSpan;
      set => m_nativeOutputSpan = value;
    }

    [SerializeField]
    [Tooltip( "Output image resolution." )]
    private Vector2Int m_resolution = new Vector2Int( 128, 128 );
    /// <summary>Image width and height in pixels, each clamped to at least one. Changing dimensions may replace owned buffers.</summary>
    public Vector2Int Resolution
    {
      get => m_resolution;
      set => PropertyUtil.Assign( ref m_resolution,
                                  new Vector2Int( Mathf.Max( 1, value.x ), Mathf.Max( 1, value.y ) ),
                                  this );
    }

    /// <summary>Number of output channels; color outputs clamp to [1, 4], depth outputs always have one.</summary>
    public uint ChannelCount => 1;

    [SerializeField]
    [Tooltip( "Storage type of each output channel. Changes can replace the native output and invalidate previously captured data." )]
    private agxSensor.CameraDepthOutput.ChannelType m_channelType = agxSensor.CameraDepthOutput.ChannelType.U16;

    /// <summary>Storage type of each output channel. Changes can replace the native output and invalidate previously captured data.</summary>
    public agxSensor.CameraDepthOutput.ChannelType ChannelType
    {
      get => m_channelType;
      set => PropertyUtil.Assign( ref m_channelType, value, this );
    }

    [SerializeField]
    [Min( 0.000001f )]
    [Tooltip( "Distance in meters represented by one output unit." )]
    private float m_depthUnit = 0.001f;
    /// <summary>Meters represented by one output unit, clamped to at least 0.000001.</summary>
    public float DepthUnit
    {
      get => m_depthUnit;
      set => PropertyUtil.Assign( ref m_depthUnit, Mathf.Max( 0.000001f, value ), this );
    }

    [NonSerialized] private RenderTexture m_depthTexture;

    [SerializeField]
    [Tooltip( "Relative illuminance interval accepted by the output. Infinite bounds disable the corresponding limit." )]
    private Vector2 m_illuminanceCutoff = new Vector2( float.NegativeInfinity, float.PositiveInfinity );

    /// <summary>Relative illuminance interval accepted by the output. Infinite bounds disable the corresponding limit.</summary>
    public Vector2 IlluminanceCutoff
    {
      get => m_illuminanceCutoff;
      set => PropertyUtil.Assign( ref m_illuminanceCutoff, value, this );
    }

    [SerializeField]
    [Tooltip( "Whether to capture continuously at the configured simulation-time framerate; otherwise request captures manually." )]
    private bool m_constantCapture = false;
    /// <summary>Whether to capture continuously at the configured simulation-time framerate; otherwise request captures manually.</summary>
    public bool ConstantCapture
    {
      get => m_constantCapture;
      set => PropertyUtil.Assign( ref m_constantCapture, value, this );
    }

    [SerializeField]
    [Min( 0.0f )]
    [Tooltip( "Target captures per simulation second. Positive changed values enable continuous capture; zero selects manual capture without forgetting the previous positive rate." )]
    private float m_framerate = 50.0f;
    /// <summary>Target captures per simulation second. Positive changed values enable continuous capture; zero selects manual capture without forgetting the previous positive rate.</summary>
    public float Framerate
    {
      get => m_framerate;
      set
      {
        value = Mathf.Max( 0.0f, value );
        if ( m_framerate == value )
          return;

        if ( value > 0f )
          m_framerate = value;
        ConstantCapture = value > 0f;
        SynchronizeConfiguration();
      }
    }

    private void RecreateBuffer()
    {
      ++m_captureGeneration;
      LatestFrame = default;
      m_stagingBufferDirty = false;
      OutputBuffer?.Release();
      OutputBuffer = new ComputeBuffer( (int)OutputSize32, sizeof( uint ) );
      m_allocatedOutputSize32 = OutputSize32;
    }

    protected override agxSensor.CameraDepthOutput InitializeNative()
    {
      // Reconnecting to an existing parent can bypass Bind's first synchronization.
      SynchronizeConfiguration();
      var native = new agxSensor.CameraDepthOutput();
      m_nativePixelCount = (long)Resolution.x * Resolution.y;
      m_nativeElementSize = ChannelCount * ChannelTypeSize;
      RecreateBuffer();
      m_disposed = false;
      m_hasUnreadData = false;
      m_currentDataStamp = -1.0;
      m_lastCapture = -1.0;
      m_accumulatedCaptureTime = 0.0;
      CameraBackend.Instance.MapDepthOutput( native, this );
      return native;
    }

    internal void SynchronizeConfiguration( bool recreateBuffer = false )
    {
      m_resolution = new Vector2Int( Mathf.Max( 1, m_resolution.x ), Mathf.Max( 1, m_resolution.y ) );
      m_depthUnit = Mathf.Max( 0.000001f, m_depthUnit );
      m_framerate = Mathf.Max( 0.0f, m_framerate );
      if ( m_framerate == 0.0f )
        m_constantCapture = false;

      if ( !NativeMatchesConfiguration ) {
        Parent?.SynchronizeNative();
        return;
      }

      if ( !CaptureLayoutMatchesConfiguration ) {
        ++m_captureGeneration;
        LatestFrame = default;
        m_stagingBufferDirty = false;
        m_hasUnreadData = false;
        m_captureResolution = Resolution;
        m_captureChannelCount = ChannelCount;
        m_captureChannelType = ChannelType;
      }

      if ( Native != null ) {
        Native.setResolution( new agx.Vec2i( Resolution.x, Resolution.y ) );
        Native.setChannelType( ChannelType );
        Native.setDepthUnit( DepthUnit );
        Native.setRelativeIlluminanceCutoff( new agx.RangeReal( IlluminanceCutoff.x, IlluminanceCutoff.y ) );
        if ( ConstantCapture )
          Native.setConstantCapture( Framerate );
        else
          Native.setManualCapture();
      }

      if ( OutputBuffer != null && ( recreateBuffer || m_allocatedOutputSize32 != OutputSize32 ) )
        RecreateBuffer();
    }

    internal void ApplyNativeParameters( agxSensor.CameraDepthOutputParameters parameters )
    {
      m_resolution = new Vector2Int( parameters.resolutionX, parameters.resolutionY );
      m_channelType = (agxSensor.CameraDepthOutput.ChannelType)(int)CameraBackend.ConvertChannelType( parameters.channelType );
      m_depthUnit = (float)parameters.depthUnit;
      m_illuminanceCutoff = new Vector2( (float)parameters.relativeIlluminanceCutoff.lower, (float)parameters.relativeIlluminanceCutoff.upper );
      m_constantCapture = parameters.framerate > 0;
      if ( m_constantCapture )
        m_framerate = (float)parameters.framerate;
      m_nativePixelCount = (long)Resolution.x * Resolution.y;
      m_nativeElementSize = ChannelTypeSize;
      SynchronizeConfiguration();
    }

    private void RenderDepth()
    {
      var resolution = Parent.Photodetector.Resolution;
      if ( m_depthTexture == null || m_depthTexture.width != resolution.x || m_depthTexture.height != resolution.y ) {
        if ( m_depthTexture != null ) {
          m_depthTexture.Release();
          CoreUtils.Destroy( m_depthTexture );
        }
        m_depthTexture = new RenderTexture( new RenderTextureDescriptor( resolution.x, resolution.y ) {
          graphicsFormat = GraphicsFormat.None, depthStencilFormat = GraphicsFormat.D32_SFloat, msaaSamples = 1
        } ) { name = "Camera depth output", hideFlags = HideFlags.DontSave };
        m_depthTexture.Create();
      }
      var camera = Parent.CameraComponent;
      var clearFlags = camera.clearFlags;
      var depthMode = camera.depthTextureMode;
#if HAS_URP
      var data = camera.GetUniversalAdditionalCameraData();
      bool postProcessing = data.renderPostProcessing;
      bool shadows = data.renderShadows;
      bool color = data.requiresColorTexture;
      bool depth = data.requiresDepthTexture;
#endif
      try {
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.depthTextureMode = DepthTextureMode.None;
#if HAS_URP
        data.renderPostProcessing = false;
        data.renderShadows = false;
        data.requiresColorTexture = false;
        data.requiresDepthTexture = false;
#endif
        camera.SubmitRenderRequest( new RenderPipeline.StandardRequest { destination = m_depthTexture } );
      }
      finally {
        camera.clearFlags = clearFlags;
        camera.depthTextureMode = depthMode;
#if HAS_URP
        data.renderPostProcessing = postProcessing;
        data.renderShadows = shadows;
        data.requiresColorTexture = color;
        data.requiresDepthTexture = depth;
#endif
      }
    }

    protected override void NativeSync() => SynchronizeConfiguration();

    protected override void DisposeNative()
    {
      m_disposed = true;
      ++m_captureGeneration;
      LatestFrame = default;
      m_nativeOutputSpan = null;
      m_stagingBuffer = null;
      m_stagingBufferDirty = false;
      m_hasUnreadData = false;
      HasQueuedCapture = false;
      OutputBuffer?.Release();
      if ( m_depthTexture != null ) {
        m_depthTexture.Release();
        CoreUtils.Destroy( m_depthTexture );
        m_depthTexture = null;
      }
      OutputBuffer = null;
      m_allocatedOutputSize32 = 0;
      if ( Native != null ) {
        if ( Parent?.Native != null )
          Parent.Native.getOutputHandler().removeChild( Native );
        CameraBackend.Instance.UnmapDepthOutput( Native );
        Native.Dispose();
      }
    }

    public void Capture()
    {
      HasQueuedCapture = true;
    }

    private bool HasQueuedCapture { get; set; } = false;

    internal void PerformQueuedCapture()
    {
      if ( !HasQueuedCapture )
        return;

      if ( Parent == null || OutputBuffer == null ) {
        Debug.LogWarning( "CameraDepthOutput attempted to capture after being disposed" );
        return;
      }

      if ( !CaptureLayoutMatchesConfiguration )
        SynchronizeConfiguration();

      Parent.EnsureHasOutput();
      RenderDepth();
      HasQueuedCapture = false;

      double requestTime = Simulation.Instance.Native.getTimeStamp();

      if ( requestTime <= m_lastCapture )
        return;

      m_lastCapture = requestTime;
      int generation = m_captureGeneration;
      var frameResolution = Resolution;
      uint frameChannelCount = ChannelCount;
      var frameChannelType = ChannelType;
      float frameDepthUnit = DepthUnit;

      if ( s_conversionCompute == null ) {
        s_conversionCompute = Resources.Load<ComputeShader>( "Shaders/Compute/CameraDepthOutputPass" );
        s_conversionKernel = s_conversionCompute.FindKernel( "DepthOutputPass" );
        s_conversionCompute.GetKernelThreadGroupSizes( s_conversionKernel,
                                                         out s_groupSizeX,
                                                         out s_groupSizeY,
                                                         out _ );
      }

      s_conversionCompute.SetInts( "OutputResolution", Resolution.x, Resolution.y );
      s_conversionCompute.SetInt( "OutputType", (int)ChannelType );
      s_conversionCompute.SetFloats( "IlluminanceCutoff", IlluminanceCutoff.x, IlluminanceCutoff.y );
      s_conversionCompute.SetFloat( "DepthUnit", frameDepthUnit );
      s_conversionCompute.SetTexture( s_conversionKernel, "Source", Parent.Output );
      s_conversionCompute.SetTexture( s_conversionKernel, "DepthTexture", m_depthTexture, 0, RenderTextureSubElement.Depth );
      var camera = Parent.CameraComponent;
      float near = camera.nearClipPlane;
      float far = camera.farClipPlane;
      float z = SystemInfo.usesReversedZBuffer ? -1 + far / near : 1 - far / near;
      float w = SystemInfo.usesReversedZBuffer ? 1 : far / near;
      s_conversionCompute.SetVector( "ZBufferParams", new Vector4( z, w, z / far, w / far ) );
      s_conversionCompute.SetVector( "ClippingPlanes", new Vector4( near, far, camera.orthographic ? 1 : 0, SystemInfo.usesReversedZBuffer ? 1 : 0 ) );
      Parent.ConfigureDistortion( s_conversionCompute, s_conversionKernel );
      s_conversionCompute.SetBuffer( s_conversionKernel, "Result", OutputBuffer );

      s_conversionCompute.Dispatch(
        s_conversionKernel,
        Mathf.CeilToInt( Resolution.x / (float)s_groupSizeX ),
        Mathf.CeilToInt( Resolution.y / (float)s_groupSizeY ),
      1 );

      AsyncGPUReadback.Request( OutputBuffer, req => {
        if ( !req.hasError )
          StoreCapturedFrame( req.GetData<uint>().AsReadOnlySpan(), generation,
                              frameResolution, frameChannelCount, frameChannelType, requestTime, frameDepthUnit );
      } );
    }

    private bool StoreCapturedFrame( ReadOnlySpan<uint> data, int generation, Vector2Int resolution,
                                     uint channelCount, agxSensor.CameraDepthOutput.ChannelType channelType,
                                     double timeStamp, float depthUnit )
    {
      if ( m_disposed || generation != m_captureGeneration || timeStamp <= m_currentDataStamp || data.Length != OutputSize32 )
        return false;

      // The completed GPU readback owns the staging size. Native output addresses
      // can arrive before format changes have finished or after the first capture.
      if ( m_stagingBuffer == null || m_stagingBuffer.Length != data.Length )
        m_stagingBuffer = new uint[ data.Length ];
      data.CopyTo( m_stagingBuffer );
      m_currentDataStamp = timeStamp;
      LatestFrame = new CapturedFrame( m_stagingBuffer, resolution, channelCount, channelType, timeStamp, depthUnit );
      m_stagingBufferDirty = true;
      return true;
    }

    public bool HasUnreadData( bool markAsRead = false )
    {
      bool unread = m_hasUnreadData;
      if ( markAsRead )
        m_hasUnreadData = false;
      return unread;
    }

    internal void Update()
    {
      if ( Native == null )
        return;
      if ( Native.isConstantlyCapturing() ) {
        m_accumulatedCaptureTime += Simulation.Instance.TimeStep;
        var frameLength = 1/Native.getFramerate();
        while ( m_accumulatedCaptureTime > frameLength ) {
          m_accumulatedCaptureTime -= frameLength;
          Capture();
        }
      }

      if ( m_stagingBufferDirty && m_nativeOutputSpan != null ) {
        m_stagingBufferDirty = false;
        if ( m_nativeOutputSpan.write( m_stagingBuffer, (uint)m_stagingBuffer.Length ) )
          m_hasUnreadData = true;
        else
          Debug.LogWarning( "Failed to write camera output data to native buffer" );
      }
    }
  }
}
