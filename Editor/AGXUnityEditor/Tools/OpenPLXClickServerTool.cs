using AGXUnity.IO.OpenPLX;
using AGXUnityEditor;
using AGXUnityEditor.Tools;
using System.IO;
using UnityEditor;
using UnityEngine;

[CustomTool( typeof( OpenPLXClickServer ) )]
public class OpenPLXClickServerTool : CustomTargetTool
{
  public OpenPLXClickServerTool( Object[] targets ) : base( targets ) => IsSingleInstanceTool = true;

  public override void OnPostTargetMembersGUI()
  {
    base.OnPostTargetMembersGUI();
    var server = Targets[ 0 ] as OpenPLXClickServer;
    EditorGUILayout.HelpBox( "An enabled Click server owns all AGX physics stepping. An empty Interface Path exposes all inputs and enabled outputs of the parent OpenPLX model.", MessageType.Info );
    DrawMetadataFileSettings( server );
    if ( server.Root == null )
      EditorGUILayout.HelpBox( "Add this server to an imported OpenPLX model or one of its child GameObjects.", MessageType.Warning );
    if ( Application.isPlaying ) {
      EditorGUILayout.LabelField( "Status", server.Status.ToString() );
      EditorGUILayout.HelpBox( "Runtime setting changes take effect after restarting the server.", MessageType.Info );
      if ( !string.IsNullOrEmpty( server.LastError ) )
        EditorGUILayout.HelpBox( server.LastError, MessageType.Error );
      if ( server.isActiveAndEnabled && GUILayout.Button( "Restart / Retry Server" ) )
        server.RetryServer();
    }
    if ( GUILayout.Button( "Export Control Metadata JSON Now" ) ) {
      try {
        server.ExportJson( server.ResolvedMetadataFilePath );
        Debug.Log( "Exported OpenPLX control metadata.", server );
      }
      catch ( System.Exception error ) { Debug.LogException( error, server ); }
    }
  }

  private void DrawMetadataFileSettings( OpenPLXClickServer server )
  {
    using var serialized = new SerializedObject( Targets );
    serialized.Update();
    var pathProperty = serialized.FindProperty( "m_metadataFilePath" );
    EditorGUILayout.PropertyField( pathProperty, new GUIContent( "Metadata File Path", "File refreshed automatically when this server starts or restarts." ) );
    serialized.ApplyModifiedProperties();

    string resolvedPath = null;
    try { resolvedPath = server.ResolvedMetadataFilePath; }
    catch ( System.Exception ) { }

    using ( new EditorGUILayout.HorizontalScope() ) {
      if ( GUILayout.Button( "Browse..." ) ) {
        var path = EditorUtility.SaveFilePanel( "Choose Control Metadata File",
                                                resolvedPath == null ? "" : Path.GetDirectoryName( resolvedPath ),
                                                resolvedPath == null ? "server-controls.json" : Path.GetFileName( resolvedPath ),
                                                "json" );
        if ( !string.IsNullOrEmpty( path ) ) {
          pathProperty.stringValue = path;
          serialized.ApplyModifiedProperties();
          resolvedPath = path;
        }
      }
      using ( new EditorGUI.DisabledScope( resolvedPath == null || pathProperty.hasMultipleDifferentValues ) )
        if ( GUILayout.Button( "Copy Full Path" ) )
          GUIUtility.systemCopyBuffer = resolvedPath;
    }

    EditorGUILayout.HelpBox( "Metadata is refreshed automatically on start, restart and recovery. Relative paths use Unity's persistent data folder.", MessageType.Info );
    if ( resolvedPath == null )
      EditorGUILayout.HelpBox( "Choose a valid metadata file path.", MessageType.Warning );
  }
}
