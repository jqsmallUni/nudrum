using System.Text.Json;
using System.Text.Json.Serialization;

namespace Wordrum.Core.Model;

/// <summary>
/// A stable entity ID. IDs come from one per-project counter (<see cref="ProjectMeta.NextId"/>) and are never reused,
/// so the visualisation can refer to song entities safely across edits.
/// </summary>
public interface IEntityId<TSelf> where TSelf : struct, IEntityId<TSelf>
{
    int Value { get; }

    static abstract TSelf FromValue(int value);
}

[JsonConverter(typeof(EntityIdJsonConverter<PhraseId>))]
public readonly record struct PhraseId(int Value) : IEntityId<PhraseId>
{
    public static PhraseId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<WordId>))]
public readonly record struct WordId(int Value) : IEntityId<WordId>
{
    public static WordId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<SyllableId>))]
public readonly record struct SyllableId(int Value) : IEntityId<SyllableId>
{
    public static SyllableId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<SectionId>))]
public readonly record struct SectionId(int Value) : IEntityId<SectionId>
{
    public static SectionId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<RhymeGroupId>))]
public readonly record struct RhymeGroupId(int Value) : IEntityId<RhymeGroupId>
{
    public static RhymeGroupId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<DrumVoiceId>))]
public readonly record struct DrumVoiceId(int Value) : IEntityId<DrumVoiceId>
{
    public static DrumVoiceId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<DrumHitId>))]
public readonly record struct DrumHitId(int Value) : IEntityId<DrumHitId>
{
    public static DrumHitId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<FontId>))]
public readonly record struct FontId(int Value) : IEntityId<FontId>
{
    public static FontId FromValue(int value) => new(value);
}

[JsonConverter(typeof(EntityIdJsonConverter<StyleId>))]
public readonly record struct StyleId(int Value) : IEntityId<StyleId>
{
    public static StyleId FromValue(int value) => new(value);
}

/// <summary>Writes an ID as a plain number, and as a string when it is a dictionary key.</summary>
public sealed class EntityIdJsonConverter<TId> : JsonConverter<TId> where TId : struct, IEntityId<TId>
{
    public override TId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => TId.FromValue(reader.GetInt32());

    public override void Write(Utf8JsonWriter writer, TId value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);

    public override TId ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        int.TryParse(reader.GetString(), out int value)
            ? TId.FromValue(value)
            : throw new JsonException($"'{reader.GetString()}' is not a valid {typeof(TId).Name}.");

    public override void WriteAsPropertyName(Utf8JsonWriter writer, TId value, JsonSerializerOptions options) =>
        writer.WritePropertyName(value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
