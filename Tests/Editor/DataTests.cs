using AGXUnity.Collide;
using AGXUnity.Model;
using NUnit.Framework;
using UnityEngine;

namespace AGXUnityTesting.Editor
{
  public class DataTests
  {
    [Test]
    public void TerrainMaterialPresetsAreFound()
    {
      var presets = DeformableTerrainMaterial.GetAvailablePresets();
      Assert.NotNull( presets );
      Assert.NotZero( presets.Length );
    }

    [Test]
    public void LidarRayPatternsAreFound()
    {
      Assert.True( LidarDataUtil.LidarRayPatternsAreFound() );
    }

    [Test]
    public void CollisionMeshOptionsLoadLegacyReductionSettings()
    {
      const string legacyOptions = @"{
        ""m_mode"": 2,
        ""m_mergeNearbyEnabled"": true,
        ""m_reductionEnabled"": true,
        ""m_mergeNearbyDistance"": 0.015625,
        ""m_reductionRatio"": 0.25,
        ""m_reductionAggressiveness"": 12,
        ""m_elementResolutionPerAxis"": 80
      }";

      var options = JsonUtility.FromJson<CollisionMeshOptions>( legacyOptions );

      Assert.That( options.Mode, Is.EqualTo( CollisionMeshOptions.MeshMode.ConvexDecomposition ) );
      Assert.That( options.MergeNearbyEnabled, Is.True );
      Assert.That( options.MergeNearbyDistance, Is.EqualTo( 0.015625f ) );
      Assert.That( options.ReductionEnabled, Is.True );
      Assert.That( options.ReductionRatio, Is.EqualTo( 0.25f ) );
      Assert.That( options.ElementResolutionPerAxis, Is.EqualTo( 80 ) );
      Assert.That( JsonUtility.ToJson( options ), Does.Not.Contain( "m_reductionAggressiveness" ) );
    }
  }
}
