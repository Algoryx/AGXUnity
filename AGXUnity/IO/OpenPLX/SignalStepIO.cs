using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using openplx;
using Array = System.Array;

namespace AGXUnity.IO.OpenPLX
{
  internal interface IStepOutput
  {
    void CaptureSnapshot( Marshalling marshalling );
    void InvalidateSnapshot( System.Exception error );
  }

  internal interface IStagedInput
  {
    bool IsArray { get; }
    void ResizeAndValidate( Marshalling layout, byte[] bytes, int size );
  }

  // Owned by one initialized signal root. All access is serialized on its heap.
  internal sealed class SignalStepIO : IDisposable
  {
    private const int InputPacketHeaderSize = 8;
    private const int InputPacketEntrySize = 12;

    private sealed class PendingInput
    {
      public byte[] Bytes = Array.Empty<byte>();
      public int Size;
      public IStagedInput Layout;
    }

    private readonly HeapControlInterface m_heap;
    private readonly std.UInt32Vector m_keys = new std.UInt32Vector();
    private readonly Dictionary<uint, List<WeakReference<IStepOutput>>> m_outputs = new Dictionary<uint, List<WeakReference<IStepOutput>>>();
    private readonly List<uint> m_unusedOutputs = new List<uint>();
    private readonly Dictionary<uint, PendingInput> m_inputs = new Dictionary<uint, PendingInput>();
    private readonly HashSet<uint> m_pending = new HashSet<uint>();
    private readonly HashSet<uint> m_remoteInputs = new HashSet<uint>();
    private readonly Dictionary<object, HashSet<uint>> m_remoteOwners = new Dictionary<object, HashSet<uint>>();
    private readonly object m_defaultRemoteOwner = new object();
    private readonly List<(DetachedControl Control, Marshalling Original, Marshalling View)> m_inputViews =
      new List<(DetachedControl, Marshalling, Marshalling)>();
    private byte[] m_inputPacket = Array.Empty<byte>();
    private readonly Action<uint, Marshalling> m_captureOutput;

    public SignalStepIO( HeapControlInterface heap )
    {
      m_heap = heap;
      m_captureOutput = CaptureOutput;
    }

    public void RegisterOutput( uint key, IStepOutput output )
    {
      if ( !m_outputs.TryGetValue( key, out var readers ) )
        m_outputs.Add( key, readers = new List<WeakReference<IStepOutput>>() );
      readers.Add( new WeakReference<IStepOutput>( output ) );
    }

    public void QueueInput<T>( uint key, SignalTransfer<T> transfer, T value )
    {
      AssertLocalInputAllowed( key );
      var size = transfer.Stage( value );
      if ( !m_inputs.TryGetValue( key, out var input ) )
        m_inputs.Add( key, input = new PendingInput() );
      if ( input.Bytes.Length < size )
        input.Bytes = new byte[ size ];
      transfer.CopyStagedBytes( input.Bytes, size );
      input.Size = size;
      input.Layout = transfer;
      m_pending.Add( key );
    }

    public void AssertLocalInputAllowed( uint key )
    {
      if ( m_remoteInputs.Contains( key ) )
        throw new InvalidOperationException( "The OpenPLX Click client owns this input. Disable the server before writing it locally." );
    }

    public void SetRemoteInputs( IEnumerable<uint> keys )
      => SetRemoteInputs( m_defaultRemoteOwner, keys );

    public void SetRemoteInputs( object owner, IEnumerable<uint> keys )
    {
      m_remoteOwners[ owner ] = new HashSet<uint>( keys );
      RebuildRemoteInputs();
    }

    private void RebuildRemoteInputs()
    {
      m_remoteInputs.Clear();
      foreach ( var keys in m_remoteOwners.Values )
        m_remoteInputs.UnionWith( keys );
      foreach ( var key in m_remoteInputs )
        CancelInput( key );
    }

    public void ReleaseRemoteInputs() => ReleaseRemoteInputs( m_defaultRemoteOwner );

    public void ReleaseRemoteInputs( object owner )
    {
      if ( m_remoteOwners.Remove( owner ) )
        RebuildRemoteInputs();
    }

    public void CancelInput( uint key )
    {
      if ( m_pending.Remove( key ) )
        m_inputs[ key ].Layout = null;
    }

    public void DispatchInputs()
    {
      lock ( m_heap ) {
        if ( m_pending.Count == 0 )
          return;
        try {
          m_keys.Clear();
          foreach ( var key in m_pending )
            m_keys.Add( key );
          using var controls = m_heap.get_control_interface();
          using var resolved = controls.resolve_input_keys( m_keys );
          DispatchInputPacket( controls, resolved );
        }
        finally {
          // Native dispatch can fail after applying some entries. Don't replay
          // any of the attempted commands automatically on a later step.
          foreach ( var key in m_pending )
            m_inputs[ key ].Layout = null;
          m_pending.Clear();
        }
      }
    }

    private void DispatchInputPacket( ControlInterface controls, std.UInt32Vector resolved )
    {
      // The bindings accept caller-owned packet storage but native marshalling
      // borrows its address. Install temporary views and restore the original
      // layouts before the managed packet is unpinned, even if dispatch fails.
      GCHandle pin = default;
      try {
        int count = resolved.Count;
        int size = checked( InputPacketHeaderSize + InputPacketEntrySize * count );
        for ( int i = 0; i < count; ++i )
          size = checked(size + InstallInputView( controls, resolved[ i ] ));
        var extent = controls.calculate_input_buffer_size( resolved );
        if ( extent != (uint)size )
          throw new InvalidOperationException( "OpenPLX returned an unexpected input packet size." );

        if ( m_inputPacket.Length < size )
          m_inputPacket = new byte[ size ];
        Array.Clear( m_inputPacket, 0, size );
        pin = GCHandle.Alloc( m_inputPacket, GCHandleType.Pinned );
        var pointer = new SWIGTYPE_p_unsigned_char( pin.AddrOfPinnedObject(), false );
        controls.prepare_input_buffer( m_keys, resolved, pointer, extent );
        foreach ( var key in m_pending ) {
          var input = m_inputs[key];
          using var view = controls.prepare_marshalling( key, pointer, extent );
          if ( view == null || view.get_buffer_size() != (uint)input.Size )
            throw new InvalidOperationException( $"OpenPLX could not prepare queued input {key}." );
          if ( input.Layout.IsArray && input.Size > 0 )
            BindNestedViews( view );
          view.CopyBufferFrom( input.Bytes, 0, input.Size );
        }
        if ( !controls.resolve_virtual_inputs( pointer, extent ) || !controls.dispatch_input_buffer( pointer, extent ) )
          throw new InvalidOperationException( "OpenPLX failed to dispatch the queued input batch." );
      }
      finally {
        foreach ( var input in m_inputViews ) {
          input.Control.set_marshalling( input.Original );
          input.View.Dispose();
          input.Original.Dispose();
          input.Control.Dispose();
        }
        m_inputViews.Clear();
        if ( pin.IsAllocated )
          pin.Free();
      }
    }

    private static void BindNestedViews( Marshalling view )
    {
      // The nested-view binding rebases children on the prepared parent's
      // storage. Sized writes need those views to point into this packet.
      var children = view.get_nested_map();
      try {
        foreach ( var child in children.Values )
          BindNestedViews( child );
      }
      finally {
        foreach ( var child in children.Values )
          child.Dispose();
      }
    }

    private int InstallInputView( ControlInterface controls, uint key )
    {
      var control = controls.lookup_detached_control( key );
      Marshalling original = null;
      Marshalling view = null;
      bool installed = false;
      try {
        original = control?.get_marshalling();
        if ( original == null || !control.is_input() )
          throw new InvalidOperationException( $"OpenPLX could not resolve the layout of input {key}." );
        view = new Marshalling();
        original.clone_into( view );
        if ( m_pending.Contains( key ) ) {
          var input = m_inputs[key];
          if ( input.Layout.IsArray && control.is_virtual() )
            throw new NotSupportedException( "Sized array writes require a non-virtual input." );
          input.Layout.ResizeAndValidate( view, input.Bytes, input.Size );
        }
        var size = checked( (int)view.get_buffer_size() );
        m_inputViews.Add( (control, original, view) );
        installed = true;
        control.set_marshalling( view );
        return size;
      }
      finally {
        if ( !installed ) {
          view?.Dispose();
          original?.Dispose();
          control?.Dispose();
        }
      }
    }

    public void CaptureOutputs()
    {
      lock ( m_heap ) {
        m_keys.Clear();
        foreach ( var output in m_outputs ) {
          var readers = output.Value;
          for ( int i = readers.Count - 1; i >= 0; --i )
            if ( !readers[ i ].TryGetTarget( out _ ) )
              readers.RemoveAt( i );
          if ( readers.Count == 0 )
            m_unusedOutputs.Add( output.Key );
          else
            m_keys.Add( output.Key );
        }
        foreach ( var key in m_unusedOutputs )
          m_outputs.Remove( key );
        m_unusedOutputs.Clear();
        if ( m_keys.Count == 0 )
          return;

        try {
          SignalOutputPacket.Read( m_heap, m_keys, m_captureOutput );
        }
        catch ( InvalidOperationException ) {
          // A failed native handler can fail the entire packet. Isolate it so
          // other outputs still get a snapshot for this step.
          foreach ( var output in m_outputs )
            CaptureOutputSeparately( output.Key );
        }
      }
    }

    private void CaptureOutputSeparately( uint key )
    {
      m_keys.Clear();
      m_keys.Add( key );
      try {
        SignalOutputPacket.Read( m_heap, m_keys, m_captureOutput );
      }
      catch ( InvalidOperationException error ) {
        foreach ( var reader in m_outputs[ key ] )
          if ( reader.TryGetTarget( out var output ) )
            output.InvalidateSnapshot( error );
      }
    }

    private void CaptureOutput( uint key, Marshalling marshalling )
    {
      foreach ( var reader in m_outputs[ key ] ) {
        if ( !reader.TryGetTarget( out var output ) )
          continue;
        try {
          output.CaptureSnapshot( marshalling );
        }
        catch ( System.Exception error ) {
          output.InvalidateSnapshot( error );
        }
      }
    }

    public void Dispose()
    {
      m_keys.Dispose();
      m_outputs.Clear();
      m_pending.Clear();
      m_remoteInputs.Clear();
      m_remoteOwners.Clear();
      m_inputs.Clear();
      m_inputPacket = Array.Empty<byte>();
    }
  }
}
