using AGXUnity.Sensor;
using AGXUnityEditor.Utils;
using NUnit.Framework;
using System.Reflection;
using UnityEngine;
using ChannelType = agxSensor.CameraColorOutput.ChannelType;
using DepthChannelType = agxSensor.CameraDepthOutput.ChannelType;

namespace AGXUnityTesting.Editor
{
  public class CameraOutputPreviewTests
  {
    [TestCase( ChannelType.U8 )]
    [TestCase( ChannelType.I8 )]
    [TestCase( ChannelType.U16 )]
    [TestCase( ChannelType.I16 )]
    [TestCase( ChannelType.U32 )]
    [TestCase( ChannelType.I32 )]
    [TestCase( ChannelType.U64 )]
    [TestCase( ChannelType.I64 )]
    [TestCase( ChannelType.F32 )]
    [TestCase( ChannelType.F64 )]
    public void NormalizesAllChannelTypesAndDisplaysSingleChannelsAsGrayscale( ChannelType type )
    {
      uint[] words = type switch
      {
        ChannelType.U8 => new uint[] { 0x00ff8000 },
        ChannelType.I8 => new uint[] { 0x007f4000 },
        ChannelType.U16 => new uint[] { 0x80000000, 0x0000ffff },
        ChannelType.I16 => new uint[] { 0x40000000, 0x00007fff },
        ChannelType.U32 => new uint[] { 0, 0x80000000, uint.MaxValue },
        ChannelType.I32 => new uint[] { 0, 0x40000000, int.MaxValue },
        ChannelType.U64 => new uint[] { 0, 0, 0, 0x80000000, uint.MaxValue, uint.MaxValue },
        ChannelType.I64 => new uint[] { 0, 0, 0, 0x40000000, uint.MaxValue, int.MaxValue },
        ChannelType.F32 => new uint[] { 0, 0x3f000000, 0x3f800000 },
        ChannelType.F64 => new uint[] { 0, 0, 0, 0x3fe00000, 0, 0x3ff00000 },
        _ => null
      };
      var frame = new ColorOutput.CapturedFrame( words, new Vector2Int( 3, 1 ), 1, type, 1.0 );
      Color32[] pixels = null;

      Assert.That( CameraOutputPreview.TryConvert( frame, ref pixels, out var error ), Is.True, error );
      Assert.That( pixels[ 0 ], Is.EqualTo( new Color32( 0, 0, 0, 255 ) ) );
      Assert.That( pixels[ 1 ].r, Is.InRange( 127, 129 ) );
      Assert.That( pixels[ 1 ].g, Is.EqualTo( pixels[ 1 ].r ) );
      Assert.That( pixels[ 1 ].b, Is.EqualTo( pixels[ 1 ].r ) );
      Assert.That( pixels[ 1 ].a, Is.EqualTo( 255 ) );
      Assert.That( pixels[ 2 ], Is.EqualTo( new Color32( 255, 255, 255, 255 ) ) );
    }

    [Test]
    public void PackedRgbPixelsCanCrossWordBoundaries()
    {
      var frame = new ColorOutput.CapturedFrame( new uint[] { 0x008000ff, 0x000040ff },
                                                new Vector2Int( 2, 1 ), 3, ChannelType.U8, 1.0 );
      Color32[] pixels = new Color32[ 2 ];
      var originalBuffer = pixels;

      Assert.That( CameraOutputPreview.TryConvert( frame, ref pixels, out var error ), Is.True, error );
      Assert.That( pixels, Is.SameAs( originalBuffer ) );
      Assert.That( pixels[ 0 ], Is.EqualTo( new Color32( 255, 0, 128, 255 ) ) );
      Assert.That( pixels[ 1 ], Is.EqualTo( new Color32( 0, 255, 64, 255 ) ) );
    }

    [Test]
    public void RgAndRgbaChannelsArePreserved()
    {
      Color32[] pixels = null;
      var rg = new ColorOutput.CapturedFrame( new uint[] { 0x0000c040 },
                                             Vector2Int.one, 2, ChannelType.U8, 1.0 );
      Assert.That( CameraOutputPreview.TryConvert( rg, ref pixels, out var error ), Is.True, error );
      Assert.That( pixels[ 0 ], Is.EqualTo( new Color32( 64, 192, 0, 255 ) ) );

      var rgba = new ColorOutput.CapturedFrame( new uint[] { 0x80402010 },
                                               Vector2Int.one, 4, ChannelType.U8, 2.0 );
      Assert.That( CameraOutputPreview.TryConvert( rgba, ref pixels, out error ), Is.True, error );
      Assert.That( pixels[ 0 ], Is.EqualTo( new Color32( 16, 32, 64, 128 ) ) );
    }

    [Test]
    public void NonFiniteFloatValuesAreClampedForDisplay()
    {
      var frame = new ColorOutput.CapturedFrame( new uint[] { 0x7fc00000, 0x7f800000, 0xff800000 },
                                                new Vector2Int( 3, 1 ), 1, ChannelType.F32, 1.0 );
      Color32[] pixels = null;
      Assert.That( CameraOutputPreview.TryConvert( frame, ref pixels, out var error ), Is.True, error );
      Assert.That( pixels[ 0 ].r, Is.EqualTo( 0 ) );
      Assert.That( pixels[ 1 ].r, Is.EqualTo( 255 ) );
      Assert.That( pixels[ 2 ].r, Is.EqualTo( 0 ) );
    }

    [Test]
    public void IncompleteFramesAreRejected()
    {
      var frame = new ColorOutput.CapturedFrame( new uint[] { 0 }, new Vector2Int( 2, 1 ), 3, ChannelType.U8, 1.0 );
      Color32[] pixels = null;
      Assert.That( CameraOutputPreview.TryConvert( frame, ref pixels, out var error ), Is.False );
      Assert.That( error, Is.Not.Empty );
      Assert.That( pixels, Is.Null );
    }

    [Test]
    public void PreviewDoesNotConsumeUnreadOutputData()
    {
      var output = CreateOutputWithFrame();
      typeof( ColorOutput ).GetField( "m_hasUnreadData", BindingFlags.Instance | BindingFlags.NonPublic )
                           .SetValue( output, true );
      Color32[] pixels = null;

      Assert.That( CameraOutputPreview.TryConvert( output.LatestFrame, ref pixels, out var error ), Is.True, error );
      Assert.That( output.HasUnreadData(), Is.True );
      Assert.That( output.LatestFrame.IsValid, Is.True );
    }

    [TestCase( nameof( ColorOutput.Resolution ) )]
    [TestCase( nameof( ColorOutput.ChannelCount ) )]
    [TestCase( nameof( ColorOutput.ChannelType ) )]
    public void ChangingFrameLayoutInvalidatesThePreviousPreview( string property )
    {
      var output = CreateOutputWithFrame();
      if ( property == nameof( ColorOutput.Resolution ) )
        output.Resolution = new Vector2Int( 2, 1 );
      else if ( property == nameof( ColorOutput.ChannelCount ) )
        output.ChannelCount = 3;
      else
        output.ChannelType = ChannelType.U16;

      Assert.That( output.LatestFrame.IsValid, Is.False );
    }

    [Test]
    public void CaptureSettingsKeepTheLastCompletedFrameUntilTheNextCapture()
    {
      var output = CreateOutputWithFrame();
      var previous = output.LatestFrame;
      output.Gamma = 2.2f;
      output.Framerate = 25.0f;

      Assert.That( output.LatestFrame.IsValid, Is.True );
      Assert.That( output.LatestFrame.TimeStamp, Is.EqualTo( previous.TimeStamp ) );
      Assert.That( output.LatestFrame.Data.Equals( previous.Data ), Is.True );
    }

    [TestCase( DepthChannelType.U8 )]
    [TestCase( DepthChannelType.I8 )]
    [TestCase( DepthChannelType.U16 )]
    [TestCase( DepthChannelType.I16 )]
    [TestCase( DepthChannelType.U32 )]
    [TestCase( DepthChannelType.I32 )]
    [TestCase( DepthChannelType.U64 )]
    [TestCase( DepthChannelType.I64 )]
    [TestCase( DepthChannelType.F32 )]
    [TestCase( DepthChannelType.F64 )]
    public void DepthFormatsUseCapturedUnitsAndACommonRangeInMeters( DepthChannelType type )
    {
      uint[] words = type switch {
        DepthChannelType.U8 or DepthChannelType.I8 => new uint[] { 0x08040200 },
        DepthChannelType.U16 or DepthChannelType.I16 => new uint[] { 0x00020000, 0x00080004 },
        DepthChannelType.U32 or DepthChannelType.I32 => new uint[] { 0, 2, 4, 8 },
        DepthChannelType.U64 or DepthChannelType.I64 => new uint[] { 0, 0, 2, 0, 4, 0, 8, 0 },
        DepthChannelType.F32 => new uint[] { 0, 0x40000000, 0x40800000, 0x41000000 },
        _ => new uint[] { 0, 0, 0, 0x40000000, 0, 0x40100000, 0, 0x40200000 }
      };
      var frame = new DepthOutput.CapturedFrame( words, new Vector2Int( 4, 1 ), 1, type, 1.0, 0.5f );
      var pixels = new Color32[ 4 ];
      var originalBuffer = pixels;
      Assert.That( CameraOutputPreview.TryConvert( frame, 4.0f, ref pixels, out var error ), Is.True, error );
      Assert.That( pixels, Is.SameAs( originalBuffer ) );
      Assert.That( pixels, Is.EqualTo( new[] { new Color32( 0, 0, 0, 255 ), new Color32( 191, 191, 191, 255 ),
                                             new Color32( 128, 128, 128, 255 ), new Color32( 0, 0, 0, 255 ) } ) );
    }

    [TestCase( DepthChannelType.F32 )]
    [TestCase( DepthChannelType.F64 )]
    public void InvalidAndMissingDepthReadingsAreBlack( DepthChannelType type )
    {
      var words = type == DepthChannelType.F32 ?
        new uint[] { 0x7fc00000, 0x7f800000, 0xff800000, 0xbf800000, 0, 0x3f800000 } :
        new uint[] { 0, 0x7ff80000, 0, 0x7ff00000, 0, 0xfff00000, 0, 0xbff00000, 0, 0, 0, 0x3ff00000 };
      var frame = new DepthOutput.CapturedFrame( words, new Vector2Int( 6, 1 ), 1, type, 1.0 );
      Color32[] pixels = null;
      Assert.That( CameraOutputPreview.TryConvert( frame, 4.0f, ref pixels, out var error ), Is.True, error );
      for ( int i = 0; i < 5; ++i )
        Assert.That( pixels[ i ], Is.EqualTo( new Color32( 0, 0, 0, 255 ) ) );
      Assert.That( pixels[ 5 ], Is.EqualTo( new Color32( 191, 191, 191, 255 ) ) );
    }

    [TestCase( 0.0f )]
    [TestCase( -1.0f )]
    [TestCase( float.NaN )]
    [TestCase( float.PositiveInfinity )]
    public void InvalidDepthPreviewRangesAreRejected( float range )
    {
      var frame = new DepthOutput.CapturedFrame( new uint[] { 1 }, Vector2Int.one, 1, DepthChannelType.U32, 1.0 );
      Color32[] pixels = null;
      Assert.That( CameraOutputPreview.TryConvert( frame, range, ref pixels, out var error ), Is.False );
      Assert.That( error, Is.Not.Empty );
      Assert.That( pixels, Is.Null );
    }

    [Test]
    public void IncompleteDepthFramesAreRejected()
    {
      var frame = new DepthOutput.CapturedFrame( new uint[] { 1 }, new Vector2Int( 2, 1 ), 1, DepthChannelType.F64, 1.0 );
      Color32[] pixels = null;
      Assert.That( CameraOutputPreview.TryConvert( frame, 10.0f, ref pixels, out var error ), Is.False );
      Assert.That( error, Is.Not.Empty );
      Assert.That( pixels, Is.Null );
    }

    private static ColorOutput CreateOutputWithFrame()
    {
      var output = new ColorOutput { Resolution = Vector2Int.one };
      var frame = new ColorOutput.CapturedFrame( new uint[] { 0xffffffff }, Vector2Int.one, 4, ChannelType.U8, 1.0 );
      typeof( ColorOutput ).GetProperty( nameof( ColorOutput.LatestFrame ) ).GetSetMethod( true )
                           .Invoke( output, new object[] { frame } );
      return output;
    }
  }
}
