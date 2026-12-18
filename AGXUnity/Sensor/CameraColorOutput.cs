using AGXUnity.Util;
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AGXUnity.Sensor
{
  [System.Serializable]
  public class ColorOutput : Subcomponent<CameraSensor, agxSensor.CameraColorOutput>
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
      public agxSensor.CameraColorOutput.ChannelType ChannelType { get; }
      /// <summary>Capture time in simulation seconds.</summary>
      public double TimeStamp { get; }
      /// <summary>Whether this view contains a completed capture.</summary>
      public bool IsValid => !Data.IsEmpty;

      public CapturedFrame( ReadOnlyMemory<uint> data, Vector2Int resolution, uint channelCount,
                            agxSensor.CameraColorOutput.ChannelType channelType, double timeStamp )
      {
        Data = data;
        Resolution = resolution;
        ChannelCount = channelCount;
        ChannelType = channelType;
        TimeStamp = timeStamp;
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
      agxSensor.CameraColorOutput.ChannelType.U8 or
      agxSensor.CameraColorOutput.ChannelType.I8 => 1,
      agxSensor.CameraColorOutput.ChannelType.U16 or
      agxSensor.CameraColorOutput.ChannelType.I16 => 2,
      agxSensor.CameraColorOutput.ChannelType.U32 or
      agxSensor.CameraColorOutput.ChannelType.I32 or
      agxSensor.CameraColorOutput.ChannelType.F32 => 4,
      agxSensor.CameraColorOutput.ChannelType.U64 or
      agxSensor.CameraColorOutput.ChannelType.I64 or
      agxSensor.CameraColorOutput.ChannelType.F64 => 8,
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
    private agxSensor.CameraColorOutput.ChannelType m_captureChannelType;
    private long m_nativePixelCount;
    private uint m_nativeElementSize;

    // Native CameraColorOutput retains its allocation and pixel stride when only
    // the channel layout changes. Recreate it when the storage layout differs.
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

    [SerializeField]
    [Tooltip( "Number of output channels. Values are clamped to the range [1, 4]." )]
    private uint m_channelCount = 4;

    /// <summary>Number of output channels; color outputs clamp to [1, 4], depth outputs always have one.</summary>
    public uint ChannelCount
    {
      get => m_channelCount;
      set
      {
        var clamped = System.Math.Clamp(value, 1, 4);
        if ( clamped != value )
          Debug.LogWarning( $"Camera color output was passed an invalid channel count {value}, valid values are [1,4]. Clamping provided value to the valid range" );
        PropertyUtil.Assign( ref m_channelCount, clamped, this );
      }
    }

    [SerializeField]
    [Tooltip( "Storage type of each output channel. Changes can replace the native output and invalidate previously captured data." )]
    private agxSensor.CameraColorOutput.ChannelType m_channelType = agxSensor.CameraColorOutput.ChannelType.U8;

    /// <summary>Storage type of each output channel. Changes can replace the native output and invalidate previously captured data.</summary>
    public agxSensor.CameraColorOutput.ChannelType ChannelType
    {
      get => m_channelType;
      set => PropertyUtil.Assign( ref m_channelType, value, this );
    }

    [SerializeField]
    [Min( 0.0001f )]
    [Tooltip( "Gamma applied to color output, clamped to at least 0.0001." )]
    private float m_gamma = 1.0f;
    /// <summary>Gamma applied to color output, clamped to at least 0.0001.</summary>
    public float Gamma
    {
      get => m_gamma;
      set => PropertyUtil.Assign( ref m_gamma, Mathf.Max( 0.0001f, value ), this );
    }

    [SerializeField]
    [Tooltip( "Linear RGBA color transform applied before gamma correction." )]
    private Matrix4x4 m_colorMapping = Matrix4x4.identity;
    /// <summary>Linear RGBA transform applied before gamma correction.</summary>
    public Matrix4x4 ColorMapping
    {
      get => m_colorMapping;
      set => PropertyUtil.Assign( ref m_colorMapping, value, this );
    }

    [SerializeField]
    [Tooltip( "Relative illuminance interval accepted by the output. Infinite bounds disable the corresponding limit." )]
    private Vector2 m_illuminanceCutoff = new Vector2(0,1);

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

    protected override agxSensor.CameraColorOutput InitializeNative()
    {
      // Reconnecting to an existing parent can bypass Bind's first synchronization.
      SynchronizeConfiguration();
      var native = new agxSensor.CameraColorOutput();
      m_nativePixelCount = (long)Resolution.x * Resolution.y;
      m_nativeElementSize = ChannelCount * ChannelTypeSize;
      RecreateBuffer();
      m_disposed = false;
      m_hasUnreadData = false;
      m_currentDataStamp = -1.0;
      m_lastCapture = -1.0;
      m_accumulatedCaptureTime = 0.0;
      CameraBackend.Instance.MapColorOutput( native, this );
      return native;
    }

    internal void SynchronizeConfiguration( bool recreateBuffer = false )
    {
      m_resolution = new Vector2Int( Mathf.Max( 1, m_resolution.x ), Mathf.Max( 1, m_resolution.y ) );
      m_channelCount = System.Math.Clamp( m_channelCount, 1, 4 );
      m_gamma = Mathf.Max( 0.0001f, m_gamma );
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
        Native.setChannelCount( ChannelCount );
        Native.setChannelType( ChannelType );
        Native.setGamma( Gamma );
        using var mapping = CameraBackend.ToNativeMatrix( ColorMapping );
        Native.setColorMappingMatrix( mapping );
        Native.setRelativeIlluminanceCutoff( new agx.RangeReal( IlluminanceCutoff.x, IlluminanceCutoff.y ) );
        if ( ConstantCapture )
          Native.setConstantCapture( Framerate );
        else
          Native.setManualCapture();
      }

      if ( OutputBuffer != null && ( recreateBuffer || m_allocatedOutputSize32 != OutputSize32 ) )
        RecreateBuffer();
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
      OutputBuffer = null;
      m_allocatedOutputSize32 = 0;
      if ( Native != null ) {
        if ( Parent?.Native != null )
          Parent.Native.getOutputHandler().removeChild( Native );
        CameraBackend.Instance.UnmapColorOutput( Native );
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
        Debug.LogWarning( "CameraColorOutput attempted to capture after being disposed" );
        return;
      }

      if ( !CaptureLayoutMatchesConfiguration )
        SynchronizeConfiguration();

      Parent.EnsureHasOutput();
      HasQueuedCapture = false;

      float requestTime = (float)Simulation.Instance.Native.getTimeStamp();

      if ( requestTime <= m_lastCapture )
        return; // TODO: Notify listeners

      m_lastCapture = requestTime;
      int generation = m_captureGeneration;
      var frameResolution = Resolution;
      uint frameChannelCount = ChannelCount;
      var frameChannelType = ChannelType;

      if ( s_conversionCompute == null ) {
        s_conversionCompute = Resources.Load<ComputeShader>( "Shaders/Compute/CameraColorOutputPass" );
        s_conversionKernel = s_conversionCompute.FindKernel( "ColorOutputPass" );
        s_conversionCompute.GetKernelThreadGroupSizes( s_conversionKernel,
                                                         out s_groupSizeX,
                                                         out s_groupSizeY,
                                                         out _ );
      }

      s_conversionCompute.SetInts( "OutputResolution", Resolution.x, Resolution.y );
      s_conversionCompute.SetInt( "ChannelCount", (int)ChannelCount );
      s_conversionCompute.SetInt( "OutputType", (int)ChannelType );
      s_conversionCompute.SetFloats( "IlluminanceCutoff", IlluminanceCutoff.x, IlluminanceCutoff.y );
      s_conversionCompute.SetFloat( "GammaInv", 1 / Gamma );
      s_conversionCompute.SetMatrix( "ColorMapping", ColorMapping );
      s_conversionCompute.SetTexture( s_conversionKernel, "Source", Parent.Output );
      s_conversionCompute.SetBuffer( s_conversionKernel, "Result", OutputBuffer );

      s_conversionCompute.Dispatch(
        s_conversionKernel,
        Mathf.CeilToInt( Resolution.x / (float)s_groupSizeX ),
        Mathf.CeilToInt( Resolution.y / (float)s_groupSizeY ),
      1 );

      AsyncGPUReadback.Request( OutputBuffer, req => {
        if ( !req.hasError )
          StoreCapturedFrame( req.GetData<uint>().AsReadOnlySpan(), generation,
                              frameResolution, frameChannelCount, frameChannelType, requestTime );
      } );
    }

    private bool StoreCapturedFrame( ReadOnlySpan<uint> data, int generation, Vector2Int resolution,
                                     uint channelCount, agxSensor.CameraColorOutput.ChannelType channelType,
                                     double timeStamp )
    {
      if ( m_disposed || generation != m_captureGeneration || timeStamp <= m_currentDataStamp || data.Length != OutputSize32 )
        return false;

      // The completed GPU readback owns the staging size. Native output addresses
      // can arrive before format changes have finished or after the first capture.
      if ( m_stagingBuffer == null || m_stagingBuffer.Length != data.Length )
        m_stagingBuffer = new uint[ data.Length ];
      data.CopyTo( m_stagingBuffer );
      m_currentDataStamp = timeStamp;
      LatestFrame = new CapturedFrame( m_stagingBuffer, resolution, channelCount, channelType, timeStamp );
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
