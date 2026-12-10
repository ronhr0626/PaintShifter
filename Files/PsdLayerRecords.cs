using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace PaintShifter.Files;

// Reads and patches the blend mode of each layer directly in a PSD file.
// Needed because ImageMagick writes and reads hidden layers as "Normal".
// Only plain PSD (version 1) is handled; anything else is left untouched.
public static class PsdLayerRecords
{
    // Byte position of the 4-letter blend key of every layer record (bottom layer first)
    public static List<int> FindBlendKeys(byte[] psd)
    {
        var keys = new List<int>();
        try
        {
            if (psd.Length < 30 || Encoding.ASCII.GetString(psd, 0, 4) != "8BPS" || ReadU16(psd, 4) != 1)
                return keys;

            int pos = 26;
            pos += 4 + ReadI32(psd, pos);   // colour mode data
            pos += 4 + ReadI32(psd, pos);   // image resources
            pos += 4;                       // layer and mask info length
            int layerInfoLength = ReadI32(psd, pos);
            pos += 4;
            if (layerInfoLength == 0) return keys;

            int count = Math.Abs((short)ReadU16(psd, pos));
            pos += 2;

            for (int i = 0; i < count; i++)
            {
                pos += 16;                              // top, left, bottom, right
                int channels = ReadU16(psd, pos);
                pos += 2 + channels * 6;                // channel id (2) + data length (4)
                if (Encoding.ASCII.GetString(psd, pos, 4) != "8BIM") return new List<int>();
                keys.Add(pos + 4);                      // blend key comes right after the signature
                pos += 4 + 4 + 4;                       // signature, blend key, opacity/clipping/flags/filler
                pos += 4 + ReadI32(psd, pos);           // extra data (mask, blending ranges, name…)
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            return new List<int>();
        }
        catch (IndexOutOfRangeException)
        {
            return new List<int>();
        }
        return keys;
    }

    // The 4-letter blend keys, e.g. "mul ", "scrn", "norm"
    public static List<string> ReadBlendKeys(byte[] psd)
    {
        var result = new List<string>();
        foreach (var pos in FindBlendKeys(psd))
            result.Add(Encoding.ASCII.GetString(psd, pos, 4));
        return result;
    }

    // Writes the given keys into the file (same order as the layers). Returns false if the file looks different
    public static bool WriteBlendKeys(byte[] psd, IReadOnlyList<string> keys)
    {
        var positions = FindBlendKeys(psd);
        if (positions.Count != keys.Count) return false;
        for (int i = 0; i < keys.Count; i++)
            Encoding.ASCII.GetBytes(keys[i], 0, 4, psd, positions[i]);
        return true;
    }

    private static int ReadU16(byte[] b, int pos) => (b[pos] << 8) | b[pos + 1];
    private static int ReadI32(byte[] b, int pos) => (b[pos] << 24) | (b[pos + 1] << 16) | (b[pos + 2] << 8) | b[pos + 3];
}
