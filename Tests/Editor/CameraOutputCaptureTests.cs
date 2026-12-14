using AGXUnity.Sensor;
using AGXUnityEditor.Utils;
using NUnit.Framework;
using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using ChannelType = agxSensor.CameraColorOutput.ChannelType;

namespace AGXUnityTesting.Editor
{
  public class CameraOutputCaptureTests
  {
    private delegate bool StoreFrame( ReadOnlySpan<uint> data, int generation, Vector2Int resolution,
                                      uint channelCount, ChannelType channelType, double timeStamp );

    [TestCase( ChannelType.U8, 3 )]
    [TestCase( ChannelType.I8, 3 )]
    [TestCase( ChannelType.U16, 5 )]
    [TestCase( ChannelType.I16, 5 )]
    [TestCase( ChannelType.U32, 9 )]
    [TestCase( ChannelType.I32, 9 )]
    [TestCase( ChannelType.F32, 9 )]
    [TestCase( ChannelType.U64, 18 )]
    [TestCase( ChannelType.I64, 18 )]
    [TestCase( ChannelType.F64, 18 )]
    public void ReadbacksContinueAcrossChannelTypeChanges( ChannelType type, int wordCount )
    {
      var output = CreateOutput();
      Assert.That( Store( output, new uint[ 3 ], Generation( output ), 1.0 ), Is.True );

      output.ChannelType = type;
      var words = new uint[ wordCount ];
      for ( int i = 0; i < words.Length; ++i )
        words[ i ] = 0xa0000000u + (uint)i;

      Assert.That( Store( output, words, Generation( output ), 2.0 ), Is.True );
      Assert.That( output.LatestFrame.IsValid, Is.True );
      Assert.That( output.LatestFrame.ChannelType, Is.EqualTo( type ) );
      Assert.That( output.LatestFrame.Data.ToArray(), Is.EqualTo( words ) );
      Assert.That( output.LatestFrame.TimeStamp, Is.EqualTo( 2.0 ) );

      output.ChannelType = ChannelType.U8;
      Assert.That( Store( output, new uint[ 3 ], Generation( output ), 3.0 ), Is.True );
      Assert.That( output.LatestFrame.ChannelType, Is.EqualTo( ChannelType.U8 ) );
      Assert.That( output.LatestFrame.Data.Length, Is.EqualTo( 3 ) );
      Assert.That( output.LatestFrame.TimeStamp, Is.EqualTo( 3.0 ) );
    }

    [Test]
    public void OldReadbacksAreRejectedEvenWhenFormatsUseTheSameBufferSize()
    {
      var output = CreateOutput();
      output.ChannelType = ChannelType.U32;
      int previousGeneration = Generation( output );
      output.ChannelType = ChannelType.F32;

      Assert.That( Store( output, new uint[ 9 ], previousGeneration, 1.0, ChannelType.U32 ), Is.False );
      Assert.That( output.LatestFrame.IsValid, Is.False );
      Assert.That( Store( output, new uint[ 9 ], Generation( output ), 1.0 ), Is.True );
      Assert.That( output.LatestFrame.ChannelType, Is.EqualTo( ChannelType.F32 ) );
    }

    [Test]
    public void IncompleteReadbackDoesNotPreventACompleteFrameWithTheSameTimeStamp()
    {
      var output = CreateOutput();
      output.ChannelType = ChannelType.U16;
      Assert.That( Store( output, new uint[ 4 ], Generation( output ), 1.0 ), Is.False );
      Assert.That( output.LatestFrame.IsValid, Is.False );
      Assert.That( Store( output, new uint[ 5 ], Generation( output ), 1.0 ), Is.True );
      Assert.That( output.LatestFrame.Data.Length, Is.EqualTo( 5 ) );
    }

    [Test]
    public void OlderReadbacksCannotReplaceTheLatestFrame()
    {
      var output = CreateOutput();
      var words = new uint[] { 1, 2, 3 };
      Assert.That( Store( output, words, Generation( output ), 2.0 ), Is.True );
      Assert.That( Store( output, new uint[ 3 ], Generation( output ), 1.0 ), Is.False );
      Assert.That( output.LatestFrame.TimeStamp, Is.EqualTo( 2.0 ) );
      Assert.That( output.LatestFrame.Data.ToArray(), Is.EqualTo( words ) );
    }

    [Test]
    public void DisposedOutputsRejectPendingReadbacks()
    {
      var output = CreateOutput();
      typeof( ColorOutput ).GetField( "m_disposed", BindingFlags.Instance | BindingFlags.NonPublic ).SetValue( output, true );
      Assert.That( Store( output, new uint[ 3 ], Generation( output ), 1.0 ), Is.False );
      Assert.That( output.LatestFrame.IsValid, Is.False );
    }

    [UnityTest]
    public IEnumerator ComputeReadbacksSurviveSwitchingThroughEveryChannelType()
    {
      if ( !SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback )
        Assert.Ignore( "This test requires compute shaders and GPU readback." );

      var shader = Resources.Load<ComputeShader>( "Shaders/Compute/CameraColorOutputPass" );
      Assert.That( shader, Is.Not.Null );
      int kernel = shader.FindKernel( "ColorOutputPass" );
      var source = new Texture2D( 1, 1, TextureFormat.RGBAFloat, false, true );
      ComputeBuffer buffer = null;
      try {
        source.SetPixel( 0, 0, new Color( 0.25f, 0.5f, 0.75f, 1.0f ) );
        source.Apply();
        shader.SetTexture( kernel, "Source", source );
        shader.SetInts( "OutputResolution", 3, 1 );
        shader.SetInt( "ChannelCount", 3 );
        shader.SetFloats( "IlluminanceCutoff", 0.0f, 1.0f );
        shader.SetFloat( "GammaInv", 1.0f );
        shader.SetMatrix( "ColorMapping", Matrix4x4.identity );

        var types = new[] { ChannelType.U8, ChannelType.I8, ChannelType.U16, ChannelType.I16,
                            ChannelType.U32, ChannelType.I32, ChannelType.F32, ChannelType.U64,
                            ChannelType.I64, ChannelType.F64, ChannelType.U8 };
        var wordCounts = new[] { 3, 3, 5, 5, 9, 9, 9, 18, 18, 18, 3 };
        var output = CreateOutput();
        Color32[] pixels = null;
        for ( int i = 0; i < types.Length; ++i ) {
          output.ChannelType = types[ i ];
          buffer = new ComputeBuffer( wordCounts[ i ], sizeof( uint ) );
          shader.SetBuffer( kernel, "Result", buffer );
          shader.SetInt( "OutputType", (int)types[ i ] );
          shader.Dispatch( kernel, 1, 1, 1 );

          var request = AsyncGPUReadback.Request( buffer );
          while ( !request.done )
            yield return null;
          Assert.That( request.hasError, Is.False, $"Readback failed for {types[ i ]}." );

          var words = new uint[ wordCounts[ i ] ];
          request.GetData<uint>().CopyTo( words );
          Assert.That( Store( output, words, Generation( output ), i + 1.0 ), Is.True );
          Assert.That( CameraOutputPreview.TryConvert( output.LatestFrame, ref pixels, out var error ), Is.True, error );
          foreach ( var pixel in pixels ) {
            Assert.That( pixel.r, Is.EqualTo( 64 ).Within( 2 ), $"Red channel for {types[ i ]}." );
            Assert.That( pixel.g, Is.EqualTo( 128 ).Within( 2 ), $"Green channel for {types[ i ]}." );
            Assert.That( pixel.b, Is.EqualTo( 191 ).Within( 2 ), $"Blue channel for {types[ i ]}." );
          }
          buffer.Release();
          buffer = null;
        }
      }
      finally {
        buffer?.Release();
        UnityEngine.Object.DestroyImmediate( source );
      }
    }

    [UnityTest]
    public IEnumerator ComputeReadbacksPreserveSharpPixelsAtMatchingAndReducedResolutions()
    {
      if ( !SystemInfo.supportsComputeShaders || !SystemInfo.supportsAsyncGPUReadback )
        Assert.Ignore( "This test requires compute shaders and GPU readback." );

      const int width = 17;
      const int height = 11;
      const int channels = 3;
      var shader = Resources.Load<ComputeShader>( "Shaders/Compute/CameraColorOutputPass" );
      Assert.That( shader, Is.Not.Null );
      int kernel = shader.FindKernel( "ColorOutputPass" );
      shader.SetInts( "OutputResolution", width, height );
      shader.SetInt( "ChannelCount", channels );
      shader.SetFloats( "IlluminanceCutoff", 0.0f, 1.0f );
      shader.SetFloat( "GammaInv", 1.0f );
      shader.SetMatrix( "ColorMapping", Matrix4x4.identity );

      foreach ( int scale in new[] { 1, 2 } ) {
        var source = new Texture2D( width * scale, height * scale, TextureFormat.RGBAFloat, false, true ) {
          filterMode = FilterMode.Bilinear,
          wrapMode = TextureWrapMode.Clamp
        };
        ComputeBuffer buffer = null;
        try {
          var sourcePixels = new Color[ source.width * source.height ];
          for ( int y = 0; y < source.height; ++y )
            for ( int x = 0; x < source.width; ++x )
              sourcePixels[ y * source.width + x ] = ( x / scale + y / scale ) % 2 == 0 ?
                new Color( 0.125f, 0.875f, 0.125f, 1.0f ) : new Color( 0.875f, 0.125f, 0.875f, 1.0f );
          source.SetPixels( sourcePixels );
          source.Apply();
          shader.SetTexture( kernel, "Source", source );

          foreach ( var type in new[] { ChannelType.U8, ChannelType.F32 } ) {
            int channelSize = type == ChannelType.U8 ? 1 : sizeof( float );
            int wordCount = ( width * height * channels * channelSize + 3 ) / 4;
            buffer = new ComputeBuffer( wordCount, sizeof( uint ) );
            shader.SetBuffer( kernel, "Result", buffer );
            shader.SetInt( "OutputType", (int)type );
            shader.Dispatch( kernel, Mathf.CeilToInt( width / 8.0f ), Mathf.CeilToInt( height / 8.0f ), 1 );

            var request = AsyncGPUReadback.Request( buffer );
            while ( !request.done )
              yield return null;
            Assert.That( request.hasError, Is.False );
            var words = new uint[ wordCount ];
            request.GetData<uint>().CopyTo( words );
            var frame = new ColorOutput.CapturedFrame( words, new Vector2Int( width, height ), channels, type, 1.0 );
            Color32[] pixels = null;
            Assert.That( CameraOutputPreview.TryConvert( frame, ref pixels, out var error ), Is.True, error );
            for ( int y = 0; y < height; ++y ) {
              for ( int x = 0; x < width; ++x ) {
                bool even = ( x + y ) % 2 == 0;
                var pixel = pixels[ y * width + x ];
                string context = $"Pixel ({x}, {y}), {type}, source scale {scale}";
                Assert.That( pixel.r, Is.EqualTo( even ? 32 : 223 ).Within( 2 ), context );
                Assert.That( pixel.g, Is.EqualTo( even ? 223 : 32 ).Within( 2 ), context );
                Assert.That( pixel.b, Is.EqualTo( even ? 32 : 223 ).Within( 2 ), context );
              }
            }
            buffer.Release();
            buffer = null;
          }
        }
        finally {
          buffer?.Release();
          UnityEngine.Object.DestroyImmediate( source );
        }
      }
    }

    private static ColorOutput CreateOutput() => new ColorOutput {
      Resolution = new Vector2Int( 3, 1 ),
      ChannelCount = 3
    };

    private static int Generation( ColorOutput output ) =>
      (int)typeof( ColorOutput ).GetField( "m_captureGeneration", BindingFlags.Instance | BindingFlags.NonPublic ).GetValue( output );

    private static bool Store( ColorOutput output, uint[] words, int generation, double timeStamp, ChannelType? type = null )
    {
      var method = typeof( ColorOutput ).GetMethod( "StoreCapturedFrame", BindingFlags.Instance | BindingFlags.NonPublic );
      var store = (StoreFrame)method.CreateDelegate( typeof( StoreFrame ), output );
      return store( words, generation, output.Resolution, output.ChannelCount, type ?? output.ChannelType, timeStamp );
    }
  }
}
