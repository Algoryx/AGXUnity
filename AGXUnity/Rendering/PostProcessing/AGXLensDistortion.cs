using UnityEngine;
using UnityEngine.Rendering;

#if HAS_URP
using UnityEngine.Rendering.Universal;

namespace AGXUnity.Rendering.PostProcessing
{
  [VolumeComponentMenu( "AGXUnity/AGX Lens Distortion" )]
  [VolumeRequiresRendererFeatures( typeof( AGXCameraPostProcessing ) )]
  [SupportedOnRenderPipeline( typeof( UniversalRenderPipelineAsset ) )]
  [DoNotGenerateCustomEditor]
  public sealed class AGXLensDistortion : VolumeComponent, IPostProcessComponent
  {
    // Set the name of the volume component in the list in the Volume Profile.
    public AGXLensDistortion()
    {
      displayName = "AGX Lens Distortion";
    }

    public EnumParameter<AGXUnity.Sensor.CameraSensor.LensDistortionModel> type = new EnumParameter<AGXUnity.Sensor.CameraSensor.LensDistortionModel>(AGXUnity.Sensor.CameraSensor.LensDistortionModel.None);

    public Vector3Parameter radialCoefficients = new Vector3Parameter(Vector3.zero);
    public Vector2Parameter tangentialCoefficients = new Vector2Parameter(Vector2.zero);
    public Vector4Parameter fisheyeCoefficients = new Vector4Parameter( Vector4.zero );
    public Vector2Parameter doubleSphereCoefficients = new Vector2Parameter( Vector2.zero );
    public Vector4Parameter imagePlane = new Vector4Parameter( new Vector4( 1, 1, -0.5f, -0.5f ) );
    public TextureParameter rayEnterDirections = new TextureParameter( null );
    public Vector4Parameter imagePositionDomain = new Vector4Parameter( new Vector4( -1, -1, 1, 1 ) );

    public bool IsActive()
    {
      switch ( type.value ) {
        case AGXUnity.Sensor.CameraSensor.LensDistortionModel.BrownConrady:
          return radialCoefficients.value.sqrMagnitude != 0.0f || tangentialCoefficients.value.sqrMagnitude != 0.0f;
        case AGXUnity.Sensor.CameraSensor.LensDistortionModel.KannalaBrandt:
          // Zero coefficients still give an equidistant fisheye projection.
          return true;
        case AGXUnity.Sensor.CameraSensor.LensDistortionModel.UsenkoDemmel:
          return doubleSphereCoefficients.value.sqrMagnitude != 0.0f;
        case AGXUnity.Sensor.CameraSensor.LensDistortionModel.LookupTable:
          // An unset inverse map represents an image reached by no rays.
          return true;
        default:
          return false;
      }
    }
  }
}
#endif
