using System;
using System.Collections.Generic;
using Output = openplx.Physics.Signals.Output;

namespace AGXUnity.IO.OpenPLX
{
  /// <summary>
  /// Explicitly captures fixed-size outputs together. Refresh fetches native
  /// values; snapshot Read calls use managed copies until the next refresh.
  /// Dispose the batch when finished. Array payloads are not supported.
  /// </summary>
  public sealed class OutputReadBatch : IDisposable
  {
    private interface IEntry
    {
      void Capture( openplx.Marshalling marshalling );
    }

    private sealed class Entry<T> : IEntry
    {
      private readonly OutputReadBatch m_batch;
      private readonly SignalTransfer<T> m_transfer;

      public Entry( OutputReadBatch batch, openplx.Marshalling marshalling, string name )
      {
        m_batch = batch;
        m_transfer = new SignalTransfer<T>( marshalling, true, name );
      }

      public void Capture( openplx.Marshalling marshalling ) => m_transfer.CaptureSnapshot( marshalling );
      public T Read() => m_batch.Read( m_transfer );
    }

    private readonly OpenPLXSignals m_root;
    private readonly openplx.HeapControlInterface m_heap;
    private readonly std.UInt32Vector m_keys = new std.UInt32Vector();
    private readonly Dictionary<uint, List<IEntry>> m_entries = new Dictionary<uint, List<IEntry>>();
    private readonly Action<uint, openplx.Marshalling> m_capture;
    private bool m_hasSnapshot;
    private bool m_disposed;

    public OutputReadBatch( OpenPLXSignals signals ) : this( InitializedHeap( signals ) )
    {
      m_root = signals;
    }

    internal OutputReadBatch( openplx.HeapControlInterface heap )
    {
      m_heap = heap ?? throw new ArgumentNullException( nameof( heap ) );
      m_capture = Capture;
    }

    private static openplx.HeapControlInterface InitializedHeap( OpenPLXSignals signals )
    {
      if ( signals == null )
        throw new ArgumentNullException( nameof( signals ) );
      return signals.HeapControlInterface ?? throw new ArgumentException( "The OpenPLX signals must be initialized.", nameof( signals ) );
    }

    /// <summary>
    /// Adds an output from this batch's initialized signal root. Adding a member
    /// requires another Refresh before any snapshot can be read.
    /// </summary>
    public OutputSnapshot<T> Add<T>( OutputSource output )
    {
      lock ( m_heap ) {
        CheckValid();
        if ( output == null )
          throw new ArgumentNullException( nameof( output ) );
        if ( !output.IsValid || !ReferenceEquals( output.SignalRoot.HeapControlInterface, m_heap ) )
          throw new ArgumentException( "The output must belong to the batch's initialized OpenPLX signals.", nameof( output ) );
        return Add<T>( output.Native, output.Name );
      }
    }

    internal OutputSnapshot<T> Add<T>( Output output, string name )
    {
      lock ( m_heap ) {
        CheckValid();
        if ( typeof( T ).IsArray )
          throw new NotSupportedException( "Output read batches currently support only fixed-size payloads." );
        var key = SignalControlLookup.OutputKey( m_heap, output );
        Entry<T> entry;
        using ( var prepared = m_heap.read_from_key( key ) )
          entry = new Entry<T>( this, prepared, name );
        if ( !m_entries.TryGetValue( key, out var group ) ) {
          group = new List<IEntry>();
          m_entries.Add( key, group );
          // Aliases must not add duplicate requested keys to the native buffer.
          m_keys.Add( key );
        }
        group.Add( entry );
        m_hasSnapshot = false;
        return new OutputSnapshot<T>( entry.Read );
      }
    }

    /// <summary>
    /// Fetches all selected outputs in one native batch and copies their bytes.
    /// A failed refresh invalidates the snapshot until a successful refresh.
    /// Ordinary reads and writes may safely occur between refreshes.
    /// </summary>
    public void Refresh()
    {
      lock ( m_heap ) {
        CheckValid();
        m_hasSnapshot = false;
        if ( m_entries.Count == 0 )
          throw new InvalidOperationException( "Add at least one output before refreshing the batch." );
        SignalOutputPacket.Read( m_heap, m_keys, m_capture );
        m_hasSnapshot = true;
      }
    }

    private void Capture( uint key, openplx.Marshalling marshalling )
    {
      foreach ( var entry in m_entries[ key ] )
        entry.Capture( marshalling );
    }

    private T Read<T>( SignalTransfer<T> transfer )
    {
      lock ( m_heap ) {
        CheckValid();
        if ( !m_hasSnapshot )
          throw new InvalidOperationException( "Refresh the output read batch before reading its snapshots." );
        return transfer.ReadSnapshot();
      }
    }

    private void CheckValid()
    {
      if ( m_disposed )
        throw new ObjectDisposedException( nameof( OutputReadBatch ) );
      if ( !ReferenceEquals( m_root, null ) &&
           ( m_root == null || !ReferenceEquals( m_root.HeapControlInterface, m_heap ) ) )
        throw new InvalidOperationException( "The batch's OpenPLX signals were destroyed or reinitialized. Create a new batch." );
    }

    public void Dispose()
    {
      lock ( m_heap ) {
        if ( m_disposed )
          return;
        m_disposed = true;
        m_hasSnapshot = false;
        m_keys.Dispose();
        m_entries.Clear();
      }
    }
  }

  /// <summary>
  /// A typed view of an output captured by OutputReadBatch.Refresh. Read does
  /// not fetch native data. Returned objects are independent; callers own and
  /// must dispose disposable results, as with OutputWrapper.Read.
  /// </summary>
  public sealed class OutputSnapshot<T>
  {
    private readonly Func<T> m_read;

    internal OutputSnapshot( Func<T> read ) => m_read = read;
    public T Read() => m_read();
  }

  internal static class SignalOutputPacket
  {
    public static void Read( openplx.HeapControlInterface heap, std.UInt32Vector keys, Action<uint, openplx.Marshalling> capture )
    {
      // Other users of the heap can replace its read-buffer header between
      // calls. Prepare it here and copy each payload before releasing the heap.
      using var controls = heap.get_control_interface();
      using var buffer = heap.read_multiple( keys );
      var pointer = buffer?.buffer_p;
      var size = buffer?.size ?? 0;
      if ( pointer == null || size == 0 )
        throw new InvalidOperationException( "OpenPLX failed to prepare the output read batch." );
      int count = keys.Count;
      for ( int i = 0; i < count; ++i ) {
        var key = keys[i];
        using var prepared = controls.prepare_marshalling( key, pointer, size );
        capture( key, prepared );
      }
    }
  }
}
