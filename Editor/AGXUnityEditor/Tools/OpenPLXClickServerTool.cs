using AGXUnity.IO.OpenPLX;
using AGXUnityEditor;
using AGXUnityEditor.Tools;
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
    if ( GUILayout.Button( "Export Control Metadata JSON..." ) ) {
      var path = EditorUtility.SaveFilePanel( "Export OpenPLX Control Metadata", "", server.gameObject.name + "-controls.json", "json" );
      if ( !string.IsNullOrEmpty( path ) ) {
        try {
          server.ExportJson( path );
          Debug.Log( $"Exported OpenPLX control metadata to '{path}'.", server );
        }
        catch ( System.Exception error ) { Debug.LogException( error, server ); }
      }
    }
  }
}
