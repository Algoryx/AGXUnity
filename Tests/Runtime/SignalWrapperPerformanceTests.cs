using AGXUnity.IO.OpenPLX;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Input = openplx.Physics.Signals.Input;
using Output = openplx.Physics.Signals.Output;

namespace AGXUnityTesting.Runtime
{
  // Run explicitly in the Test Runner. Timing results are observations, not
  // CI thresholds. The same fixture also runs in a standalone native harness.
  public class SignalWrapperPerformanceTests
  {
    private const int Samples = 5;
    private const int WarmupOperations = 4096;
    private const double TargetSampleSeconds = 0.15;

    [Test, Explicit( "Writes warmed-up signal performance measurements to a temporary CSV." ), Category( "Native" ), Category( "Performance" )]
    public void MeasureWarmedScalarAndVectorTransfers()
    {
      TestContext.WriteLine( Run( Path.Combine( Path.GetTempPath(), "AGXUnitySignalBenchmarks", DateTime.UtcNow.ToString( "yyyyMMdd_HHmmss" ) ) ) );
    }

    public static string Run( string outputDirectory )
    {
      Directory.CreateDirectory( outputDirectory );
      var path = Path.Combine( outputDirectory, "signals.csv" );
      File.WriteAllText( Path.Combine( outputDirectory, "environment.txt" ),
        $"UTC: {DateTime.UtcNow:O}\nRuntime: {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}\n" +
        $"OS: {System.Runtime.InteropServices.RuntimeInformation.OSDescription}\nArchitecture: {System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture}\n" +
        $"Logical processors: {Environment.ProcessorCount}\nStopwatch frequency: {Stopwatch.Frequency}\n" +
        $"Samples: {Samples}; target seconds/sample: {TargetSampleSeconds}; minimum warmup operations: {WarmupOperations}\n" +
        "Setup, compilation, calibration and logging are excluded. Samples retain natural GC activity.\n" +
        "Wall time uses Stopwatch; CPU time is total process CPU, including GC/background threads.\n" +
        "Process CPU readings have coarser resolution; aggregate multiple samples before comparing.\n" +
        "Allocated bytes count the calling managed thread only; native allocations are not measured.\n" +
        "transfer: detached owned buffers, copying and mapping only.\n" +
        "heap: per-call heap lock, native prepare, transfer, proxy disposal, and flush on every write.\n" +
        "The heap path matches wrapper operations but excludes Unity endpoint validity checks.\n" +
        "rebuild: reproduces the layout capture/validation path before the fixed-layout cache.\n" +
        "cached: uses the current SignalTransfer. Neither path caches output values.\n" +
        "Repeated reads invoke the same endpoint eight times without stepping the simulation.\n" +
        "Many-channel workloads use distinct signals and native sources, visited in order.\n" +
        "Source models also declare inherited controls; their total registered counts are printed during setup.\n" +
        "Native vector read results are consumed and disposed inside the measured region.\n" +
        "No physics stepping, renderer, lidar, or Unity frame overhead is included.\n" );
      using ( var csv = new StreamWriter( path ) ) {
        csv.WriteLine( "type,channels,path,layout,direction,reads_per_channel,sample,operations,wall_ns_per_op,process_cpu_ns_per_op,managed_bytes_per_op,sweep_us,checksum" );
        foreach ( var count in new[] { 1, 64, 256 } ) {
          RunType( csv, "double", count, "Physics.Signals.AngularVelocity1D", i => 1.25 + i, v => v );
          RunType( csv, "Vector2", count, "Physics.Signals.TorqueRange", i => new UnityEngine.Vector2( -2 - i, 3 + i ), v => v.x + v.y );
          RunType( csv, "Vector3", count, "Physics3D.Signals.LinearVelocity3D", i => new UnityEngine.Vector3( 1 + i, 2, 3 ), v => v.x + v.y + v.z );
          RunType( csv, "agx.Vec3", count, "Physics3D.Signals.LinearVelocity3D", i => new agx.Vec3( 1 + i, 2, 3 ), v => v.x + v.y + v.z );
          RunType( csv, "openplx.Math.Vec3", count, "Physics3D.Signals.LinearVelocity3D", i => openplx.Math.Vec3.from_xyz( 1 + i, 2, 3 ), v => v.x() + v.y() + v.z(), v => v.Dispose() );
        }
      }
      return path;
    }

    private static void RunType<T>( StreamWriter csv, string name, int count, string signal, Func<int, T> value, Func<T, double> sum, Action<T> dispose = null )
    {
      Console.WriteLine( $"Signal benchmark: {name}, {count} channels" );
      using ( var fixture = new Fixture<T>( count, signal, value, sum, dispose ) ) {
        foreach ( var heap in new[] { false, true } )
          foreach ( var read in new[] { true, false } )
            foreach ( var repeats in read ? new[] { 1, 8 } : new[] { 1 } ) {
              // Alternate order between workloads; both variants get their own
              // warmup/calibration. Record every sample rather than just a best run.
              foreach ( var cached in count == 64 ? new[] { false, true } : new[] { true, false } ) {
                var batch = fixture.Batch( heap, cached, read, repeats );
                var perBatch = count * repeats;
                var warmupBatches = Math.Max( 1, ( WarmupOperations + perBatch - 1 ) / perBatch );
                batch( warmupBatches );
                var calibrationStart = Stopwatch.GetTimestamp();
                batch( warmupBatches );
                var seconds = ( Stopwatch.GetTimestamp() - calibrationStart ) / (double)Stopwatch.Frequency;
                var batches = (int)Math.Min( int.MaxValue / perBatch, Math.Max( warmupBatches, Math.Ceiling( warmupBatches * TargetSampleSeconds / Math.Max( seconds, 1e-6 ) ) ) );
                var operations = (long)batches * perBatch;
                using ( var process = Process.GetCurrentProcess() ) {
                  // Warm the measurement APIs before collecting any sample.
                  var ignoredCpu = process.TotalProcessorTime;
                  GC.GetAllocatedBytesForCurrentThread();
                  for ( int sample = 0; sample < Samples; ++sample ) {
                    fixture.Checksum = 0;
                    var cpuStart = process.TotalProcessorTime;
                    var allocatedStart = GC.GetAllocatedBytesForCurrentThread();
                    var start = Stopwatch.GetTimestamp();
                    batch( batches );
                    var elapsed = Stopwatch.GetTimestamp() - start;
                    var allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedStart;
                    var cpu = process.TotalProcessorTime - cpuStart;
                    var wallNs = elapsed * ( 1e9 / Stopwatch.Frequency ) / operations;
                    csv.WriteLine( FormattableString.Invariant(
                      $"{name},{count},{( heap ? "heap" : "transfer" )},{( cached ? "cached" : "rebuild" )},{( read ? "read" : "write" )},{repeats},{sample},{operations},{wallNs:F3},{cpu.TotalMilliseconds * 1e6 / operations:F3},{allocated / (double)operations:F3},{wallNs * perBatch / 1000:F3},{fixture.Checksum:R}" ) );
                    if ( read )
                      Assert.That( fixture.Checksum, Is.EqualTo( fixture.ExpectedSum * batches * repeats ).Within( Math.Abs( fixture.ExpectedSum * batches * repeats ) * 1e-9 + 1e-6 ) );
                  }
                }
                csv.Flush();
              }
            }
      }
    }

    // Deliberately retains the previous layout-capture algorithm for an
    // apples-to-apples comparison with the same mapping and native bindings.
    private sealed class RebuildingTransfer<T>
    {
      private readonly SignalMapping<T> m_mapping;
      private readonly byte[] m_buffer;

      public RebuildingTransfer( openplx.Marshalling marshalling, bool read )
      {
        var layout = SignalLayout.Capture( marshalling );
        m_mapping = new SignalMapping<T>( layout, read );
        m_buffer = new byte[ layout.BufferSize ];
      }

      public T Read( openplx.Marshalling marshalling )
      {
        var layout = SignalLayout.Capture( marshalling );
        marshalling.CopyBufferTo( m_buffer, 0 );
        return m_mapping.Read( m_buffer, layout );
      }

      public void Write( openplx.Marshalling marshalling, T value )
      {
        var layout = SignalLayout.Capture( marshalling );
        Array.Clear( m_buffer, 0, layout.BufferSize );
        m_mapping.Write( m_buffer, layout, value );
        marshalling.CopyBufferFrom( m_buffer, 0, layout.BufferSize );
      }
    }

    private sealed class Fixture<T> : IDisposable
    {
      private sealed class Channel
      {
        public Input Input;
        public Output Output;
        public T Value;
        public openplx.Marshalling ReadBuffer;
        public openplx.Marshalling WriteBuffer;
        public SignalTransfer<T> Reader;
        public SignalTransfer<T> Writer;
        public RebuildingTransfer<T> OldReader;
        public RebuildingTransfer<T> OldWriter;
      }

      private readonly List<IDisposable> m_owned = new List<IDisposable>();
      private readonly Channel[] m_channels;
      private readonly openplx.HeapControlInterface m_heap;
      private readonly Func<T, double> m_sum;
      private readonly Action<T> m_dispose;
      public double Checksum;
      public double ExpectedSum;

      public Fixture( int count, string signal, Func<int, T> value, Func<T, double> sum, Action<T> dispose )
      {
        m_sum = sum;
        m_dispose = dispose;
        try {
          Own( new agx.AutoInit() );
          var bundles = Own( new std.StringVector( new[] { Path.GetFullPath( "Assets/AGXUnity/OpenPLX" ) } ) );
          var context = Own( new openplx.Core.Api.OpenPlxContext( bundles ) );
          agxOpenPLXSWIG.register_bundles( context );
          var source = new StringBuilder( "PerformanceScene is Physics3D.System:\n  world is Physics3D.Interactions.MateConnector\n" );
          var motor = !signal.Contains( "3D" );
          for ( int i = 0; i < count; ++i ) {
            source.Append( $"  body_{i} is Physics3D.Bodies.RigidBody:\n    connector is Physics3D.Interactions.MateConnector\n" );
            if ( motor )
              source.Append( $"  hinge_{i} is Physics3D.Interactions.Hinge:\n    connectors: [world, body_{i}.connector]\n  motor_{i} is Physics3D.Interactions.RotationalVelocityMotor:\n    connectors: hinge_{i}.connectors\n" );
            var target = motor ? $"motor_{i}" : $"body_{i}";
            source.Append( $"  input_{i} is {signal}Input:\n    source: {target}\n  output_{i} is {signal}Output:\n    source: {target}\n" );
          }
          var root = Own( CoreSWIG.loadModelFromString( source.ToString(), "PerformanceScene", context ) );
          Assert.That( context.hasErrors(), Is.False );
          Assert.That( root, Is.Not.Null );
          var entries = Own( new std.StringReferenceLookup() );
          for ( int i = 0; i < count; ++i ) {
            agx.Referenced native;
            if ( motor )
              native = Own( Own( new agx.Hinge() ).getMotor1D() );
            else
              native = Own( new agx.RigidBody() );
            using ( var declaration = root.getObject( motor ? $"motor_{i}" : $"body_{i}" ) )
              entries.Add( new KeyValuePair<string, agx.Referenced>( declaration.getName(), native ) );
          }
          var mapper = Own( agxopenplx.AgxObjectMap.createPreMapped( entries, agxopenplx.AgxObjectMapMode.Name ) );
          var metadata = Own( new agxopenplx.AgxMetadata() );
          var dispatch = Own( new openplx.ControlDispatch() );
          agxOpenPLXSWIG.register_control_handlers( dispatch, mapper, metadata );
          var controls = Own( new openplx.ControlInterface( dispatch ) );
          controls.add_controls_from_object( root );
          controls.prepare_controls();
          using ( var inputs = controls.lookup_input_control_keys() )
          using ( var outputs = controls.lookup_output_control_keys() )
            Console.WriteLine( $"Registered controls: {inputs.Count} inputs, {outputs.Count} outputs ({count} explicit input/output pairs)." );
          m_heap = Own( new openplx.HeapControlInterface( controls ) );
          m_channels = new Channel[ count ];
          for ( int i = 0; i < count; ++i ) {
            var channel = m_channels[ i ] = new Channel {
              Input = Own( (Input)root.getObject( $"input_{i}" ) ), Output = Own( (Output)root.getObject( $"output_{i}" ) ), Value = value( i )
            };
            if ( channel.Value is IDisposable ownedValue )
              m_owned.Add( ownedValue );
            using ( var prepared = m_heap.prepare_write( channel.Input ) ) {
              channel.Writer = new SignalTransfer<T>( prepared, false );
              channel.OldWriter = new RebuildingTransfer<T>( prepared, false );
              channel.Writer.Write( prepared, channel.Value );
              Assert.That( m_heap.flush(), Is.True );
              channel.WriteBuffer = Own( prepared.detach_copy() );
            }
            using ( var prepared = m_heap.prepare_read( channel.Output ) ) {
              channel.Reader = new SignalTransfer<T>( prepared, true );
              channel.OldReader = new RebuildingTransfer<T>( prepared, true );
              channel.ReadBuffer = Own( prepared.detach_copy() );
              var actual = channel.Reader.Read( prepared );
              try {
                Assert.That( sum( actual ), Is.EqualTo( sum( channel.Value ) ).Within( 1e-6 ) );
                ExpectedSum += sum( actual );
              }
              finally { dispose?.Invoke( actual ); }
            }
          }
        }
        catch { Dispose(); throw; }
      }

      public Action<int> Batch( bool heap, bool cached, bool read, int repeats )
      {
        var readers = new Func<openplx.Marshalling, T>[ m_channels.Length ];
        var writers = new Action<openplx.Marshalling, T>[ m_channels.Length ];
        for ( int i = 0; i < m_channels.Length; ++i ) {
          readers[ i ] = cached ? (Func<openplx.Marshalling, T>)m_channels[ i ].Reader.Read : m_channels[ i ].OldReader.Read;
          writers[ i ] = cached ? (Action<openplx.Marshalling, T>)m_channels[ i ].Writer.Write : m_channels[ i ].OldWriter.Write;
        }
        return batches => {
          for ( int batch = 0; batch < batches; ++batch )
            for ( int i = 0; i < m_channels.Length; ++i )
              for ( int repeat = 0; repeat < repeats; ++repeat ) {
                var channel = m_channels[ i ];
                if ( heap ) {
                  lock ( m_heap ) {
                    using ( var prepared = read ? m_heap.prepare_read( channel.Output ) : m_heap.prepare_write( channel.Input ) ) {
                      if ( read )
                        Consume( readers[ i ]( prepared ) );
                      else {
                        writers[ i ]( prepared, channel.Value );
                        if ( !m_heap.flush() )
                          throw new InvalidOperationException( "Benchmark input flush failed." );
                      }
                    }
                  }
                }
                else if ( read )
                  Consume( readers[ i ]( channel.ReadBuffer ) );
                else
                  writers[ i ]( channel.WriteBuffer, channel.Value );
              }
        };
      }

      private void Consume( T value )
      {
        Checksum += m_sum( value );
        m_dispose?.Invoke( value );
      }

      private U Own<U>( U value ) where U : class, IDisposable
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
  }
}
