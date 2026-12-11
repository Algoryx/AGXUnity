using AGXUnity.Sensor;
using AGXUnityEditor.Windows;
using UnityEditor;
using UnityEngine.UIElements;

namespace AGXUnityEditor.Editors
{
  [CustomEditor( typeof( CameraSensor ) )]
  [CanEditMultipleObjects]
  public class CameraSensorEditor : ScriptableComponentEditor
  {
    public override VisualElement CreateInspectorGUI()
    {
      var container = base.CreateInspectorGUI();
      container.Add( new Button( () => CameraSensorPreviewWindow.Open( target as CameraSensor ) ) {
        text = "Open Preview",
        tooltip = "Open the camera preview window. The active camera can be changed in the window."
      } );
      return container;
    }
  }
}
