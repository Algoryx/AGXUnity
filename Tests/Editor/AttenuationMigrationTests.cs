using AGXUnity;
using AGXUnity.Model;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace AGXUnityTesting.Editor
{
  public class AttenuationMigrationTests
  {
    private readonly List<UnityEngine.Object> m_objects = new List<UnityEngine.Object>();

    private T CreateAsset<T>() where T : ScriptAsset
    {
      var asset = ScriptAsset.Create<T>();
      m_objects.Add( asset );
      return asset;
    }

    private T CreateComponent<T>() where T : Component
    {
      var go = new GameObject( typeof( T ).Name );
      m_objects.Add( go );
      return go.AddComponent<T>();
    }

    private static void SetSerializationVersion( object target, int version )
    {
      var baseType = target is ScriptAsset ? typeof( ScriptAsset ) : typeof( ScriptComponent );
      baseType.GetField( "m_serializationVersion", BindingFlags.Instance | BindingFlags.NonPublic )
              .SetValue( target, version );
    }

    private static void VerifyAfterSave( ISerializationCallbackReceiver target, Action verify )
    {
      target.OnAfterDeserialize();
      verify();
      target.OnBeforeSerialize();
      target.OnAfterDeserialize();
      verify();
    }

    [TearDown]
    public void DestroyObjects()
    {
      for ( int i = m_objects.Count - 1; i >= 0; --i )
        UnityEngine.Object.DestroyImmediate( m_objects[ i ] );
      m_objects.Clear();
    }

    [TestCase( 2, 50.0f )]
    [TestCase( 3, 1.0f )]
    public void ContactMaterialConvertsOnlyOldDamping( int version, float scale )
    {
      var material = CreateAsset<ContactMaterial>();
      material.Attenuation = 0.06f;
      SetSerializationVersion( material, version );

      VerifyAfterSave( material, () =>
        Assert.That( material.Attenuation, Is.EqualTo( 0.06f * scale ).Within( 1e-6f ) ) );
    }

    [TestCase( 2, 50.0f )]
    [TestCase( 3, 1.0f )]
    public void ShapeMaterialConvertsBothOldDampingValues( int version, float scale )
    {
      var material = CreateAsset<ShapeMaterial>();
      material.AttenuationBend = 0.02f;
      material.AttenuationStretch = 0.08f;
      SetSerializationVersion( material, version );

      VerifyAfterSave( material, () => {
        Assert.That( material.AttenuationBend, Is.EqualTo( 0.02f * scale ).Within( 1e-6f ) );
        Assert.That( material.AttenuationStretch, Is.EqualTo( 0.08f * scale ).Within( 1e-6f ) );
      } );
    }

    [TestCase( 2, 50.0f )]
    [TestCase( 3, 1.0f )]
    public void CablePropertiesConvertsAllOldDampingValues( int version, float scale )
    {
      var properties = CreateAsset<CableProperties>();
      foreach ( CableProperties.Direction dir in CableProperties.Directions )
        properties[ dir ].Attenuation = 0.02f * ( (int)dir + 1 );
      SetSerializationVersion( properties, version );

      VerifyAfterSave( properties, () => {
        foreach ( CableProperties.Direction dir in CableProperties.Directions )
          Assert.That( properties[ dir ].Attenuation,
                       Is.EqualTo( 0.02f * ( (int)dir + 1 ) * scale ).Within( 1e-6f ) );
      } );
    }

    [TestCase( 2, false )]
    [TestCase( 2, true )]
    [TestCase( 3, false )]
    [TestCase( 3, true )]
    public void SharedCablePropertiesAreConvertedOnlyByTheAsset( int assetVersion, bool assetFirst )
    {
      var properties = CreateAsset<CableProperties>();
      foreach ( CableProperties.Direction dir in CableProperties.Directions )
        properties[ dir ].Attenuation = 0.04f;
      SetSerializationVersion( properties, assetVersion );
      var cables = new[] { CreateComponent<Cable>(), CreateComponent<Cable>() };
      foreach ( var cable in cables ) {
        cable.Properties = properties;
        SetSerializationVersion( cable, 2 );
      }

      if ( assetFirst )
        properties.OnAfterDeserialize();
      foreach ( var cable in cables )
        cable.OnAfterDeserialize();
      if ( !assetFirst )
        properties.OnAfterDeserialize();

      foreach ( CableProperties.Direction dir in CableProperties.Directions )
        Assert.That( properties[ dir ].Attenuation,
                     Is.EqualTo( assetVersion == 2 ? 2.0f : 0.04f ).Within( 1e-6f ) );
    }

    [Test]
    public void CableWithoutPropertiesCanBeDeserialized()
    {
      var cable = CreateComponent<Cable>();
      Assert.That( cable.Properties, Is.Null );
      SetSerializationVersion( cable, 2 );

      Assert.DoesNotThrow( cable.OnAfterDeserialize );
    }

    [TestCase( typeof( Constraint ), 2, 50.0f )]
    [TestCase( typeof( Constraint ), 3, 1.0f )]
    [TestCase( typeof( WheelJoint ), 2, 50.0f )]
    [TestCase( typeof( WheelJoint ), 3, 1.0f )]
    public void ConstraintsConvertOrdinaryAndControllerRows( Type type, int version, float scale )
    {
      ScriptComponent component;
      if ( type == typeof( Constraint ) ) {
        var constraint = CreateComponent<Constraint>();
        constraint.ChangeType( ConstraintType.CylindricalJoint );
        component = constraint;
      }
      else
        component = CreateComponent<WheelJoint>();

      var joint = (IConstraint)component;
      Assert.That( joint.GetOrdinaryElementaryConstraints(), Is.Not.Empty );
      Assert.That( joint.GetElementaryConstraintControllers(), Is.Not.Empty );
      var rows = joint.ElementaryConstraints.SelectMany( ec => ec.RowData ).ToArray();
      for ( int i = 0; i < rows.Length; ++i )
        rows[ i ].Attenuation = 0.02f * ( i + 1 );
      SetSerializationVersion( component, version );

      VerifyAfterSave( component, () => {
        for ( int i = 0; i < rows.Length; ++i )
          Assert.That( rows[ i ].Attenuation,
                       Is.EqualTo( 0.02f * ( i + 1 ) * scale ).Within( 1e-6f ), $"Row {i}" );
      } );
    }
  }
}
