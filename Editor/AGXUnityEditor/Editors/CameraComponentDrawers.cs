using AGXUnityEditor.UIElements;
using AGXUnityEditor.Utils;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace AGXUnityEditor.Editors
{
  [CustomPropertyDrawer( typeof( AGXUnity.Sensor.ILensDistortion ) )]
  [CanEditMultipleObjects]
  public class LensDistortionEditor : PropertyDrawer
  {
    private static AGXUnity.Sensor.CameraSensor.LensDistortionModel ToDistortionModel( SerializedProperty prop )
    {
      return prop.boxedValue switch {
        AGXUnity.Sensor.LensDistortionBrownConrady _ => AGXUnity.Sensor.CameraSensor.LensDistortionModel.BrownConrady,
        AGXUnity.Sensor.LensDistortionKannalaBrandt _ => AGXUnity.Sensor.CameraSensor.LensDistortionModel.KannalaBrandt,
        AGXUnity.Sensor.LensDistortionUsenkoDemmel _ => AGXUnity.Sensor.CameraSensor.LensDistortionModel.UsenkoDemmel,
        AGXUnity.Sensor.LensDistortionLookupTable _ => AGXUnity.Sensor.CameraSensor.LensDistortionModel.LookupTable,
        _ => AGXUnity.Sensor.CameraSensor.LensDistortionModel.None
      };
    }

    public override VisualElement CreatePropertyGUI( SerializedProperty property )
    {
      var container = new VisualElement();
      var subContainer = new VisualElement();

      void RebuildFields()
      {
        subContainer.Clear();
        foreach ( var child in property.FindChildren() )
          subContainer.Add( new PropertyField( child ) );
      }

      var typeSelect = new EnumField( "Lens Distortion", ToDistortionModel( property ) );
      typeSelect.TrackPropertyValue( property, prop => {
        var model = ToDistortionModel( prop );
        if ( !Equals( typeSelect.value, model ) ) {
          typeSelect.SetValueWithoutNotify( model );
          RebuildFields();
          subContainer.Bind( property.serializedObject );
        }
      } );
      typeSelect.AddUnityAlignment();

      typeSelect.RegisterValueChangedCallback( type => {
        var val = (AGXUnity.Sensor.CameraSensor.LensDistortionModel)type.newValue;
        property.managedReferenceValue = val switch {
          AGXUnity.Sensor.CameraSensor.LensDistortionModel.BrownConrady => new AGXUnity.Sensor.LensDistortionBrownConrady(),
          AGXUnity.Sensor.CameraSensor.LensDistortionModel.KannalaBrandt => new AGXUnity.Sensor.LensDistortionKannalaBrandt(),
          AGXUnity.Sensor.CameraSensor.LensDistortionModel.UsenkoDemmel => new AGXUnity.Sensor.LensDistortionUsenkoDemmel(),
          AGXUnity.Sensor.CameraSensor.LensDistortionModel.LookupTable => new AGXUnity.Sensor.LensDistortionLookupTable(),
          _ => null
        };
        property.serializedObject.ApplyModifiedProperties();
        RebuildFields();
        subContainer.Bind( property.serializedObject );
      } );
      container.Add( typeSelect );

      RebuildFields();
      subContainer.style.marginLeft = 15;
      container.Add( subContainer );
      return container;
    }
  }

  [CustomPropertyDrawer( typeof( AGXUnity.Sensor.CameraAutofocuser ) )]
  [CanEditMultipleObjects]
  public class CameraAutofocuserEditor : PropertyDrawer
  {
    public override VisualElement CreatePropertyGUI( SerializedProperty property )
    {
      var container = new VisualElement();
      container.Add( new PropertyField( property.FindPropertyRelative( nameof( AGXUnity.Sensor.CameraAutofocuser.AutofocusMode ) ) ) );
      container.Add( new PropertyField( property.FindPropertyRelative( "m_minimumFocusDistance" ) ) );
      return container;
    }
  }
}
