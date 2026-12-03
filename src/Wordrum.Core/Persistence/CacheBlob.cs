using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Wordrum.Core.Persistence;

/// <summary>
/// The analysis cache's file format (Docs/PLAN.md §7.2): a short header, a few doubles (rates, durations), then float
/// arrays, all little-endian. Anything that doesn't read back exactly is treated as a miss, never an error.
/// </summary>
public static class CacheBlob
{
    private const uint Magic = 0x42435257; // "WRCB"
    private const int FormatVersion = 1;

    public static byte[] Write(IReadOnlyList<double> scalars, IReadOnlyList<float[]> arrays)
    {
        int size = 16 + 8 * scalars.Count + arrays.Sum(a => 4 + 4 * a.Length);
        byte[] bytes = new byte[size];
        Span<byte> span = bytes;
        BinaryPrimitives.WriteUInt32LittleEndian(span, Magic);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], FormatVersion);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], scalars.Count);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], arrays.Count);
        int at = 16;
        foreach (double value in scalars)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(span[at..], value);
            at += 8;
        }
        foreach (float[] array in arrays)
        {
            BinaryPrimitives.WriteInt32LittleEndian(span[at..], array.Length);
            at += 4;
            if (BitConverter.IsLittleEndian)
                MemoryMarshal.AsBytes(array.AsSpan()).CopyTo(span[at..]);
            else
                for (int i = 0; i < array.Length; i++)
                    BinaryPrimitives.WriteSingleLittleEndian(span[(at + 4 * i)..], array[i]);
            at += 4 * array.Length;
        }
        return bytes;
    }

    /// <summary>The scalars and arrays <see cref="Write"/> stored, or null when the bytes aren't a whole blob.</summary>
    public static (double[] Scalars, float[][] Arrays)? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 16 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic || BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]) != FormatVersion)
            return null;
        int scalarCount = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]);
        int arrayCount = BinaryPrimitives.ReadInt32LittleEndian(bytes[12..]);
        if (scalarCount < 0 || arrayCount < 0 || 16L + 8L * scalarCount > bytes.Length)
            return null;
        int at = 16;
        double[] scalars = new double[scalarCount];
        for (int i = 0; i < scalarCount; i++, at += 8)
            scalars[i] = BinaryPrimitives.ReadDoubleLittleEndian(bytes[at..]);
        float[][] arrays = new float[arrayCount][];
        for (int a = 0; a < arrayCount; a++)
        {
            if (at + 4 > bytes.Length)
                return null;
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);
            at += 4;
            if (length < 0 || at + 4L * length > bytes.Length)
                return null;
            float[] array = new float[length];
            for (int i = 0; i < length; i++)
                array[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes[(at + 4 * i)..]);
            arrays[a] = array;
            at += 4 * length;
        }
        return at == bytes.Length ? (scalars, arrays) : null;
    }
}
