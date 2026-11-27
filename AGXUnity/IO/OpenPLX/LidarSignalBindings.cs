using System;
using System.Collections.Generic;
using LidarOutput = openplx.Sensors.Signals.LidarOutput;

namespace AGXUnity.IO.OpenPLX
{
  internal sealed class LidarSignalBindings : IDisposable
  {
    private readonly agxopenplx.OpenPlxSensorsMapper m_mapper;
    private readonly Dictionary<string, Binding> m_bindings = new Dictionary<string, Binding>();
    private bool m_disposed;

    public LidarSignalBindings( agxopenplx.AgxMetadata metadata )
    {
      if ( metadata == null )
        throw new ArgumentNullException( nameof( metadata ) );
      using ( var reporter = new openplx.ErrorReporter() )
        m_mapper = new agxopenplx.OpenPlxSensorsMapper( reporter, metadata );
    }

    public int Count => m_bindings.Count;

    public agxSensor.RtOutput Register( LidarOutput definition, agxSensor.Lidar sensor, uint outputId )
    {
      if ( m_disposed )
        throw new ObjectDisposedException( nameof( LidarSignalBindings ) );
      if ( definition == null )
        throw new ArgumentNullException( nameof( definition ) );
      if ( sensor == null || agxSensor.Lidar.getCPtr( sensor ).Handle == IntPtr.Zero )
        throw new ArgumentException( "The lidar must have an initialized native sensor.", nameof( sensor ) );
      var uuid = definition.getUuid();
      if ( string.IsNullOrEmpty( uuid ) )
        throw new ArgumentException( "The lidar output must have an OpenPLX UUID.", nameof( definition ) );
      if ( m_bindings.TryGetValue( uuid, out var existing ) ) {
        if ( existing.Sensor != sensor )
          throw new InvalidOperationException( $"Lidar output '{definition.getName()}' is already bound to another sensor." );
        return existing.Output;
      }

      var binding = new Binding( m_mapper, definition, sensor, outputId );
      m_bindings.Add( uuid, binding );
      return binding.Output;
    }

    public void Dispose()
    {
      if ( m_disposed )
        return;
      m_disposed = true;
      List<Exception> errors = null;
      foreach ( var binding in m_bindings.Values ) {
        try { binding.Dispose(); }
        catch ( Exception exception ) {
          if ( errors == null )
            errors = new List<Exception>();
          errors.Add( exception );
        }
      }
      m_bindings.Clear();
      m_mapper.Dispose();
      if ( errors != null )
        throw new AggregateException( "Failed to release OpenPLX lidar output bindings.", errors );
    }

    private sealed class Binding : IDisposable
    {
      private readonly agxopenplx.OpenPlxSensorsMapper m_mapper;
      private readonly LidarOutput m_definition;
      private readonly uint m_outputId;
      private bool m_disposed;

      public agxSensor.Lidar Sensor { get; }
      public agxSensor.RtOutput Output { get; }

      public Binding( agxopenplx.OpenPlxSensorsMapper mapper, LidarOutput definition, agxSensor.Lidar sensor,
                      uint outputId )
      {
        m_mapper = mapper;
        m_definition = definition;
        m_outputId = outputId;
        // Keep the sensor alive if Unity destroys the component before the signal root.
        Sensor = new agxSensor.Lidar( agxSensor.Lidar.getCPtr( sensor ).Handle, true );
        try {
          Output = m_mapper.mapLidarSignalOutput( Sensor, definition, outputId );
          if ( Output == null )
            throw new InvalidOperationException( $"Could not map lidar output '{definition.getName()}' with ID {outputId}." );
        }
        catch {
          Sensor.Dispose();
          throw;
        }
      }

      public void Dispose()
      {
        if ( m_disposed )
          return;
        m_disposed = true;
        try {
          if ( !m_mapper.unmapLidarSignalOutput( Sensor, m_definition, m_outputId, Output ) )
            throw new InvalidOperationException( $"Could not unmap lidar output '{m_definition.getName()}' with ID {m_outputId}." );
        }
        finally {
          Output.Dispose();
          Sensor.Dispose();
        }
      }
    }
  }
}
