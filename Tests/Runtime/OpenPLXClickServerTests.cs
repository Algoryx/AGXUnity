using AGXUnity;
using AGXUnity.IO.OpenPLX;
using NUnit.Framework;
using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;

namespace AGXUnityTesting.Runtime
{
  public class OpenPLXClickServerTests
  {
    [Test, Platform( "Win" )]
    public void MetadataReplacementIsAtomicAndCleansUpAfterWriteFailure()
    {
      var directory = Path.Combine( Path.GetTempPath(), "click-export-" + Guid.NewGuid().ToString( "N" ) );
      var path = Path.Combine( directory, "server.json" );
      try {
        OpenPLXClickServer.WriteMetadataFile( path, "first native JSON" );
        using ( var locked = new FileStream( path, FileMode.Open, FileAccess.Read, FileShare.None ) )
          Assert.Throws<IOException>( () => OpenPLXClickServer.WriteMetadataFile( path, "replacement native JSON" ) );
        Assert.That( File.ReadAllText( path ), Is.EqualTo( "first native JSON" ) );
        Assert.That( Directory.GetFiles( directory ), Has.Length.EqualTo( 1 ), "A failed replacement must remove its temporary file." );
        OpenPLXClickServer.WriteMetadataFile( path, "replacement native JSON" );
        Assert.That( File.ReadAllText( path ), Is.EqualTo( "replacement native JSON" ) );
      }
      finally {
        if ( File.Exists( path ) ) File.Delete( path );
        if ( Directory.Exists( directory ) ) Directory.Delete( directory );
      }
    }

    private const string Source = @"
Scene is Physics3D.System:
    with Physics.Signals.AngleInputTrait
    with Physics.Signals.AngleOutputTrait
    command is Physics.Signals.AngleInput:
        source: this
    visible is Physics.Signals.AngleOutput:
        source: this
    hidden is Physics.Signals.AngleOutput:
        source: this
        enabled: false
    controls is Physics.Signals.SignalInterface:
        command_alias is Physics.Signals.AngleInput reference: command
        angle_alias is Physics.Signals.AngleOutput reference: visible
";

    [Test, Category( "Native" )]
    public void OfflineExportDoesNotBindAndRespectsSelection()
    {
      using var initialization = new agx.AutoInit();
      using var bundles = new std.StringVector( OpenPLXImporter.OpenPLXBundlesDirs );
      using var context = new openplx.Core.Api.OpenPlxContext( bundles );
      agxOpenPLXSWIG.register_bundles( context );
      using var root = CoreSWIG.loadModelFromString( Source, "Scene", context );
      Assert.That( context.hasErrors(), Is.False );
      var node = new GameObject( "Offline server" );
      node.SetActive( false );
      var listener = new TcpListener( IPAddress.Loopback, 0 );
      listener.Start();
      try {
        var server = node.AddComponent<OpenPLXClickServer>();
        server.Port = ( (IPEndPoint)listener.LocalEndpoint ).Port;
        using ( var detached = new openplx.ControlInterface( null ) ) {
          detached.add_controls_from_json( server.ExportJson( root ) );
          detached.prepare_controls();
          Assert.That( detached.lookup_control_key_from_name( "command" ), Is.Not.EqualTo( openplx.ControlInterface.INVALID_KEY ) );
          Assert.That( detached.lookup_control_key_from_name( "visible" ), Is.Not.EqualTo( openplx.ControlInterface.INVALID_KEY ) );
          Assert.That( detached.lookup_control_key_from_name( "hidden" ), Is.EqualTo( openplx.ControlInterface.INVALID_KEY ) );
        }
        server.InterfacePath = "controls";
        using ( var detached = new openplx.ControlInterface( null ) ) {
          detached.add_controls_from_json( server.ExportJson( root ) );
          detached.prepare_controls();
          Assert.That( detached.lookup_control_key_from_name( "command_alias" ), Is.Not.EqualTo( openplx.ControlInterface.INVALID_KEY ) );
          Assert.That( detached.lookup_control_key_from_name( "angle_alias" ), Is.Not.EqualTo( openplx.ControlInterface.INVALID_KEY ) );
          using var inputs = detached.lookup_input_control_keys();
          using var outputs = detached.lookup_output_control_keys();
          Assert.That( inputs.Count, Is.EqualTo( 1 ) );
          Assert.That( outputs.Count, Is.EqualTo( 1 ) );
        }
      }
      finally {
        listener.Stop();
        UnityEngine.Object.DestroyImmediate( node );
      }
    }

    [Test, Category( "Native" )]
    public void RemoteOwnershipCancelsQueuedWritesAndReleasesLocalInputs()
    {
      using var fixture = new SignalReadBatchTests.Fixture();
      using var step = new SignalStepIO( fixture.Heap );
      using var input = (openplx.Physics.Signals.Input)fixture.Root.getObject( "speed_input" );
      using var prepared = fixture.Heap.prepare_write( input );
      var transfer = new SignalTransfer<double>( prepared, false );
      var key = SignalControlLookup.InputKey( fixture.Heap, input );
      step.QueueInput( key, transfer, 15.0 );
      step.SetRemoteInputs( new[] { key } );
      Assert.Throws<InvalidOperationException>( () => step.QueueInput( key, transfer, 20.0 ) );
      Assert.Throws<InvalidOperationException>( () => step.AssertLocalInputAllowed( key ) );
      step.DispatchInputs();
      // The write staged before takeover must not overwrite remote state.
      using ( var controls = fixture.Heap.get_control_interface() )
      using ( var current = fixture.Heap.read_from_key( controls.lookup_control_key_from_name( "speed" ) ) )
        Assert.That( new SignalTransfer<double>( current, true ).Read( current ), Is.EqualTo( 2.5 ) );
      step.ReleaseRemoteInputs();
      Assert.DoesNotThrow( () => step.QueueInput( key, transfer, 20.0 ) );

      // Resolving a competing-server error must not release another server's
      // claim on the same model before that server is disabled or restarted.
      var first = new object();
      var second = new object();
      step.SetRemoteInputs( first, new[] { key } );
      step.SetRemoteInputs( second, new[] { key } );
      step.ReleaseRemoteInputs( second );
      Assert.Throws<InvalidOperationException>( () => step.AssertLocalInputAllowed( key ) );
      step.ReleaseRemoteInputs( first );
      Assert.DoesNotThrow( () => step.AssertLocalInputAllowed( key ) );
    }
  }

  public class OpenPLXClickServerRuntimeTests : AGXUnityFixture
  {
    [UnityTest, Category( "Native" )]
    public IEnumerator ClientOwnsSteppingAcrossIdleReconnectAndRelease()
    {
      var simulation = Simulation.Instance;
      if ( !NativeHandler.Instance.HasValidLicense )
        Assert.Ignore( "A valid AGX license is required for the Unity stepping integration test." );
      var localMode = simulation.AutoSteppingMode;
      var start = simulation.Native.getTimeStamp();
      GameObject model = null;
      OpenPLXClickServer server = null;
      TcpClient client = null;
      var metadataPath = Path.Combine( Application.temporaryCachePath, "click-metadata-" + Guid.NewGuid().ToString( "N" ), "server-controls.json" );
      try {
        simulation.AutoSteppingMode = Simulation.AutoSteppingModes.FixedUpdate;
        model = OpenPLXImporter.ImportOpenPLXFile<GameObject>( OpenPLXTests.TestDataFolder + "/click_server.openplx" );
        Assert.That( model, Is.Not.Null );
        server = model.GetComponentInChildren<OpenPLXClickServer>();
        Assert.That( server, Is.Not.Null );
        server.Port = 0;
        server.MetadataFilePath = metadataPath;
        yield return null;
        yield return new WaitForSecondsRealtime( 0.1f );
        Assert.That( server.Status, Is.EqualTo( OpenPLXClickServer.ServerStatus.WaitingForClient ) );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( start ) );
        Assert.Throws<InvalidOperationException>( () => simulation.DoStep() );

        Assert.That( File.Exists( metadataPath ), Is.True, "Startup must publish runtime metadata automatically." );
        var metadata = File.ReadAllText( metadataPath );
        Assert.That( metadata, Is.EqualTo( server.ExportJson() ) );
        var firstMetadata = metadata;
        var port = Regex.Match( metadata, "\"tcp_port\"\\s*:\\s*(\\d+)" );
        Assert.That( port.Success, Is.True );
        client = new TcpClient { NoDelay = true };
        client.Connect( IPAddress.Loopback, int.Parse( port.Groups[ 1 ].Value ) );
        var stream = client.GetStream();
        SendConnect( stream, metadata, 1 );
        yield return ReceivePacket( client );
        Assert.That( server.Status, Is.EqualTo( OpenPLXClickServer.ServerStatus.Connected ) );

        SendInput( stream, false );
        yield return ReceivePacket( client );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( start ) );
        SendInput( stream, true );
        yield return ReceivePacket( client );
        var stepped = simulation.Native.getTimeStamp();
        Assert.That( stepped, Is.EqualTo( start + simulation.TimeStep ).Within( 1e-8 ) );
        simulation.AutoSteppingMode = Simulation.AutoSteppingModes.Update;
        yield return new WaitForSecondsRealtime( 0.1f );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( stepped ) );

        LogAssert.Expect( LogType.Error, new Regex( "^OpenPLX Click exchange failed" ) );
        client.Close();
        client = null;
        var deadline = Time.realtimeSinceStartup + 3;
        while ( server.Status != OpenPLXClickServer.ServerStatus.Error ) {
          Assert.That( Time.realtimeSinceStartup, Is.LessThan( deadline ) );
          yield return null;
        }
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( stepped ) );
        metadata = File.ReadAllText( metadataPath );
        Assert.That( metadata, Is.EqualTo( server.ExportJson() ), "Recovery must replace the metadata file before accepting another client." );
        Assert.That( metadata, Is.Not.EqualTo( firstMetadata ) );
        port = Regex.Match( metadata, "\"tcp_port\"\\s*:\\s*(\\d+)" );
        Assert.That( port.Success, Is.True );
        client = new TcpClient { NoDelay = true };
        client.Connect( IPAddress.Loopback, int.Parse( port.Groups[ 1 ].Value ) );
        stream = client.GetStream();
        SendConnect( stream, metadata, 2 );
        yield return ReceivePacket( client );
        Assert.That( server.Status, Is.EqualTo( OpenPLXClickServer.ServerStatus.Connected ) );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( stepped ) );
        SendInput( stream, false, 2 );
        yield return ReceivePacket( client );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( stepped ) );

        // An explicit restart must refresh the same file without advancing physics.
        client.Close();
        client = null;
        server.RetryServer();
        var restartedMetadata = File.ReadAllText( metadataPath );
        Assert.That( restartedMetadata, Is.EqualTo( server.ExportJson() ) );
        Assert.That( restartedMetadata, Is.Not.EqualTo( metadata ) );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( stepped ) );

        // An unwritable destination is a startup error and must retain step ownership.
        server.MetadataFilePath = Path.GetDirectoryName( metadataPath );
        LogAssert.Expect( LogType.Error, new Regex( "^Could not write Click server metadata" ) );
        server.RetryServer();
        Assert.That( server.Status, Is.EqualTo( OpenPLXClickServer.ServerStatus.Error ), server.LastError );
        Assert.That( server.LastError, Does.StartWith( "Could not write Click server metadata" ) );
        Assert.That( File.ReadAllText( metadataPath ), Is.EqualTo( restartedMetadata ) );
        yield return new WaitForSecondsRealtime( 0.1f );
        Assert.That( simulation.Native.getTimeStamp(), Is.EqualTo( stepped ) );
        Assert.Throws<InvalidOperationException>( () => simulation.DoStep() );
        server.MetadataFilePath = metadataPath;
        server.RetryServer();
        Assert.That( server.Status, Is.EqualTo( OpenPLXClickServer.ServerStatus.WaitingForClient ) );
        Assert.That( File.ReadAllText( metadataPath ), Is.EqualTo( server.ExportJson() ) );

        server.enabled = false;
        Assert.That( simulation.AutoSteppingMode, Is.EqualTo( Simulation.AutoSteppingModes.Update ) );
        yield return new WaitForSecondsRealtime( 0.1f );
        Assert.That( simulation.Native.getTimeStamp(), Is.GreaterThan( stepped ) );
      }
      finally {
        if ( server != null ) server.enabled = false;
        client?.Close();
        simulation.AutoSteppingMode = localMode;
        if ( model != null ) UnityEngine.Object.DestroyImmediate( model );
        if ( File.Exists( metadataPath ) ) File.Delete( metadataPath );
        if ( Directory.Exists( Path.GetDirectoryName( metadataPath ) ) )
          Directory.Delete( Path.GetDirectoryName( metadataPath ) );
      }
    }

    // This fixture has one scalar velocity input. Production clients use the
    // OpenPLX API; explicit packets here exercise the Unity/native integration.
    private static void SendConnect( NetworkStream stream, string metadata, ulong session )
    {
      var instance = Regex.Match( metadata, "\"server_instance_id\"\\s*:\\s*(\\d+)" );
      Assert.That( instance.Success, Is.True );
      var bytes = new byte[ 4 + 17 ];
      bytes[ 3 ] = 17;
      Buffer.BlockCopy( BitConverter.GetBytes( session ), 0, bytes, 5, sizeof( ulong ) );
      Buffer.BlockCopy( BitConverter.GetBytes( ulong.Parse( instance.Groups[ 1 ].Value ) ), 0, bytes, 13, sizeof( ulong ) );
      stream.Write( bytes, 0, bytes.Length );
    }

    private static void SendInput( NetworkStream stream, bool step, ulong session = 1 )
    {
      var bytes = new byte[ 9 + sizeof( uint ) + sizeof( double ) ];
      bytes[ 0 ] = step ? (byte)2 : (byte)4;
      Buffer.BlockCopy( BitConverter.GetBytes( session ), 0, bytes, 1, sizeof( ulong ) );
      Buffer.BlockCopy( BitConverter.GetBytes( 0.5 ), 0, bytes, 13, sizeof( double ) );
      stream.Write( bytes, 0, bytes.Length );
    }

    private static IEnumerator ReceivePacket( TcpClient client )
    {
      var stream = client.GetStream();
      var header = new byte[ 4 ];
      var deadline = Time.realtimeSinceStartup + 3;
      var offset = 0;
      while ( offset != header.Length ) {
        Assert.That( Time.realtimeSinceStartup, Is.LessThan( deadline ) );
        if ( client.Available == 0 ) { yield return null; continue; }
        var read = stream.Read( header, offset, Math.Min( client.Available, header.Length - offset ) );
        Assert.That( read, Is.GreaterThan( 0 ) );
        offset += read;
      }
      var size = ( header[ 0 ] << 24 ) | ( header[ 1 ] << 16 ) | ( header[ 2 ] << 8 ) | header[ 3 ];
      Assert.That( size, Is.InRange( 1, 1024 * 1024 ) );
      var packet = new byte[ size ];
      offset = 0;
      while ( offset != size ) {
        Assert.That( Time.realtimeSinceStartup, Is.LessThan( deadline ) );
        if ( client.Available == 0 ) { yield return null; continue; }
        var read = stream.Read( packet, offset, Math.Min( client.Available, size - offset ) );
        Assert.That( read, Is.GreaterThan( 0 ) );
        offset += read;
      }
    }
  }
}
