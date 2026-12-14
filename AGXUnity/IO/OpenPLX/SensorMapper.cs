using AGXUnity.Sensor;
using openplx.Sensors;
using openplx.Sensors.Optics;
using openplx.Sensors.Optics.Traits;
using System.Collections.Generic;
using UnityEngine;
using Lenses = openplx.Sensors.Optics.Lenses;

#if HAS_URP
using UnityEngine.Rendering.Universal;
#endif

namespace AGXUnity.IO.OpenPLX
{
  public class SensorMapper
  {
    private MapperData Data;
    private readonly Dictionary<CameraLogic, CameraSensor> m_cameras = new Dictionary<CameraLogic, CameraSensor>();

    public SensorMapper( MapperData data )
    {
      Data = data;
    }

    /// <summary>
    /// Maps a camera's optical configuration and parents it to its mapped mate connector.
    /// Signal inputs and outputs are outside this mapping's scope.
    /// </summary>
    public GameObject MapCamera( CameraLogic camera )
    {
      if ( camera.sensor() is not CameraCMOSSensor detector )
        return Utils.ReportUnimplemented<GameObject>( camera.sensor(), Data );

      var go = Data.CreateOpenPLXObject( camera.getName() );
      var sensor = go.AddComponent<CameraSensor>();
      var attachment = Data.MateConnectorCache[ camera.mate_connector_attachment() ];
      go.transform.SetParent( attachment.transform, false );
      // The camera looks along the mate connector's +X axis, with +Z up. Unity
      // cameras use +Z forward and +Y up, after the mapper's handedness conversion.
      go.transform.localRotation = CameraBackend.CameraAxes.inverse.rotation;
      sensor.CameraComponent.usePhysicalProperties = true;
#if HAS_URP
      sensor.CameraComponent.GetUniversalAdditionalCameraData().renderPostProcessing = true;
#endif

      var lens = camera.lens();
      sensor.Lens.FocalLength = (float)lens.focal_length();
      sensor.Lens.FStop = (float)lens.f_stop();
      // Traits added in a model need not be interfaces on its generated C# wrapper.
      // Query them explicitly and read their fields through the OpenPLX object.
      if ( lens.HasTrait<Lenses.Traits.ManualFocus>() ) {
        sensor.Lens.Autofocus = false;
        sensor.Lens.FocusDistance = (float)lens.getDynamic( "focus_distance" ).asReal();
      }
      else {
        sensor.Lens.Autofocus = true;
        sensor.Lens.MinimumFocusDistance = lens.HasTrait<Lenses.Traits.Autofocus>() ?
          (float)lens.getDynamic( "minimum_focus_distance" ).asReal() : 0.0f;
      }

      if ( lens.HasTrait<Lenses.Traits.LensDistortion>() )
        sensor.Lens.LensDistortion = MapLensDistortion( lens.getObject( "distortion" ) );
      if ( lens.HasTrait<Lenses.Traits.LensDiaphragm>() )
        Utils.ReportUnimplemented( lens.getObject( "diaphragm" ), Data );
      if ( lens.illuminated_image_circle_radius().GetValueOrDefault() > 0.0 )
        ReportUnsupportedCameraFeature( lens, "illuminated image circle radius" );

      sensor.Photodetector.SensorSize = new Vector2( (float)detector.width(), (float)detector.height() );
      sensor.Photodetector.Resolution = new Vector2Int( checked( (int)detector.horizontal_resolution() ),
                                                       checked( (int)detector.vertical_resolution() ) );
      sensor.Photodetector.ISO = checked( (int)detector.ISO() );
      // Match the native mapper's CMOS constructor default when no shutter is specified.
      sensor.Photodetector.ShutterSpeed = detector.HasTrait<GlobalElectronicShutter>() ?
        (float)detector.getDynamic( "shutter_speed" ).asReal() : 6.5e-3f;
      if ( detector.HasTrait<ManualExposure>() ) {
        sensor.Photodetector.AutoExposure = false;
        sensor.Photodetector.ExposureCompensation = (float)detector.getDynamic( "exposure_compensation" ).asReal();
      }
      else {
        sensor.Photodetector.AutoExposure = true;
        sensor.Photodetector.DynamicRange = detector.HasTrait<AutoExposure>() ?
          (float)detector.getDynamic( "dynamic_range" ).asReal() : float.PositiveInfinity;
      }
      if ( detector.HasTrait<PoissonianGaussianNoise>() )
        ReportUnsupportedCameraFeature( detector, "Poissonian Gaussian detector noise" );
      foreach ( var distortion in camera.sensing_distortions() )
        Utils.ReportUnimplemented( distortion, Data );

      m_cameras.Add( camera, sensor );
      return go;
    }

    private ILensDistortion MapLensDistortion( openplx.Core.Object distortion )
    {
      return distortion switch {
        Lenses.BrownConradyLensDistortion brownConrady => new LensDistortionBrownConrady {
          RadialCoefficients = new Vector3( (float)brownConrady.k1(), (float)brownConrady.k2(), (float)brownConrady.k3() ),
          TangentialCoefficients = new Vector2( (float)brownConrady.p1(), (float)brownConrady.p2() )
        },
        Lenses.KannalaBrandtLensDistortion kannalaBrandt => new LensDistortionKannalaBrandt {
          Coefficients = new Vector4( (float)kannalaBrandt.k1(), (float)kannalaBrandt.k2(),
                                     (float)kannalaBrandt.k3(), (float)kannalaBrandt.k4() )
        },
        Lenses.UsenkoDemmelLensDistortion usenkoDemmel => new LensDistortionUsenkoDemmel {
          Xi = (float)usenkoDemmel.xi(),
          Alpha = (float)usenkoDemmel.alpha()
        },
        null => null,
        _ => Utils.ReportUnimplemented<ILensDistortion>( distortion, Data )
      };
    }

    /// <summary>
    /// Adds a point or spot illuminator to its camera, retaining its mate connector attachment.
    /// </summary>
    public void MapCameraActiveIllumination( CameraActiveIllumination illumination )
    {
      if ( !m_cameras.TryGetValue( illumination.camera(), out var camera ) )
        return;

      var light = illumination.getObject( "light" );
      var illuminator = new Illuminator {
        Attachment = Data.MateConnectorCache[ illumination.mate_connector_attachment() ].GetComponent<ObserverFrame>(),
        FlashDuration = (float)illumination.flash_duration().GetValueOrDefault( double.PositiveInfinity )
      };
      openplx.Visuals.Properties.Color color;
      if ( light is openplx.Sensors.Optics.Lights.PointLight point ) {
        illuminator.IlluminatorType = Illuminator.Type.Point;
        illuminator.Intensity = (float)point.intensity();
        color = point.color();
      }
      else if ( light is openplx.Sensors.Optics.Lights.Spotlight spot ) {
        illuminator.IlluminatorType = Illuminator.Type.Spot;
        illuminator.Intensity = (float)spot.intensity();
        // OpenPLX stores cone half-angles in radians; Unity exposes full angles in degrees.
        illuminator.ConeAngles = new Vector2( (float)spot.inner_angle(), (float)spot.outer_angle() ) * ( 2 * Mathf.Rad2Deg );
        color = spot.color();
      }
      else {
        Utils.ReportUnimplemented( light, Data );
        return;
      }
      illuminator.Color = color == null ? new Color( 1.0f, 0.9843137255f, 0.9607843137f ) :
        new Color( (float)color.r(), (float)color.g(), (float)color.b(), (float)color.a() );
      camera.Illuminators.Add( illuminator );
    }

    private void ReportUnsupportedCameraFeature( openplx.Core.Object source, string feature ) =>
      Data.Warnings.Add( new UnsupportedCameraFeatureWarning( source, feature ) );

    public GameObject MapLidar( LidarLogic lidar )
    {
      // TODO: OpenPLX LiDAR sensor mapping currently does not create any outputs and thus will not properly handle 
      var go = Data.CreateOpenPLXObject(lidar.getName());

      var lidarComp = go.AddComponent<LidarSensor>();
      lidarComp.LidarModelPreset = LidarModelPreset.LidarModelGenericHorizontalSweep;
      GenericSweepData modelData = (GenericSweepData)lidarComp.ModelData;

      if ( lidar is RayEmitter rayEmitter ) {
        if ( rayEmitter is BeamEmitter beamEmitter ) {
          if ( beamEmitter.beam_divergence() is ConicalBeamDivergence conical ) {
            modelData.BeamDivergence = (float)conical.divergence_angle();
            modelData.BeamExitRadius = (float)conical.waist_radius();
          }

          if ( beamEmitter is PulsedBeamEmitter pulsedEmitter ) {
            // TODO: Wavelength is not supported in AGXUnity
            //modelData.wavelength = (float)pulsedEmitter.wavelength();
          }
        }

      }
      if ( lidar is PulsedLidarLogic pulsed ) {
        if ( pulsed.ray_source() is HorizontalSweepRaySource horizontalSweep ) {
          modelData.Frequency = (float)horizontalSweep.frequency();

          modelData.ResolutionMode = GenericSweepData.ResolutionModes.TotalPoints;
          modelData.HorizontalResolution = horizontalSweep.horizontal_resolution();
          modelData.VerticalResolution = horizontalSweep.vertical_resolution();

          modelData.FoVMode = GenericSweepData.FoVModes.Window;
          modelData.HorizontalFoVWindow = new RangeReal(
            (float)( horizontalSweep.horizontal_fov().x() * Mathf.Rad2Deg ),
            (float)( horizontalSweep.horizontal_fov().y() * Mathf.Rad2Deg ) );
          modelData.VerticalFoVWindow = new RangeReal(
            (float)( horizontalSweep.vertical_fov().x() * Mathf.Rad2Deg ),
            (float)( horizontalSweep.vertical_fov().y() * Mathf.Rad2Deg ) );
        }
      }

      if ( lidar is DistortedRayEmission rayDistortions ) {
        foreach ( var dist in rayDistortions.ray_emission_distortions() ) {
          if ( dist is RayEmissionAngleGaussianNoise gaussian ) {

            var distortionAxis = gaussian.rotation_axis().ToVec3();
            agxSensor.LidarRayAngleGaussianNoise.Axis axis = 0;
            if ( distortionAxis.dot( agx.Vec3.X_AXIS() ) >= 0.95f )
              axis = agxSensor.LidarRayAngleGaussianNoise.Axis.AXIS_X;
            else if ( distortionAxis.dot( agx.Vec3.Y_AXIS() ) >= 0.95f )
              axis = agxSensor.LidarRayAngleGaussianNoise.Axis.AXIS_Y;
            else if ( distortionAxis.dot( agx.Vec3.Z_AXIS() ) >= 0.95f )
              axis = agxSensor.LidarRayAngleGaussianNoise.Axis.AXIS_Z;
            else {
              Data.ReportError( new NonPrincipalAxisError( gaussian.rotation_axis() ) );
            }

            lidarComp.RayAngleGaussianNoises.Add( new LidarRayAngleGaussianNoise()
            {
              DistortionAxis = axis,
              Enable = true,
              Mean = (float)gaussian.gaussian_distribution().mean(),
              StandardDeviation = (float)gaussian.gaussian_distribution().standard_deviation()
            } );
          }
        }
      }

      foreach ( var dist in lidar.sensing_distortions() ) {
        if ( dist is LidarDetectionDistanceGaussianNoise gaussianDistanceNoise ) {
          if ( lidarComp.DistanceGaussianNoise.Enable == true ) {
            Data.ReportError( new MultipleDistanceDistortionsError( gaussianDistanceNoise ) );
            continue;
          }
          lidarComp.DistanceGaussianNoise.Enable = true;
          lidarComp.DistanceGaussianNoise.Mean = (float)gaussianDistanceNoise.gaussian_distribution().mean();
          lidarComp.DistanceGaussianNoise.StandardDeviationBase = (float)gaussianDistanceNoise.gaussian_distribution().standard_deviation();
          lidarComp.DistanceGaussianNoise.StandardDeviationSlope = (float)gaussianDistanceNoise.standard_deviation_slope();
        }
      }

      lidarComp.LidarFrame = Data.MateConnectorCache[ lidar.mate_connector_attachment() ];

      // Epxlicitly exclude the lidar logic attachment system as this may contain LiDAR-visuals or collision geometries.
      var inclusion = lidarComp.LidarFrame.transform.parent.gameObject.AddComponent<ExplicitSensorEnvironmentInclusion>();
      inclusion.PropagateToChildrenRecusively = true;
      inclusion.Include = false;

      return go;
    }
  }
}
