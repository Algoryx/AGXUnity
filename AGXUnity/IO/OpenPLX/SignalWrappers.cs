using openplx;
using System;
using UnityEngine;

using Marshalling = openplx.Marshalling;

namespace AGXUnity.IO.OpenPLX
{
  public enum ValueType
  {
    Integer,
    Real,
    Vec3,
    Vec2,
    Boolean,
    Ignored,
    Unknown
  }

  public static class SignalUtils
  {

    public static ValueType GetTypeEnum<U>() => GetTypeEnum( typeof( U ) );
    public static ValueType GetTypeEnum( System.Type type )
    {
      switch ( System.Type.GetTypeCode( type ) ) {
        case TypeCode.Byte: return ValueType.Integer;
        case TypeCode.SByte: return ValueType.Integer;
        case TypeCode.UInt16: return ValueType.Integer;
        case TypeCode.UInt32: return ValueType.Integer;
        case TypeCode.UInt64: return ValueType.Integer;
        case TypeCode.Int16: return ValueType.Integer;
        case TypeCode.Int32: return ValueType.Integer;
        case TypeCode.Int64: return ValueType.Integer;
        case TypeCode.Decimal: return ValueType.Real;
        case TypeCode.Double: return ValueType.Real;
        case TypeCode.Single: return ValueType.Real;
        case TypeCode.Boolean: return ValueType.Boolean;
        default: break;
      }

      if ( type == typeof( Vector3 )
        || type == typeof( agx.Vec3 )
        || type == typeof( agx.Vec3f )
        || type == typeof( openplx.Math.Vec3 ) )
        return ValueType.Vec3;

      if ( type == typeof( Vector2 )
        || type == typeof( agx.Vec2 )
        || type == typeof( agx.Vec2f )
        || type == typeof( openplx.Math.Vec2 ) )
        return ValueType.Vec2;

      return ValueType.Unknown;
    }

    public static ValueType GetOpenPLXTypeEnum( FieldType type )
    {
      switch ( type ) {
        case FieldType.Int: return ValueType.Integer;
        case FieldType.UInt: return ValueType.Integer;
        case FieldType.Bool: return ValueType.Boolean;
        case FieldType.Real: return ValueType.Real;
        default: return ValueType.Unknown;
      }
    }

    public static bool IsValueTypeCompatible<U>( FieldType typeCode, bool toCSType ) => IsValueTypeCompatible( typeof( U ), typeCode, toCSType );
    public static bool IsValueTypeCompatible( System.Type type, FieldType typeCode, bool toCSType )
    {
      var requestedType = GetTypeEnum(type);
      var endpointType = GetOpenPLXTypeEnum(typeCode);

      if ( requestedType == ValueType.Unknown || requestedType == ValueType.Ignored ) {
        Debug.LogWarning( $"The requested type {type.Name} is not supported" );
        return false;
      }

      if ( endpointType == ValueType.Unknown || endpointType == ValueType.Ignored ) {
        Debug.LogWarning( $"The endpoint value type ({typeCode}) is not handled" );
        return false;
      }

      if ( toCSType && requestedType == ValueType.Real )
        return endpointType == ValueType.Real || endpointType == ValueType.Integer;
      else if ( !toCSType && endpointType == ValueType.Real )
        return requestedType == ValueType.Real || requestedType == ValueType.Integer;

      return requestedType == endpointType;
    }
  }

  /// <summary>
  /// Reads a signal as a scalar, an object with matching public members, or an
  /// array of primitives/fixed-layout structs. Array payloads require exact types.
  /// </summary>
  public class OutputWrapper<T>
  {
    private readonly OutputSource m_output;
    private readonly SignalTransfer<T> m_transfer;
    private readonly HeapControlInterface m_heap;
    private readonly uint m_key;

    public OutputWrapper( OutputSource output )
    {
      m_output = output ?? throw new ArgumentNullException( nameof( output ) );
      if ( !output.IsValid || output.SignalRoot.HeapControlInterface == null )
        throw new ArgumentException( "The output must belong to initialized OpenPLX signals.", nameof( output ) );
      m_heap = output.SignalRoot.HeapControlInterface;
      lock ( m_heap ) {
        m_key = SignalControlLookup.OutputKey( m_heap, output.Native );
        using ( var marshalling = m_heap.read_from_key( m_key ) ) {
          m_transfer = new SignalTransfer<T>( marshalling, true, output.Name );
          m_transfer.CaptureSnapshot( marshalling );
        }
        output.SignalRoot.StepIO.RegisterOutput( m_key, m_transfer );
      }
    }

    /// <summary>Reads the latest simulation step snapshot, seeded with the current value at construction.</summary>
    public T Read()
    {
      lock ( m_heap )
        return IsValid() ? m_transfer.ReadSnapshot() : default;
    }

    /// <summary>Fetches a current native value without changing the simulation step snapshot.</summary>
    public T ReadImmediate()
    {
      lock ( m_heap ) {
        if ( !IsValid() )
          return default;
        using ( var marshalling = m_heap.read_from_key( m_key ) )
          return m_transfer.Read( marshalling );
      }
    }

    /// <summary>
    /// Copies the latest simulation step snapshot into an existing array and
    /// returns its element count. Unused destination elements are preserved.
    /// </summary>
    public int ReadInto( T destination )
    {
      lock ( m_heap )
        return IsValid() ? m_transfer.ReadSnapshotInto( destination ) : 0;
    }

    /// <summary>Fetches the current native array into the supplied destination.</summary>
    public int ReadIntoImmediate( T destination )
    {
      lock ( m_heap ) {
        if ( !IsValid() )
          return 0;
        using ( var marshalling = m_heap.read_from_key( m_key ) )
          return m_transfer.ReadInto( marshalling, destination );
      }
    }

    private bool IsValid()
    {
      if ( m_output.IsValid && ReferenceEquals( m_output.SignalRoot.HeapControlInterface, m_heap ) )
        return true;
      Debug.LogWarning( $"Read() called on OutputWrapper wrapping invalid Output '{m_output.Name}'. " +
                        "The Root may have been destroyed or its signals reinitialized. Create a new wrapper for initialized signals." );
      return false;
    }
  }

  /// <summary>Writes a signal using the same mapping rules as OutputWrapper.</summary>
  public class InputWrapper<T>
  {
    private readonly InputTarget m_input;
    private readonly SignalTransfer<T> m_transfer;
    private readonly HeapControlInterface m_heap;
    private readonly SignalArrayInput m_arrayInput;
    private readonly uint m_key;

    public InputWrapper( InputTarget input )
    {
      m_input = input ?? throw new ArgumentNullException( nameof( input ) );
      if ( !input.IsValid || input.SignalRoot.HeapControlInterface == null )
        throw new ArgumentException( "The input must belong to initialized OpenPLX signals.", nameof( input ) );
      m_heap = input.SignalRoot.HeapControlInterface;
      lock ( m_heap ) {
        if ( typeof( T ).IsArray )
          m_arrayInput = new SignalArrayInput( m_heap, input.Native.getUuid() );
        m_key = m_arrayInput?.Key ?? SignalControlLookup.InputKey( m_heap, input.Native );
        using ( var marshalling = m_heap.prepare_write( input.Native ) )
          m_transfer = new SignalTransfer<T>( marshalling, false, input.Name );
      }
    }

    /// <summary>Stages the value for the next simulation step. The latest value for an input wins.</summary>
    public void Write( T value )
    {
      lock ( m_heap ) {
        if ( IsValid() ) {
          m_input.SignalRoot.AssertLocalInputAllowed( m_key );
          m_input.SignalRoot.StepIO.QueueInput( m_key, m_transfer, value );
        }
      }
    }

    /// <summary>Applies the value now and replaces any queued value for this input.</summary>
    public void WriteImmediate( T value )
    {
      lock ( m_heap ) {
        if ( !IsValid() )
          return;
        m_input.SignalRoot.AssertLocalInputAllowed( m_key );
        // Sized preparation allocates heap-owned storage as well as adjusting
        // the marshalling metadata for the payload.
        using ( var marshalling = m_arrayInput != null ? m_arrayInput.Prepare( m_transfer.WriteCapacity( value ) ) :
                                                       m_heap.prepare_write( m_input.Native ) ) {
          m_transfer.Write( marshalling, value );
          if ( !m_heap.flush() )
            throw new InvalidOperationException( $"OpenPLX failed to flush input '{m_input.Name}'." );
        }
        m_input.SignalRoot.StepIO.CancelInput( m_key );
      }
    }

    private bool IsValid()
    {
      if ( !m_input.IsValid || !ReferenceEquals( m_input.SignalRoot.HeapControlInterface, m_heap ) ) {
        Debug.LogWarning( $"Write() called on InputWrapper wrapping invalid Input '{m_input.Name}'. " +
                          "The Root may have been destroyed or its signals reinitialized. Create a new wrapper for initialized signals." );
        return false;
      }
      return true;
    }
  }

  internal static class SignalControlLookup
  {
    public static uint InputKey( HeapControlInterface heap, openplx.Physics.Signals.Input input )
    {
      if ( input == null )
        throw new ArgumentNullException( nameof( input ) );
      using ( var controls = heap.get_control_interface() ) {
        var key = controls.lookup_control_key_from_uuid( input.getUuid() );
        if ( key == ControlInterface.INVALID_KEY )
          throw new InvalidOperationException( "The input is not registered with the OpenPLX control interface." );
        return key;
      }
    }

    public static uint OutputKey( HeapControlInterface heap, openplx.Physics.Signals.Output output )
    {
      if ( output == null )
        throw new ArgumentNullException( nameof( output ) );
      using ( var controls = heap.get_control_interface() ) {
        var key = controls.lookup_control_key_from_uuid( output.getUuid() );
        if ( key == ControlInterface.INVALID_KEY )
          throw new InvalidOperationException( "The output is not registered with the OpenPLX control interface." );
        return key;
      }
    }
  }

  // A binding belongs to one initialized heap. Keep only the relative name;
  // sized preparation still allocates/checks current storage on every write.
  internal sealed class SignalArrayInput
  {
    private readonly HeapControlInterface m_heap;
    public string Name { get; }
    public uint Key { get; }

    public SignalArrayInput( HeapControlInterface heap, string inputUuid )
    {
      m_heap = heap;
      using ( var controls = heap.get_control_interface() ) {
        Key = controls.lookup_control_key_from_uuid( inputUuid );
        using var input = controls.lookup_detached_control( Key );
        if ( input == null || !input.is_input() )
          throw new InvalidOperationException( "The input is not registered with the OpenPLX control interface." );
        Name = input.get_name();
      }
    }

    public Marshalling Prepare( int byteCapacity ) => m_heap.PrepareWrite( Name, byteCapacity );
  }

  internal class SignalTransfer<T> : IStepOutput, IStagedInput
  {
    private readonly SignalMapping<T> m_mapping;
    private readonly SignalLayout m_fixedLayout;
    private readonly string m_preparationFailure;
    private byte[] m_buffer = System.Array.Empty<byte>();
    private byte[] m_snapshot = System.Array.Empty<byte>();
    private SignalLayout m_snapshotLayout;
    private System.Exception m_snapshotError;

    public SignalTransfer( Marshalling marshalling, bool read, string signalName = null )
    {
      m_preparationFailure = $"OpenPLX could not prepare {( read ? "output" : "input" )} '{signalName ?? "<unknown>"}'. " +
                             "Verify that its control handler and source/output mappings are initialized. " +
                             "A null marshalling is a failed preparation, not an empty payload.";
      var layout = Capture( marshalling );
      m_mapping = new SignalMapping<T>( layout, read );
      // Non-array mappings reject any arrays in the native payload. Their
      // field metadata is fixed for this control's initialized lifetime.
      // Cache only managed metadata, never a marshalling or buffer pointer.
      if ( !typeof( T ).IsArray )
        m_fixedLayout = layout;
    }

    public int WriteCapacity( T value ) => m_mapping.WriteCapacity( value );

    internal int Stage( T value ) => m_mapping.StageWrite( value, ref m_buffer );

    internal void CopyStagedBytes( byte[] destination, int size ) =>
      System.Buffer.BlockCopy( m_buffer, 0, destination, 0, size );

    bool IStagedInput.IsArray => m_fixedLayout == null;

    void IStagedInput.ResizeAndValidate( Marshalling layout, byte[] bytes, int size )
    {
      if ( m_fixedLayout != null ) {
        if ( layout.get_buffer_size() != (uint)size )
          throw new InvalidOperationException( "The native input size changed after the wrapper was constructed." );
        return;
      }
      if ( layout.get_array_type() != FieldArrayType.None )
        throw new NotSupportedException( "Array inputs require a flexible array inside a scalar root layout." );
      layout.set_buffer_size( (uint)size );
      layout.calculate_nested_buffer_sizes();
      m_mapping.ValidateStagedArray( bytes, SignalLayout.Capture( layout ), size );
    }

    public T Read( Marshalling marshalling )
    {
      var layout = CaptureBuffer( marshalling );
      return m_mapping.Read( m_buffer, layout );
    }

    public int ReadInto( Marshalling marshalling, T destination )
    {
      var layout = CaptureBuffer( marshalling );
      return m_mapping.ReadInto( m_buffer, layout, destination );
    }

    public void CaptureSnapshot( Marshalling marshalling )
    {
      var layout = PreparedLayout( marshalling );
      EnsureCapacity( ref m_snapshot, layout.BufferSize );
      marshalling.CopyBufferTo( m_snapshot, 0 );
      m_snapshotLayout = layout;
      m_snapshotError = null;
    }

    void IStepOutput.InvalidateSnapshot( System.Exception error ) => m_snapshotError = error;

    internal T ReadSnapshot() => m_mapping.Read( m_snapshot, SnapshotLayout() );
    internal int ReadSnapshotInto( T destination ) => m_mapping.ReadInto( m_snapshot, SnapshotLayout(), destination );

    private SignalLayout SnapshotLayout()
    {
      if ( m_snapshotError != null )
        throw new InvalidOperationException( m_preparationFailure, m_snapshotError );
      return m_snapshotLayout ?? throw new InvalidOperationException( "No output snapshot has been captured." );
    }

    private SignalLayout CaptureBuffer( Marshalling marshalling )
    {
      var layout = Prepare( marshalling );
      marshalling.CopyBufferTo( m_buffer, 0 );
      return layout;
    }

    public void Write( Marshalling marshalling, T value )
    {
      var layout = Prepare( marshalling );
      System.Array.Clear( m_buffer, 0, layout.BufferSize );
      m_mapping.Write( m_buffer, layout, value );
      marshalling.CopyBufferFrom( m_buffer, 0, layout.BufferSize );
    }

    private SignalLayout Prepare( Marshalling marshalling )
    {
      var layout = PreparedLayout( marshalling );
      EnsureCapacity( ref m_buffer, layout.BufferSize );
      return layout;
    }

    private SignalLayout PreparedLayout( Marshalling marshalling )
    {
      if ( marshalling == null )
        throw new InvalidOperationException( m_preparationFailure );
      var layout = m_fixedLayout;
      if ( layout == null )
        layout = SignalLayout.Capture( marshalling );
      else if ( checked((int)marshalling.get_buffer_size()) != layout.BufferSize )
        throw new ArgumentException( "The prepared fixed signal payload size changed after the wrapper was constructed. " +
                                     "Recreate the wrapper if the control schema was reconfigured." );
      return layout;
    }

    private static void EnsureCapacity( ref byte[] buffer, int size )
    {
      if ( buffer.Length < size )
        buffer = new byte[ size ];
    }

    private SignalLayout Capture( Marshalling marshalling )
    {
      if ( marshalling == null )
        throw new InvalidOperationException( m_preparationFailure );
      return SignalLayout.Capture( marshalling );
    }
  }
}
