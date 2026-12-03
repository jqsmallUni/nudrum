namespace Wordrum.Analysis.Dsp;

/// <summary>
/// An in-place radix-2 FFT. Small and dependency-free so it runs the same on desktop and WebAssembly. One instance per
/// size; it holds the twiddle factors and bit-reversal table, and is not thread-safe while transforming.
/// </summary>
public sealed class Fft
{
    private readonly int[] reversed;
    private readonly double[] cos;
    private readonly double[] sin;

    public Fft(int size)
    {
        if (size < 2 || (size & (size - 1)) != 0)
            throw new ArgumentOutOfRangeException(nameof(size), "The FFT size must be a power of two.");
        Size = size;

        int bits = System.Numerics.BitOperations.Log2((uint)size);
        reversed = new int[size];
        for (int i = 0; i < size; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++)
                r |= ((i >> b) & 1) << (bits - 1 - b);
            reversed[i] = r;
        }

        cos = new double[size / 2];
        sin = new double[size / 2];
        for (int i = 0; i < size / 2; i++)
        {
            cos[i] = Math.Cos(-2 * Math.PI * i / size);
            sin[i] = Math.Sin(-2 * Math.PI * i / size);
        }
    }

    public int Size { get; }

    /// <summary>Forward transform of (<paramref name="re"/>, <paramref name="im"/>), in place.</summary>
    public void Forward(Span<double> re, Span<double> im)
    {
        for (int i = 0; i < Size; i++)
        {
            int j = reversed[i];
            if (j > i)
            {
                (re[i], re[j]) = (re[j], re[i]);
                (im[i], im[j]) = (im[j], im[i]);
            }
        }

        for (int length = 2; length <= Size; length <<= 1)
        {
            int half = length / 2, step = Size / length;
            for (int start = 0; start < Size; start += length)
            {
                for (int k = 0; k < half; k++)
                {
                    double wr = cos[k * step], wi = sin[k * step];
                    int a = start + k, b = a + half;
                    double tr = re[b] * wr - im[b] * wi;
                    double ti = re[b] * wi + im[b] * wr;
                    re[b] = re[a] - tr;
                    im[b] = im[a] - ti;
                    re[a] += tr;
                    im[a] += ti;
                }
            }
        }
    }

    /// <summary>Magnitudes of bins 0..Size/2 of a real signal (overwrites <paramref name="re"/> and <paramref name="im"/>).</summary>
    public void Magnitudes(Span<double> re, Span<double> im, Span<double> magnitudes)
    {
        Forward(re, im);
        for (int k = 0; k <= Size / 2; k++)
            magnitudes[k] = Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
    }
}
