using Avalonia.Threading;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Core.Platform;
using Wordrum.Layout.Scene;

namespace Wordrum.App.Workspace;

/// <summary>
/// Keeps a <see cref="CompiledScene"/> for the open project. Each change that affects the display queues a compile on
/// the background runner; the preview keeps drawing the previous scene until the new one is swapped in, so editing
/// during playback doesn't stutter (Docs/PLAN.md §6.5). Only one compile runs at a time, and changes that arrive
/// during one are folded into a single follow-up compile of the latest snapshot.
/// </summary>
public sealed class DisplayEngine : IDisposable
{
    private const ChangeScope DisplayScopes =
        ChangeScope.TempoMap | ChangeScope.Sections | ChangeScope.Lyrics | ChangeScope.Rhymes | ChangeScope.Drums | ChangeScope.Layout | ChangeScope.Look;

    private readonly ProjectWorkspace workspace;
    private readonly IBackgroundRunner runner;
    private readonly SceneCompiler compiler = new();
    private readonly Wordrum.App.Platform.ISharedWordList? sharedWords;
    private static readonly Lazy<Wordrum.Analysis.Language.Pronouncer> Pronouncer = new(() => new Wordrum.Analysis.Language.Pronouncer());

    /// <summary>
    /// The stressed syllables, for the stressed style: each word read as the Syllables page reads it (the dictionary and
    /// word lists, split as the song splits it), with each syllable's own stress correction.
    /// </summary>
    private IReadOnlySet<SyllableId> StressedSyllables(Project project)
    {
        var stressed = new HashSet<SyllableId>();
        IReadOnlyDictionary<string, WordListEntry>? shared = sharedWords?.Entries is { } entries ? new Dictionary<string, WordListEntry>(entries) : null;
        foreach (Word word in project.Song.Lyrics.AllWords())
        {
            if (word.Syllables.IsDefaultOrEmpty)
                continue;
            var reading = Pronouncer.Value.ReadSplit(word.Text, [.. word.Syllables.Select(s => s.Text)], project.Song.WordList, shared);
            for (int i = 0; i < word.Syllables.Length; i++)
            {
                int stress = word.Syllables[i].SoundOverride?.Stress ?? (i < reading.Syllables.Length ? reading.Syllables[i].Sound.Stress : 0);
                if (stress > 0)
                    stressed.Add(word.Syllables[i].Id);
            }
        }
        return stressed;
    }
    private CompiledScene scene = CompiledScene.Empty();
    private bool compiling;
    private bool pending;
    private bool disposed;
    private string? lastIssueSummary;

    public DisplayEngine(ProjectWorkspace workspace, IBackgroundRunner runner, Wordrum.App.Platform.ISharedWordList? sharedWords = null)
    {
        this.workspace = workspace;
        this.runner = runner;
        this.sharedWords = sharedWords;
        compiler.StressedSyllables = StressedSyllables;
        workspace.ProjectChanged += OnProjectChanged;
        if (workspace.Project is not null)
            RequestCompile();
    }

    public ProjectWorkspace Workspace => workspace;

    /// <summary>The user's word list shared by all songs, or null where there is none.</summary>
    public IReadOnlyDictionary<string, WordListEntry>? SharedWords =>
        sharedWords?.Entries is { } entries ? new Dictionary<string, WordListEntry>(entries) : null;

    /// <summary>The latest compiled scene. Swapped atomically; safe to read from any thread.</summary>
    public CompiledScene Scene => Volatile.Read(ref scene);

    /// <summary>Raised on the UI thread after a new scene is swapped in.</summary>
    public event EventHandler? SceneChanged;

    /// <summary>Completes when no compile is running or queued. For tests.</summary>
    public Task Idle => idle.Task;

    private TaskCompletionSource idle = NewIdle(completed: true);

    private void OnProjectChanged(object? sender, ProjectChangedEventArgs e)
    {
        if (e.Kind == ChangeKind.Replace || (e.Scope & DisplayScopes) != 0)
            RequestCompile();
    }

    public void RequestCompile()
    {
        if (disposed)
            return;
        if (compiling)
        {
            pending = true;
            return;
        }
        _ = CompileLoopAsync();
    }

    private async Task CompileLoopAsync()
    {
        compiling = true;
        if (idle.Task.IsCompleted)
            idle = NewIdle(completed: false);
        try
        {
            do
            {
                pending = false;
                Project? snapshot = workspace.Project;
                compiler.PackageFolder = workspace.Storage?.Location; // font files stored in the package
                CompiledScene next = snapshot is null
                    ? CompiledScene.Empty()
                    : await runner.RunAsync(context => ValueTask.FromResult(compiler.Compile(snapshot, context.CancellationToken)));
                if (disposed)
                    return;

                Volatile.Write(ref scene, next);
                ReportIssues(next);
                if (Dispatcher.UIThread.CheckAccess())
                    SceneChanged?.Invoke(this, EventArgs.Empty);
                else
                    Dispatcher.UIThread.Post(() => SceneChanged?.Invoke(this, EventArgs.Empty));
            }
            while (pending && !disposed);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            workspace.Report($"The verse display couldn't be laid out: {e.Message}");
            DebugOutput.WriteLine(e);
        }
        finally
        {
            compiling = false;
            idle.TrySetResult();
        }
    }

    /// <summary>Reports layout problems once, when they change, so the status line isn't flooded on every edit.</summary>
    private void ReportIssues(CompiledScene compiled)
    {
        string? summary = compiled.Issues.IsDefaultOrEmpty
            ? null
            : compiled.Issues.Length == 1 ? compiled.Issues[0].Message : $"{compiled.Issues[0].Message} (and {compiled.Issues.Length - 1} more layout issues; see the Debug log)";
        if (summary == lastIssueSummary)
            return;
        lastIssueSummary = summary;
        if (summary is null)
            return;
        foreach (LayoutIssue issue in compiled.Issues.Skip(1))
            DebugOutput.WriteLine($"Layout: {issue.Message}");
        workspace.Report(summary);
    }

    private static TaskCompletionSource NewIdle(bool completed)
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed)
            source.SetResult();
        return source;
    }

    public void Dispose()
    {
        disposed = true;
        workspace.ProjectChanged -= OnProjectChanged;
        if (!compiling)
            compiler.Dispose();
    }
}
