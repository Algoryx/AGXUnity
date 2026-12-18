using AGXUnity.IO;
using AGXUnityEditor.IO.OpenPLX;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Callbacks;
using UnityEditor.TestTools;
using UnityEngine.TestTools;

[assembly: TestPlayerBuildModifier( typeof( SetupPlaymodeTestPlayer ) )]
[assembly: PostBuildCleanup( typeof( SetupPlaymodeTestPlayer ) )]
[assembly: TestMustExpectAllLogs]

public class SetupPlaymodeTestPlayer : ITestPlayerBuildModifier, IPostBuildCleanup
{
  const string CLI_ARG = "onlyBuildTestsTo";
  private static bool s_buildingTestPlayer;

  public BuildPlayerOptions ModifyOptions( BuildPlayerOptions playerOptions )
  {
    var CLI = Environment.CommandLine;
    if ( CLI.HasArg( CLI_ARG ) ) {
      playerOptions.options &= ~( BuildOptions.AutoRunPlayer | BuildOptions.ConnectToHost );
      string path = (CLI.GetValues(CLI_ARG) ? [0]) ?? "TestPlayers";
      var buildLocation = Path.GetFullPath( path );
      var fileName = Path.GetFileName(playerOptions.locationPathName);
      if ( !string.IsNullOrEmpty( fileName ) )
        buildLocation = Path.Combine( buildLocation, fileName );
      playerOptions.locationPathName = buildLocation;
    }

    var scenes = playerOptions.scenes.Where( s => s.StartsWith("Assets/InitTestScene"));

    playerOptions.scenes = scenes.ToArray();
    s_buildingTestPlayer = true;
    return playerOptions;
  }

  [PostProcessBuild( 17 )]
  public static void CopyOpenPLXTestDependencies( BuildTarget target, string targetPathFilename )
  {
    if ( !s_buildingTestPlayer )
      return;
    s_buildingTestPlayer = false;

    var player = new FileInfo( targetPathFilename );
    var openPLXDirectory = Path.Combine( player.DirectoryName, Path.GetFileNameWithoutExtension( player.Name ) + "_Data", "OpenPLX" );
    const string testResources = "Assets/AGXUnity/Tests/Runtime/Test Resources/";
    // The runtime import tests need these files even when the Editor importer has no cached dependencies.
    OpenPLXCopier.CopyAsset( testResources + "Icosahedron.obj", openPLXDirectory );
    OpenPLXCopier.CopyAsset( testResources + "Icosahedron.mtl", openPLXDirectory );
  }

  public void Cleanup()
  {
    s_buildingTestPlayer = false;
    if ( Environment.CommandLine.HasArg( CLI_ARG ) )
      EditorApplication.Exit( 0 );
  }
}
