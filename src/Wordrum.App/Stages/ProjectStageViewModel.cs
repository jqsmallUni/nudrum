using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Stages;

/// <summary>The Project stage: the project's name, its audio and its stems.</summary>
public sealed partial class ProjectStageViewModel : ObservableObject
{
    private bool syncing;

    [ObservableProperty]
    private string name = "";

    [ObservableProperty]
    private string audioSummary = "No audio imported.";

    [ObservableProperty]
    private string vocalsSummary = "No vocal stem.";

    [ObservableProperty]
    private string drumsSummary = "No drum stem.";

    [ObservableProperty]
    private bool hasVocals;

    [ObservableProperty]
    private bool hasDrums;

    [ObservableProperty]
    private decimal vocalsOffsetMs;

    [ObservableProperty]
    private decimal drumsOffsetMs;

    public ProjectStageViewModel(ProjectWorkspace workspace)
    {
        Workspace = workspace;
        workspace.ProjectChanged += (_, _) => Sync();
        Sync();
    }

    public ProjectWorkspace Workspace { get; }

    // ---------- Stem separation (Demucs on desktop) ----------

    /// <summary>This platform can separate stems itself (false in the browser).</summary>
    public bool CanSeparate => Workspace.StemSeparator is not null;

    /// <summary>Where the separator is, or how to install it.</summary>
    public string SeparatorStatus => Workspace.StemSeparator?.Status ?? "";

    public bool SeparatorMissing => Workspace.StemSeparator is { IsAvailable: false };

    [RelayCommand]
    private async Task LocateSeparatorAsync()
    {
        if (Workspace.Ui is not { } ui || Workspace.StemSeparator is not { } separator)
            return;
        Workspace.Report(await separator.LocateAsync(ui.StorageProvider)
            ? separator.Status
            : "That isn't Demucs: choose demucs.exe, or the python.exe Demucs was installed into.");
        OnPropertyChanged(nameof(SeparatorStatus));
        OnPropertyChanged(nameof(SeparatorMissing));
    }

    partial void OnNameChanged(string value)
    {
        if (!syncing && !string.IsNullOrWhiteSpace(value))
            Workspace.Execute(ProjectCommands.Rename(value.Trim()));
    }

    partial void OnVocalsOffsetMsChanged(decimal value) => SetOffset(StemKind.Vocals, value);

    partial void OnDrumsOffsetMsChanged(decimal value) => SetOffset(StemKind.Drums, value);

    /// <summary>Fine-tunes a stem's alignment by hand, in milliseconds (positive: the stem plays later than the mix).</summary>
    private void SetOffset(StemKind kind, decimal milliseconds)
    {
        if (!syncing && Workspace.Project?.Song.Audio?.Stems[kind] is { } file)
            Workspace.Execute(ProjectCommands.SetStem(kind, file with { OffsetSeconds = (double)milliseconds / 1000 }, "Adjust stem alignment"));
    }

    private static string Describe(StemFile? file, string none) => file is null
        ? none
        : $"{file.Path}\nLined up with the mix at {(file.OffsetSeconds >= 0 ? "+" : "")}{file.OffsetSeconds * 1000:0} ms";

    private void Sync()
    {
        syncing = true;
        try
        {
            Project? project = Workspace.Project;
            Name = project?.Meta.Name ?? "";
            AudioSummary = project?.Song.Audio is { } audio
                ? $"{audio.Path}\n{TimeSpan.FromSeconds(audio.DurationSeconds):m\\:ss} · {audio.SampleRate} Hz\nSHA-256 {audio.ContentHash[..Math.Min(12, audio.ContentHash.Length)]}…"
                : "No audio imported.";
            StemFile? vocals = project?.Song.Audio?.Stems.Vocals, drums = project?.Song.Audio?.Stems.Drums;
            VocalsSummary = Describe(vocals, "No vocal stem.");
            DrumsSummary = Describe(drums, "No drum stem.");
            HasVocals = vocals is not null;
            HasDrums = drums is not null;
            VocalsOffsetMs = Math.Round((decimal)(vocals?.OffsetSeconds ?? 0) * 1000, 1);
            DrumsOffsetMs = Math.Round((decimal)(drums?.OffsetSeconds ?? 0) * 1000, 1);
        }
        finally
        {
            syncing = false;
        }
    }
}
