using AGXUnity;
using AGXUnity.IO.OpenPLX;
using System.Collections;
using System.Linq;
using UnityEngine;

namespace AGXUnityTesting.Runtime.Aux
{
  public sealed class SignalInterfaceTestDriver : MonoBehaviour
  {
    public Vector3 TargetLinearVelocity;
    public bool IsConnected => m_input != null;

    private InputWrapper<Vector3> m_input;

    private void OnEnable() => StartCoroutine( ConnectAfterStartup() );

    private IEnumerator ConnectAfterStartup()
    {
      yield return null;
      var signals = GetComponent<OpenPLXSignals>().GetInitialized<OpenPLXSignals>();
      var controls = signals.Interfaces.Single( value => value.Name == "controls" );
      m_input = new InputWrapper<Vector3>( controls.FindInput( "set_linear_velocity" ) );
      Simulation.Instance.StepCallbacks.PreStepForward += Write;
    }

    private void OnDisable()
    {
      StopAllCoroutines();
      if ( m_input != null && Simulation.HasInstance )
        Simulation.Instance.StepCallbacks.PreStepForward -= Write;
      m_input = null;
    }

    private void Write() => m_input.Write( TargetLinearVelocity );
  }
}
