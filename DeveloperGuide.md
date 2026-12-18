# AGXUnity developer guide

This guide covers component implementation, editor integration, rendering, import support, testing, and documentation. Follow the code style defined in [.editorconfig](.editorconfig).

## Creating components

All AGXUnity components should inherit from `ScriptComponent`. It coordinates initialization of native objects and their dependencies, property synchronization, and component lifecycle state.

### Native initialization and dependencies

Create native objects in `Initialize()` rather than implementing Unity's `Awake()` or `Start()` methods. `ScriptComponent` normally initializes during `Start()`, but another component can request initialization earlier through `GetInitialized<T>()`.

Use these methods when working with native dependencies:

- `Initialize()` creates the component's internal and native objects and returns `true` on success.
- `GetInitialized<T>()` returns the component after successful initialization, or `null` if initialization fails. Use it before accessing another component's native object.
- `GameObject.GetInitializedComponent<T>()`, from `AGXUnity.Utils`, finds and initializes a component on a GameObject. It also returns `null` if the component is missing.

For example, the following initialization excerpt creates a native lock joint between two GameObjects containing rigid bodies. The owning component stores the GameObjects and `m_lock` in fields.

```csharp
protected override bool Initialize()
{
  AGXUnity.RigidBody rb1 = m_gameObject1.GetInitializedComponent<AGXUnity.RigidBody>();
  AGXUnity.RigidBody rb2 = m_gameObject2.GetInitializedComponent<AGXUnity.RigidBody>();
  if ( rb1 == null || rb2 == null ) {
    Debug.LogError( "Both GameObjects must have an initialized RigidBody.", this );
    return false;
  }

  m_lock = new agx.LockJoint( rb1.Native, rb2.Native );
  GetSimulation().add( m_lock );

  return base.Initialize();
}
```

Once initialization succeeds, subsequent calls to `GetInitialized<T>()` return the initialized component without calling `Initialize()` again. An initialization attempt that returns `false` mean that the component failed to initialize (usually due to invalid configuration). Using a component which has failed to initialize is not supported.

For new components, explicitly synchronize the stored configuration after creating native objects. `ScriptComponent` also runs the legacy property synchronizer after successful initialization, but new components should use the workflow described in [Properties and synchronization](#properties-and-synchronization).

### Enable, disable, and destruction

Implement `OnEnable()` and `OnDisable()` so that the component's native behavior follows its enabled state. Prefer enabling and disabling the native representation where possible. Otherwise, remove it from the simulation when disabled and add it again when enabled.

Handle callbacks that occur before native initialization, and ensure the native object respects the component's current enabled state when it is first created. If a component cannot support disabling, document the reason in code and notify the user of the limitation.

In `OnDestroy()`, remove native objects from the simulation, unregister callbacks and listeners, and release owned resources. Cleanup must also work after partial initialization and during simulation teardown. Check whether the simulation still exists before accessing it, and call `base.OnDestroy()` so that `ScriptComponent` can perform its own cleanup. The lock-joint example above also needs these enable/disable and destruction implementations.

### Parent components and subcomponents

When a component naturally separates into a parent and subcomponents, use the `Subcomponent<,>` base class to handle synchronization between them. If the parent stores subcomponents in a list, use `SubcomponentList<,>` to manage that collection.

## Properties and synchronization

### Recommended workflow for new components

Use the explicit synchronization workflow implemented by [CameraSensor](AGXUnity/Sensor/CameraSensor.cs) for new components. Keep persistent configuration in Unity-serialized managed fields and implement `AGXUnity.Util.INativeSynchronizer` on the component.

1. Expose configuration through public properties. Use `PropertyUtil.Assign( ref field, value, this )` in setters, validating the value as needed. This stores changed values and immediately calls `SynchronizeNative()`. Scripts should use these properties.
2. Implement `SynchronizeNative()` to normalize the serialized configuration and apply it to any existing native objects. It must also work before initialization, including in edit mode. Create the component's initial native representation in `Initialize()`. Once the parent is initialized, synchronization can create or replace owned native subcomponents when configuration changes, as the camera's collection reconciliation does.
3. Explicitly call `SynchronizeNative()` after creating native objects in `Initialize()`. `PropertyUtil.Assign` skips equal values, so assigning a property its existing value is not a way to initialize or resynchronize native state.
4. Let the inherited `ScriptComponent.OnValidate()` queue Inspector changes for synchronization. If overriding `OnValidate()`, call `base.OnValidate()` and avoid Unity or native API calls there: Unity can invoke it off the main thread.
5. Keep configuration updates in the synchronization methods. Use update and simulation callbacks for behavior that changes with time, such as autofocus, rather than polling every configuration field for changes.

Unity's Inspector writes serialized fields directly, bypassing property setters. For this reason, synchronization must validate the fields too. `ScriptComponent.SynchronizePendingNativeChanges()` drains the queued changes on the main thread before editor updates and before simulation step callbacks. In play mode it waits until the component has initialized successfully.

For example, these members belong to a component implementing `INativeSynchronizer` that owns a native rigid body in `m_native`:

```csharp
[SerializeField]
[Tooltip( "Mass of the rigid body in kilograms. Must be positive." )]
private float m_mass = 1.0f;

/// <summary>
/// Gets or sets the rigid body's mass in kilograms, clamped to at least 0.001 kg.
/// </summary>
public float Mass
{
  get => m_mass;
  set => PropertyUtil.Assign( ref m_mass, Mathf.Max( 0.001f, value ), this );
}

public void SynchronizeNative()
{
  m_mass = Mathf.Max( 0.001f, m_mass );
  m_native?.getMassProperties().setMass( m_mass );
}
```

For nested configuration, use `Subcomponent<ParentT, NativeT>`. Create the native object in `InitializeNative()` and normalize and apply configuration in `NativeSync()`. The parent calls `InitializeOrSynchronize( this )` during initialization; this binds the parent, creates missing native state, and explicitly synchronizes it. Use `Bind( this )` when configuration needs its parent before native initialization, and call `Disconnect()` when removing or destroying an owned subcomponent. Implement `DisposeNative()` to release its resources.

For collections, use `SubcomponentList<,>` and subscribe to `OnChange` so additions, removals, and reordering reconcile native state immediately. Inspector edits still arrive through the parent's deferred synchronization. Unsubscribe during destruction. See the camera's lens, photodetector, illuminators, and outputs for examples.

### Legacy property synchronization

`AGXUnity.Utils.PropertySynchronizer` belongs to the old synchronization system. Maintain it where existing components depend on it; use the explicit workflow above for new components.

The legacy synchronizer uses reflection to pair backing fields with public setters. For example, `m_mass` matches `Mass` and `m_myVectorValue` matches `MyVectorValue`. After initialization it effectively performs `component.Mass = component.m_mass`. Setters used by this legacy mechanism must apply the stored value even when the managed value has not changed. This requirement does not apply to the equality-skipping setters in the recommended workflow, which initializes native state through explicit synchronization.

## Code comments and API documentation

Document non-trivial code with comments that explain its purpose, assumptions, and reasoning. In particular, explain coordinate conversions, ownership and native lifetimes, callback ordering, and workarounds where the reason is not apparent from the code. Keep comments accurate as the implementation changes.

Annotate fields exposed in the Inspector with Unity's `[Tooltip( "..." )]` attribute. Describe what the field controls, its units, valid range, and any special values or dependencies that affect how it is used.

Document public properties with `///` XML documentation comments, including a `<summary>`. Explain the value's meaning, units, validation or clamping, and relevant side effects or lifetime constraints. Inspector tooltips and API comments serve different readers; provide both when a setting is exposed through a serialized field and a public property.

## Native event listeners

Listeners such as `agxSDK.StepEventListener` and `agxSDK.ContactEventListener` have both a managed C# implementation and a native C++ representation. Keep a managed reference for as long as native code can invoke the listener. Adding it to a native simulation alone does not keep the C# callback implementation alive.

Avoid creating a listener only as a temporary argument:

```csharp
// The managed listener can be garbage-collected while native code still uses it.
GetSimulation().add( new MyListener() );
```

Instead, store the listener in a field. For example, these excerpts retain a step listener and release it during component destruction:

```csharp
private class MyListener : agxSDK.StepEventListener
{
  public override void pre( double time )
  {
    // Perform work before the simulation step.
  }
}

private MyListener m_listener = null;

protected override bool Initialize()
{
  m_listener = new MyListener();
  GetSimulation().add( m_listener );
  return base.Initialize();
}

protected override void OnDestroy()
{
  if ( m_listener != null ) {
    if ( Simulation.HasInstance ) {
      GetSimulation()?.remove( m_listener );
    }

    m_listener.Dispose();
    m_listener = null;
  }

  base.OnDestroy();
}
```

Also implement listener activation and deactivation according to the component's enable/disable behavior. Remove the listener from the simulation before disposing it while the simulation is alive. Losing the managed reference too early can cause callback failures, including `NullReferenceException` in the generated C#-to-C++ bridge.

## Extending the Unity editor

### Inspectors and reusable drawers

For new components, use the UI Toolkit Inspector workflow implemented by the camera sensor. Mark the component with `[DoNotGenerateCustomEditor]` to opt out of legacy custom-editor generation. The fallback [ScriptableComponentEditor](Editor/AGXUnityEditor/Editors/ScriptComponentEditor.cs) draws serialized fields using reusable drawers.

Add custom property drawers for nested configuration that needs specialized controls. Only add a component-specific editor when it needs extra UI. Derive it from `AGXUnityEditor.Editors.ScriptableComponentEditor`, call `base.CreateInspectorGUI()`, and add controls to the returned container. Keep it in an `Editor` folder or editor-only assembly and register it with `[CustomEditor]`; use `[CanEditMultipleObjects]` when supported. [CameraSensorEditor](Editor/AGXUnityEditor/Editors/CameraSensorEditor.cs) adds its preview button this way, and [CameraComponentDrawers](Editor/AGXUnityEditor/Editors/CameraComponentDrawers.cs) provides reusable nested controls.

<a id="propagation"></a>

### Propagating Inspector changes

Use serialized property binding and `ApplyModifiedProperties()` for custom Inspector controls so Unity records edits and invokes validation. Do not rely on the controls invoking public property setters. The component's inherited `OnValidate()` and `INativeSynchronizer` implementation propagate serialized changes using the deferred workflow described in [Properties and synchronization](#properties-and-synchronization), including changes to nested subcomponents and collections.

### Legacy inspectors

`AGXUnityEditor.InspectorEditor` and component-bound AGXUnity tools belong to the old Inspector and synchronization system. Maintain them for existing components that use that infrastructure. They support:

- Displaying fields and C# properties.
- Invoking property getters and setters when values are edited.
- Invoking methods exposed as Inspector buttons.
- Handling AGXUnity inspector attributes, including value constraints.

For example, a legacy inspector can use:

```csharp
using UnityEditor;

[CustomEditor( typeof( TestComponent ) )]
[CanEditMultipleObjects]
public class TestComponentEditor : AGXUnityEditor.InspectorEditor
{
}
```

Here, `TestComponent` is the existing component being edited. New components should use `ScriptableComponentEditor` and explicit synchronization as described above.

### Tools and authoring experience

For each new component, consider whether additional tools would improve the user experience. These can include Scene view gizmos, editor windows, keybindings, and GUI buttons on the component.

Decide whether each tool is editor-specific or should also work in built applications. Keep editor-only dependencies out of runtime code, and make any intended runtime tooling available in builds.

## Rendering

The Universal Render Pipeline (URP) is the only officially supported render pipeline.

Use Unity's built-in rendering components where possible. When those do not fit the component's rendering needs, prefer the `DrawMesh*` family of drawing methods.

## API changes and serialized data migration

When changing an existing component's API in a way that affects supported serialized data, add a migration through `PerformMigration()`. A new component does not need migrations for earlier development iterations that have no compatibility requirement. Check `m_serializationVersion` against the version threshold for the change so that older data is converted without reapplying the migration to newer data. Return `true` when a migration was performed and `false` otherwise.

`ScriptComponent` invokes this method during deserialization when the stored version differs from `CurrentSerializationVersion`. Coordinate the threshold with the serialization version and version log in `ScriptComponent`.

Unity restricts which APIs can be used during serialization and deserialization. Keep migrations within those restrictions and defer work that requires other Unity APIs until an appropriate lifecycle or editor callback.

## OpenPLX and .agx import

As part of implementing support for a component, add support for importing it from OpenPLX and `.agx` files. Include signal routing so that imported signals reach the native object and outputs are routed back correctly.

When a model or feature is unsupported, notify the user and explain why it cannot be imported. Import support should be covered by the tests below.

## Unit tests

For every new component, cover at least:

- Adding components to and removing components from an existing simulation, including error handling for invalid creation and removal.
- Destroying components and verifying that their resources are cleaned up.
- Enabling and disabling components in a running simulation.
- Changing properties of initialized components during simulation and verifying that the native object stays synchronized.

When implementing OpenPLX support, also verify that:

- An OpenPLX model containing the component loads successfully.
- Signals route correctly both to and from the native object.
- Unsupported models fail with a notification that explains the reason to the user.

Existing runtime and editor tests are in [Tests/Runtime](Tests/Runtime) and [Tests/Editor](Tests/Editor). OpenPLX import tests are in [OpenPLXTests.cs](Tests/Runtime/OpenPLXTests.cs), and shared simulation helpers are in [TestUtils.cs](Tests/TestUtils.cs).

## Tutorials, examples, and component documentation

For every new component, explicitly decide whether to extend an existing example, create a new example, or provide no example. Document the decision and the reasoning behind it.

Component documentation should include:

- A screenshot of the component in its default configuration.
- A description of what the component does and what each parameter controls.
- A video showing the component in a simulation, when applicable.
- A link to the corresponding entry in the AGX manual.
- A script example demonstrating any non-trivial scripting usage.
