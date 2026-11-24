using CommunityToolkit.Mvvm.ComponentModel;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;

namespace Wordrum.App.Stages;

/// <summary>The Project stage: the project's name and its audio.</summary>
public sealed partial class ProjectStageViewModel : ObservableObject
{
    private bool syncing;

    [ObservableProperty]
    private string name = "";

    [ObservableProperty]
    private string audioSummary = "No audio imported.";

    public ProjectStageViewModel(ProjectWorkspace workspace)
    {
        Workspace = workspace;
        workspace.ProjectChanged += (_, _) => Sync();
        Sync();
    }

    public ProjectWorkspace Workspace { get; }

    partial void OnNameChanged(string value)
    {
        if (!syncing && !string.IsNullOrWhiteSpace(value))
            Workspace.Execute(ProjectCommands.Rename(value.Trim()));
    }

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
        }
        finally
        {
            syncing = false;
        }
    }
}
