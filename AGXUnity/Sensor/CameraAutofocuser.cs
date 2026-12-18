using AGXUnity.Util;
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using static UnityEngine.Rendering.RenderPipeline;

#if HAS_URP
using UnityEngine.Rendering.Universal;
#endif

namespace AGXUnity.Sensor
{
  [Serializable]
  public class CameraAutofocuser : Subcomponent<CameraLens>
  {
    public enum Mode
    {
      Progressive,
      Instant
    }

    [SerializeField]
    [UnityEngine.Serialization.FormerlySerializedAs( "AutofocusMode" )]
    [Tooltip( "Instant focus snaps to the measured distance; Progressive focus approaches it over successive Unity frames." )]
    private Mode m_autofocusMode = Mode.Progressive;

    /// <summary>Instant focus snaps to the measured distance; Progressive focus approaches it over successive Unity frames.</summary>
    public Mode AutofocusMode
    {
      get => m_autofocusMode;
      set => PropertyUtil.Assign( ref m_autofocusMode, value, this );
    }

    private RenderTexture Depth { get; set; }
    private ComputeShader DepthSampler;
    private int DepthSamplerKernel;
    private ComputeBuffer DepthSamplerBuffer;
    private Camera m_camera;
    private bool m_disposed = true;
    private int m_generation;
    private float m_targetFocusDistance;
    private float m_autofocusPeriod = 0.1f;
    private float m_lastFocus = float.NegativeInfinity;

    [SerializeField]
    [Min( 0.0f )]
    [Tooltip( "Minimum autofocus distance in meters, clamped to zero or greater." )]
    private float m_minimumFocusDistance = 0.1f;
    /// <summary>Minimum autofocus distance in meters, clamped to zero or greater.</summary>
    public float MinimumFocusDistance
    {
      get => m_minimumFocusDistance;
      set => PropertyUtil.Assign( ref m_minimumFocusDistance, Mathf.Max( 0.0f, value ), this );
    }

    /// <summary>Last measured focus distance in meters, bounded by Minimum Focus Distance.</summary>
    public float FocusDistance { get; private set; }

    internal void Activate( Camera cam, float initialFocusDistance )
    {
      m_camera = cam;
      FocusDistance = initialFocusDistance;

      if ( m_disposed ) {
        ++m_generation;
        m_lastFocus = float.NegativeInfinity;
        m_targetFocusDistance = initialFocusDistance;
        var desc = new RenderTextureDescriptor( 256, 256 )
        {
          graphicsFormat = GraphicsFormat.None,
          depthStencilFormat = GraphicsFormat.D32_SFloat,
          msaaSamples = 1
        };
        Depth = new RenderTexture( desc ) { name = "Camera autofocus depth", hideFlags = HideFlags.DontSave };
        Depth.Create();

        DepthSampler ??= Resources.Load<ComputeShader>( "Shaders/Compute/CameraAutofocusDistance" );
        DepthSamplerKernel = DepthSampler.FindKernel( "SampleDepth" );
        DepthSamplerBuffer ??= new ComputeBuffer( 1, sizeof( float ) );
      }

      m_disposed = false;
    }

    internal void Dispose()
    {
      m_disposed = true;
      ++m_generation;
      Depth?.Release();
      CoreUtils.Destroy( Depth );
      Depth = null;
      DepthSamplerBuffer?.Dispose();
      DepthSamplerBuffer = null;
      m_camera = null;
    }

    internal void Update()
    {
      if ( m_camera == null || m_disposed )
        return;

      if ( Time.time > m_lastFocus + m_autofocusPeriod ) {

#if HAS_URP
        var urpData = m_camera.GetUniversalAdditionalCameraData();

        bool prePP = urpData.renderPostProcessing;
        bool preShadows = urpData.renderShadows;
        bool preReqColor = urpData.requiresColorTexture;
        bool preReqDepth = urpData.requiresDepthTexture;

        urpData.renderPostProcessing = false;
        urpData.renderShadows = false;
        urpData.requiresColorTexture = false;
        urpData.requiresDepthTexture = false;
#endif

        CameraClearFlags preClear = m_camera.clearFlags;
        DepthTextureMode preDepthMode = m_camera.depthTextureMode;

        m_camera.clearFlags = CameraClearFlags.SolidColor;
        m_camera.depthTextureMode = DepthTextureMode.None;

        var request = new StandardRequest() { destination = Depth };
        m_camera.SubmitRenderRequest( request );

#if HAS_URP
        urpData.renderPostProcessing = prePP;
        urpData.renderShadows = preShadows;
        urpData.requiresColorTexture = preReqColor;
        urpData.requiresDepthTexture = preReqDepth;
#endif

        m_camera.clearFlags = preClear;
        m_camera.depthTextureMode = preDepthMode;

        Vector4 zBufferParams;
        float n = m_camera.nearClipPlane;
        float f = m_camera.farClipPlane;

        if ( SystemInfo.usesReversedZBuffer ) {
          float x = -1.0f + f / n;
          zBufferParams = new Vector4( x, 1.0f, x / f, 1.0f / f );
        }
        else {
          float x = 1.0f - f / n;
          float y = f / n;
          zBufferParams = new Vector4( x, y, x / f, y / f );
        }

        DepthSampler.SetBuffer( DepthSamplerKernel, "Result", DepthSamplerBuffer );
        DepthSampler.SetTexture( DepthSamplerKernel, "DepthTexture", Depth, 0, RenderTextureSubElement.Depth );
        DepthSampler.SetVector( "ZBufferParams", zBufferParams );
        DepthSampler.Dispatch( DepthSamplerKernel, 1, 1, 1 );

        int generation = m_generation;
        AsyncGPUReadback.Request( DepthSamplerBuffer, req => {
          if ( req.hasError || m_disposed || generation != m_generation )
            return;
          m_targetFocusDistance = req.GetData<float>()[ 0 ];
        } );
        m_lastFocus = Time.time;
      }

      if ( AutofocusMode == Mode.Instant )
        FocusDistance = Mathf.Max( MinimumFocusDistance, m_targetFocusDistance );
      else if ( AutofocusMode == Mode.Progressive )
        FocusDistance = Mathf.Max( MinimumFocusDistance, Mathf.Lerp( FocusDistance, m_targetFocusDistance, 0.1f ) );
    }

    protected override void NativeSync()
    {
      m_minimumFocusDistance = Mathf.Max( 0.0f, m_minimumFocusDistance );
      Parent?.SynchronizeAutofocus();
    }
  }
}
