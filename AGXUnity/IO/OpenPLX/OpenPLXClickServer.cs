using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using NativeServer = openplx.Server;
using ServerModel = openplx.Control.Network.Server;
using Object = openplx.Core.Object;

namespace AGXUnity.IO.OpenPLX
{
  /// <summary>A single-client OpenPLX Control server owning the shared simulation's stepping.</summary>
  [DefaultExecutionOrder( -10000 )]
  [DisallowMultipleComponent]
  [AddComponentMenu( "AGXUnity/OpenPLX/Click Server" )]
  [HelpURL( "https://us.download.algoryx.se/AGXUnity/documentation/current/editor_interface.html#openplx" )]
  public class OpenPLXClickServer : ScriptComponent
  {
    public enum TransportType { Tcp, Udp, SharedMemory }
    public enum ServerStatus { Disabled, WaitingForClient, Connected, Error }

    [SerializeField] private TransportType m_transport = TransportType.Tcp;
    [SerializeField] private string m_address = "127.0.0.1";
    [SerializeField] private int m_port = 5555;
    [SerializeField] private string m_identifier = "agxunity-click";
    [SerializeField, Tooltip( "Path to a signal interface under the imported model. Empty exposes all inputs and enabled outputs." )]
    private string m_interfacePath = "";
    [SerializeField, HideInInspector, Tooltip( "Runtime control metadata JSON, refreshed after every server start, restart and recovery. Relative paths are resolved against Application.persistentDataPath." )]
    private string m_metadataFilePath = "server-controls.json";
    [SerializeField, HideInInspector] private bool m_synchronous = true;
    [SerializeField, HideInInspector] private bool m_waitForClient;

    public TransportType Transport { get => m_transport; set => m_transport = value; }
    public string Address { get => m_address; set => m_address = value; }
    public int Port { get => m_port; set => m_port = value; }
    public string Identifier { get => m_identifier; set => m_identifier = value; }
    [HideInInspector] public string MetadataFilePath { get => m_metadataFilePath; set => m_metadataFilePath = value ?? ""; }

    [HideInInspector]
    public string ResolvedMetadataFilePath
    {
      get
      {
        if ( string.IsNullOrWhiteSpace( m_metadataFilePath ) )
          throw new InvalidOperationException( "A Click server metadata file path is required." );
        return Path.GetFullPath( Path.IsPathRooted( m_metadataFilePath ) ? m_metadataFilePath :
                                 Path.Combine( Application.persistentDataPath, m_metadataFilePath ) );
      }
    }
    public string InterfacePath
    {
      get => m_interfacePath;
      set
      {
        m_interfacePath = value ?? "";
        if ( Application.isPlaying && isActiveAndEnabled && m_server == null && m_signals != null )
          ClaimConfiguredInputs( m_signals );
      }
    }

    [HideInInspector] public OpenPLXRoot Root => GetComponentInParent<OpenPLXRoot>();
    [HideInInspector] public ServerStatus Status { get; private set; } = ServerStatus.Disabled;
    [HideInInspector] public string LastError { get; private set; } = "";

    private NativeServer m_server;
    private openplx.ControlInterface m_controls;
    private OpenPLXSignals m_signals;

    // Registration does not initialize physics. It is also consulted by the
    // simulation's manual step entry point before ScriptComponent.Start runs.
    private static readonly HashSet<OpenPLXClickServer> s_active = new HashSet<OpenPLXClickServer>();
    private static bool s_discovered;

    [RuntimeInitializeOnLoadMethod( RuntimeInitializeLoadType.SubsystemRegistration )]
    private static void ResetRegistration()
    {
      foreach ( var server in s_active )
        if ( server != null ) ScriptComponent.OnInitialized -= server.OnComponentInitialized;
      s_active.Clear();
      s_discovered = false;
    }

    internal static bool HasSteppingAuthority
    {
      get
      {
        DiscoverServers();
        return s_active.Count != 0;
      }
    }

    internal static bool IsSoleOwner( OpenPLXClickServer server )
    {
      DiscoverServers();
      return s_active.Count == 1 && s_active.Contains( server );
    }

    private static void DiscoverServers()
    {
      if ( !s_discovered ) {
        s_discovered = true;
        foreach ( var server in UnityEngine.Object.FindObjectsOfType<OpenPLXClickServer>() )
          if ( server.isActiveAndEnabled )
            s_active.Add( server );
      }
      s_active.RemoveWhere( server => server == null || !server.isActiveAndEnabled );
    }

    protected override void OnEnable()
    {
      base.OnEnable();
      if ( !Application.isPlaying )
        return;
      s_active.Add( this );
      ScriptComponent.OnInitialized -= OnComponentInitialized;
      ScriptComponent.OnInitialized += OnComponentInitialized;
      Status = ServerStatus.WaitingForClient;
      if ( State == States.INITIALIZED )
        StartServer();
      else if ( Root != null )
        ClaimConfiguredInputs( Root.GetComponent<OpenPLXSignals>() );
    }

    private void OnComponentInitialized( ScriptComponent component )
    {
      if ( State != States.INITIALIZING && component is OpenPLXSignals signals && signals.Root == Root )
        ClaimConfiguredInputs( signals );
    }

    // Prepare ownership on Unity's main-thread lifecycle callbacks, including
    // explicit signal initialization in a user's Awake. No socket is opened.
    // Wrapper writes then need only their existing heap lock and managed keys.
    private void ClaimConfiguredInputs( OpenPLXSignals signals )
    {
      if ( signals == null || signals.State != States.INITIALIZED )
        return;
      try {
        using var model = CreateServerModel( signals.Root.Native, false );
        using var factory = new openplx.ServerFactory();
        using var controls = factory.prepareControlInterface( model, null, true );
        if ( m_signals != null && m_signals != signals )
          m_signals.ReleaseRemoteInputs( this );
        signals.ClaimRemoteInputs( this, controls );
        m_signals = signals;
      }
      catch ( System.Exception error ) { ReportFailure( error.Message ); }
    }

    protected override bool Initialize()
    {
      if ( Application.isPlaying && isActiveAndEnabled )
        StartServer();
      // Startup failures retain authority. Retry is an explicit inspector/API action.
      return true;
    }

    /// <summary>Retries a failed startup without resetting the simulated model.</summary>
    public void RetryServer()
    {
      if ( !Application.isPlaying || !isActiveAndEnabled )
        throw new InvalidOperationException( "Enable the server in Play Mode before retrying." );
      if ( State == States.INITIALIZED )
        StartServer();
      else if ( GetInitialized<OpenPLXClickServer>() == null )
        ReportFailure( "AGX could not initialize the Click server. Check the native runtime and license configuration." );
    }

    private void StartServer()
    {
      ReleaseNativeResources( false );
      LastError = "";
      try {
        if ( !IsSoleOwner( this ) )
          throw new InvalidOperationException( "Only one enabled Click server may control an AGX simulation." );
        if ( !m_synchronous )
          throw new NotSupportedException( "The OpenPLX Control module does not support asynchronous servers." );
        if ( Root == null )
          throw new InvalidOperationException( "A Click server must be under an imported OpenPLX model." );
        var signals = Root.GetComponent<OpenPLXSignals>();
        if ( m_signals != null && m_signals != signals )
          m_signals.ReleaseRemoteInputs( this );
        m_signals = signals;
        if ( m_signals == null || m_signals.GetInitialized() == null )
          throw new InvalidOperationException( "The model's OpenPLX signals could not be initialized." );
        using var model = CreateServerModel( Root.Native );
        using var factory = new openplx.ServerFactory();
        m_controls = factory.prepareControlInterface( model, m_signals.ControlDispatch, true );
        m_signals.ClaimRemoteInputs( this, m_controls );
        m_server = factory.createPreparedServer( model, m_controls );
        if ( m_server == null || m_server.state() == openplx.ControlProtocolState.Error )
          throw new InvalidOperationException( "OpenPLX could not start the Click server transport." );
        var metadataPath = ResolvedMetadataFilePath;
        try {
          WriteMetadataFile( metadataPath, m_server.json_handshake() );
        }
        catch ( System.Exception error ) {
          throw new IOException( $"Could not write Click server metadata to '{metadataPath}': {error.Message}", error );
        }
        Status = ServerStatus.WaitingForClient;
      }
      catch ( System.Exception error ) {
        ReleaseNativeResources( false );
        ReportFailure( error.Message );
      }
    }

    private void Update()
    {
      if ( !Application.isPlaying || !isActiveAndEnabled )
        return;
      if ( State != States.INITIALIZED ) {
        if ( Status != ServerStatus.Error )
          ReportFailure( "AGX could not initialize the Click server. Check the native runtime and license configuration." );
        return;
      }
      if ( !IsSoleOwner( this ) ) {
        if ( Status != ServerStatus.Error || m_server != null ) {
          ReleaseNativeResources();
          ReportFailure( "Only one enabled Click server may control an AGX simulation. Disable the competing server, then retry." );
        }
        return;
      }
      if ( m_server == null )
        return;
      if ( m_signals == null || m_signals.HeapControlInterface == null || Root != m_signals.Root ) {
        ReportFailure( "The Click server's model signals changed, were destroyed or are uninitialized. Physics remains paused; restart the server after fixing its model." );
        ReleaseNativeResources( false );
        return;
      }
      try {
        if ( m_server.state() != openplx.ControlProtocolState.Connected ) {
          if ( m_server.state() == openplx.ControlProtocolState.Disconnected && string.IsNullOrEmpty( LastError ) )
            Status = ServerStatus.WaitingForClient;
          if ( m_server.poll_connect() ) {
            Status = ServerStatus.Connected;
            LastError = "";
          }
          else if ( m_server.state() == openplx.ControlProtocolState.Error )
            RecoverConnection();
          return;
        }
        bool step;
        lock ( m_signals.HeapControlInterface ) {
          using var exchange = m_server.poll_read_write();
          if ( exchange.status == openplx.SocketPollResult.Error ) {
            RecoverConnection();
            return;
          }
          step = exchange.status == openplx.SocketPollResult.Complete && exchange.step;
        }
        if ( step )
          Simulation.Instance.DoRemoteStep( this );
      }
      catch ( System.Exception error ) {
        ReportFailure( error.Message );
        // An exception may be a handler/physics error. Do not retry it every frame.
        ReleaseNativeResources( false );
      }
    }

    private void RecoverConnection()
    {
      var message = $"OpenPLX Click exchange failed ({m_server.error_code()}). Physics remains paused; restarting the server and refreshing its metadata file for a replacement client.";
      ReportFailure( message );
      // Native protocol Error states are terminal. Recreate only the transport
      // and controls, retaining the imported physics model and input ownership.
      StartServer();
      if ( m_server != null ) {
        Status = ServerStatus.Error;
        LastError = message;
      }
    }

    private void ReportFailure( string message )
    {
      Status = ServerStatus.Error;
      LastError = message;
      Debug.LogError( message, this );
    }

    protected override void OnDisable()
    {
      ScriptComponent.OnInitialized -= OnComponentInitialized;
      s_active.Remove( this );
      ReleaseNativeResources();
      Status = ServerStatus.Disabled;
      base.OnDisable();
    }

    protected override void OnDestroy()
    {
      ScriptComponent.OnInitialized -= OnComponentInitialized;
      s_active.Remove( this );
      ReleaseNativeResources();
      base.OnDestroy();
    }

    protected override void OnApplicationQuit()
    {
      ScriptComponent.OnInitialized -= OnComponentInitialized;
      ReleaseNativeResources();
      base.OnApplicationQuit();
    }

    private void ReleaseNativeResources( bool releaseInputs = true )
    {
      m_server?.Dispose();
      m_server = null;
      if ( releaseInputs ) {
        m_signals?.ReleaseRemoteInputs( this );
        m_signals = null;
      }
      m_controls?.Dispose();
      m_controls = null;
    }

    /// <summary>Returns the native OpenPLX JSON; Edit Mode does not listen or initialize physics.</summary>
    public string ExportJson()
    {
      NativeHandler.Instance.MakeMainThread();
      if ( Application.isPlaying && m_server != null )
        return m_server.json_handshake();
      if ( Root == null )
        throw new InvalidOperationException( "A Click server must be under an imported OpenPLX model." );
      var importer = new OpenPLXImporter();
      importer.ErrorReporter = error => throw new InvalidOperationException( error.getMessage( true ) );
      using var parsed = importer.ParseOpenPLXSource( Root.OpenPLXFile,
                                                    string.IsNullOrEmpty( Root.OpenPLXModelName ) ? null : Root.OpenPLXModelName );
      if ( parsed == null )
        throw new InvalidOperationException( "The OpenPLX model could not be parsed for metadata export." );
      return ExportJson( parsed );
    }

    internal string ExportJson( Object root )
    {
      using var model = CreateServerModel( root, false );
      using var factory = new openplx.ServerFactory();
      using var controls = factory.prepareControlInterface( model, null, true );
      return controls.to_json();
    }

    public void ExportJson( string path ) => WriteMetadataFile( path, ExportJson() );

    internal static void WriteMetadataFile( string path, string json )
    {
      path = Path.GetFullPath( path );
      if ( Directory.Exists( path ) )
        throw new IOException( "The metadata destination is a directory; select a JSON file path." );
      var directory = Path.GetDirectoryName( path );
      Directory.CreateDirectory( directory );
      var temporaryPath = Path.Combine( directory, "." + Path.GetFileName( path ) + "." + Guid.NewGuid().ToString( "N" ) + ".tmp" );
      try {
        File.WriteAllText( temporaryPath, json );
        // Publish the native JSON in one operation; readers see either complete version.
        if ( File.Exists( path ) )
          File.Replace( temporaryPath, path, null );
        else
          File.Move( temporaryPath, path );
      }
      finally {
        if ( File.Exists( temporaryPath ) )
          File.Delete( temporaryPath );
      }
    }

    internal ServerModel CreateServerModel( Object root, bool validateEndpoint = true )
    {
      if ( root == null )
        throw new ArgumentNullException( nameof( root ) );
      if ( validateEndpoint && m_transport != TransportType.SharedMemory && ( m_port < 0 || m_port > ushort.MaxValue ) )
        throw new ArgumentOutOfRangeException( nameof( Port ), "Port must be between 0 and 65535." );
      ServerModel model;
      switch ( m_transport ) {
        case TransportType.Tcp: model = new openplx.Control.Network.TcpServer(); break;
        case TransportType.Udp: model = new openplx.Control.Network.UdpServer(); break;
        case TransportType.SharedMemory: model = new openplx.Control.Network.MemoryMappedServer(); break;
        default: throw new ArgumentOutOfRangeException( nameof( Transport ) );
      }
      try {
        model.setDynamic( "enabled", new openplx.Core.Any( true ) );
        model.setDynamic( "synchronous", new openplx.Core.Any( m_synchronous ) );
        model.setDynamic( "wait_for_client", new openplx.Core.Any( m_waitForClient ) );
        if ( m_transport == TransportType.SharedMemory ) {
          if ( validateEndpoint && string.IsNullOrWhiteSpace( m_identifier ) )
            throw new InvalidOperationException( "The shared-memory identifier is empty." );
          model.setDynamic( "identifier", new openplx.Core.Any( m_identifier ) );
        }
        else {
          model.setDynamic( "address", new openplx.Core.Any( m_address ?? "" ) );
          model.setDynamic( "port", new openplx.Core.Any( (long)m_port ) );
        }
        if ( string.IsNullOrWhiteSpace( m_interfacePath ) )
          model.setDynamic( "interface", openplx.Core.Any.fromObject( root ) );
        else {
          using var selection = root.getObject( m_interfacePath );
          if ( selection is not openplx.Physics.Signals.SignalInterface && selection is not openplx.Control.OrderedInterface && selection is not openplx.Physics.System )
            throw new InvalidOperationException( $"'{m_interfacePath}' is not a signal interface or system under the imported model." );
          model.setDynamic( "interface", openplx.Core.Any.fromObject( selection ) );
        }
        return model;
      }
      catch { model.Dispose(); throw; }
    }

    internal void ImportSettings( ServerModel model, Object root )
    {
      m_synchronous = model.synchronous();
      m_waitForClient = model.wait_for_client();
      if ( model is openplx.Control.Network.TcpServer tcp ) {
        m_transport = TransportType.Tcp;
        m_address = tcp.address();
        m_port = checked((int)tcp.port());
      }
      else if ( model is openplx.Control.Network.UdpServer udp ) {
        m_transport = TransportType.Udp;
        m_address = udp.address();
        m_port = checked((int)udp.port());
      }
      else if ( model is openplx.Control.Network.MemoryMappedServer mmap ) {
        m_transport = TransportType.SharedMemory;
        m_identifier = mmap.identifier();
      }
      else
        throw new NotSupportedException( $"Unsupported OpenPLX server '{model.getName()}'." );
      using var selection = model.getDynamic( "interface" );
      using var selected = selection.isObject() ? selection.asObject() : null;
      if ( selected == null )
        throw new InvalidOperationException( "The imported server has no control interface." );
      var rootName = root.getName();
      var selectedName = selected.getName();
      if ( selectedName == rootName )
        m_interfacePath = "";
      else if ( selectedName.StartsWith( rootName + ".", StringComparison.Ordinal ) )
        m_interfacePath = selectedName.Substring( rootName.Length + 1 );
      else
        throw new InvalidOperationException( "The server's control interface must belong to its imported model." );
      enabled = model.enabled();
    }
  }
}
