using Wordrum.Core.Model;

namespace Wordrum.Core.Platform;

// Services that touch the operating system. Shared code only sees these interfaces; each head
// (Wordrum.Desktop, later Wordrum.Browser) implements them. See Docs/PLAN.md §2.1.

/// <summary>Where one project lives: a folder on desktop, browser storage on the web.</summary>
public interface IProjectStorage
{
    string DisplayName { get; }

    /// <summary>
    /// False for a source that can be opened but not written, such as a Transcriber verse file: saving then creates a
    /// new project package instead.
    /// </summary>
    bool CanSave => true;

    /// <summary>Where the project lives (a folder on desktop), so a variant can find its source again. Null when it has no address.</summary>
    string? Location => null;

    Task<Project> LoadAsync(CancellationToken cancellationToken = default);

    Task SaveAsync(Project project, CancellationToken cancellationToken = default);

    /// <summary>
    /// Copies a file into the project package (for example into <c>audio/</c>) and returns its path relative to the
    /// project, using forward slashes. A clashing name gets a number appended.
    /// </summary>
    Task<string> ImportFileAsync(Stream source, string fileName, string packageFolder, CancellationToken cancellationToken = default);

    /// <summary>Opens a file inside the package by the relative path <see cref="ImportFileAsync"/> returned.</summary>
    Task<Stream> OpenFileAsync(string relativePath, CancellationToken cancellationToken = default);

    /// <summary>The project's analysis cache (its <c>cache/</c> folder on desktop), or null when it has nowhere to keep one.</summary>
    ICacheStore? Cache => null;
}

/// <summary>
/// Identifies one analysis artifact by what it was computed from. When an input, a parameter or the algorithm
/// changes, the key changes and the old entry simply stops matching (Docs/PLAN.md §7.2).
/// </summary>
public readonly record struct CacheKey(string Artifact, string InputsHash, string ParamsHash, int AlgorithmVersion)
{
    public override string ToString() => $"{Artifact}-{InputsHash}-{ParamsHash}-v{AlgorithmVersion}";

    /// <summary>A short hash of a description of the parameters, for <see cref="ParamsHash"/>.</summary>
    public static string HashOf(string parameters) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(parameters)))[..16];

    /// <summary>
    /// The audio's content hash shortened for a key, or null when it has none (nothing is cached then, since the key
    /// couldn't tell two recordings apart).
    /// </summary>
    public static string? InputsOf(string? contentHash) => string.IsNullOrEmpty(contentHash) ? null : contentHash[..Math.Min(32, contentHash.Length)];
}

/// <summary>The analysis cache. Never holds a user decision, so losing it only costs recomputation.</summary>
public interface ICacheStore
{
    Task<byte[]?> TryReadAsync(CacheKey key, CancellationToken cancellationToken = default);

    Task WriteAsync(CacheKey key, ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default);

    Task ClearAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Runs slow work (analysis, compile) without freezing the UI. The browser may not have real background threads,
/// so work must be written in chunks that call <see cref="IWorkContext.YieldAsync"/> between them.
/// </summary>
public interface IBackgroundRunner
{
    Task<T> RunAsync<T>(Func<IWorkContext, ValueTask<T>> work, IProgress<double>? progress = null, CancellationToken cancellationToken = default);
}

public interface IWorkContext
{
    CancellationToken CancellationToken { get; }

    void ReportProgress(double fraction);

    /// <summary>Lets the UI run between chunks of work. Costs nothing where work already runs on a background thread.</summary>
    ValueTask YieldAsync();
}
