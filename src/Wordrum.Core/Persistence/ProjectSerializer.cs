using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Wordrum.Core.Model;

namespace Wordrum.Core.Persistence;

/// <summary>The layout of a <c>.wordrum</c> project folder (Docs/PLAN.md §8, Persistence).</summary>
public static class ProjectPackage
{
    public const string Extension = ".wordrum";
    public const string ProjectFileName = "project.json";
    public const string AudioFolderName = "audio";
    public const string FontsFolderName = "fonts";
    public const string CacheFolderName = "cache";
}

public sealed class ProjectFormatException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Reads and writes <c>project.json</c>. Older schema versions are upgraded on load through <see cref="Migrations"/>.
/// </summary>
/// <remarks>
/// The model's properties are <c>{ get; set; }</c> rather than <c>init</c>, and must stay so: the source-generated
/// reader sets every <c>init</c> property in one object initializer, so a property missing from an older file would be
/// set to zero or null instead of keeping its default. With setters it only sets the properties the file has.
/// </remarks>
public static class ProjectSerializer
{
    public const int CurrentSchemaVersion = 7;

    // Key N upgrades the JSON of schema version N to N + 1, so old project files keep opening.
    private static readonly ImmutableDictionary<int, Func<JsonObject, JsonObject>> Migrations =
        ImmutableDictionary<int, Func<JsonObject, JsonObject>>.Empty
            .Add(1, Migration1To2.Upgrade)
            .Add(2, Migration2To3.Upgrade)
            .Add(3, Migration3To4.Upgrade)
            .Add(4, Migration4To5.Upgrade)
            .Add(5, Migration5To6.Upgrade)
            .Add(6, Migration6To7.Upgrade);

    public static string Serialize(Project project) =>
        JsonSerializer.Serialize(new ProjectDocument(CurrentSchemaVersion, project), WordrumJsonContext.Default.ProjectDocument);

    public static Task SerializeAsync(Project project, Stream stream, CancellationToken cancellationToken = default) =>
        JsonSerializer.SerializeAsync(stream, new ProjectDocument(CurrentSchemaVersion, project), WordrumJsonContext.Default.ProjectDocument, cancellationToken);

    public static Project Deserialize(string json) => FromNode(Parse(() => JsonNode.Parse(json)));

    public static Project Deserialize(Stream stream) => FromNode(Parse(() => JsonNode.Parse(stream)));

    private static JsonNode? Parse(Func<JsonNode?> parse)
    {
        try
        {
            return parse();
        }
        catch (JsonException e)
        {
            throw new ProjectFormatException("The project file is not valid JSON.", e);
        }
    }

    private static Project FromNode(JsonNode? node)
    {
        if (node is not JsonObject root)
            throw new ProjectFormatException("The project file does not contain a JSON object.");

        int version = ReadSchemaVersion(root);
        if (version > CurrentSchemaVersion)
            throw new ProjectFormatException($"This project was saved by a newer version of Wordrum (schema {version}; this version reads up to {CurrentSchemaVersion}).");

        while (version < CurrentSchemaVersion)
        {
            if (!Migrations.TryGetValue(version, out var migrate))
                throw new ProjectFormatException($"No upgrade is available from schema version {version}.");
            root = migrate(root);
            version++;
            root["schemaVersion"] = version;
        }

        try
        {
            ProjectDocument? document = root.Deserialize(WordrumJsonContext.Default.ProjectDocument);
            return document?.Project ?? throw new ProjectFormatException("The project file has no project in it.");
        }
        catch (JsonException e)
        {
            throw new ProjectFormatException($"The project file is damaged: {e.Message}", e);
        }
    }

    private static int ReadSchemaVersion(JsonObject root)
    {
        if (root["schemaVersion"] is JsonValue value && value.TryGetValue(out int version) && version >= 1)
            return version;
        throw new ProjectFormatException("The project file has no valid schemaVersion.");
    }
}

internal sealed record ProjectDocument(int SchemaVersion, Project Project);

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ProjectDocument))]
internal sealed partial class WordrumJsonContext : JsonSerializerContext;
