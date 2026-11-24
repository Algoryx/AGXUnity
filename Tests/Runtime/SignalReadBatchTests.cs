using AGXUnity.IO.OpenPLX;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Input = openplx.Physics.Signals.Input;
using Output = openplx.Physics.Signals.Output;

namespace AGXUnityTesting.Runtime
{
  public class SignalReadBatchTests
  {
    internal sealed class Fixture : IDisposable
    {
      private readonly List<IDisposable> m_owned = new List<IDisposable>();
      public readonly openplx.Core.Object Root;
      public readonly openplx.HeapControlInterface Heap;
      public readonly agx.RigidBody Body;

      public Fixture()
      {
        try {
          Own( new agx.AutoInit() );
          var bundles = Own( new std.StringVector( new[] { Path.GetFullPath( "Assets/AGXUnity/OpenPLX" ) } ) );
          var context = Own( new openplx.Core.Api.OpenPlxContext( bundles ) );
          agxOpenPLXSWIG.register_bundles( context );
          Root = Own( CoreSWIG.loadModelFromString( @"BatchScene is Physics3D.System:
  body is Physics3D.Bodies.RigidBody:
    connector is Physics3D.Interactions.MateConnector
  world is Physics3D.Interactions.MateConnector
  hinge is Physics3D.Interactions.Hinge:
    connectors: [world, body.connector]
  motor is Physics3D.Interactions.RotationalVelocityMotor:
    connectors: hinge.connectors
  speed_input is Physics.Signals.AngularVelocity1DInput:
    source: motor
  speed is Physics.Signals.AngularVelocity1DOutput:
    source: motor
  velocity_input is Physics3D.Signals.LinearVelocity3DInput:
    source: body
  velocity is Physics3D.Signals.LinearVelocity3DOutput:
    source: body
  scaled_speed is Control.Virtual.AffineTransform1DOutput:
    source: speed
    field_name: ""angular_velocity""
    scale: 2
    offset: 1
  scaled_input is Control.Virtual.AffineTransform1DInput:
    target: speed_input
    field_name: ""angular_velocity""
    scale: 2
    offset: 1
  controls is Physics.Signals.SignalInterface:
    enable: true
    speed_alias is Physics.Signals.AngularVelocity1DOutput reference: speed
    speed_input_alias is Physics.Signals.AngularVelocity1DInput reference: speed_input
", "BatchScene", context ) );
          Assert.That( context.hasErrors(), Is.False );
          Assert.That( Root, Is.Not.Null );
          Body = Own( new agx.RigidBody() );
          var hinge = Own( new agx.Hinge() );
          var motor = Own( hinge.getMotor1D() );
          var entries = Own( new std.StringReferenceLookup() );
          using ( var body = Root.getObject( "body" ) )
          using ( var motorObject = Root.getObject( "motor" ) ) {
            entries.Add( new KeyValuePair<string, agx.Referenced>( body.getName(), Body ) );
            entries.Add( new KeyValuePair<string, agx.Referenced>( motorObject.getName(), motor ) );
          }
          var mapper = Own( agxopenplx.AgxObjectMap.createPreMapped( entries, agxopenplx.AgxObjectMapMode.Name ) );
          var metadata = Own( new agxopenplx.AgxMetadata() );
          var dispatch = Own( new openplx.ControlDispatch() );
          agxOpenPLXSWIG.register_control_handlers( dispatch, mapper, metadata );
          var controls = Own( new openplx.ControlInterface( dispatch ) );
          controls.add_controls_from_object( Root );
          controls.prepare_controls();
          Heap = Own( new openplx.HeapControlInterface( controls ) );
          Write( "speed_input", 2.5 );
          Write( "velocity_input", new Vector3( 1, 2, 3 ) );
        }
        catch { Dispose(); throw; }
      }

      public Output Output( string name ) => Own( (Output)Root.getObject( name ) );

      public void Write<T>( string name, T value )
      {
        using ( var input = (Input)Root.getObject( name ) )
        using ( var prepared = Heap.prepare_write( input ) ) {
          new SignalTransfer<T>( prepared, false ).Write( prepared, value );
          Assert.That( Heap.flush(), Is.True );
        }
      }

      private T Own<T>( T value ) where T : class, IDisposable
      {
        if ( value != null )
          m_owned.Add( value );
        return value;
      }

      public void Dispose()
      {
        for ( int i = m_owned.Count - 1; i >= 0; --i )
          m_owned[ i ].Dispose();
        m_owned.Clear();
      }
    }

    [TestCase( true ), TestCase( false ), Category( "Native" )]
    public void SignalRoutingWithAndWithoutMultipleInterfaces( bool hasInterfaces )
    {
      using var initialization = new agx.AutoInit();
      using var bundles = new std.StringVector( new[] { Path.GetFullPath( "Assets/AGXUnity/OpenPLX" ) } );
      using var context = new openplx.Core.Api.OpenPlxContext( bundles );
      agxOpenPLXSWIG.register_bundles( context );
      var file = Path.GetFullPath( "Assets/AGXUnity/Tests/Runtime/Test Resources/multiple_signal_interfaces.openplx" );
      using var root = CoreSWIG.loadModelFromFile( file, hasInterfaces ? "MultiInterfaceScene" : "StandaloneScene", context );
      Assert.That( context.hasErrors(), Is.False );
      Assert.That( root, Is.Not.Null );

      using var body = new agx.RigidBody();
      using var nestedBody = new agx.RigidBody();
      using var entries = new std.StringReferenceLookup();
      using ( var definition = root.getObject( "body" ) )
        entries.Add( new KeyValuePair<string, agx.Referenced>( definition.getName(), body ) );
      if ( hasInterfaces )
        using ( var definition = root.getObject( "nested.body" ) )
          entries.Add( new KeyValuePair<string, agx.Referenced>( definition.getName(), nestedBody ) );
      using var mapper = agxopenplx.AgxObjectMap.createPreMapped( entries, agxopenplx.AgxObjectMapMode.Name );
      using var metadata = new agxopenplx.AgxMetadata();
      using var dispatch = new openplx.ControlDispatch();
      agxOpenPLXSWIG.register_control_handlers( dispatch, mapper, metadata );
      using var controls = new openplx.ControlInterface( dispatch );
      controls.add_controls_from_object( root );
      controls.prepare_controls();
      using var heap = new openplx.HeapControlInterface( controls );
      using var step = new SignalStepIO( heap );

      uint Queue( string path, Vector3 value )
      {
        using var input = (Input)root.getObject( path );
        Assert.That( input, Is.Not.Null, path );
        using var prepared = heap.prepare_write( input );
        var key = SignalControlLookup.InputKey( heap, input );
        step.QueueInput( key, new SignalTransfer<Vector3>( prepared, false ), value );
        return key;
      }

      (uint Key, SignalTransfer<Vector3> Reader) Subscribe( string path )
      {
        using var output = (Output)root.getObject( path );
        Assert.That( output, Is.Not.Null, path );
        var key = SignalControlLookup.OutputKey( heap, output );
        using var prepared = heap.read_from_key( key );
        var reader = new SignalTransfer<Vector3>( prepared, true );
        step.RegisterOutput( key, reader );
        return (key, reader);
      }

      if ( !hasInterfaces ) {
        Assert.That( root.getEntries<openplx.Physics.Signals.SignalInterface>(), Is.Empty );
        var standalone = Subscribe( "value" );
        Queue( "command", new Vector3( 1, 2, 3 ) );
        step.DispatchInputs();
        step.CaptureOutputs();
        Assert.That( standalone.Reader.ReadSnapshot(), Is.EqualTo( new Vector3( 1, 2, 3 ) ) );
        return;
      }

      var drive = Subscribe( "controls.value" );
      var shared = Subscribe( "attitude.shared_value" );
      var attitude = Subscribe( "attitude.value" );
      var composed = Subscribe( "controls.direct_attitude" );
      var nested = Subscribe( "nested.controls.value" );
      var direct = Subscribe( "linear_output" );
      var unaliased = Subscribe( "position" );
      Assert.That( shared.Key, Is.EqualTo( drive.Key ) );
      Assert.That( direct.Key, Is.EqualTo( drive.Key ) );
      Assert.That( attitude.Key, Is.Not.EqualTo( drive.Key ) );
      Assert.That( composed.Key, Is.EqualTo( attitude.Key ) );
      Assert.That( nested.Key, Is.Not.EqualTo( drive.Key ) );
      Assert.That( unaliased.Key, Is.Not.EqualTo( drive.Key ) );

      var driveKey = Queue( "controls.command", Vector3.one );
      var lastLinear = new Vector3( 4, 5, 6 );
      var angular = new Vector3( 0, 0, 2 );
      var nestedLinear = new Vector3( 7, 8, 9 );
      Assert.That( Queue( "attitude.shared_command", lastLinear ), Is.EqualTo( driveKey ) );
      Assert.That( Queue( "attitude.command", angular ), Is.Not.EqualTo( driveKey ) );
      Assert.That( Queue( "nested.controls.command", nestedLinear ), Is.Not.EqualTo( driveKey ) );
      step.DispatchInputs();
      step.CaptureOutputs();
      Assert.That( drive.Reader.ReadSnapshot(), Is.EqualTo( lastLinear ) );
      Assert.That( shared.Reader.ReadSnapshot(), Is.EqualTo( lastLinear ) );
      Assert.That( direct.Reader.ReadSnapshot(), Is.EqualTo( lastLinear ) );
      Assert.That( attitude.Reader.ReadSnapshot(), Is.EqualTo( angular ) );
      Assert.That( composed.Reader.ReadSnapshot(), Is.EqualTo( angular ) );
      Assert.That( nested.Reader.ReadSnapshot(), Is.EqualTo( nestedLinear ) );
      Assert.That( unaliased.Reader.ReadSnapshot(), Is.EqualTo( Vector3.zero ) );
    }

    [Test, Category( "Native" )]
    public void StepSignalsDispatchLatestInputsAndKeepThePreviousOutputSnapshotUntilCapture()
    {
      using ( var fixture = new Fixture() )
      using ( var step = new SignalStepIO( fixture.Heap ) ) {
        var speedKey = SignalControlLookup.OutputKey( fixture.Heap, fixture.Output( "speed" ) );
        var velocityKey = SignalControlLookup.OutputKey( fixture.Heap, fixture.Output( "velocity" ) );
        using var speedBuffer = fixture.Heap.read_from_key( speedKey );
        var speed = new SignalTransfer<double>( speedBuffer, true );
        using var velocityBuffer = fixture.Heap.read_from_key( velocityKey );
        var velocity = new SignalTransfer<Vector3>( velocityBuffer, true );
        step.RegisterOutput( speedKey, speed );
        step.RegisterOutput( velocityKey, velocity );
        step.CaptureOutputs();

        using var input = (Input)fixture.Root.getObject( "speed_input" );
        using var alias = (Input)fixture.Root.getObject( "controls.speed_input_alias" );
        using var bodyInput = (Input)fixture.Root.getObject( "velocity_input" );
        using var preparedSpeed = fixture.Heap.prepare_write( input );
        var speedWriter = new SignalTransfer<double>( preparedSpeed, false );
        using var preparedAlias = fixture.Heap.prepare_write( alias );
        var aliasWriter = new SignalTransfer<float>( preparedAlias, false );
        using var preparedVelocity = fixture.Heap.prepare_write( bodyInput );
        var velocityWriter = new SignalTransfer<Vector3>( preparedVelocity, false );
        var inputKey = SignalControlLookup.InputKey( fixture.Heap, input );
        Assert.That( SignalControlLookup.InputKey( fixture.Heap, alias ), Is.EqualTo( inputKey ) );
        step.QueueInput( inputKey, speedWriter, 10.0 );
        step.QueueInput( inputKey, aliasWriter, -7.25f );
        step.QueueInput( SignalControlLookup.InputKey( fixture.Heap, bodyInput ), velocityWriter, new Vector3( 9, 8, 7 ) );

        using ( var live = fixture.Heap.read_from_key( speedKey ) )
          Assert.That( speed.Read( live ), Is.EqualTo( 2.5 ) );
        step.DispatchInputs();
        using ( var live = fixture.Heap.read_from_key( speedKey ) )
          Assert.That( speed.Read( live ), Is.EqualTo( -7.25 ) );
        Assert.That( speed.ReadSnapshot(), Is.EqualTo( 2.5 ) );
        Assert.That( velocity.ReadSnapshot(), Is.EqualTo( new Vector3( 1, 2, 3 ) ) );
        step.CaptureOutputs();
        Assert.That( speed.ReadSnapshot(), Is.EqualTo( -7.25 ) );
        Assert.That( velocity.ReadSnapshot(), Is.EqualTo( new Vector3( 9, 8, 7 ) ) );

        fixture.Write( "speed_input", 11.0 );
        step.DispatchInputs();
        using ( var live = fixture.Heap.read_from_key( speedKey ) )
          Assert.That( speed.Read( live ), Is.EqualTo( 11.0 ), "A flushed write must not be sent again." );
      }
    }

    [Test, Category( "Native" )]
    public void StepSignalsResolveVirtualInputsAndKeepImmediateWritesUsable()
    {
      using ( var fixture = new Fixture() )
      using ( var step = new SignalStepIO( fixture.Heap ) ) {
        var speedKey = SignalControlLookup.OutputKey( fixture.Heap, fixture.Output( "speed" ) );
        using var input = (Input)fixture.Root.getObject( "scaled_input" );
        using var prepared = fixture.Heap.prepare_write( input );
        var writer = new SignalTransfer<double>( prepared, false );
        var key = SignalControlLookup.InputKey( fixture.Heap, input );
        step.QueueInput( key, writer, 3.0 );
        step.DispatchInputs();
        using ( var live = fixture.Heap.read_from_key( speedKey ) )
          Assert.That( live.readDouble( "angular_velocity" ), Is.EqualTo( 7.0 ) );

        // An immediate write can supersede an already staged value.
        step.QueueInput( key, writer, 100.0 );
        fixture.Write( "scaled_input", 9.0 );
        step.CancelInput( key );
        step.DispatchInputs();
        using ( var live = fixture.Heap.read_from_key( speedKey ) )
          Assert.That( live.readDouble( "angular_velocity" ), Is.EqualTo( 19.0 ) );
      }
    }

    [Test, Category( "Native" )]
    public void StepCaptureIsolatesAnOutputWithABrokenVirtualDependency()
    {
      using var fixture = new Fixture();
      using var step = new SignalStepIO( fixture.Heap );
      var scaledOutput = fixture.Output( "scaled_speed" );
      var scaledKey = SignalControlLookup.OutputKey( fixture.Heap, scaledOutput );
      var speedKey = SignalControlLookup.OutputKey( fixture.Heap, fixture.Output( "speed" ) );
      using var preparedSpeed = fixture.Heap.read_from_key( speedKey );
      using var preparedScaled = fixture.Heap.read_from_key( scaledKey );
      var speed = new SignalTransfer<double>( preparedSpeed, true );
      var scaled = new SignalTransfer<double>( preparedScaled, true );
      step.RegisterOutput( speedKey, speed );
      step.RegisterOutput( scaledKey, scaled );
      step.CaptureOutputs();
      Assert.That( scaled.ReadSnapshot(), Is.EqualTo( 6.0 ) );
      using ( var invalid = new openplx.Core.Any( "missing_field" ) )
        scaledOutput.setDynamic( "field_name", invalid );
      fixture.Write( "speed_input", 4.0 );
      step.CaptureOutputs();
      Assert.That( speed.ReadSnapshot(), Is.EqualTo( 4.0 ) );
      Assert.Throws<InvalidOperationException>( () => scaled.ReadSnapshot() );
      using ( var restored = new openplx.Core.Any( "angular_velocity" ) )
        scaledOutput.setDynamic( "field_name", restored );
      step.CaptureOutputs();
      Assert.That( scaled.ReadSnapshot(), Is.EqualTo( 9.0 ) );
    }

    [Test, Category( "Native" )]
    public void CachedOutputKeysResolveAliasesAndStillFetchCurrentValues()
    {
      using ( var fixture = new Fixture() ) {
        var output = fixture.Output( "speed" );
        var key = SignalControlLookup.OutputKey( fixture.Heap, output );
        Assert.That( SignalControlLookup.OutputKey( fixture.Heap, fixture.Output( "controls.speed_alias" ) ), Is.EqualTo( key ) );
        using ( var prepared = fixture.Heap.read_from_key( key ) ) {
          var reader = new SignalTransfer<double>( prepared, true );
          Assert.That( reader.Read( prepared ), Is.EqualTo( 2.5 ) );
          fixture.Write( "speed_input", -7.25 );
          using ( var next = fixture.Heap.read_from_key( key ) )
            Assert.That( reader.Read( next ), Is.EqualTo( -7.25 ) );
        }
        using ( var missing = new openplx.Physics.Signals.AngularVelocity1DOutput() )
          Assert.Throws<InvalidOperationException>( () => SignalControlLookup.OutputKey( fixture.Heap, missing ) );
        Assert.Throws<InvalidOperationException>( () => new SignalArrayInput( fixture.Heap, output.getUuid() ) );
      }
    }

    [Test, Category( "Native" )]
    public void BatchRefreshCapturesMixedOutputsAndSurvivesInterleavedHeapOperations()
    {
      using ( var fixture = new Fixture() )
      using ( var batch = new OutputReadBatch( fixture.Heap ) ) {
        var speed = batch.Add<double>( fixture.Output( "speed" ), "speed" );
        var velocity = batch.Add<Vector3>( fixture.Output( "velocity" ), "velocity" );
        Assert.Throws<InvalidOperationException>( () => speed.Read() );
        batch.Refresh();
        Assert.That( speed.Read(), Is.EqualTo( 2.5 ) );
        Assert.That( velocity.Read(), Is.EqualTo( new Vector3( 1, 2, 3 ) ) );

        fixture.Write( "speed_input", -7.25 );
        fixture.Write( "velocity_input", new Vector3( 9, -8, 7 ) );
        using ( var ordinaryRead = fixture.Heap.prepare_read( fixture.Output( "velocity" ) ) )
          Assert.That( new SignalTransfer<Vector3>( ordinaryRead, true ).Read( ordinaryRead ), Is.EqualTo( new Vector3( 9, -8, 7 ) ) );
        Assert.That( speed.Read(), Is.EqualTo( 2.5 ) );
        Assert.That( velocity.Read(), Is.EqualTo( new Vector3( 1, 2, 3 ) ) );

        batch.Refresh();
        Assert.That( speed.Read(), Is.EqualTo( -7.25 ) );
        Assert.That( velocity.Read(), Is.EqualTo( new Vector3( 9, -8, 7 ) ) );
      }
    }

    [Test, Category( "Native" )]
    public void BatchDeduplicatesAliasesAndKeepsReturnedObjectsIndependent()
    {
      using ( var fixture = new Fixture() )
      using ( var batch = new OutputReadBatch( fixture.Heap ) ) {
        var speed = batch.Add<double>( fixture.Output( "speed" ), "speed" );
        var alias = batch.Add<float>( fixture.Output( "controls.speed_alias" ), "alias" );
        var velocity = batch.Add<openplx.Math.Vec3>( fixture.Output( "velocity" ), "velocity" );
        batch.Refresh();
        Assert.That( alias.Read(), Is.EqualTo( speed.Read() ) );
        using ( var first = velocity.Read() )
        using ( var second = velocity.Read() ) {
          Assert.That( second, Is.Not.SameAs( first ) );
          fixture.Write( "velocity_input", new Vector3( 5, 6, 7 ) );
          batch.Refresh();
          Assert.That( first.x(), Is.EqualTo( 1 ) );
          using ( var next = velocity.Read() )
            Assert.That( next.x(), Is.EqualTo( 5 ) );
        }
      }
    }

    [Test, Category( "Native" )]
    public void BatchMembershipAndDisposalHaveExplicitSnapshotValidity()
    {
      using ( var fixture = new Fixture() ) {
        var batch = new OutputReadBatch( fixture.Heap );
        Assert.Throws<InvalidOperationException>( () => batch.Refresh() );
        var speed = batch.Add<double>( fixture.Output( "speed" ), "speed" );
        batch.Refresh();
        Assert.Throws<NotSupportedException>( () => batch.Add<double[]>( fixture.Output( "velocity" ), "array" ) );
        Assert.That( speed.Read(), Is.EqualTo( 2.5 ), "An unsuccessful addition must leave the previous snapshot usable." );
        batch.Add<Vector3>( fixture.Output( "velocity" ), "velocity" );
        Assert.Throws<InvalidOperationException>( () => speed.Read() );
        batch.Refresh();
        Assert.That( speed.Read(), Is.EqualTo( 2.5 ) );
        batch.Dispose();
        Assert.Throws<ObjectDisposedException>( () => speed.Read() );
        Assert.Throws<ObjectDisposedException>( () => batch.Refresh() );
        Assert.Throws<ObjectDisposedException>( () => batch.Add<double>( fixture.Output( "speed" ), "speed" ) );
        Assert.DoesNotThrow( () => batch.Dispose() );
      }
    }

    [Test, Category( "Native" )]
    public void BatchResolvesVirtualDependenciesAndInvalidatesFailedRefreshes()
    {
      using ( var fixture = new Fixture() )
      using ( var batch = new OutputReadBatch( fixture.Heap ) ) {
        var scaledOutput = fixture.Output( "scaled_speed" );
        var scaled = batch.Add<double>( scaledOutput, "scaled" );
        var velocity = batch.Add<Vector3>( fixture.Output( "velocity" ), "velocity" );
        batch.Refresh();
        Assert.That( scaled.Read(), Is.EqualTo( 6 ) );
        Assert.That( velocity.Read().x, Is.EqualTo( 1 ) );
        using ( var invalid = new openplx.Core.Any( "missing_field" ) )
          scaledOutput.setDynamic( "field_name", invalid );
        Assert.Throws<InvalidOperationException>( () => batch.Refresh() );
        Assert.Throws<InvalidOperationException>( () => scaled.Read() );
        Assert.Throws<InvalidOperationException>( () => velocity.Read() );
        using ( var restored = new openplx.Core.Any( "angular_velocity" ) )
          scaledOutput.setDynamic( "field_name", restored );
        using ( var scale = new openplx.Core.Any( 3.0 ) )
          scaledOutput.setDynamic( "scale", scale );
        batch.Refresh();
        Assert.That( scaled.Read(), Is.EqualTo( 8.5 ) );
        Assert.That( velocity.Read().x, Is.EqualTo( 1 ) );
      }
    }

    [Test, Category( "Native" )]
    public void RepeatedValueSnapshotReadsDoNotAllocateOrFetchNativeValues()
    {
      using ( var fixture = new Fixture() )
      using ( var batch = new OutputReadBatch( fixture.Heap ) ) {
        var speed = batch.Add<double>( fixture.Output( "speed" ), "speed" );
        var velocity = batch.Add<Vector3>( fixture.Output( "velocity" ), "velocity" );
        batch.Refresh();
        for ( int i = 0; i < 256; ++i ) {
          speed.Read();
          velocity.Read();
        }
        var start = GC.GetAllocatedBytesForCurrentThread();
        double sum = 0;
        for ( int i = 0; i < 256; ++i )
          sum += speed.Read() + velocity.Read().x;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - start;
        Assert.That( sum, Is.EqualTo( 256 * 3.5 ) );
        Assert.That( allocated, Is.LessThanOrEqualTo( 64 ) );
      }
    }
  }
}
