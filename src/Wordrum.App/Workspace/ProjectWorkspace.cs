using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Platform;
using Wordrum.Audio;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Persistence;
using Wordrum.Core.Platform;
using Wordrum.Core.Time;

namespace Wordrum.App.Workspace;

/// <summary>A decoded stem and where it sits against the mix (the stem's sound at t + offset is the mix's at t).</summary>
public sealed record LoadedStem(StemKind Kind, string Path, DecodedAudio Audio, PeakPyramid Peaks, double OffsetSeconds);

/// <summary>Cancel comes first so a dialog closed without a choice (its default value) cancels.</summary>
public enum SaveChoice
{
    Cancel,
    Save,
    Discard
}

/// <summary>What the workspace needs from the window: file pickers and a "save changes?" prompt.</summary>
public interface IWorkspaceUi
{
    IStorageProvider StorageProvider { get; }

    Task<SaveChoice> AskToSaveChangesAsync(string projectName);
}

/// <summary>
/// The open project: its edit session, where it's stored, and its decoded audio. Every stage reads the project
/// from here and edits it through <see cref="Execute"/>.
/// </summary>
public sealed partial class ProjectWorkspace : ObservableObject, IDisposable
{
    private readonly IPlatform platform;
    private IWorkspaceUi? ui;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProject), nameof(Title))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(ImportAudioCommand), nameof(ImportStemCommand))]
    private ProjectSession? session;

    [ObservableProperty]
    private IProjectStorage? storage;

    [ObservableProperty]
    private DecodedAudio? audio;

    [ObservableProperty]
    private PeakPyramid? peaks;

    [ObservableProperty]
    private string status = "Create or open a project to begin.";

    /// <summary>
    /// Every message in the app goes here: the latest shows in the status line at the bottom of the window, and each one
    /// is appended to the Debug log so earlier ones can be read back.
    /// </summary>
    public void Report(string message)
    {
        if (Status == message)
            DebugOutput.WriteLine(message); // same text: no property change, but it still happened again
        else
            Status = message;
    }

    partial void OnStatusChanged(string value) => DebugOutput.WriteLine(value);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(NewProjectCommand), nameof(OpenProjectCommand), nameof(OpenVerseCommand), nameof(SaveCommand), nameof(ImportAudioCommand), nameof(ImportStemCommand))]
    private bool isBusy;

    public ProjectWorkspace(IPlatform platform)
    {
        this.platform = platform;
        Transport = new Transport(platform.CreateAudioOutput());
    }

    public Transport Transport { get; }

    private readonly Dictionary<StemKind, (string Path, DecodedAudio Audio, PeakPyramid Peaks)> stems = [];

    /// <summary>A stem the project uses that has been decoded, with its current offset; null when there isn't one.</summary>
    public LoadedStem? Stem(StemKind kind) =>
        Project?.Song.Audio?.Stems[kind] is { } file && stems.TryGetValue(kind, out var loaded) && loaded.Path == file.Path
            ? new LoadedStem(kind, file.Path, loaded.Audio, loaded.Peaks, file.OffsetSeconds)
            : null;

    /// <summary>
    /// Imports a separated vocal or drum stem (from any external separator): copies it into the project, decodes it
    /// and lines it up with the mix automatically (Docs/PLAN.md §7.1).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task ImportStemAsync(string kindName)
    {
        if (ui is null || Storage is null || Session is null || !Enum.TryParse(kindName, out StemKind kind))
            return;
        if (!Storage.CanSave)
        {
            Status = "Save this verse as a Wordrum project first, then import stems into it.";
            return;
        }
        if (Session.Current.Song.Audio is null)
        {
            Status = "Import the song's audio first; stems are lined up against it.";
            return;
        }

        IReadOnlyList<IStorageFile> files = await ui.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = kind == StemKind.Vocals ? "Import vocal stem (acapella)" : "Import drum stem",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Audio") { Patterns = ["*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.wma"] }]
        });
        if (files.Count == 0)
            return;

        IStorageFile file = files[0];
        await RunBusyAsync($"Importing {file.Name}…", async () =>
        {
            string relativePath;
            await using (Stream source = await file.OpenReadAsync())
                relativePath = await Storage.ImportFileAsync(source, file.Name, ProjectPackage.AudioFolderName);
            string hash;
            await using (Stream copy = await Storage.OpenFileAsync(relativePath))
                hash = await ContentHash.Sha256Async(copy);

            DecodedAudio decoded = await DecodeAsync(relativePath);
            DecodedAudio? mix = Audio;
            (PeakPyramid peaks, double offset) = await platform.BackgroundRunner.RunAsync(_ => ValueTask.FromResult(
                (PeakPyramid.Build(decoded), mix is null ? 0 : Wordrum.Analysis.Audio.StemAligner.FindOffset(mix, decoded))));

            stems[kind] = (relativePath, decoded, peaks);
            Execute(ProjectCommands.SetStem(kind, new StemFile(relativePath, hash, offset), $"Import {kind.ToString().ToLowerInvariant()} stem"));
            await SaveSnapshotAsync();
            Status = $"Imported the {kind.ToString().ToLowerInvariant()} stem {file.Name}" + (Math.Abs(offset) < 0.0005
                ? "; it lines up with the mix."
                : $"; it was {Math.Abs(offset) * 1000:0} ms {(offset > 0 ? "late" : "early")} against the mix, so it's shifted to line up.");
        });
    }

    [RelayCommand]
    private void RemoveStem(string kindName)
    {
        if (Enum.TryParse(kindName, out StemKind kind))
            Execute(ProjectCommands.SetStem(kind, null));
    }

    private async Task LoadStemsAsync(Project project)
    {
        stems.Clear();
        foreach (StemKind kind in Enum.GetValues<StemKind>())
        {
            if (project.Song.Audio?.Stems[kind] is not { } file)
                continue;
            try
            {
                DecodedAudio decoded = await DecodeAsync(file.Path);
                PeakPyramid peaks = await platform.BackgroundRunner.RunAsync(_ => ValueTask.FromResult(PeakPyramid.Build(decoded)));
                stems[kind] = (file.Path, decoded, peaks);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                Report($"The {kind.ToString().ToLowerInvariant()} stem couldn't be loaded: {e.Message}");
            }
        }
        if (stems.Count > 0)
            ProjectChanged?.Invoke(this, new ProjectChangedEventArgs(ChangeScope.Audio, ChangeKind.Edit));
    }

    public Project? Project => Session?.Current;

    public bool HasProject => Session is not null;

    public string Title => Session is null
        ? "Wordrum"
        : $"{Session.Current.Meta.Name}{(Session.IsDirty ? " •" : "")} — Wordrum";

    /// <summary>Raised after every change to the project, including undo, redo and opening another project.</summary>
    public event EventHandler<ProjectChangedEventArgs>? ProjectChanged;

    public void AttachUi(IWorkspaceUi windowUi) => ui = windowUi;

    /// <summary>The window's pickers and prompts, once attached.</summary>
    public IWorkspaceUi? Ui => ui;

    public bool Execute(IEditCommand command) => Session?.Execute(command) ?? false;

    public async Task OpenStartupProjectAsync()
    {
        if (platform.StartupProject is { } startup)
            await RunBusyAsync($"Opening {startup.DisplayName}…", () => OpenAsync(startup));
    }

    [RelayCommand(CanExecute = nameof(CanStartFileOperation))]
    private async Task NewProjectAsync()
    {
        if (ui is null || !await ConfirmCloseAsync())
            return;

        IProjectStorage? target = await RunGuardedAsync(() => platform.PickNewProjectAsync(ui.StorageProvider, "My song"));
        if (target is null)
            return;

        await RunBusyAsync("Creating project…", async () =>
        {
            Project project = Project.CreateNew(target.DisplayName);
            await target.SaveAsync(project);
            await OpenAsync(target);
            Status = $"Created {target.DisplayName}. Import an audio file to start.";
        });
    }

    [RelayCommand(CanExecute = nameof(CanStartFileOperation))]
    private async Task OpenProjectAsync()
    {
        if (ui is null || !await ConfirmCloseAsync())
            return;

        IProjectStorage? target = await RunGuardedAsync(() => platform.PickExistingProjectAsync(ui.StorageProvider));
        if (target is not null)
            await RunBusyAsync($"Opening {target.DisplayName}…", () => OpenAsync(target));
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    public async Task SaveAsync()
    {
        if (Session is null || Storage is null)
            return;

        if (!Storage.CanSave)
        {
            await RunBusyAsync("Saving as a Wordrum project…", SaveAsNewPackageAsync);
            return;
        }

        await RunBusyAsync("Saving…", async () =>
        {
            await EmbedFontsAsync(Storage, Storage);
            await SaveSnapshotAsync();
            Status = $"Saved {Storage.DisplayName}.";
        });
    }

    // ---------- Fonts in the package ----------

    /// <summary>
    /// Copies a font file into the project package and returns the path to store (fonts/…), so the project carries its
    /// fonts to other computers. Before the project is a package, it returns the file's own path; saving copies it in.
    /// </summary>
    public async Task<string?> ImportFontAsync(IStorageFile file)
    {
        string? localPath = file.TryGetLocalPath();
        if (Storage is not { CanSave: true } storage)
            return localPath;
        try
        {
            await using Stream source = await file.OpenReadAsync();
            return await storage.ImportFileAsync(source, file.Name, ProjectPackage.FontsFolderName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DebugOutput.WriteLine(e);
            Report($"The font couldn't be copied into the project ({e.Message}); it's used from where it is.");
            return localPath;
        }
    }

    /// <summary>
    /// Copies every font file the open project uses into <paramref name="target"/>'s fonts folder: files elsewhere on
    /// disk, and (when the target is another package) files in <paramref name="source"/>'s package. The fonts are then
    /// pointed at their copies, in one undoable change.
    /// </summary>
    private async Task EmbedFontsAsync(IProjectStorage source, IProjectStorage target)
    {
        if (Session?.Current.Visualisation.Look.Typography.Fonts is not { IsDefaultOrEmpty: false } fonts)
            return;
        Dictionary<FontId, string> copied = await CopyFontsAsync(fonts, source, target);
        if (copied.Count > 0)
            Execute(StyleCommands.SetFontPaths(copied));
    }

    /// <summary>Copies font files into <paramref name="target"/> and returns each copied font's new path.</summary>
    private async Task<Dictionary<FontId, string>> CopyFontsAsync(IEnumerable<FontRef> fonts, IProjectStorage source, IProjectStorage target)
    {
        var copied = new Dictionary<FontId, string>();
        foreach (FontRef font in fonts.Where(f => f.Path.Length > 0))
        {
            bool onDisk = Path.IsPathRooted(font.Path);
            if (!onDisk && ReferenceEquals(source, target))
                continue; // already in this package
            try
            {
                if (onDisk && !File.Exists(font.Path))
                    continue;
                await using Stream from = onDisk ? File.OpenRead(font.Path) : await source.OpenFileAsync(font.Path);
                copied[font.Id] = await target.ImportFileAsync(from, Path.GetFileName(font.Path), ProjectPackage.FontsFolderName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileNotFoundException)
            {
                DebugOutput.WriteLine(e);
                Report($"The font {Path.GetFileName(font.Path)} couldn't be copied into the project ({e.Message}).");
            }
        }
        return copied;
    }

    private async Task SaveSnapshotAsync()
    {
        if (Session is null || Storage is null)
            return;

        Project snapshot = Session.Current;
        await Storage.SaveAsync(snapshot);
        if (ReferenceEquals(Session.Current, snapshot))
            Session.MarkSaved();
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task ImportAudioAsync()
    {
        if (ui is null || Storage is null || Session is null)
            return;
        if (!Storage.CanSave)
        {
            Status = "Save this verse as a Wordrum project first, then import audio into it.";
            return;
        }

        IReadOnlyList<IStorageFile> files = await ui.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import audio",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Audio") { Patterns = ["*.mp3", "*.wav", "*.m4a", "*.aac", "*.flac", "*.wma"] }]
        });
        if (files.Count == 0)
            return;

        IStorageFile file = files[0];
        await RunBusyAsync($"Importing {file.Name}…", async () =>
        {
            string relativePath;
            await using (Stream source = await file.OpenReadAsync())
                relativePath = await Storage.ImportFileAsync(source, file.Name, ProjectPackage.AudioFolderName);

            string hash;
            await using (Stream copy = await Storage.OpenFileAsync(relativePath))
                hash = await ContentHash.Sha256Async(copy);

            DecodedAudio decoded = await DecodeAsync(relativePath);
            Execute(ProjectCommands.SetAudio(new AudioSource
            {
                Path = relativePath,
                ContentHash = hash,
                DurationSeconds = decoded.DurationSeconds,
                SampleRate = decoded.SampleRate
            }));
            // Start with one beat section covering the song (4/4, 120 BPM), ready to tap or type the real tempo.
            if (Session.Current.Song.TempoMap is { HasGrid: false })
                Execute(TempoMapCommands.Generate(TempoMap.DefaultBpm, 0, decoded.DurationSeconds));
            await LoadAudioAsync(decoded);

            // The file is already in the package, so save now; otherwise closing without saving leaves the
            // project pointing at no audio and the copy orphaned.
            await SaveSnapshotAsync();
            Status = $"Imported {file.Name} ({FormatDuration(decoded.DurationSeconds)}) and saved.";
        });
    }

    /// <summary>
    /// Opens a verse file saved by the Transcriber as a new, unsaved project: its beat grid, lyrics, rhymes and audio.
    /// Saving it creates a Wordrum project package. Temporary, until the Lyrics and Syllables stages exist.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStartFileOperation))]
    private async Task OpenVerseAsync()
    {
        if (ui is null || !await ConfirmCloseAsync())
            return;

        IProjectStorage? target = await RunGuardedAsync(() => platform.PickVerseFileAsync(ui.StorageProvider));
        if (target is not null)
            await RunBusyAsync($"Opening {target.DisplayName}…", () => OpenAsync(target));
    }

    /// <summary>Saves a project opened from a read-only source into a new package, copying its audio in.</summary>
    private async Task SaveAsNewPackageAsync()
    {
        if (ui is null || Session is null || Storage is null)
            return;

        IProjectStorage? target = await RunGuardedAsync(() => platform.PickNewProjectAsync(ui.StorageProvider, Session.Current.Meta.Name));
        if (target is null)
            return;

        if (Session.Current.Song.Audio is { } audio)
        {
            try
            {
                string relativePath;
                await using (Stream source = await Storage.OpenFileAsync(audio.Path))
                    relativePath = await target.ImportFileAsync(source, Path.GetFileName(audio.Path), ProjectPackage.AudioFolderName);
                string hash;
                await using (Stream copy = await target.OpenFileAsync(relativePath))
                    hash = await ContentHash.Sha256Async(copy);
                Execute(ProjectCommands.SetAudio(audio with
                {
                    Path = relativePath,
                    ContentHash = hash,
                    DurationSeconds = Audio?.DurationSeconds ?? audio.DurationSeconds,
                    SampleRate = Audio?.SampleRate ?? audio.SampleRate
                }));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                DebugOutput.WriteLine(e);
                Execute(ProjectCommands.SetAudio(null));
                Report($"The audio couldn't be copied into the project ({e.Message}), so it was saved without it.");
            }
        }

        await EmbedFontsAsync(Storage, target);
        Storage = target;
        await SaveSnapshotAsync();
        Status = $"Saved as {target.DisplayName}.";
    }

    // ---------- Aspect-ratio variants (Docs/PLAN.md §5.3) ----------

    /// <summary>True when the open project is a variant of another, so it can pull that project's changes.</summary>
    public bool IsVariant => Session?.Current.Meta.VariantOf is not null;

    /// <summary>
    /// Creates a variant of the open project for another canvas shape, as a new project package (with the audio and stems
    /// copied in), and opens it. The open project is saved first, so the variant and its source start the same.
    /// </summary>
    public async Task CreateVariantAsync(int width, int height, string label)
    {
        if (ui is null || Session is null || Storage is null)
            return;
        if (!Storage.CanSave)
        {
            Status = "Save this verse as a Wordrum project first; a variant keeps a link to the project it came from.";
            return;
        }
        if (Session.IsDirty)
            await RunBusyAsync("Saving…", SaveSnapshotAsync);

        Project source = Session.Current;
        IProjectStorage sourceStorage = Storage;
        IProjectStorage? target = await RunGuardedAsync(() => platform.PickNewProjectAsync(ui.StorageProvider, $"{source.Meta.Name} {label}"));
        if (target is null)
            return;

        await RunBusyAsync($"Creating the {label} variant…", async () =>
        {
            Project variant = VariantCommands.MakeVariant(source, width, height, target.DisplayName, sourceStorage.Location);
            if (variant.Song.Audio is { } audio)
            {
                async Task<string> Copy(string path)
                {
                    string folder = Path.GetDirectoryName(path)?.Replace('\\', '/') is { Length: > 0 } f ? f : ProjectPackage.AudioFolderName;
                    await using Stream from = await sourceStorage.OpenFileAsync(path);
                    return await target.ImportFileAsync(from, Path.GetFileName(path), folder);
                }
                try
                {
                    Stems stems = audio.Stems;
                    if (stems.Vocals is { } vocals)
                        stems = stems with { Vocals = vocals with { Path = await Copy(vocals.Path) } };
                    if (stems.Drums is { } drums)
                        stems = stems with { Drums = drums with { Path = await Copy(drums.Path) } };
                    variant = variant with { Song = variant.Song with { Audio = audio with { Path = await Copy(audio.Path), Stems = stems } } };
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    DebugOutput.WriteLine(e);
                    Report($"The audio couldn't be copied into the variant ({e.Message}).");
                }
            }
            if (!variant.Visualisation.Look.Typography.Fonts.IsDefaultOrEmpty)
            {
                Dictionary<FontId, string> fontPaths = await CopyFontsAsync(variant.Visualisation.Look.Typography.Fonts, sourceStorage, target);
                variant = StyleCommands.SetFontPaths(fontPaths).Apply(variant);
            }
            await target.SaveAsync(variant);
            await OpenAsync(target);
            Status = $"Created the {label} variant \"{target.DisplayName}\". Its layout is its own; Pull changes brings the source's later edits in.";
        });
    }

    /// <summary>
    /// Copies the source project's song (and optionally its look) into this variant, as one undoable change. The
    /// variant's layout and audio files stay its own.
    /// </summary>
    public async Task PullFromSourceAsync(bool includeLook)
    {
        if (Session?.Current.Meta.VariantOf is not { } link)
            return;
        if (platform.ProjectAt(link.Path) is not { } sourceStorage)
        {
            Status = $"The source project isn't at {link.Path} any more.";
            return;
        }
        await RunBusyAsync("Pulling changes from the source…", async () =>
        {
            Project source = await sourceStorage.LoadAsync();
            if (source.Meta.ProjectId != link.ProjectId)
            {
                Status = $"The project at {link.Path} isn't this variant's source any more.";
                return;
            }
            int dropped = VariantCommands.DroppedPins(Session.Current, source);
            Execute(VariantCommands.PullFromSource(source, includeLook));
            Status = $"Pulled the song{(includeLook ? " and look" : "")} from {sourceStorage.DisplayName}." +
                     (dropped == 0 ? "" : $" {dropped} pinned row{(dropped == 1 ? " was" : "s were")} dropped (their words are gone).");
        });
    }

    [RelayCommand]
    public void Undo() => Session?.Undo();

    [RelayCommand]
    public void Redo() => Session?.Redo();

    /// <summary>Offers to save unsaved changes. False means the user cancelled, so stay open.</summary>
    public async Task<bool> ConfirmCloseAsync()
    {
        if (Session is not { IsDirty: true } || ui is null)
            return true;

        switch (await ui.AskToSaveChangesAsync(Session.Current.Meta.Name))
        {
            case SaveChoice.Save:
                await SaveAsync();
                return Session is null || !Session.IsDirty;
            case SaveChoice.Discard:
                return true;
            default:
                return false;
        }
    }

    private async Task OpenAsync(IProjectStorage target)
    {
        Project project = await target.LoadAsync();

        Transport.Pause();
        if (Session is not null)
            Session.Changed -= OnSessionChanged;

        var newSession = new ProjectSession(project);
        newSession.Changed += OnSessionChanged;
        Storage = target;
        Session = newSession;
        Audio = null;
        Peaks = null;
        Transport.Load(null);
        Transport.SetBeatGrid(project.Song.TempoMap);
        ProjectChanged?.Invoke(this, new ProjectChangedEventArgs(ChangeScope.All, ChangeKind.Replace));
        Status = target.CanSave
            ? $"Opened {target.DisplayName}."
            : $"Opened the verse {target.DisplayName}. Save to make it a Wordrum project.";

        if (project.Song.Audio is { } source)
        {
            try
            {
                await LoadAudioAsync(await DecodeAsync(source.Path));
                await LoadStemsAsync(project);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.COMException)
            {
                Status = $"Opened {target.DisplayName}, but its audio couldn't be loaded: {e.Message}";
                DebugOutput.WriteLine(e);
            }
        }
    }

    private async Task<DecodedAudio> DecodeAsync(string relativePath)
    {
        await using Stream stream = await Storage!.OpenFileAsync(relativePath);
        return await platform.AudioDecoder.DecodeAsync(stream, relativePath);
    }

    private async Task LoadAudioAsync(DecodedAudio decoded)
    {
        PeakPyramid pyramid = await platform.BackgroundRunner.RunAsync(_ => ValueTask.FromResult(PeakPyramid.Build(decoded)));
        Audio = decoded;
        Peaks = pyramid;
        Transport.Load(decoded);
        ProjectChanged?.Invoke(this, new ProjectChangedEventArgs(ChangeScope.Audio, ChangeKind.Edit));
    }

    private void OnSessionChanged(object? sender, ProjectChangedEventArgs e)
    {
        if (e.Scope.HasFlag(ChangeScope.TempoMap) && Session is not null)
            Transport.SetBeatGrid(Session.Current.Song.TempoMap);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Project));
        ProjectChanged?.Invoke(this, e);
    }

    private bool CanStartFileOperation() => !IsBusy;

    private bool CanSave() => !IsBusy && Session is not null;

    private async Task RunBusyAsync(string message, Func<Task> work)
    {
        IsBusy = true;
        Status = message;
        try
        {
            await work();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Status = $"Something went wrong: {e.Message}";
            DebugOutput.WriteLine(e);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<T?> RunGuardedAsync<T>(Func<Task<T?>> work) where T : class
    {
        try
        {
            return await work();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Status = e.Message;
            return null;
        }
    }

    private static string FormatDuration(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss");

    public void Dispose()
    {
        if (Session is not null)
            Session.Changed -= OnSessionChanged;
        Transport.Dispose();
    }
}
