using AGXUnity.Sensor;
using UnityEditor;
using UnityEngine;

namespace AGXUnityEditor.Windows
{
  public class CameraSensorPreviewWindow : EditorWindow
  {
    [SerializeField]
    private CameraSensor m_sensor;

    [MenuItem( "AGXUnity/Camera Preview", priority = 67 )]
    public static CameraSensorPreviewWindow Open()
    {
      var window = GetWindow<CameraSensorPreviewWindow>( false, "Camera Preview", true );
      if ( window.m_sensor == null && Selection.activeGameObject != null )
        window.m_sensor = Selection.activeGameObject.GetComponent<CameraSensor>();
      return window;
    }

    public static CameraSensorPreviewWindow Open( CameraSensor sensor )
    {
      var window = Open();
      window.m_sensor = sensor;
      window.Repaint();
      return window;
    }

    private void OnEnable()
    {
      titleContent = new GUIContent( "Camera Preview" );
      minSize = new Vector2( 240.0f, 160.0f );
      autoRepaintOnSceneChange = true;
    }

    private void Update()
    {
      if ( EditorApplication.isPlaying )
        Repaint();
    }

    private void OnInspectorUpdate()
    {
      Repaint();
    }

    private void OnGUI()
    {
      RenderTexture output;
      using ( new EditorGUILayout.HorizontalScope( EditorStyles.toolbar ) ) {
        GUILayout.Label( "Camera", EditorStyles.miniLabel, GUILayout.Width( 45.0f ) );
        m_sensor = (CameraSensor)EditorGUILayout.ObjectField( m_sensor, typeof( CameraSensor ), true,
                                                            GUILayout.MinWidth( 80.0f ),
                                                            GUILayout.ExpandWidth( true ) );
        output = m_sensor != null ? m_sensor.Output : null;
        if ( output != null )
          GUILayout.Label( $"{output.width} x {output.height}", EditorStyles.miniLabel );
      }

      if ( m_sensor == null ) {
        EditorGUILayout.HelpBox( "Select a camera sensor above to preview its output.", MessageType.Info );
        return;
      }

      if ( !EditorApplication.isPlaying ) {
        EditorGUILayout.HelpBox( "Enter Play Mode to view the camera preview.", MessageType.Info );
        return;
      }

      if ( output == null || !output.IsCreated() ) {
        EditorGUILayout.HelpBox( "Waiting for camera output.", MessageType.Info );
        return;
      }

      var previewRect = GUILayoutUtility.GetRect( 0.0f, 0.0f,
                                                GUILayout.ExpandWidth( true ),
                                                GUILayout.ExpandHeight( true ) );
      if ( Event.current.type == EventType.Repaint ) {
        EditorGUI.DrawRect( previewRect, Color.black );
        EditorGUI.DrawPreviewTexture( previewRect, output, null, ScaleMode.ScaleToFit );
      }
    }
  }
}
