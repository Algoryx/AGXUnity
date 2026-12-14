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

Once initialization succeeds, subsequent calls to `GetInitialized<T>()` return the initialized component without calling `Initialize()` again. An initialization attempt that returns `false` can be retried, so clean up any partially created resources before reporting failure.

After successful initialization, `ScriptComponent` synchronizes serialized property values to the newly created native objects. See [Properties and synchronization](#properties-and-synchronization).

### Enable, disable, and destruction

Implement `OnEnable()` and `OnDisable()` so that the component's native behavior follows its enabled state. Prefer enabling and disabling the native representation where possible. Otherwise, remove it from the simulation when disabled and add it again when enabled.

Handle callbacks that occur before native initialization, and ensure the native object respects the component's current enabled state when it is first created. If a component cannot support disabling, document the reason in code and notify the user of the limitation.

In `OnDestroy()`, remove native objects from the simulation, unregister callbacks and listeners, and release owned resources. Cleanup must also work after partial initialization and during simulation teardown. Check whether the simulation still exists before accessing it, and call `base.OnDestroy()` so that `ScriptComponent` can perform its own cleanup. The lock-joint example above also needs these enable/disable and destruction implementations.

### Parent components and subcomponents

When a component naturally separates into a parent and subcomponents, use the `Subcomponent<,>` base class to handle synchronization between them. If the parent stores subcomponents in a list, use `SubcomponentList<,>` to manage that collection.

## Properties and synchronization

Keep persistent configuration in Unity-serialized managed fields. Native objects are normally created at initialization, so property setters must work both before and after the native representation exists:

1. Validate and store the managed value.
2. Apply it to the native object if one exists.

Use `PropertyUtil.Assign` wherever possible when implementing properties. The explicit setter below illustrates the data flow that property assignment must preserve; it is an excerpt from a component that owns a native rigid body in `m_native`.

```csharp
[SerializeField]
private float m_mass = 1.0f;

public float Mass
{
  get => m_mass;
  set
  {
    if ( value <= 0.0f ) {
      return;
    }

    m_mass = value;
    if ( m_native != null ) {
      m_native.getMassProperties().setMass( m_mass );
    }
  }
}
```

This keeps native updates with the property assignment rather than distributing them across unrelated update methods. Scripts should use the property when changing configuration.

`PropertySynchronizer` uses reflection to pair backing fields with public properties. Name the serialized field with an `m_` prefix and the property with the same name after removing the prefix and capitalizing the first letter. For example, `m_mass` matches `Mass`, and `m_myVectorValue` matches `MyVectorValue`. The property needs a public setter.

After initialization, synchronization effectively performs `component.Mass = component.m_mass`, invoking the setter with the stored field value. The normal startup sequence is:

1. Unity restores serialized managed fields from the scene or prefab.
2. `ScriptComponent.Initialize()` creates native objects and initializes dependencies.
3. Property synchronization applies the stored values through the matching setters.

A setter must therefore apply the stored value to a newly created native object even when the managed value has not changed.

Unity serializes fields rather than C# properties. A private field marked `[SerializeField]` can appear in the default Inspector, but editing that field does not automatically invoke its matching property setter. Ensure Inspector edits reach the native object as described in [Propagating Inspector changes](#propagation).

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

Prefer Unity's default Inspector rendering and reusable drawers for new components. Historically, custom inspectors were implemented through AGXUnity tools bound to components. Use custom inspector code where the default rendering and reusable drawers do not meet the component's needs.

<a id="propagation"></a>

### Propagating Inspector changes

Whether values are changed through scripts or the Inspector, changes must reach the native representation when it exists. When extending default Inspector rendering, ensure that editing serialized fields triggers the necessary property assignment or synchronization. Initialization synchronization alone does not handle later Inspector edits during simulation.

Existing components use `AGXUnityEditor.InspectorEditor`, which supports:

- Displaying fields and C# properties.
- Invoking property getters and setters when values are edited.
- Invoking methods exposed as Inspector buttons.
- Handling AGXUnity inspector attributes, including value constraints.

When maintaining an inspector that uses this infrastructure, register it with Unity using `[CustomEditor]` and keep its implementation in an `Editor` folder or editor-only assembly. For example, an existing component can use:

```csharp
using UnityEditor;

[CustomEditor( typeof( TestComponent ) )]
[CanEditMultipleObjects]
public class TestComponentEditor : AGXUnityEditor.InspectorEditor
{
}
```

Here, `TestComponent` is the component being edited.

### Tools and authoring experience

For each new component, consider whether additional tools would improve the user experience. These can include Scene view gizmos, editor windows, keybindings, and GUI buttons on the component.

Decide whether each tool is editor-specific or should also work in built applications. Keep editor-only dependencies out of runtime code, and make any intended runtime tooling available in builds.

## Rendering

The Universal Render Pipeline (URP) is the only officially supported render pipeline.

Use Unity's built-in rendering components where possible. When those do not fit the component's rendering needs, prefer the `DrawMesh*` family of drawing methods.

## API changes and serialized data migration

When introducing API changes, add a migration through `PerformMigration()` for affected serialized data. Check `m_serializationVersion` against the version threshold for the change so that older data is converted without reapplying the migration to newer data. Return `true` when a migration was performed and `false` otherwise.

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
