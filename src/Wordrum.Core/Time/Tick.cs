using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wordrum.Core.Time;

/// <summary>
/// A musical position or duration, counted in ticks of a quarter-note beat.
/// 960 divides evenly into every grid Wordrum uses: 16th = 240, 32nd = 120, 16th triplet = 160, 32nd triplet = 80.
/// </summary>
[JsonConverter(typeof(TickJsonConverter))]
public readonly record struct Tick(long Value) : IComparable<Tick>
{
    public const int PerBeat = 960;

    public static readonly Tick Zero = new(0);

    public double Beats => (double)Value / PerBeat;

    public static Tick FromBeats(double beats) => new((long)Math.Round(beats * PerBeat, MidpointRounding.AwayFromZero));

    /// <summary>A position given as a fraction of beats, as in the legacy JSON format (<c>numerator / denominator</c>).</summary>
    public static Tick FromBeats(long numerator, long denominator)
    {
        if (denominator == 0)
            throw new ArgumentOutOfRangeException(nameof(denominator), "Denominator must not be zero.");
        return new((long)Math.Round((double)numerator * PerBeat / denominator, MidpointRounding.AwayFromZero));
    }

    public int CompareTo(Tick other) => Value.CompareTo(other.Value);

    public static Tick operator +(Tick a, Tick b) => new(a.Value + b.Value);
    public static Tick operator -(Tick a, Tick b) => new(a.Value - b.Value);
    public static Tick operator -(Tick a) => new(-a.Value);
    public static Tick operator *(Tick a, long factor) => new(a.Value * factor);
    public static bool operator <(Tick a, Tick b) => a.Value < b.Value;
    public static bool operator >(Tick a, Tick b) => a.Value > b.Value;
    public static bool operator <=(Tick a, Tick b) => a.Value <= b.Value;
    public static bool operator >=(Tick a, Tick b) => a.Value >= b.Value;

    public static Tick Min(Tick a, Tick b) => a <= b ? a : b;
    public static Tick Max(Tick a, Tick b) => a >= b ? a : b;

    public override string ToString() => $"{Value}t";
}

/// <summary>Writes a <see cref="Tick"/> as a plain JSON number.</summary>
public sealed class TickJsonConverter : JsonConverter<Tick>
{
    public override Tick Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetInt64());

    public override void Write(Utf8JsonWriter writer, Tick value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
}
