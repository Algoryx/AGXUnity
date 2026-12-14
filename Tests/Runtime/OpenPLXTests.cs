using AGXUnity;
using AGXUnity.IO;
using AGXUnity.IO.OpenPLX;
using AGXUnity.Model;
using AGXUnity.Sensor;
using AGXUnity.Utils;
using NUnit.Framework;
using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.TestTools.Utils;
using static AGXUnity.ContactMaterial;

namespace AGXUnityTesting.Runtime
{

  [TestFixture]
  public class OpenPLXTests : AGXUnityFixture
  {
    private string TestDataFolder => "Assets/AGXUnity/Tests/Runtime/Test Resources";
    private T FindComponentByName<T>( string name ) where T : MonoBehaviour
    {
      var go = GameObject.Find(name);
      Assert.IsNotNull( go, "Finding object by name" );
      var comp = go.GetComponent<T>();
      Assert.IsNotNull( comp, "Finding component on object" );
      return comp;
    }

    private void AssertAnglesEqual( double expected, double actual, double delta, string message )
    {
      var normalized = actual > 180 ? actual - 360 : actual;
      Assert.AreEqual( expected, normalized, delta, message );
    }

    public OpenPLXRoot LoadOpenPLX( string source, string modelName = null, MapperOptions? options = null )
    {
      MapperOptions localOptions;
      if ( !options.HasValue ) {
        localOptions = new MapperOptions();
        localOptions.RotateUp = true;
      }
      else
        localOptions = options.Value;

      var openPLXObj = OpenPLXImporter.ImportOpenPLXFile<GameObject>( System.IO.Path.Combine( TestDataFolder, source ), localOptions, null, modelName );
      Assert.NotNull( openPLXObj, $"Failed to import OpenPLX file '{source}'" );
      openPLXObj.InitializeAll();

      return openPLXObj.GetComponent<OpenPLXRoot>();
    }

    [UnityTest]
    public IEnumerator TestLinearSpring()
    {
      LoadOpenPLX( "LinearSpringTest.openplx" );

      yield return TestUtils.SimulateSeconds( 2.0f );

      var rodRB = FindComponentByName<RigidBody>("LinearSpringTest/FallingRodScene/falling_rod/rod1");
      Assert.NotNull( rodRB );
      Assert.AreEqual( 0.0f, rodRB.LinearVelocity.y, 0.001f );
      Assert.AreEqual( -0.5f, rodRB.transform.position.y, 0.001f );
    }

    [UnityTest]
    public IEnumerator TestLinearRange()
    {
      LoadOpenPLX( "LinearRangeTest.openplx" );

      yield return TestUtils.SimulateSeconds( 2.0f );

      var rodRB = FindComponentByName<RigidBody>("LinearRangeTest/FallingRodScene/falling_rod/rod1");
      Assert.AreEqual( 0.0f, rodRB.LinearVelocity.y, 0.001f );
      // MC is offset by -0.5 and range is -0.5 = -1.0 total displacement
      Assert.AreEqual( -1f, rodRB.transform.position.y, 0.001f );
    }

    [Test]
    public void TestWorldMCOffset()
    {
      LoadOpenPLX( "world_mc.openplx", null, new MapperOptions() );

      var attach1 = GameObject.Find("world_mc/World Proxy Body/SignalScene.box1.local_attachment");
      var attach2 = GameObject.Find("world_mc/World Proxy Body/SignalScene.box2.local_attachment");
      Assert.That( attach1.transform.position, Is.EqualTo( new agx.Vec3( 1, 1, 1 ).ToHandedVector3() ) );
      Assert.That(
        attach1.transform.rotation,
        Is.EqualTo(
          new agx.Quat( new agx.Vec3( 0, 0, 1 ), new agx.Vec3( 0, 1, 0 ) )
          .ToHandedQuaternion() )
        .Using( QuaternionEqualityComparer.Instance ) );
      Assert.That( attach2.transform.position, Is.EqualTo( new agx.Vec3( -1, -1, 1 ).ToHandedVector3() ) );
      Assert.That( attach2.transform.rotation,
        Is.EqualTo( Quaternion.identity )
        .Using( QuaternionEqualityComparer.Instance ) );
    }

    [UnityTest]
    public IEnumerator TestSimplerInvertedPendulum()
    {
      LoadOpenPLX( "simpler_inverted_pendulum.openplx" );
      GameObject.Find( "simpler_inverted_pendulum" ).AddComponent<Aux.SimplerInvertedPendulum>();
      var rodRB = FindComponentByName<RigidBody>("simpler_inverted_pendulum/PendulumScene/rod");

      rodRB.Native.addForceAtLocalPosition( new agx.Vec3( 10000, 0, 0 ), new agx.Vec3( 0, 1, 0 ) );

      yield return TestUtils.SimulateSeconds( 2.0f );

      AssertAnglesEqual( 0.0f, rodRB.transform.localRotation.eulerAngles.y, 0.1f, "Pendulum Angles" );
    }

    [UnityTest]
    public IEnumerator TestInvertedPendulum()
    {
      LoadOpenPLX( "inverted_pendulum.openplx" );
      GameObject.Find( "inverted_pendulum" ).AddComponent<Aux.InvertedPendulumController>();

      var cartRB = FindComponentByName<RigidBody>("inverted_pendulum/PendulumScene/cart");
      var rodRB = FindComponentByName<RigidBody>("inverted_pendulum/PendulumScene/rod");

      // SNAP does not work properly for this model so allow model to "settle" manually until this is fixed
      yield return TestUtils.SimulateSeconds( 1.0f );

      rodRB.Native.addForceAtLocalPosition( new agx.Vec3( 25, 0, 0 ), new agx.Vec3( 0, 0, 1 ) );

      yield return TestUtils.SimulateSeconds( 4.0f );

      AssertAnglesEqual( 0.0f, rodRB.transform.localRotation.eulerAngles.y, 0.1f, "Pendulum Angles" );
      Assert.AreEqual( 0.0f, rodRB.transform.position.x, 0.01f, "Pendulum Position" );

      Assert.AreEqual( 0.0f, cartRB.transform.position.x, 0.01f, "Cart Position" );
      Assert.AreEqual( 0.0f, cartRB.LinearVelocity.x, 0.1f, "Cart Velocity" );
    }

    [UnityTest]
    public IEnumerator TestImportAndMove()
    {
      yield return TestUtils.WaitUntilLoaded();

      var openPLXObj = OpenPLXImporter.ImportOpenPLXFile<GameObject>(TestDataFolder + "/LinearSpringTest.openplx");

      openPLXObj.name = "Imported OpenPLX Object";
      openPLXObj.transform.position = new Vector3( 30, 0, 3 );
      openPLXObj.transform.rotation = Quaternion.AngleAxis( -90, Vector3.right );
      yield return TestUtils.SimulateSeconds( 2.0f );

      var rodRB = FindComponentByName<RigidBody>("Imported OpenPLX Object/FallingRodScene/falling_rod/rod1");
      Assert.AreEqual( 0.0f, rodRB.LinearVelocity.y, 0.001f );
      Assert.AreEqual( -0.5f, rodRB.transform.position.y, 0.001f );

      Assert.AreEqual( 30f, rodRB.transform.position.x, 0.001f );
      Assert.AreEqual( 3f, rodRB.transform.position.z, 0.001f );
    }

    [UnityTest]
    public IEnumerator TestImportExtendedAGXAtRuntime()
    {
      LoadOpenPLX( "extended_pendulum_from_agx.openplx" );

      yield return TestUtils.SimulateSeconds( 1.2f );

      var tip = GameObject.Find("extended_pendulum_from_agx/MyScene/inv_pendulum/top_extension/arrow");
      Assert.NotNull( tip );
      Assert.Less( tip.transform.position.y, 0.0f );
    }

    [UnityTest]
    public IEnumerator TestSimpleDrivetrain()
    {
      LoadOpenPLX( "drive_train_velocity_input.openplx" );

      yield return TestUtils.Step();

      var hinge = FindComponentByName<Constraint>("drive_train_velocity_input/PendulumScene/pendulum/hinge");
      Assert.AreEqual( 1, hinge.GetCurrentSpeed() );
    }

    [UnityTest]
    public IEnumerator TestDrivetrainVelocitySignal()
    {
      LoadOpenPLX( "drive_train_velocity_input.openplx" );

      yield return TestUtils.Step();

      var signals = FindComponentByName<OpenPLXSignals>("drive_train_velocity_input");
      FindComponentByName<RigidBody>( "drive_train_velocity_input/PendulumScene/pendulum/rod" );

      var motorInput = signals.FindInputTarget("PendulumScene.velocity_motor_input");
      Assert.NotNull( motorInput, "Finding input target" );
      var hinge = signals.Root.FindMappedObject("PendulumScene.pendulum.hinge").GetComponent<Constraint>();
      Assert.AreEqual( 1, hinge.GetCurrentSpeed() );
      signals.SendInputSignal( openplx.Physics.Signals.RealInputSignal.create( -1, motorInput.Native ) );

      yield return TestUtils.SimulateSeconds( 0.1f );
      Assert.AreEqual( -1, hinge.GetCurrentSpeed() );
    }

    [UnityTest]
    public IEnumerator TestDrivetrainTorqueSignal()
    {
      LoadOpenPLX( "drive_train_torque_input.openplx" );

      yield return TestUtils.Step();

      var signals = FindComponentByName<OpenPLXSignals>("drive_train_torque_input");
      FindComponentByName<RigidBody>( "drive_train_torque_input/PendulumScene/pendulum/rod" );

      var motorInput = signals.FindInputTarget("PendulumScene.torque_motor_input");
      Assert.NotNull( motorInput, "Finding input target" );

      void torqueMotorSignalSender() { signals.SendInputSignal( openplx.Physics.Signals.RealInputSignal.create( -1000, motorInput.Native ) ); }

      Simulation.Instance.StepCallbacks.PreStepForward += torqueMotorSignalSender;
      yield return TestUtils.SimulateSeconds( 1 );
      Simulation.Instance.StepCallbacks.PreStepForward -= torqueMotorSignalSender;

      var hinge = signals.Root.FindMappedObject("PendulumScene.pendulum.hinge").GetComponent<Constraint>();
      Assert.LessOrEqual( hinge.GetCurrentSpeed(), -10 );
    }

    [UnityTest]
    public IEnumerator TestDrivetrainDifferentialAndGear()
    {
      LoadOpenPLX( "differential_test.openplx" );
      yield return TestUtils.SimulateSeconds( 0.5f );

      var rod1RB = FindComponentByName<RigidBody>("differential_test/PendulumScene/pendulum1/rod");
      var rod2RB = FindComponentByName<RigidBody>("differential_test/PendulumScene/pendulum2/rod");
      Assert.GreaterOrEqual( Mathf.Abs( rod1RB.AngularVelocity.z ), 0.1f );
      Assert.GreaterOrEqual( Mathf.Abs( rod2RB.AngularVelocity.z ), 0.1f );
      Assert.AreEqual( rod1RB.AngularVelocity.z, -rod2RB.AngularVelocity.z, 1e-9f, "Gear gives similar and opposite AVs" );
    }

    [UnityTest]
    public IEnumerator TestDrivetrainBrake()
    {
      LoadOpenPLX( "drive_train_brake.openplx" );
      var signals = FindComponentByName<OpenPLXSignals>( "drive_train_brake" );

      var engageBrakeInput = signals.FindInputTarget( "PendulumScene.pendulum.brake.engage_input" );
      var engagedBrakeOutput = signals.FindOutputSource( "PendulumScene.pendulum.brake.engaged_output" );
      var angularVelocityOutput = signals.FindOutputSource("PendulumScene.pendulum.hinge.angular_velocity_output");

      yield return TestUtils.SimulateSeconds( 0.5f );

      Assert.That( !engagedBrakeOutput.GetValue<bool>() );
      var speed = angularVelocityOutput.GetValue<float>();
      Assert.AreEqual( 1.0f, speed, 0.0001f );

      engageBrakeInput.SendSignal( true );

      yield return TestUtils.SimulateSeconds( 0.5f );

      Assert.That( engagedBrakeOutput.GetValue<bool>() );
      speed = angularVelocityOutput.GetValue<float>();
      Assert.AreEqual( 0.0f, speed, 0.0001f );
    }

    [UnityTest]
    public IEnumerator TestDrivetrainClutch()
    {
      LoadOpenPLX( "drive_train_clutch.openplx" );
      var signals = FindComponentByName<OpenPLXSignals>( "drive_train_clutch" );

      var engageClutchInput = signals.FindInputTarget( "PendulumScene.pendulum.clutch.engage_input" );
      var engagedClutchOutput = signals.FindOutputSource( "PendulumScene.pendulum.clutch.engaged_output" );
      var torqueOutput = signals.FindOutputSource("PendulumScene.pendulum.motor.torque_output");

      yield return TestUtils.SimulateSeconds( 0.5f );

      Assert.That( engagedClutchOutput.GetValue<bool>() );

      var torque = torqueOutput.GetValue<float>();
      Assert.Greater( torque, 1.0f );

      engageClutchInput.SendSignal( false );

      yield return TestUtils.SimulateSeconds( 0.5f );

      Assert.That( !engagedClutchOutput.GetValue<bool>() );
      // Torque should drop as the clutch is disengaged
      torque = torqueOutput.GetValue<float>();
      Assert.Less( torque, 1.0f );
    }

    [Test]
    public void TestLoadWithMaterials()
    {
      LoadOpenPLX( "material_scene.openplx" );
      var root = FindComponentByName<OpenPLXRoot>( "material_scene" );

      var b1 = root.FindMappedObject("MaterialScene.Box1.geometry").GetComponent<AGXUnity.Collide.Shape>();
      var b2 = root.FindMappedObject("MaterialScene.Box2.geometry").GetComponent<AGXUnity.Collide.Shape>();
      var b3 = root.FindMappedObject("MaterialScene.BoxInline.geometry").GetComponent<AGXUnity.Collide.Shape>();
      var ground = root.FindMappedObject("MaterialScene.Ground.geometry").GetComponent<AGXUnity.Collide.Shape>();

      Assert.NotNull( b1.Material, "Box1 has material" );
      Assert.NotNull( b2.Material, "Box2 has material" );
      Assert.NotNull( b3.Material, "BoxInline has material" );
      Assert.NotNull( ground.Material, "Ground has material" );

      Assert.IsTrue( ContactMaterialManager.Instance.ContactMaterials.Any( cm => cm.Material1 == ground.Material && cm.Material2 == b1.Material ), "Loaded Box1 <-> Ground CM" );
      Assert.IsTrue( ContactMaterialManager.Instance.ContactMaterials.Any( cm => cm.Material1 == ground.Material && cm.Material2 == b2.Material ), "Loaded Box2 <-> Ground CM" );
      Assert.IsTrue( ContactMaterialManager.Instance.ContactMaterials.Any( cm => cm.Material1 == ground.Material && cm.Material2 == b3.Material ), "Loaded BoxInline <-> Ground CM" );
    }

    [Test]
    public void TestMultiInteractions()
    {
      LoadOpenPLX( "multi_interaction.openplx" );

      var openPLX = FindComponentByName<OpenPLXRoot>("multi_interaction");
      var hinge = openPLX.FindMappedObject("PendulumScene.hingePendulum");
      Assert.NotNull( hinge );
      var constraints = hinge.gameObject.GetComponentsInChildren<Constraint>();
      // Pendulum system contains 1 hinge, 2 motors, 2 ranges, 2 springs. Should map to 7 constraints
      Assert.AreEqual( 7, constraints.Length );

      var prismatic = openPLX.FindMappedObject("PendulumScene.linearPendulum");
      Assert.NotNull( prismatic );
      constraints = prismatic.gameObject.GetComponentsInChildren<Constraint>();
      // Pendulum system contains 1 prismatic, 2 motors, 2 ranges, 2 springs. Should map to 7 constraints
      Assert.AreEqual( 7, constraints.Length );
    }

    [UnityTest]
    public IEnumerator TestImportOBJAtRuntime()
    {
      LoadOpenPLX( "obj_import_test.openplx" );

      yield return TestUtils.SimulateSeconds( 1.0f );
    }

    [UnityTest]
    public IEnumerator TestCachedSignals()
    {
      LoadOpenPLX( "signal_test.openplx" );
      var signals = FindComponentByName<OpenPLXSignals>("signal_test");
      var input = signals.FindInputTarget("SignalScene.motorSpeedInput");
      signals.SendInputSignal( openplx.Physics.Signals.RealInputSignal.create( 1, input.Native ) );
      yield return TestUtils.SimulateSeconds( 0.2f );

      Assert.AreEqual( 1, signals.GetValue<float>( "SignalScene.angularVelocity" ), 1e-10 );
      Assert.AreEqual( 1, signals.GetValue<double>( "SignalScene.angularVelocity" ), 1e-10 );

      var groundTruth = new agx.EulerAngles(signals.Root.FindMappedObject("SignalScene.box").GetComponent<RigidBody>().Native.getRotation(),agx.EulerConvention.XYZs);
      // Pitch and yaw are inverted from what agx returns
      groundTruth.y *= -1;
      groundTruth.z *= -1;

      var vec3Result = signals.GetValue<agx.Vec3>("SignalScene.boxRPY");
      Assert.AreEqual( groundTruth.x, vec3Result.x, 1e-10 );
      Assert.AreEqual( groundTruth.y, vec3Result.y, 1e-10 );
      Assert.AreEqual( groundTruth.z, vec3Result.z, 1e-10 );

      var vec3fResult = signals.GetValue<agx.Vec3f>("SignalScene.boxRPY");
      Assert.AreEqual( (float)groundTruth.x, vec3fResult.x, 1e-10 );
      Assert.AreEqual( (float)groundTruth.y, vec3fResult.y, 1e-10 );
      Assert.AreEqual( (float)groundTruth.z, vec3fResult.z, 1e-10 );

      var vector3Result = signals.GetValue<Vector3>("SignalScene.boxRPY");
      Assert.AreEqual( (float)groundTruth.x, vector3Result.x, 1e-10 );
      Assert.AreEqual( (float)groundTruth.y, vector3Result.y, 1e-10 );
      Assert.AreEqual( (float)groundTruth.z, vector3Result.z, 1e-10 );

      var openPLXVec3Result = signals.GetValue<openplx.Math.Vec3>("SignalScene.boxRPY");
      Assert.AreEqual( groundTruth.x, openPLXVec3Result.x(), 1e-10 );
      Assert.AreEqual( groundTruth.y, openPLXVec3Result.y(), 1e-10 );
      Assert.AreEqual( groundTruth.z, openPLXVec3Result.z(), 1e-10 );
    }

    [UnityTest]
    public IEnumerator TestEndpointWrapper()
    {
      LoadOpenPLX( "signal_test.openplx" );

      var signals = FindComponentByName<OpenPLXSignals>("signal_test");
      var input = signals.FindInputTarget("SignalScene.motorSpeedInput");
      var velocityOutput = signals.FindOutputSource("SignalScene.angularVelocity");
      var boxRPY = signals.FindOutputSource("SignalScene.boxRPY");

      input.SendSignal( -1 );

      yield return TestUtils.SimulateSeconds( 0.2f );

      Assert.AreEqual( -1, velocityOutput.GetValue<float>(), 1e-10 );
      Assert.AreEqual( -1, velocityOutput.GetValue<double>(), 1e-10 );

      var groundTruth = new agx.EulerAngles(signals.Root.FindMappedObject("SignalScene.box").GetComponent<RigidBody>().Native.getRotation(), agx.EulerConvention.XYZs);
      // Pitch and yaw are inverted from what agx returns
      groundTruth.y *= -1;
      groundTruth.z *= -1;

      var vec3Result = boxRPY.GetValue<agx.Vec3>();
      Assert.AreEqual( groundTruth.x, vec3Result.x, 1e-10 );
      Assert.AreEqual( groundTruth.y, vec3Result.y, 1e-10 );
      Assert.AreEqual( groundTruth.z, vec3Result.z, 1e-10 );

      var vec3fResult = boxRPY.GetValue<agx.Vec3f>();
      Assert.AreEqual( (float)groundTruth.x, vec3fResult.x, 1e-10 );
      Assert.AreEqual( (float)groundTruth.y, vec3fResult.y, 1e-10 );
      Assert.AreEqual( (float)groundTruth.z, vec3fResult.z, 1e-10 );

      var vector3Result = boxRPY.GetValue<Vector3>();
      Assert.AreEqual( (float)groundTruth.x, vector3Result.x, 1e-10 );
      Assert.AreEqual( (float)groundTruth.y, vector3Result.y, 1e-10 );
      Assert.AreEqual( (float)groundTruth.z, vector3Result.z, 1e-10 );

      var openPLXVec3Result = boxRPY.GetValue<openplx.Math.Vec3>();
      Assert.AreEqual( groundTruth.x, openPLXVec3Result.x(), 1e-10 );
      Assert.AreEqual( groundTruth.y, openPLXVec3Result.y(), 1e-10 );
      Assert.AreEqual( groundTruth.z, openPLXVec3Result.z(), 1e-10 );
    }

    [UnityTest]
    public IEnumerator TestRBLinearVelocitySignal()
    {
      LoadOpenPLX( "rb_velocity_signal_test.openplx" );

      var signals = FindComponentByName<OpenPLXSignals>("rb_velocity_signal_test");

      var input = signals.FindInputTarget("SignalScene.box_linear_vel_in");
      var output = signals.FindOutputSource("SignalScene.box_linear_vel_out");

      input.SendSignal( new agx.Vec3( 1, 1, 1 ) );

      yield return TestUtils.SimulateSeconds( 0.1f );

      var outVel = output.GetValue<agx.Vec3>();

      Assert.AreEqual( outVel, new agx.Vec3( 1, 1, 1 ) );
    }

    [UnityTest]
    public IEnumerator TestRBAngularVelocitySignal()
    {
      LoadOpenPLX( "rb_velocity_signal_test.openplx" );

      var signals = FindComponentByName<OpenPLXSignals>("rb_velocity_signal_test");

      var input = signals.FindInputTarget("SignalScene.box_angular_vel_in");
      var output = signals.FindOutputSource("SignalScene.box_angular_vel_out");

      input.SendSignal( new agx.Vec3( 1, 1, 1 ) );

      yield return TestUtils.SimulateSeconds( 0.1f );

      var outVel = output.GetValue<agx.Vec3>();

      Assert.AreEqual( outVel, new agx.Vec3( 1, 1, 1 ) );
    }

    [UnityTest]
    public IEnumerator TestMCLinearVelocitySignal()
    {
      LoadOpenPLX( "mc_signal_test.openplx" );

      var signals = FindComponentByName<OpenPLXSignals>("mc_signal_test");

      var output = signals.FindOutputSource("SignalScene.mc_linvel_signal");

      yield return TestUtils.SimulateSeconds( 0.1f );

      var outVel = output.GetValue<agx.Vec3>();

      Assert.That( outVel.x, Is.Not.EqualTo( 0 ).Within( 1e-10 ) );
      Assert.That( outVel.y, Is.Not.EqualTo( 0 ).Within( 1e-10 ) );
      Assert.That( outVel.z, Is.Not.EqualTo( 0 ).Within( 1e-10 ) );
    }

    [UnityTest]
    public IEnumerator TestMCAngularVelocitySignal()
    {
      LoadOpenPLX( "mc_signal_test.openplx" );

      var signals = FindComponentByName<OpenPLXSignals>("mc_signal_test");

      var output = signals.FindOutputSource("SignalScene.mc_angvel_signal");

      yield return TestUtils.SimulateSeconds( 0.1f );

      var outVel = output.GetValue<agx.Vec3>();

      Assert.That( outVel.x, Is.Not.EqualTo( 0 ).Within( 1e-10 ) );
      Assert.That( outVel.y, Is.Not.EqualTo( 0 ).Within( 1e-10 ) );
      Assert.That( outVel.z, Is.Not.EqualTo( 0 ).Within( 1e-10 ) );
    }

    [Test]
    public void TestImportTexturedVisualMaterial()
    {
      var material = OpenPLXImporter.ImportOpenPLXFile<Material>( TestDataFolder + "/textured_mat.openplx" );
      Assert.NotNull( material );

      byte[] data = System.IO.File.ReadAllBytes( OpenPLXImporter.TransformOpenPLXPath(TestDataFolder + "/simple_checkerboard.png") );
      Assert.NotNull( data );
      var groundTruthTexture = new Texture2D(2, 2);
      ImageConversion.LoadImage( groundTruthTexture, data );

      var plxTex = material.mainTexture as Texture2D;
      Assert.NotNull( plxTex );
      Assert.That( plxTex.height, Is.EqualTo( groundTruthTexture.height ) );
      Assert.That( plxTex.width, Is.EqualTo( groundTruthTexture.width ) );

      for ( int y = 0; y < plxTex.height; y++ )
        for ( int x = 0; x < plxTex.width; x++ )
          Assert.That( plxTex.GetPixel( x, y ), Is.EqualTo( groundTruthTexture.GetPixel( x, y ) ) );
    }

    [Test]
    public void TestImportSwizzledVisualMaterial()
    {
      var material = OpenPLXImporter.ImportOpenPLXFile<Material>( TestDataFolder + "/swizzle_mat.openplx" );
      Assert.NotNull( material );

      byte[] data = System.IO.File.ReadAllBytes( OpenPLXImporter.TransformOpenPLXPath(TestDataFolder + "/checkerboardRGBA.png") );
      Assert.NotNull( data );
      var groundTruthTexture = new Texture2D(2, 2);
      ImageConversion.LoadImage( groundTruthTexture, data );

      var plxTex = material.GetTexture("_Metallic_Map") as Texture2D;
      Assert.NotNull( plxTex );
      Assert.That( plxTex.height, Is.EqualTo( groundTruthTexture.height ) );
      Assert.That( plxTex.width, Is.EqualTo( groundTruthTexture.width ) );
      Assert.That( plxTex.format, Is.EqualTo( TextureFormat.R8 ) );

      for ( int y = 0; y < plxTex.height; y++ )
        for ( int x = 0; x < plxTex.width; x++ )
          Assert.That( plxTex.GetPixel( x, y ).r, Is.EqualTo( groundTruthTexture.GetPixel( x, y ).r ) );
    }

    [Test]
    public void TestImportVisualMaterial()
    {
      var material = OpenPLXImporter.ImportOpenPLXFile<Material>( TestDataFolder + "/visual_mat.openplx" );
      Assert.NotNull( material );

      Assert.That( material.GetFloat( "_Smoothness" ), Is.EqualTo( 0.8f ).Within( 1 ).Ulps );
      Assert.That( material.GetFloat( "_Metallic" ), Is.EqualTo( 0.4f ).Within( 1 ).Ulps );
    }

    [Test]
    public void TestImportVisualMesh()
    {
      var scene = OpenPLXImporter.ImportOpenPLXFile<GameObject>( TestDataFolder + "/visual_mesh_import.openplx" );
      Assert.NotNull( scene );

      var mf = scene.GetComponentInChildren<MeshFilter>();
      Assert.NotNull( mf );
      Assert.NotNull( mf.sharedMesh );
    }

    [Test]
    public void TestBundleDirectory()
    {
      OpenPLXSettings.Instance.AdditionalBundleDirs.Add( TestDataFolder + "/TestBundle" );
      var dependant = OpenPLXImporter.ImportOpenPLXFile<GameObject>( TestDataFolder + "/use_test_bundle.openplx" );

      Assert.NotNull( dependant );
    }

    [UnityTest]
    public IEnumerator TestRangeSignals()
    {
      LoadOpenPLX( "torque_range.openplx" );
      var signals = FindComponentByName<OpenPLXSignals>( "torque_range" );
      Assert.NotNull( signals );

      var rangeInput = signals.FindInputTarget("PendulumScene.pendulum.motor.torque_range_input");
      var rangeOutput = signals.FindOutputSource("PendulumScene.pendulum.motor.torque_range_output");
      var torqueOutput = signals.FindOutputSource("PendulumScene.pendulum.motor.torque_output");

      yield return TestUtils.Step();

      Assert.That( Mathf.Abs( torqueOutput.GetValue<float>() ), Is.GreaterThan( 2 ) );

      rangeInput.SendSignal( new Vector2( -1, 1 ) );
      yield return TestUtils.Step();
      Assert.That( Mathf.Abs( torqueOutput.GetValue<float>() ), Is.LessThanOrEqualTo( 1 ) );
      var rangeSignalVector2 = rangeOutput.GetValue<Vector2>();
      Assert.That( rangeSignalVector2.x, Is.EqualTo( -1.0f ).Within( 1e-10 ) );
      Assert.That( rangeSignalVector2.y, Is.EqualTo( 1.0f ).Within( 1e-10 ) );

      rangeInput.SendSignal( new agx.Vec2( 2, 3 ) );
      yield return TestUtils.Step();
      var rangeSignalVec2 = rangeOutput.GetValue<agx.Vec2>();
      Assert.That( rangeSignalVec2.x, Is.EqualTo( 2.0f ).Within( 1e-10 ) );
      Assert.That( rangeSignalVec2.y, Is.EqualTo( 3.0f ).Within( 1e-10 ) );

      rangeInput.SendSignal( new agx.Vec2f( 4, 5 ) );
      yield return TestUtils.Step();
      var rangeSignalVec2f = rangeOutput.GetValue<agx.Vec2f>();
      Assert.That( rangeSignalVec2f.x, Is.EqualTo( 4.0f ).Within( 1e-10 ) );
      Assert.That( rangeSignalVec2f.y, Is.EqualTo( 5.0f ).Within( 1e-10 ) );
    }

    [Test]
    public void TestAGXContactModelReduction()
    {
      var dependant = OpenPLXImporter.ImportOpenPLXFile<GameObject>( TestDataFolder + "/agx_bundle_test.openplx" );
      Assert.NotNull( dependant );
      var level = dependant.GetComponent<SavedPrefabLocalData>().ContactMaterials[0].ContactReductionLevel;
      Assert.That( level, Is.EqualTo( ContactReductionLevelType.Moderate ) );
    }

    [Test]
    public void TestWheelImportComponents()
    {
      var root = LoadOpenPLX( "elastic_wheel.openplx" );
      var leftWheel = root.FindMappedObject( "WheelScene.left_wheel" );
      Assert.IsTrue( leftWheel.TryGetComponent<TwoBodyTire>( out var leftTire ), "Elastic wheel should be mapepd to TwoBodyTire" );
      var leftSuspension = root.FindMappedObject("WheelScene.suspension_left.mate");
      Assert.IsTrue( leftSuspension.TryGetComponent<WheelJoint>( out var leftWheelJoint ), "Suspensions should be mapped to WheelJoint" );
      Assert.That( leftWheelJoint.GetController<LockController>( WheelJoint.WheelDimension.Steering ).Enable, Is.False, "Suspensions with steering trait should not be constrained around the steering axis" );
    }

    [UnityTest]
    public IEnumerator TestSteering()
    {
      var root = LoadOpenPLX( "elastic_wheel.openplx" );
      var steering = root.FindMappedObject( "WheelScene.steering" );
      Assert.IsTrue( steering.TryGetComponent<Steering>( out var steeringComp ), "Steering should map to steering constraint" );

      Assert.That( steeringComp.Mechanism, Is.EqualTo( Steering.SteeringMechanism.Ackermann ), "Specific steering mechanisms should map to proper enum flag" );

      var signals = root.GetComponent<OpenPLXSignals>();
      var steeringInput = signals.FindInputTarget( "WheelScene.steering.interaction.steering_angle_input" );
      var steeringOutput = signals.FindOutputSource( "WheelScene.steering.interaction.steering_angle_output" );

      yield return TestUtils.Step();

      Assert.That( steeringOutput.GetValue<float>(), Is.EqualTo( 0.0f ).Within( 1e-6f ), "Steering angle should default to 0.0f" );
      steeringInput.SendSignal( 0.5f );

      yield return TestUtils.SimulateSeconds( 1.0f );

      Assert.That( steeringOutput.GetValue<float>(), Is.EqualTo( 0.5 ).Within( 1e-6f ), "Sending steering angle input should cause the output to match" );
    }

    [UnityTest]
    public IEnumerator TestShovelTerrainImport()
    {
      LogAssert.Expect( LogType.Warning, new Regex( @"AGXUnity\.Rendering\.DeformableTerrainParticleRenderer:.*" ) );

      var root = LoadOpenPLX( "shovel.openplx" );
      var shovelGO = root.FindMappedObject( "ShovelScene.shovel.shovel" );
      Assert.NotNull( shovelGO );
      Assert.IsTrue( shovelGO.TryGetComponent<DeformableTerrainShovel>( out var shovel ), "Shovels should be properly mapped" );
      var terrainGO = root.FindMappedObject("ShovelScene.terrain");
      Assert.NotNull( terrainGO );
      Assert.IsTrue( terrainGO.TryGetComponent<MovableTerrain>( out var terrain ), "Terrains should be properly mapped" );

      Assert.NotNull( shovel.Settings );

      yield return TestUtils.SimulateSeconds( 1 );

      Assert.That( terrain.GetSoilSimulationInterface().getNumSoilParticles(), Is.GreaterThan( 0 ), "After some time, the shovel should have dug up some particles" );
    }

    [Test]
    public void TestValidLidarOK()
    {
      LoadOpenPLX( "simple_lidar.openplx", "ValidLidar" );

      var lidar = FindComponentByName<LidarSensor>( "simple_lidar/ValidLidar/sensor" );

      Assert.That( lidar.DistanceGaussianNoise.Enable );
      Assert.That( lidar.DistanceGaussianNoise.Mean, Is.EqualTo( 0f ) );
      Assert.That( lidar.DistanceGaussianNoise.StandardDeviationBase, Is.EqualTo( 0.01f ) );
      Assert.That( lidar.DistanceGaussianNoise.StandardDeviationSlope, Is.EqualTo( 0.02f ) );
    }

    [Test]
    public void TestCameraManualOpticsAndAttachment()
    {
      var root = LoadOpenPLX( "camera_sensor.openplx", "CameraRig" );
      var sensor = root.FindMappedObject( "logic" ).GetComponent<CameraSensor>();
      var attachment = root.FindMappedObject( "connector" ).GetComponent<ObserverFrame>();
      Assert.That( sensor, Is.Not.Null );
      Assert.That( sensor.transform.parent, Is.EqualTo( attachment.transform ) );
      Assert.That( sensor.transform.localPosition, Is.EqualTo( Vector3.zero ) );
      Assert.That( Vector3.Angle( sensor.transform.forward, -attachment.transform.right ), Is.LessThan( 0.01f ) );
      Assert.That( Vector3.Angle( sensor.transform.up, attachment.transform.forward ), Is.LessThan( 0.01f ) );
      Assert.That( sensor.Native.getFrame().getParent(), Is.EqualTo( attachment.Native.getFrame() ) );

      var lens = sensor.NativeLens as agxSensor.CameraLensSingleElement;
      var detector = sensor.NativePhotodetector as agxSensor.CameraCMOSSensor;
      Assert.That( lens.getFocalLength(), Is.EqualTo( 0.04 ).Within( 1e-6 ) );
      Assert.That( lens.getFStop(), Is.EqualTo( 2.8 ).Within( 1e-6 ) );
      Assert.That( lens.getFocusDistance(), Is.EqualTo( 6.0 ).Within( 1e-6 ) );
      Assert.That( lens.isAutofocusEnabled(), Is.False );
      Assert.That( detector.getSize().x, Is.EqualTo( 0.032 ).Within( 1e-6 ) );
      Assert.That( detector.getSize().y, Is.EqualTo( 0.024 ).Within( 1e-6 ) );
      Assert.That( detector.getResolution().x, Is.EqualTo( 40 ) );
      Assert.That( detector.getResolution().y, Is.EqualTo( 24 ) );
      Assert.That( detector.getISO(), Is.EqualTo( 320 ) );
      Assert.That( detector.getShutterSpeed(), Is.EqualTo( 0.012 ).Within( 1e-6 ) );
      Assert.That( detector.getExposureCompensationReplacement(), Is.EqualTo( 1.5 ).Within( 1e-6 ) );
      var distortion = sensor.Lens.LensDistortion as LensDistortionBrownConrady;
      Assert.That( distortion, Is.Not.Null );
      Assert.That( distortion.Native.getK1(), Is.EqualTo( 0.1 ).Within( 1e-6 ) );
      Assert.That( distortion.RadialCoefficients, Is.EqualTo( new Vector3( 0.1f, 0.02f, 0.003f ) ) );
      Assert.That( distortion.TangentialCoefficients, Is.EqualTo( new Vector2( 0.004f, 0.005f ) ) );
      Assert.That( sensor.CameraComponent.usePhysicalProperties, Is.True );
      Assert.That( sensor.Outputs.Count, Is.Zero );
      Assert.That( sensor.DepthOutputs.Count, Is.Zero );
    }

    [TestCase( "AutomaticCamera", 0.3f, 8.0f )]
    [TestCase( "DefaultCamera", 0.0f, float.PositiveInfinity )]
    public void TestCameraAutomaticAndDefaultOptics( string model, float minimumFocus, float dynamicRange )
    {
      var root = LoadOpenPLX( "camera_sensor.openplx", model );
      var sensor = root.FindMappedObject( "logic" ).GetComponent<CameraSensor>();
      var lens = sensor.NativeLens as agxSensor.CameraLensSingleElement;
      var detector = sensor.NativePhotodetector as agxSensor.CameraCMOSSensor;
      Assert.That( lens.isAutofocusEnabled(), Is.True );
      Assert.That( lens.getMinimumFocusDistance(), Is.EqualTo( minimumFocus ).Within( 1e-6 ) );
      Assert.That( sensor.Photodetector.AutoExposure, Is.True );
      Assert.That( detector.getDynamicRangeReplacement(), Is.EqualTo( dynamicRange ) );
      Assert.That( detector.getShutterSpeed(), Is.EqualTo( model == "DefaultCamera" ? 0.0065 : 0.01 ).Within( 1e-6 ) );
      Assert.That( sensor.Lens.LensDistortion, Is.Null );
    }

    [Test]
    public void TestCameraIlluminatorsRetainParametersAndAttachments()
    {
      var root = LoadOpenPLX( "camera_sensor.openplx", "CameraRig" );
      var sensor = root.FindMappedObject( "logic" ).GetComponent<CameraSensor>();
      var attachment = root.FindMappedObject( "light_connector" ).GetComponent<ObserverFrame>();
      Assert.That( sensor.Illuminators.Count, Is.EqualTo( 2 ) );
      var point = sensor.Illuminators.Single( light => light.IlluminatorType == Illuminator.Type.Point );
      var spot = sensor.Illuminators.Single( light => light.IlluminatorType == Illuminator.Type.Spot );
      Assert.That( point.Intensity, Is.EqualTo( 30.0f ) );
      Assert.That( point.FlashDuration, Is.EqualTo( float.PositiveInfinity ) );
      Assert.That( spot.Intensity, Is.EqualTo( 60.0f ) );
      Assert.That( spot.FlashDuration, Is.EqualTo( 0.015f ) );
      Assert.That( spot.ConeAngles.x, Is.EqualTo( 30.0f ).Within( 1e-4 ) );
      Assert.That( spot.ConeAngles.y, Is.EqualTo( 50.0f ).Within( 1e-4 ) );
      Assert.That( spot.Color, Is.EqualTo( new Color( 0.2f, 0.4f, 0.6f, 1.0f ) ) );
      Assert.That( point.Attachment, Is.EqualTo( attachment ) );
      Assert.That( spot.Attachment, Is.EqualTo( attachment ) );

      var body = root.FindMappedObject( "body" ).GetComponent<RigidBody>();
      body.Native.setPosition( new agx.Vec3( 2, 3, 4 ) );
      Simulation.Instance.DoStep();
      var pointLight = sensor.GetComponentsInChildren<Light>().Single( light => light.type == LightType.Point );
      Assert.That( Vector3.Distance( pointLight.transform.position, attachment.transform.position ), Is.LessThan( 1e-5f ) );
      Assert.That( Vector3.Angle( pointLight.transform.forward, -attachment.transform.right ), Is.LessThan( 0.01f ) );
      Assert.That( Vector3.Distance( sensor.transform.position, sensor.Native.getFrame().getTranslate().ToHandedVector3() ), Is.LessThan( 1e-5f ) );
    }

    [TestCase( "KannalaBrandtCamera" )]
    [TestCase( "UsenkoDemmelCamera" )]
    public void TestCameraFisheyeDistortions( string model )
    {
      var root = LoadOpenPLX( "camera_sensor.openplx", model );
      var sensor = root.FindMappedObject( "logic" ).GetComponent<CameraSensor>();
      if ( model == "KannalaBrandtCamera" ) {
        var distortion = sensor.Lens.LensDistortion as LensDistortionKannalaBrandt;
        Assert.That( distortion, Is.Not.Null );
        Assert.That( distortion.Coefficients, Is.EqualTo( new Vector4( 0.1f, 0.02f, 0.003f, 0.0004f ) ) );
        Assert.That( distortion.Native.getK4(), Is.EqualTo( 0.0004 ).Within( 1e-7 ) );
      }
      else {
        var distortion = sensor.Lens.LensDistortion as LensDistortionUsenkoDemmel;
        Assert.That( distortion, Is.Not.Null );
        Assert.That( distortion.Native.getXi(), Is.EqualTo( 0.4 ).Within( 1e-6 ) );
        Assert.That( distortion.Native.getAlpha(), Is.EqualTo( 0.6 ).Within( 1e-6 ) );
      }
    }

    [Test]
    public void TestCameraUnsupportedDetectorIsReported()
    {
      LogAssert.Expect( LogType.Error, new Regex( ".*RectangularPhotodetector.*not implemented.*" ) );
      var root = LoadOpenPLX( "camera_sensor.openplx", "UnsupportedDetectorCamera" );
      Assert.That( root.GetComponentsInChildren<CameraSensor>(), Is.Empty );
    }

    [Test]
    public void TestCameraUnsupportedNoiseIsReported()
    {
      LogAssert.Expect( LogType.Error, new Regex( ".*Poissonian Gaussian detector noise.*not supported.*" ) );
      var root = LoadOpenPLX( "camera_sensor.openplx", "NoisyCamera" );
      Assert.That( root.GetComponentsInChildren<CameraSensor>().Length, Is.EqualTo( 1 ) );
    }

    [Test]
    public void TestDoubleDistanceDistortionLidarError()
    {
      LogAssert.Expect( LogType.Error, new Regex( ".*distance distortion.*" ) );

      var go = OpenPLXImporter.ImportOpenPLXFile<GameObject>(
        TestDataFolder + "/simple_lidar.openplx", default, null, "DoubleDistanceDistortionLidar" );
    }

    [Test]
    public void TestMapperErrorsSurviveGarbageCollection()
    {
      var data = new MapperData();
      data.ErrorReporter = new openplx.ErrorReporter();
      var errorReference = ReportErrorForGarbageCollectionTest( data );

      System.GC.Collect();
      System.GC.WaitForPendingFinalizers();
      System.GC.Collect();

      Assert.That( errorReference.IsAlive, Is.True, "Managed error callbacks must stay alive while the mapper retains native errors" );
      var errors = data.ErrorReporter.getErrors();
      Assert.That( errors.Count, Is.EqualTo( 1 ) );
      Assert.That( errors[ 0 ].getMessage( true ), Does.Contain( "gc-test.openplx" ) );
      System.GC.KeepAlive( data );
    }

    [System.Runtime.CompilerServices.MethodImpl( System.Runtime.CompilerServices.MethodImplOptions.NoInlining )]
    private static System.WeakReference ReportErrorForGarbageCollectionTest( MapperData data )
    {
      var error = new FileDoesNotExistError( "gc-test.openplx" );
      data.ReportError( error );
      return new System.WeakReference( error );
    }

    [Test]
    public void TestImportSimpleTrack()
    {
      var go = LoadOpenPLX("track_system.openplx", "Scene" );
      Assert.NotNull( go.gameObject );

      var track = go.FindMappedObject( "Scene.track_system" ).GetComponent<Track>();
      Assert.NotNull( track );

      Assert.False( track.FullDoF );
    }

    [Test]
    public void TestImportFullDoFTrack()
    {
      var go = LoadOpenPLX("track_system.openplx", "FullDoFScene" );
      Assert.NotNull( go.gameObject );

      var track = go.FindMappedObject( "FullDoFScene.track_system" ).GetComponent<Track>();
      Assert.NotNull( track );

      Assert.True( track.FullDoF );
    }

    [Test]
    public void TestTrackImportMaterials()
    {
      var go = LoadOpenPLX("track_system.openplx", "FullDoFScene" );
      Assert.NotNull( go.gameObject );

      var track = go.FindMappedObject( "FullDoFScene.track_system" ).GetComponent<Track>();
      Assert.NotNull( track );

      Assert.True( track.Material != null );
    }

    [TestCase( "attribute_naming.openplx", "BaseScene.child.nested.backticks" )]
    [TestCase( "attribute_naming.openplx", "child.nested.backticks" )]
    [TestCase( "attribute_naming.openplx", "BaseScene.backtick.child.nested.backticks" )]
    [TestCase( "attribute_naming.openplx", "backtick.child.nested.backticks" )]
    [TestCase( "TestBundle/attribute_naming.openplx", "Test.BaseScene.child.nested.backticks" )]
    [TestCase( "TestBundle/attribute_naming.openplx", "child.nested.backticks" )]
    [TestCase( "TestBundle/attribute_naming.openplx", "Test.BaseScene.backtick.child.nested.backticks" )]
    [TestCase( "TestBundle/attribute_naming.openplx", "backtick.child.nested.backticks" )]
    public void TestFindNestedNativeFindsRelative( string openplxFile, string declaration )
    {
      var go = LoadOpenPLX(openplxFile);
      Assert.NotNull( go, "Failed to import OpenPLX file" );

      Assert.NotNull( go.FindMappedObject( declaration ), "A mapped representation of the declaration should be found" );
      Assert.NotNull( go.FindNestedNative( declaration ), "A native OpenPLX object of the declaration should be found" );
    }
  }
}
