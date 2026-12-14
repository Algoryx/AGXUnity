using AGXUnity.Sensor;
using AGXUnityEditor.Utils;
using UnityEditor;
using UnityEngine;

namespace AGXUnityEditor.Windows
{
  public class CameraSensorPreviewWindow : EditorWindow
  {
    [SerializeField]
    private CameraSensor m_sensor;

    [SerializeField]
    private int m_sensorInstanceId;

    [SerializeField]
    private int m_selectedOutputIndex = -1;

    [SerializeField]
    private bool m_showOutputs = true;

    [SerializeField]
    private Vector2 m_outputScroll;

    private ColorOutput m_selectedOutput;
    private Texture2D m_previewTexture;
    private Color32[] m_previewPixels;
    private double m_previewTimeStamp = double.NegativeInfinity;
    private double m_nextPreviewUpdate;
    private string m_previewError;

    [MenuItem( "AGXUnity/Camera Preview", priority = 67 )]
    public static CameraSensorPreviewWindow Open()
    {
      var window = GetWindow<CameraSensorPreviewWindow>( false, "Camera Preview", true );
      if ( window.m_sensor == null && Selection.activeGameObject != null )
        window.SetSensor( Selection.activeGameObject.GetComponent<CameraSensor>() );
      return window;
    }

    public static CameraSensorPreviewWindow Open( CameraSensor sensor )
    {
      var window = Open();
      window.SetSensor( sensor );
      window.Repaint();
      return window;
    }

    private void OnEnable()
    {
      titleContent = new GUIContent( "Camera Preview" );
      minSize = new Vector2( 440.0f, 320.0f );
      autoRepaintOnSceneChange = true;
      if ( m_sensor != null )
        m_sensorInstanceId = m_sensor.GetInstanceID();
      EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    private void Update()
    {
      if ( EditorApplication.isPlaying ) {
        ValidateOutputSelection();
        UpdateOutputPreview();
        Repaint();
      }
      else if ( m_previewTexture != null )
        ReleasePreview();
    }

    private void OnDisable()
    {
      EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
      ReleasePreview();
    }

    private void OnPlayModeStateChanged( PlayModeStateChange state )
    {
      if ( state != PlayModeStateChange.EnteredPlayMode && state != PlayModeStateChange.EnteredEditMode )
        return;

      // With domain reload disabled, the old wrapper can be destroyed while the
      // recreated scene component retains its instance ID. Resolve the live wrapper.
      m_sensor = EditorUtility.InstanceIDToObject( m_sensorInstanceId ) as CameraSensor;
      m_selectedOutput = null;
      m_nextPreviewUpdate = 0.0;
      ReleasePreview();
      ValidateOutputSelection();
      Repaint();
    }

    private void OnInspectorUpdate()
    {
      Repaint();
    }

    private void OnGUI()
    {
      using ( new EditorGUILayout.HorizontalScope( EditorStyles.toolbar ) ) {
        GUILayout.Label( "Camera", EditorStyles.miniLabel, GUILayout.Width( 45.0f ) );
        var sensor = (CameraSensor)EditorGUILayout.ObjectField( m_sensor, typeof( CameraSensor ), true,
                                                               GUILayout.MinWidth( 80.0f ),
                                                               GUILayout.ExpandWidth( true ) );
        if ( !ReferenceEquals( sensor, m_sensor ) )
          SetSensor( sensor );
      }

      if ( m_sensor == null ) {
        EditorGUILayout.HelpBox( "Select a camera sensor above to preview its output.", MessageType.Info );
        return;
      }

      ValidateOutputSelection();
      DrawOutputSelector();
      DrawOutputList();

      if ( !EditorApplication.isPlaying ) {
        EditorGUILayout.HelpBox( "Enter Play Mode to view the camera preview.", MessageType.Info );
        return;
      }

      Texture image = m_selectedOutputIndex < 0 ? m_sensor.Output : m_previewTexture;
      if ( image == null || image is RenderTexture renderTexture && !renderTexture.IsCreated() ) {
        string message = m_selectedOutputIndex < 0 ? "Waiting for camera output." :
                         m_selectedOutput?.Native == null ? "Waiting for output initialization." :
                         "No captured frame yet. Click Capture or enable continuous capture in the Inspector.";
        EditorGUILayout.HelpBox( m_previewError ?? message,
                                 m_previewError == null ? MessageType.Info : MessageType.Warning );
        return;
      }

      string caption = m_selectedOutputIndex < 0 ? $"Camera image ({image.width} x {image.height})" :
                         $"Output {m_selectedOutputIndex} ({image.width} x {image.height})  |  Captured at {m_previewTimeStamp:F3} s";
      EditorGUILayout.LabelField( caption, EditorStyles.miniLabel );
      var previewRect = GUILayoutUtility.GetRect( 0.0f, 0.0f,
                                                GUILayout.ExpandWidth( true ),
                                                GUILayout.ExpandHeight( true ) );
      if ( Event.current.type == EventType.Repaint ) {
        EditorGUI.DrawRect( previewRect, Color.black );
        EditorGUI.DrawPreviewTexture( previewRect, image, null, ScaleMode.ScaleToFit );
      }
    }

    private void DrawOutputSelector()
    {
      var names = new string[ m_sensor.Outputs.Count + 1 ];
      names[ 0 ] = "Camera image";
      for ( int i = 0; i < m_sensor.Outputs.Count; ++i ) {
        var output = m_sensor.Outputs[ i ];
        names[ i + 1 ] = output == null ? $"Output {i} (unavailable)" :
                          $"Output {i} ({output.Resolution.x} x {output.Resolution.y}, {ChannelLayout( output.ChannelCount )} {output.ChannelType})";
      }

      using ( new EditorGUILayout.HorizontalScope( EditorStyles.toolbar ) ) {
        GUILayout.Label( "Output", EditorStyles.miniLabel, GUILayout.Width( 45.0f ) );
        int selected = EditorGUILayout.Popup( m_selectedOutputIndex + 1, names, EditorStyles.toolbarPopup );
        if ( selected != m_selectedOutputIndex + 1 )
          SelectOutput( selected - 1 );

        using ( new EditorGUI.DisabledScope( !EditorApplication.isPlaying || m_selectedOutput?.Native == null ) )
          if ( GUILayout.Button( "Capture", EditorStyles.toolbarButton, GUILayout.Width( 60.0f ) ) )
            m_selectedOutput.Native.capture();
      }
    }

    private void DrawOutputList()
    {
      m_showOutputs = EditorGUILayout.Foldout( m_showOutputs, $"Available outputs ({m_sensor.Outputs.Count})", true );
      if ( !m_showOutputs )
        return;
      if ( m_sensor.Outputs.Count == 0 ) {
        EditorGUILayout.HelpBox( "No color outputs are configured on this camera.", MessageType.Info );
        return;
      }

      using ( new EditorGUILayout.VerticalScope( EditorStyles.helpBox ) ) {
        m_outputScroll = EditorGUILayout.BeginScrollView( m_outputScroll,
                          GUILayout.Height( Mathf.Min( 156.0f, m_sensor.Outputs.Count * 38.0f + 4.0f ) ) );
        for ( int i = 0; i < m_sensor.Outputs.Count; ++i ) {
          var output = m_sensor.Outputs[ i ];
          var row = GUILayoutUtility.GetRect( 0.0f, 38.0f, GUILayout.ExpandWidth( true ) );
          if ( i == m_selectedOutputIndex && Event.current.type == EventType.Repaint )
            EditorGUI.DrawRect( row, EditorGUIUtility.isProSkin ? new Color( 0.2f, 0.3f, 0.42f ) :
                                                                new Color( 0.7f, 0.82f, 0.96f ) );
          if ( output == null ) {
            EditorGUI.LabelField( row, $"Output {i}: unavailable", EditorStyles.miniLabel );
            continue;
          }

          if ( GUI.Button( row, new GUIContent( "", "Select this output to preview its captured frames." ), GUIStyle.none ) )
            SelectOutput( i );

          string capture = output.ConstantCapture && output.Framerate > 0.0f ? $"{output.Framerate:G3} Hz" : "Manual";
          string summary = $"Output {i}    {output.Resolution.x} x {output.Resolution.y}    {ChannelLayout( output.ChannelCount )} {output.ChannelType}    {capture}";
          var line = new Rect( row.x + 5.0f, row.y + 1.0f, row.width - 10.0f, 18.0f );
          EditorGUI.LabelField( line, summary, EditorStyles.miniBoldLabel );
          line.y += 17.0f;
          EditorGUI.LabelField( line, $"Gamma {output.Gamma:G3}    Cutoff {output.IlluminanceCutoff.x:G3} - {output.IlluminanceCutoff.y:G3}",
                                EditorStyles.miniLabel );
        }
        EditorGUILayout.EndScrollView();
      }
    }

    private static string ChannelLayout( uint channels ) => channels switch
    {
      1 => "R",
      2 => "RG",
      3 => "RGB",
      4 => "RGBA",
      _ => $"{channels} channels"
    };

    private void SetSensor( CameraSensor sensor )
    {
      if ( ReferenceEquals( m_sensor, sensor ) )
        return;
      m_sensor = sensor;
      m_sensorInstanceId = sensor != null ? sensor.GetInstanceID() : 0;
      SelectOutput( -1 );
    }

    private void SelectOutput( int index )
    {
      m_selectedOutputIndex = index;
      m_selectedOutput = m_sensor != null && index >= 0 && index < m_sensor.Outputs.Count ? m_sensor.Outputs[ index ] : null;
      if ( m_selectedOutput == null )
        m_selectedOutputIndex = -1;
      m_nextPreviewUpdate = 0.0;
      ReleasePreview();
      Repaint();
    }

    private void ValidateOutputSelection()
    {
      if ( m_selectedOutput != null && m_sensor != null ) {
        for ( int i = 0; i < m_sensor.Outputs.Count; ++i )
          if ( ReferenceEquals( m_selectedOutput, m_sensor.Outputs[ i ] ) ) {
            m_selectedOutputIndex = i;
            return;
          }
        SelectOutput( -1 );
      }
      else if ( m_selectedOutputIndex >= 0 )
        SelectOutput( m_selectedOutputIndex );
    }

    private void UpdateOutputPreview()
    {
      if ( m_selectedOutput == null || EditorApplication.timeSinceStartup < m_nextPreviewUpdate )
        return;
      m_nextPreviewUpdate = EditorApplication.timeSinceStartup + 1.0 / 15.0;

      var frame = m_selectedOutput.LatestFrame;
      if ( !frame.IsValid ) {
        ReleasePreview();
        return;
      }
      if ( frame.TimeStamp == m_previewTimeStamp )
        return;

      if ( !CameraOutputPreview.TryConvert( frame, ref m_previewPixels, out var error ) ) {
        ReleasePreview();
        m_previewError = error;
        return;
      }

      if ( m_previewTexture == null || m_previewTexture.width != frame.Resolution.x || m_previewTexture.height != frame.Resolution.y ) {
        if ( m_previewTexture != null )
          DestroyImmediate( m_previewTexture );
        m_previewTexture = new Texture2D( frame.Resolution.x, frame.Resolution.y, TextureFormat.RGBA32, false, true ) {
          hideFlags = HideFlags.HideAndDontSave,
          name = "Camera Output Preview"
        };
      }
      m_previewTexture.SetPixels32( m_previewPixels );
      m_previewTexture.Apply( false, false );
      m_previewTimeStamp = frame.TimeStamp;
      m_previewError = null;
    }

    private void ReleasePreview()
    {
      if ( m_previewTexture != null )
        DestroyImmediate( m_previewTexture );
      m_previewTexture = null;
      m_previewPixels = null;
      m_previewTimeStamp = double.NegativeInfinity;
      m_previewError = null;
    }
  }
}
