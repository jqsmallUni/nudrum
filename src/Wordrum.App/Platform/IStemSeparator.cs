using Avalonia.Platform.Storage;
using Wordrum.Audio;

namespace Wordrum.App.Platform;

/// <summary>
/// Separated stems as local files in a temporary folder, deleted on <see cref="Dispose"/> once they are imported.
/// </summary>
public sealed record SeparatedStems(string Folder, string VocalsPath, string DrumsPath) : IDisposable
{
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Folder))
                Directory.Delete(Folder, recursive: true);
        }
        catch (IOException)
        {
            // Left for the OS to clean up with the rest of the temp folder.
        }
    }
}

/// <summary>
/// Splits a song into vocal and drum stems with a separator the user installed (Docs/PLAN.md §7.1): Demucs on
/// desktop. Not bundled, like FFmpeg: it is found, or located once and remembered.
/// </summary>
public interface IStemSeparator
{
    /// <summary>"Demucs".</summary>
    string Name { get; }

    bool IsAvailable { get; }

    /// <summary>Where the separator is, or why it isn't available and how to install it.</summary>
    string Status { get; }

    /// <param name="mix">
    /// The song as Wordrum decoded it. The separator works from exactly these samples, so its stems line up with the
    /// mix sample for sample (decoders differ in how much padding they drop from the start of an mp3).
    /// </param>
    /// <param name="progress">0–1 as the separator reports it.</param>
    Task<SeparatedStems> SeparateAsync(DecodedAudio mix, IProgress<double>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>Lets the user point at the separator and remembers it. False when cancelled or not usable.</summary>
    Task<bool> LocateAsync(IStorageProvider storageProvider);
}
