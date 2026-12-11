using AGXUnity;
using AGXUnity.Util;
using System;
using UnityEngine;

namespace AGXUnityTesting
{
  [DoNotGenerateCustomEditor]
  public class NativeSynchronizationTestComponent : ScriptComponent, INativeSynchronizer
  {
    [SerializeField]
    private float m_value = 0.0f;

    public float AppliedValue { get; private set; }
    public int SynchronizationCount { get; private set; }
    public Action OnSynchronize { get; set; }

    public void RequestSynchronization() => OnValidate();

    public void SynchronizeNative()
    {
      AppliedValue = m_value;
      ++SynchronizationCount;
      OnSynchronize?.Invoke();
    }
  }
}
