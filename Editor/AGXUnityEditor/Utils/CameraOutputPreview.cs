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
      error = null;
      int channelSize = GetChannelSize( frame.ChannelType );
      if ( channelSize == 0 ) {
        error = "This output format cannot be previewed.";
        return false;
      }

      long pixelCount = (long)frame.Resolution.x * frame.Resolution.y;
      if ( frame.Resolution.x < 1 || frame.Resolution.y < 1 || pixelCount > int.MaxValue ||
           frame.ChannelCount < 1 || frame.ChannelCount > 4 ) {
        error = "The captured frame has invalid dimensions or channel count.";
        return false;
      }

      long requiredWords = ( pixelCount * frame.ChannelCount * channelSize + 3 ) / 4;
      if ( frame.Data.Length < requiredWords ) {
        error = "The captured frame is incomplete.";
        return false;
      }

      if ( pixels == null || pixels.Length != pixelCount )
        pixels = new Color32[ (int)pixelCount ];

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
      switch ( type ) {
        case ChannelType.U8:
          return ( ( words[ (int)( index / 4 ) ] >> (int)( index % 4 * 8 ) ) & 0xffu ) / 255.0;
        case ChannelType.I8:
          return unchecked( (sbyte)( words[ (int)( index / 4 ) ] >> (int)( index % 4 * 8 ) ) ) / 127.0;
        case ChannelType.U16:
          return ( ( words[ (int)( index / 2 ) ] >> (int)( index % 2 * 16 ) ) & 0xffffu ) / 65535.0;
        case ChannelType.I16:
          return unchecked( (short)( words[ (int)( index / 2 ) ] >> (int)( index % 2 * 16 ) ) ) / 32767.0;
        case ChannelType.U32:
          return words[ (int)index ] / (double)uint.MaxValue;
        case ChannelType.I32:
          return unchecked( (int)words[ (int)index ] ) / (double)int.MaxValue;
        case ChannelType.F32:
          return BitConverter.Int32BitsToSingle( unchecked( (int)words[ (int)index ] ) );
        case ChannelType.U64:
          return ReadUInt64( words, index ) / (double)ulong.MaxValue;
        case ChannelType.I64:
          return unchecked( (long)ReadUInt64( words, index ) ) / (double)long.MaxValue;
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
