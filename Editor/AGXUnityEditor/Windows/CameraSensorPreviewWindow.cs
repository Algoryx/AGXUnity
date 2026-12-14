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
    private bool m_selectedIsDepth;

    [SerializeField]
    private float m_depthPreviewRange = 10.0f;

    [SerializeField]
    private bool m_showOutputs = true;

    [SerializeField]
    private Vector2 m_outputScroll;

    private ColorOutput m_selectedOutput;
    private DepthOutput m_selectedDepthOutput;
    private Texture2D m_previewTexture;
    private Color32[] m_previewPixels;
    private double m_previewTimeStamp = double.NegativeInfinity;
    private float m_previewDepthRange = float.NaN;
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
      m_selectedDepthOutput = null;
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
      if ( m_selectedIsDepth && m_selectedDepthOutput != null )
        DrawDepthSettings();
      DrawOutputList();

      if ( !EditorApplication.isPlaying ) {
        EditorGUILayout.HelpBox( "Enter Play Mode to view the camera preview.", MessageType.Info );
        return;
      }

      Texture image = m_selectedOutputIndex < 0 ? m_sensor.Output : m_previewTexture;
      if ( image == null || image is RenderTexture renderTexture && !renderTexture.IsCreated() ) {
        string message = m_selectedOutputIndex < 0 ? "Waiting for camera output." :
                         !SelectedOutputInitialized ? "Waiting for output initialization." :
                         "No captured frame yet. Click Capture or enable continuous capture in the Inspector.";
        EditorGUILayout.HelpBox( m_previewError ?? message,
                                 m_previewError == null ? MessageType.Info : MessageType.Warning );
        return;
      }

      string caption = m_selectedOutputIndex < 0 ? $"Camera image ({image.width} x {image.height})" :
                         $"{( m_selectedIsDepth ? "Depth" : "Color" )} output {m_selectedOutputIndex} ({image.width} x {image.height})  |  Captured at {m_previewTimeStamp:F3} s";
      EditorGUILayout.LabelField( caption, EditorStyles.miniLabel );
      var previewRect = GUILayoutUtility.GetRect( 0.0f, 0.0f,
                                                GUILayout.ExpandWidth( true ),
                                                GUILayout.ExpandHeight( true ) );
      if ( Event.current.type == EventType.Repaint ) {
        EditorGUI.DrawRect( previewRect, Color.black );
        EditorGUI.DrawPreviewTexture( previewRect, image, null, ScaleMode.ScaleToFit );
      }
    }

    private bool SelectedOutputInitialized => m_selectedIsDepth ? m_selectedDepthOutput?.Native != null : m_selectedOutput?.Native != null;

    private string[] GetOutputNames()
    {
      var names = new string[ m_sensor.Outputs.Count + m_sensor.DepthOutputs.Count + 1 ];
      names[ 0 ] = "Camera image";
      for ( int i = 0; i < m_sensor.Outputs.Count; ++i ) {
        var output = m_sensor.Outputs[ i ];
        names[ i + 1 ] = output == null ? $"Color output {i} (unavailable)" :
                          $"Color output {i} ({output.Resolution.x} x {output.Resolution.y}, {ChannelLayout( output.ChannelCount )} {output.ChannelType})";
      }
      for ( int i = 0; i < m_sensor.DepthOutputs.Count; ++i ) {
        var output = m_sensor.DepthOutputs[ i ];
        names[ m_sensor.Outputs.Count + i + 1 ] = output == null ? $"Depth output {i} (unavailable)" :
                          $"Depth output {i} ({output.Resolution.x} x {output.Resolution.y}, {output.ChannelType})";
      }
      return names;
    }

    private void DrawOutputSelector()
    {
      int current = m_selectedOutputIndex < 0 ? 0 :
                    m_selectedOutputIndex + 1 + ( m_selectedIsDepth ? m_sensor.Outputs.Count : 0 );
      using ( new EditorGUILayout.HorizontalScope( EditorStyles.toolbar ) ) {
        GUILayout.Label( "Output", EditorStyles.miniLabel, GUILayout.Width( 45.0f ) );
        int selected = EditorGUILayout.Popup( current, GetOutputNames(), EditorStyles.toolbarPopup );
        if ( selected != current ) {
          if ( selected <= m_sensor.Outputs.Count )
            SelectOutput( selected - 1 );
          else
            SelectDepthOutput( selected - m_sensor.Outputs.Count - 1 );
        }
        using ( new EditorGUI.DisabledScope( !EditorApplication.isPlaying || !SelectedOutputInitialized ) )
          if ( GUILayout.Button( "Capture", EditorStyles.toolbarButton, GUILayout.Width( 60.0f ) ) )
            CaptureSelectedOutput();
      }
    }

    private void CaptureSelectedOutput()
    {
      if ( m_selectedIsDepth )
        m_selectedDepthOutput?.Native?.capture();
      else
        m_selectedOutput?.Native?.capture();
    }

    private void DrawDepthSettings()
    {
      EditorGUI.BeginChangeCheck();
      float range = EditorGUILayout.FloatField( new GUIContent( "Depth range (m)",
        "Near surfaces are white. Distances at or beyond this range, and missing readings, are black." ), m_depthPreviewRange );
      if ( EditorGUI.EndChangeCheck() ) {
        m_depthPreviewRange = float.IsFinite( range ) ? Mathf.Max( 0.000001f, range ) : 10.0f;
        m_nextPreviewUpdate = 0;
      }
      EditorGUILayout.LabelField( "Near: white     Far / missing reading: black", EditorStyles.miniLabel );
    }

    private void DrawOutputList()
    {
      int count = m_sensor.Outputs.Count + m_sensor.DepthOutputs.Count;
      m_showOutputs = EditorGUILayout.Foldout( m_showOutputs, $"Available outputs ({count})", true );
      if ( !m_showOutputs )
        return;
      if ( count == 0 ) {
        EditorGUILayout.HelpBox( "No color or depth outputs are configured on this camera.", MessageType.Info );
        return;
      }

      using ( new EditorGUILayout.VerticalScope( EditorStyles.helpBox ) ) {
        m_outputScroll = EditorGUILayout.BeginScrollView( m_outputScroll,
                          GUILayout.Height( Mathf.Min( 156.0f, count * 38.0f + 4.0f ) ) );
        for ( int i = 0; i < m_sensor.Outputs.Count; ++i )
          DrawOutputRow( i, false );
        for ( int i = 0; i < m_sensor.DepthOutputs.Count; ++i )
          DrawOutputRow( i, true );
        EditorGUILayout.EndScrollView();
      }
    }

    private void DrawOutputRow( int index, bool isDepth )
    {
      var row = GUILayoutUtility.GetRect( 0.0f, 38.0f, GUILayout.ExpandWidth( true ) );
      if ( index == m_selectedOutputIndex && isDepth == m_selectedIsDepth && Event.current.type == EventType.Repaint )
        EditorGUI.DrawRect( row, EditorGUIUtility.isProSkin ? new Color( 0.2f, 0.3f, 0.42f ) : new Color( 0.7f, 0.82f, 0.96f ) );
      var color = isDepth ? null : m_sensor.Outputs[ index ];
      var depth = isDepth ? m_sensor.DepthOutputs[ index ] : null;
      string name = $"{( isDepth ? "Depth" : "Color" )} output {index}";
      if ( color == null && depth == null ) {
        EditorGUI.LabelField( row, name + ": unavailable", EditorStyles.miniLabel );
        return;
      }
      if ( GUI.Button( row, new GUIContent( "", "Select this output to preview its captured frames." ), GUIStyle.none ) ) {
        if ( isDepth )
          SelectDepthOutput( index );
        else
          SelectOutput( index );
      }
      var resolution = isDepth ? depth.Resolution : color.Resolution;
      bool continuous = isDepth ? depth.ConstantCapture : color.ConstantCapture;
      float framerate = isDepth ? depth.Framerate : color.Framerate;
      string capture = continuous && framerate > 0 ? $"{framerate:G3} Hz" : "Manual";
      string format = isDepth ? depth.ChannelType.ToString() : $"{ChannelLayout( color.ChannelCount )} {color.ChannelType}";
      string summary = $"{name}    {resolution.x} x {resolution.y}    {format}    {capture}";
      var line = new Rect( row.x + 5.0f, row.y + 1.0f, row.width - 10.0f, 18.0f );
      EditorGUI.LabelField( line, summary, EditorStyles.miniBoldLabel );
      line.y += 17.0f;
      var cutoff = isDepth ? depth.IlluminanceCutoff : color.IlluminanceCutoff;
      string settings = isDepth ? $"Depth unit {depth.DepthUnit:G4} m" : $"Gamma {color.Gamma:G3}";
      EditorGUI.LabelField( line, $"{settings}    Cutoff {cutoff.x:G3} - {cutoff.y:G3}", EditorStyles.miniLabel );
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

    private void SelectOutput( int index ) => SetOutputSelection( index, false );

    private void SelectDepthOutput( int index ) => SetOutputSelection( index, true );

    private void SetOutputSelection( int index, bool isDepth )
    {
      m_selectedIsDepth = isDepth;
      m_selectedOutputIndex = index;
      m_selectedOutput = !isDepth && m_sensor != null && index >= 0 && index < m_sensor.Outputs.Count ? m_sensor.Outputs[ index ] : null;
      m_selectedDepthOutput = isDepth && m_sensor != null && index >= 0 && index < m_sensor.DepthOutputs.Count ? m_sensor.DepthOutputs[ index ] : null;
      if ( m_selectedOutput == null && m_selectedDepthOutput == null ) {
        m_selectedOutputIndex = -1;
        m_selectedIsDepth = false;
      }
      m_nextPreviewUpdate = 0.0;
      ReleasePreview();
      Repaint();
    }

    private void ValidateOutputSelection()
    {
      if ( m_sensor != null && m_selectedIsDepth && m_selectedDepthOutput != null ) {
        for ( int i = 0; i < m_sensor.DepthOutputs.Count; ++i )
          if ( ReferenceEquals( m_selectedDepthOutput, m_sensor.DepthOutputs[ i ] ) ) {
            m_selectedOutputIndex = i;
            return;
          }
        SelectOutput( -1 );
      }
      else if ( m_selectedOutput != null && m_sensor != null ) {
        for ( int i = 0; i < m_sensor.Outputs.Count; ++i )
          if ( ReferenceEquals( m_selectedOutput, m_sensor.Outputs[ i ] ) ) {
            m_selectedOutputIndex = i;
            return;
          }
        SelectOutput( -1 );
      }
      else if ( m_selectedOutputIndex >= 0 )
        SetOutputSelection( m_selectedOutputIndex, m_selectedIsDepth );
    }

    private void UpdateOutputPreview()
    {
      if ( m_selectedOutput == null && m_selectedDepthOutput == null || EditorApplication.timeSinceStartup < m_nextPreviewUpdate )
        return;
      m_nextPreviewUpdate = EditorApplication.timeSinceStartup + 1.0 / 15.0;

      var color = m_selectedOutput?.LatestFrame ?? default;
      var depth = m_selectedDepthOutput?.LatestFrame ?? default;
      if ( !( m_selectedIsDepth ? depth.IsValid : color.IsValid ) ) {
        ReleasePreview();
        return;
      }
      double timeStamp = m_selectedIsDepth ? depth.TimeStamp : color.TimeStamp;
      if ( timeStamp == m_previewTimeStamp && ( !m_selectedIsDepth || m_previewDepthRange == m_depthPreviewRange ) )
        return;

      string error;
      bool converted = m_selectedIsDepth ? CameraOutputPreview.TryConvert( depth, m_depthPreviewRange, ref m_previewPixels, out error ) :
                                          CameraOutputPreview.TryConvert( color, ref m_previewPixels, out error );
      if ( !converted ) {
        ReleasePreview();
        m_previewError = error;
        return;
      }

      var resolution = m_selectedIsDepth ? depth.Resolution : color.Resolution;
      if ( m_previewTexture == null || m_previewTexture.width != resolution.x || m_previewTexture.height != resolution.y ) {
        if ( m_previewTexture != null )
          DestroyImmediate( m_previewTexture );
        m_previewTexture = new Texture2D( resolution.x, resolution.y, TextureFormat.RGBA32, false, true ) {
          hideFlags = HideFlags.HideAndDontSave,
          name = "Camera Output Preview"
        };
      }
      m_previewTexture.SetPixels32( m_previewPixels );
      m_previewTexture.Apply( false, false );
      m_previewTimeStamp = timeStamp;
      m_previewDepthRange = m_depthPreviewRange;
      m_previewError = null;
    }

    private void ReleasePreview()
    {
      if ( m_previewTexture != null )
        DestroyImmediate( m_previewTexture );
      m_previewTexture = null;
      m_previewPixels = null;
      m_previewTimeStamp = double.NegativeInfinity;
      m_previewDepthRange = float.NaN;
      m_previewError = null;
    }
  }
}
