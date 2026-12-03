using Avalonia.Platform.Storage;
using Wordrum.Audio;
using Wordrum.Core.Platform;

namespace Wordrum.App.Platform;

/// <summary>
/// Everything the shared app needs from the platform head. Wordrum.Desktop implements it now; Wordrum.Browser later.
/// Set <see cref="App.Platform"/> before the app starts.
/// </summary>
public interface IPlatform
{
    IAudioDecoder AudioDecoder { get; }

    IBackgroundRunner BackgroundRunner { get; }

    IAudioOutput CreateAudioOutput();

    IExportPlatform Export { get; }

    ISharedWordList SharedWordList { get; }

    /// <summary>Asks where to create a new project. Null when the user cancels.</summary>
    Task<IProjectStorage?> PickNewProjectAsync(IStorageProvider storageProvider, string suggestedName);

    /// <summary>Asks which existing project to open. Null when the user cancels.</summary>
    Task<IProjectStorage?> PickExistingProjectAsync(IStorageProvider storageProvider);

    /// <summary>
    /// Asks for a verse file saved by the Transcriber (<c>.json</c>) and returns it as a read-only project source
    /// (see <see cref="Wordrum.Core.Import.LegacyJsonImporter"/>). Null when the user cancels.
    /// </summary>
    Task<IProjectStorage?> PickVerseFileAsync(IStorageProvider storageProvider);

    /// <summary>A project passed on the command line, if any.</summary>
    IProjectStorage? StartupProject { get; }

    /// <summary>The project at a <see cref="IProjectStorage.Location"/>, or null when it isn't there (or this platform can't reach it).</summary>
    IProjectStorage? ProjectAt(string location) => null;

    /// <summary>Separates a song into stems (Demucs on desktop), or null where that isn't offered (the browser).</summary>
    IStemSeparator? StemSeparator => null;

    /// <summary>Times syllables against a vocal (forced alignment on desktop), or null where that isn't offered.</summary>
    IVocalAligner? VocalAligner => null;

    /// <summary>
    /// Drum transcribers this platform adds to the built-in one (<see cref="SignalDrumTranscriber"/>), such as trained
    /// models run in Python on desktop. Best first: the Drums page picks the first available one.
    /// </summary>
    IReadOnlyList<IDrumTranscriber> DrumTranscribers => [];

    /// <summary>The eyedropper that picks a colour from anywhere on screen, or null where there isn't one.</summary>
    Wordrum.App.Controls.IScreenColourPicker? ScreenColourPicker => null;
}
