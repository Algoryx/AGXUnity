using AGXUnity.Util;
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AGXUnity.Sensor
{
  [Serializable]
  public class LensDistortionKannalaBrandt : Subcomponent<CameraLens, agxSensor.LensDistortionKannalaBrandt>, ILensDistortion
  {
    [SerializeField]
    [Tooltip( "Kannala-Brandt coefficients k1, k2, k3 and k4." )]
    private Vector4 m_coefficients = Vector4.zero;
    public Vector4 Coefficients
    {
      get => m_coefficients;
      set => PropertyUtil.Assign( ref m_coefficients, value, this );
    }

    protected override agxSensor.LensDistortionKannalaBrandt InitializeNative() =>
      new agxSensor.LensDistortionKannalaBrandt( Coefficients.x, Coefficients.y, Coefficients.z, Coefficients.w );

    protected override void NativeSync() =>
      Native?.setCoefficients( Coefficients.x, Coefficients.y, Coefficients.z, Coefficients.w );
  }

  [Serializable]
  public class LensDistortionUsenkoDemmel : Subcomponent<CameraLens, agxSensor.LensDistortionUsenkoDemmel>, ILensDistortion
  {
    [SerializeField]
    private float m_xi = 0.0f;
    public float Xi
    {
      get => m_xi;
      set => PropertyUtil.Assign( ref m_xi, value, this );
    }

    [SerializeField]
    [Range( 0.0f, 1.0f )]
    private float m_alpha = 0.0f;
    public float Alpha
    {
      get => m_alpha;
      set => PropertyUtil.Assign( ref m_alpha, value, this );
    }

    protected override agxSensor.LensDistortionUsenkoDemmel InitializeNative() =>
      new agxSensor.LensDistortionUsenkoDemmel( Xi, Alpha );

    protected override void NativeSync()
    {
      m_alpha = Mathf.Clamp01( m_alpha );
      Native?.setCoefficients( Xi, Alpha );
    }
  }

  /// <summary>
  /// Floating point, linear lookup maps in the AGX image frame (right, up, negative Z forward).
  /// RGB stores incoming directions; RG stores outgoing normalized image positions, indexed
  /// by the octahedral encoding of the incoming direction. Maps must be readable for native use.
  /// </summary>
  [Serializable]
  public class LensDistortionLookupTable : Subcomponent<CameraLens, agxSensor.LensDistortionLookupTable>, ILensDistortion
  {
    [SerializeField]
    [Tooltip( "Linear floating point RGB directions, with negative Z forward. Enable Read/Write for native use." )]
    private Texture2D m_rayEnterDirections;
    public Texture2D RayEnterDirections
    {
      get => m_rayEnterDirections;
      set => PropertyUtil.Assign( ref m_rayEnterDirections, value, this );
    }

    [SerializeField]
    [Tooltip( "Linear floating point RG image positions indexed by octahedral direction. Enable Read/Write for native use." )]
    private Texture2D m_rayExitPositions;
    public Texture2D RayExitPositions
    {
      get => m_rayExitPositions;
      set => PropertyUtil.Assign( ref m_rayExitPositions, value, this );
    }

    [SerializeField]
    private Vector2 m_imagePositionDomainMin = new Vector2( -1.0f, -1.0f );
    public Vector2 ImagePositionDomainMin
    {
      get => m_imagePositionDomainMin;
      set => PropertyUtil.Assign( ref m_imagePositionDomainMin, value, this );
    }

    [SerializeField]
    private Vector2 m_imagePositionDomainMax = Vector2.one;
    public Vector2 ImagePositionDomainMax
    {
      get => m_imagePositionDomainMax;
      set => PropertyUtil.Assign( ref m_imagePositionDomainMax, value, this );
    }

    [NonSerialized] private Texture2D m_nativeEnterMap;
    [NonSerialized] private Texture2D m_nativeExitMap;
    [NonSerialized] private uint m_enterUpdateCount;
    [NonSerialized] private uint m_exitUpdateCount;
    [NonSerialized] private bool m_mapsSynchronized;
    [NonSerialized] private Texture2D m_ownedEnterMap;
    [NonSerialized] private Texture2D m_ownedExitMap;

    protected override agxSensor.LensDistortionLookupTable InitializeNative()
    {
      m_mapsSynchronized = false;
      using var directions = new agx.Vec3Vector();
      using var positions = new agx.Vec2Vector();
      var resolution = new agx.Vec2i( 0, 0 );
      using var domain = CreateDomain();
      return new agxSensor.LensDistortionLookupTable( directions, resolution, positions, resolution, domain );
    }

    private agx.Bound2 CreateDomain() => new agx.Bound2(
      new agx.Vec2( ImagePositionDomainMin.x, ImagePositionDomainMin.y ),
      new agx.Vec2( ImagePositionDomainMax.x, ImagePositionDomainMax.y ) );

    protected override void NativeSync()
    {
      if ( Native == null )
        return;

      using var domain = CreateDomain();
      Native.setImagePositionDomain( domain );
      if ( !m_mapsSynchronized || m_nativeEnterMap != RayEnterDirections ||
           ( RayEnterDirections != null && m_enterUpdateCount != RayEnterDirections.updateCount ) ) {
        using var directions = new agx.Vec3Vector();
        var map = ReadableMap( RayEnterDirections );
        if ( map != null )
          foreach ( var pixel in map.GetPixels() )
            directions.Add( new agx.Vec3( pixel.r, pixel.g, pixel.b ) );
        Native.setRayEnterDirectionMap( directions, new agx.Vec2i( map != null ? map.width : 0, map != null ? map.height : 0 ) );
        m_nativeEnterMap = RayEnterDirections;
        m_enterUpdateCount = RayEnterDirections != null ? RayEnterDirections.updateCount : 0;
      }
      if ( !m_mapsSynchronized || m_nativeExitMap != RayExitPositions ||
           ( RayExitPositions != null && m_exitUpdateCount != RayExitPositions.updateCount ) ) {
        using var positions = new agx.Vec2Vector();
        var map = ReadableMap( RayExitPositions );
        if ( map != null )
          foreach ( var pixel in map.GetPixels() )
            positions.Add( new agx.Vec2( pixel.r, pixel.g ) );
        Native.setRayExitPositionMap( positions, new agx.Vec2i( map != null ? map.width : 0, map != null ? map.height : 0 ) );
        m_nativeExitMap = RayExitPositions;
        m_exitUpdateCount = RayExitPositions != null ? RayExitPositions.updateCount : 0;
      }
      m_mapsSynchronized = true;
    }

    private static Texture2D ReadableMap( Texture2D map )
    {
      if ( map == null || map.isReadable )
        return map;
      Debug.LogWarning( $"Lens distortion map '{map.name}' requires Read/Write enabled for native synchronization." );
      return null;
    }

    internal void SetMaps( agxSensor.LensDistortionLookupTableMaps maps )
    {
      var directions = CreateMap( maps.rayEnterDirections, maps.rayEnterDirectionResolutionX, maps.rayEnterDirectionResolutionY, 3 );
      var positions = CreateMap( maps.rayExitPositions, maps.rayExitPositionResolutionX, maps.rayExitPositionResolutionY, 2 );
      ReleaseOwnedMaps();
      m_rayEnterDirections = m_ownedEnterMap = directions;
      m_rayExitPositions = m_ownedExitMap = positions;
      var min = maps.imagePositionDomainMin;
      var max = maps.imagePositionDomainMax;
      m_imagePositionDomainMin = new Vector2( (float)min[ 0 ], (float)min[ 1 ] );
      m_imagePositionDomainMax = new Vector2( (float)max[ 0 ], (float)max[ 1 ] );
      NativeSync();
    }

    private static Texture2D CreateMap( double[] values, int width, int height, int components )
    {
      if ( values == null || width <= 0 || height <= 0 )
        return null;
      var pixels = new Color[ width * height ];
      for ( int i = 0; i < pixels.Length; ++i )
        pixels[ i ] = new Color( (float)values[ components * i ], (float)values[ components * i + 1 ],
                                components == 3 ? (float)values[ components * i + 2 ] : 0.0f, 1.0f );
      var texture = new Texture2D( width, height, TextureFormat.RGBAFloat, false, true ) {
        name = "Lens distortion map", hideFlags = HideFlags.DontSave,
        filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
      };
      texture.SetPixels( pixels );
      texture.Apply();
      return texture;
    }

    internal void ReleaseOwnedMaps()
    {
      CoreUtils.Destroy( m_ownedEnterMap );
      CoreUtils.Destroy( m_ownedExitMap );
      m_ownedEnterMap = m_ownedExitMap = null;
    }

    protected override void DisposeNative()
    {
      m_mapsSynchronized = false;
      ReleaseOwnedMaps();
    }
  }
}
