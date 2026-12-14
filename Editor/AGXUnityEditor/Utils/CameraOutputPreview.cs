using AGXUnity.Sensor;
using System;
using UnityEngine;
using ChannelType = agxSensor.CameraColorOutput.ChannelType;

namespace AGXUnityEditor.Utils
{
  public static class CameraOutputPreview
  {
    public static bool TryConvert( ColorOutput.CapturedFrame frame, ref Color32[] pixels, out string error )
    {
      if ( !ValidateFrame( frame.Data, frame.Resolution, frame.ChannelCount, frame.ChannelType,
                           out int pixelCount, out error ) )
        return false;

      if ( pixels == null || pixels.Length != pixelCount )
        pixels = new Color32[ pixelCount ];

      var words = frame.Data.Span;
      for ( int i = 0; i < pixels.Length; ++i ) {
        long offset = (long)i * frame.ChannelCount;
        byte r = ToByte( ReadChannel( words, offset, frame.ChannelType ) );
        byte g = frame.ChannelCount == 1 ? r : ToByte( ReadChannel( words, offset + 1, frame.ChannelType ) );
        byte b = frame.ChannelCount == 1 ? r : frame.ChannelCount > 2 ?
                   ToByte( ReadChannel( words, offset + 2, frame.ChannelType ) ) : (byte)0;
        byte a = frame.ChannelCount == 4 ? ToByte( ReadChannel( words, offset + 3, frame.ChannelType ) ) : (byte)255;
        pixels[ i ] = new Color32( r, g, b, a );
      }
      return true;
    }

    public static bool TryConvert( DepthOutput.CapturedFrame frame, float maximumDepth,
                                   ref Color32[] pixels, out string error )
    {
      if ( !( maximumDepth > 0 ) || float.IsInfinity( maximumDepth ) ) {
        error = "The depth preview range must be a positive finite distance.";
        return false;
      }
      if ( !( frame.DepthUnit > 0 ) || float.IsInfinity( frame.DepthUnit ) || frame.ChannelCount != 1 ) {
        error = "The captured depth frame has an invalid depth unit or channel count.";
        return false;
      }
      var type = (ChannelType)(int)frame.ChannelType;
      if ( !ValidateFrame( frame.Data, frame.Resolution, frame.ChannelCount, type, out int pixelCount, out error ) )
        return false;
      if ( pixels == null || pixels.Length != pixelCount )
        pixels = new Color32[ pixelCount ];

      var words = frame.Data.Span;
      for ( int i = 0; i < pixels.Length; ++i ) {
        double depth = ReadRawChannel( words, i, type ) * frame.DepthUnit;
        byte gray = depth > 0 && !double.IsInfinity( depth ) ? ToByte( 1.0 - depth / maximumDepth ) : (byte)0;
        pixels[ i ] = new Color32( gray, gray, gray, 255 );
      }
      return true;
    }

    private static bool ValidateFrame( ReadOnlyMemory<uint> data, Vector2Int resolution, uint channelCount,
                                       ChannelType type, out int pixelCount, out string error )
    {
      pixelCount = 0;
      error = null;
      int channelSize = GetChannelSize( type );
      if ( channelSize == 0 ) {
        error = "This output format cannot be previewed.";
        return false;
      }

      long count = (long)resolution.x * resolution.y;
      if ( resolution.x < 1 || resolution.y < 1 || count > int.MaxValue || channelCount < 1 || channelCount > 4 ) {
        error = "The captured frame has invalid dimensions or channel count.";
        return false;
      }

      long requiredWords = ( count * channelCount * channelSize + 3 ) / 4;
      if ( data.Length < requiredWords ) {
        error = "The captured frame is incomplete.";
        return false;
      }

      pixelCount = (int)count;
      return true;
    }

    private static int GetChannelSize( ChannelType type ) => type switch
    {
      ChannelType.U8 or ChannelType.I8 => 1,
      ChannelType.U16 or ChannelType.I16 => 2,
      ChannelType.U32 or ChannelType.I32 or ChannelType.F32 => 4,
      ChannelType.U64 or ChannelType.I64 or ChannelType.F64 => 8,
      _ => 0
    };

    private static double ReadChannel( ReadOnlySpan<uint> words, long index, ChannelType type )
    {
      double value = ReadRawChannel( words, index, type );
      return type switch {
        ChannelType.U8 => value / byte.MaxValue,
        ChannelType.I8 => value / sbyte.MaxValue,
        ChannelType.U16 => value / ushort.MaxValue,
        ChannelType.I16 => value / short.MaxValue,
        ChannelType.U32 => value / uint.MaxValue,
        ChannelType.I32 => value / int.MaxValue,
        ChannelType.U64 => value / ulong.MaxValue,
        ChannelType.I64 => value / long.MaxValue,
        _ => value
      };
    }

    private static double ReadRawChannel( ReadOnlySpan<uint> words, long index, ChannelType type )
    {
      switch ( type ) {
        case ChannelType.U8:
          return ( words[ (int)( index / 4 ) ] >> (int)( index % 4 * 8 ) ) & 0xffu;
        case ChannelType.I8:
          return unchecked( (sbyte)( words[ (int)( index / 4 ) ] >> (int)( index % 4 * 8 ) ) );
        case ChannelType.U16:
          return ( words[ (int)( index / 2 ) ] >> (int)( index % 2 * 16 ) ) & 0xffffu;
        case ChannelType.I16:
          return unchecked( (short)( words[ (int)( index / 2 ) ] >> (int)( index % 2 * 16 ) ) );
        case ChannelType.U32:
          return words[ (int)index ];
        case ChannelType.I32:
          return unchecked( (int)words[ (int)index ] );
        case ChannelType.F32:
          return BitConverter.Int32BitsToSingle( unchecked( (int)words[ (int)index ] ) );
        case ChannelType.U64:
          return ReadUInt64( words, index );
        case ChannelType.I64:
          return unchecked( (long)ReadUInt64( words, index ) );
        case ChannelType.F64:
          return BitConverter.Int64BitsToDouble( unchecked( (long)ReadUInt64( words, index ) ) );
        default:
          return 0.0;
      }
    }

    private static ulong ReadUInt64( ReadOnlySpan<uint> words, long index ) =>
      words[ (int)( index * 2 ) ] | ( (ulong)words[ (int)( index * 2 + 1 ) ] << 32 );

    private static byte ToByte( double value )
    {
      if ( !( value > 0.0 ) )
        return 0;
      return value >= 1.0 ? (byte)255 : (byte)( value * 255.0 + 0.5 );
    }
  }
}
