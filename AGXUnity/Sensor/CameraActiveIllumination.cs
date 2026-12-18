using AGXUnity.Util;
using UnityEngine;
using UnityEngine.Rendering;

namespace AGXUnity.Sensor
{
  [System.Serializable]
  public class Illuminator : Subcomponent<CameraSensor, agxSensor.ICameraActiveIllumination>
  {
    public enum Type
    {
      Spot,
      Point
    }

    [SerializeField]
    [Tooltip( "The native and Unity light type." )]
    private Type m_illuminatorType = Type.Spot;

    [SerializeField]
    [Tooltip( "Linear light color; alpha is not used by native illumination." )]
    private Color m_color = Color.white;

    [SerializeField]
    [Min( 0.0f )]
    [Tooltip( "Light intensity in lumens, clamped to zero or greater." )]
    private float m_intensity = 10.0f;

    private bool HasAngles => m_illuminatorType == Type.Spot;

    [SerializeField]
    [Tooltip( "Inner and outer cone angles in degrees. Used by spot illuminators." )]
    [DynamicallyShowInInspector(nameof(HasAngles))]
    private Vector2 m_coneAngles = new Vector2( 100.0f, 120.0f );

    [SerializeField]
    [Min( 0.0f )]
    [Tooltip( "Flash decay duration in seconds, clamped to zero or greater. Zero disables illumination; positive infinity is continuous." )]
    private float m_flashDuration = Mathf.Infinity;

    [SerializeField]
    [Tooltip( "Optional illumination attachment frame. When unset, the illuminator follows the camera." )]
    private ObserverFrame m_attachment;

    /// <summary>
    /// Gets or sets the illumination attachment frame. Null attaches the light to the camera.
    /// The frame's +X axis is the light's forward direction and +Z is up.
    /// </summary>
    public ObserverFrame Attachment
    {
      get => m_attachment;
      set => PropertyUtil.Assign( ref m_attachment, value, this );
    }

    /// <summary>Point or spot light type. Changing type replaces the owned native light.</summary>
    public Type IlluminatorType
    {
      get => m_illuminatorType;
      set => PropertyUtil.Assign( ref m_illuminatorType, value, this );
    }

    /// <summary>Linear light color; alpha is not used by native illumination.</summary>
    public Color Color
    {
      get => m_color;
      set => PropertyUtil.Assign( ref m_color, value, this );
    }

    /// <summary>Light intensity in lumens, clamped to zero or greater.</summary>
    public float Intensity
    {
      get => m_intensity;
      set => PropertyUtil.Assign( ref m_intensity, Mathf.Max( 0.0f, value ), this );
    }

    /// <summary>Full inner and outer spot angles in degrees. Outer is clamped to [1, 179], inner to [0, outer]; unused by point lights.</summary>
    public Vector2 ConeAngles
    {
      get => m_coneAngles;
      set => PropertyUtil.Assign( ref m_coneAngles, value, this );
    }

    /// <summary>Flash decay duration in seconds, clamped to zero or greater. Zero disables illumination; positive infinity is continuous.</summary>
    public float FlashDuration
    {
      get => m_flashDuration;
      set => PropertyUtil.Assign( ref m_flashDuration, Mathf.Max( 0.0f, value ), this );
    }

    internal Light UnityLight { get; set; }
    internal agxSensor.CameraActiveIllumination NativeProxy { get; private set; }
    private ObserverFrame m_configuredAttachment;

    internal void EnsureNativeProxy()
    {
      if ( Native == null || Parent?.Native == null )
        return;

      bool created = NativeProxy == null;
      if ( created ) {
        NativeProxy = Native.createCameraActiveIlluminationProxy().get();
        Parent.Native.addChild( NativeProxy );
      }
      if ( created || m_configuredAttachment != Attachment ) {
        var attachment = Attachment != null ? Attachment.GetInitialized<ObserverFrame>() : null;
        if ( Attachment != null && attachment == null )
          return;
        // Keep a proxy-owned frame: sharing the observer's frame would let later
        // reattachment mutate a frame owned by another component.
        NativeProxy.getFrame().setParent( attachment != null ? attachment.Native.getFrame() : Parent.Native.getFrame() );
        NativeProxy.getFrame().setLocalMatrix( agx.AffineMatrix4x4.identity() );
        m_configuredAttachment = Attachment;
      }
    }

    internal void SynchronizePose()
    {
      if ( NativeProxy != null && UnityLight != null )
        CameraBackend.SetPose( UnityLight.transform, NativeProxy.getFrame().getMatrix() );
    }

    internal bool NativeMatchesConfiguration =>
      Native == null ||
      IlluminatorType == Type.Spot && Native is agxSensor.CameraSpotlight ||
      IlluminatorType == Type.Point && Native is agxSensor.CameraPointLight;

    private float LastFlash { get; set; } = float.NegativeInfinity;

    protected override agxSensor.ICameraActiveIllumination InitializeNative()
    {
      agxSensor.ICameraActiveIllumination native = null;
      if ( IlluminatorType == Type.Spot ) {
        native = new agxSensor.CameraSpotlight(
          agx.AffineMatrix4x4.identity(),
          Intensity,
          new agx.Vec3( Color.r, Color.g, Color.b ),
          new agx.RangeReal( ConeAngles.x * Mathf.Deg2Rad * 0.5f, ConeAngles.y * Mathf.Deg2Rad * 0.5f ),
          FlashDuration );
      }
      else {
        native = new agxSensor.CameraPointLight(
          agx.AffineMatrix4x4.identity(),
          Intensity,
          new agx.Vec3( Color.r, Color.g, Color.b ),
          FlashDuration );
      }

      CameraBackend.Instance.MapLight( native, this );
      SynchronizeConfiguration();
      return native;
    }

    internal void SynchronizeConfiguration()
    {
      m_intensity = Mathf.Max( 0.0f, m_intensity );
      m_flashDuration = Mathf.Max( 0.0f, m_flashDuration );
      m_coneAngles.y = Mathf.Clamp( m_coneAngles.y, 1.0f, 179.0f );
      m_coneAngles.x = Mathf.Clamp( m_coneAngles.x, 0.0f, m_coneAngles.y );
      if ( Native != null && !NativeMatchesConfiguration ) {
        Parent?.SynchronizeNative();
        return;
      }

      var nativeColor = new agx.Vec3( Color.r, Color.g, Color.b );
      if ( Native is agxSensor.CameraSpotlight spotlight ) {
        spotlight.setColor( nativeColor );
        spotlight.setIntensity( Intensity );
        spotlight.setConeAngle( new agx.RangeReal( ConeAngles.x * Mathf.Deg2Rad * 0.5f, ConeAngles.y * Mathf.Deg2Rad * 0.5f ) );
        spotlight.setFlashDuration( FlashDuration );
      }
      else if ( Native is agxSensor.CameraPointLight pointLight ) {
        pointLight.setColor( nativeColor );
        pointLight.setIntensity( Intensity );
        pointLight.setFlashDuration( FlashDuration );
      }

      if ( NativeProxy != null )
        EnsureNativeProxy();
      SynchronizeUnityLight();
    }

    protected override void NativeSync()
    {
      SynchronizeConfiguration();
    }

    internal void SynchronizeUnityLight()
    {
      if ( UnityLight == null )
        return;

      UnityLight.type = IlluminatorType == Type.Spot ? LightType.Spot : LightType.Point;
      UnityLight.color = Color;
      UnityLight.range = 100.0f;
      if ( IlluminatorType == Type.Spot ) {
        UnityLight.spotAngle = ConeAngles.y;
        UnityLight.innerSpotAngle = ConeAngles.x;
      }

      if ( NativeProxy != null )
        SynchronizePose();
      else if ( Attachment != null ) {
        UnityLight.transform.SetPositionAndRotation( Attachment.transform.position,
          Attachment.transform.rotation * CameraBackend.CameraAxes.inverse.rotation );
      }
      else {
        UnityLight.transform.localPosition = Vector3.zero;
        UnityLight.transform.localRotation = Quaternion.identity;
      }

      UpdateLightIntensity();
    }

    protected override void DisposeNative()
    {
      if ( NativeProxy != null ) {
        Parent?.Native?.removeChild( NativeProxy );
        NativeProxy.Dispose();
        NativeProxy = null;
      }
      if ( Native != null )
        CameraBackend.Instance.UnmapLight( Native );
      Native?.Dispose();
      m_configuredAttachment = null;
      UnityLight = null;
    }

    public void UpdateLightIntensity()
    {
      if ( Parent == null || UnityLight == null )
        return;

      var baseIntensity = LightUnitUtils.ConvertIntensity( UnityLight,
                                                          Intensity,
                                                          LightUnit.Lumen,
                                                          LightUnitUtils.GetNativeLightUnit( UnityLight.type ) );

      // Scaling based on flash duration throughout camera frame (t0.1, exponential falloff).
      float flashScale = 1.0f;
      if ( FlashDuration == 0.0f )
        flashScale = 0.0f;
      else if ( float.IsFinite( FlashDuration ) ) {
        float scaledTime = 2.302585093f * Parent.Photodetector.ShutterSpeed / FlashDuration;
        flashScale = scaledTime > 1e-5f ? ( 1.0f - Mathf.Exp( -scaledTime ) ) / scaledTime : 1.0f;
      }

      UnityLight.intensity = baseIntensity * flashScale;
      UnityLight.enabled = FlashDuration > 0.0f && ( !float.IsFinite( FlashDuration ) || LastFlash >= Time.time );
    }

    public void Flash()
    {
      LastFlash = Time.time;
      UpdateLightIntensity();
    }
  }
}
