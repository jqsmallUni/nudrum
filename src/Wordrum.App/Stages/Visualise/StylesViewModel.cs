using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.App.Workspace;
using Wordrum.Core.Editing;
using Wordrum.Core.Model;
using Wordrum.Layout.Fonts;

namespace Wordrum.App.Stages.Visualise;

/// <summary>A choice in a style list: a style, or "no change" (null).</summary>
public sealed record StyleChoice(StyleId? Id, string Name)
{
    public override string ToString() => Name;
}

/// <summary>
/// The Styles inspector: the song's lyric styles (the first is the base style every syllable starts from), their fonts,
/// and which style syllables switch to while they enter, while they're sung, after, and when stressed.
/// Items are updated in place, so the lists' controls keep their state while values change.
/// </summary>
public sealed partial class StylesViewModel : ObservableObject
{
    private readonly ProjectWorkspace workspace;
    private bool syncing;

    public StylesViewModel(ProjectWorkspace workspace)
    {
        this.workspace = workspace;
        workspace.ProjectChanged += (_, e) =>
        {
            if (e.Kind == ChangeKind.Replace || (e.Scope & ChangeScope.Look) != 0)
                RefreshSoon();
        };
        Refresh();
    }

    public ObservableCollection<StyleItem> Styles { get; } = [];

    /// <summary>"No change" and every style, for the phase and stressed choices.</summary>
    public ObservableCollection<StyleChoice> Choices { get; } = [];

    /// <summary>The built-in font, then the fonts installed on this computer, then font files the song uses.</summary>
    public ObservableCollection<string> Fonts { get; } = [];

    internal const string NoChange = "No change";

    [ObservableProperty]
    private StyleChoice? preStyle;

    [ObservableProperty]
    private StyleChoice? activeStyle;

    [ObservableProperty]
    private StyleChoice? postStyle;

    [ObservableProperty]
    private StyleChoice? stressedStyle;

    partial void OnPreStyleChanged(StyleChoice? value) => SetPhase(SyllablePhase.Pre, value);
    partial void OnActiveStyleChanged(StyleChoice? value) => SetPhase(SyllablePhase.Active, value);
    partial void OnPostStyleChanged(StyleChoice? value) => SetPhase(SyllablePhase.Post, value);

    partial void OnStressedStyleChanged(StyleChoice? value)
    {
        if (!syncing && value is not null)
            workspace.Execute(StyleCommands.SetStressedStyle(value.Id));
    }

    private void SetPhase(SyllablePhase phase, StyleChoice? value)
    {
        if (!syncing && value is not null)
            workspace.Execute(StyleCommands.SetPhaseStyle(phase, value.Id));
    }

    [RelayCommand]
    private void AddStyle()
    {
        if (workspace.Project is not { } project)
            return;
        int n = project.Visualisation.Look.Typography.Styles.Length + 1;
        string name = n <= 1 ? "Style 2" : $"Style {n}";
        workspace.Execute(StyleCommands.AddStyle(name, Styles.Count > 0 ? Styles[^1].Id : null));
    }

    internal void Execute(IEditCommand command) => workspace.Execute(command);

    /// <summary>Asks for a .ttf or .otf file and uses it for a style.</summary>
    internal async Task PickFontFileAsync(StyleId style)
    {
        if (workspace.Ui?.StorageProvider is not { } storage)
            return;
        IReadOnlyList<IStorageFile> files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a font file",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Fonts") { Patterns = ["*.ttf", "*.otf"] }]
        });
        // Copied into the project package (or, before it is one, used from where it is until the next save).
        if (files.Count > 0 && await workspace.ImportFontAsync(files[0]) is { Length: > 0 } path)
            workspace.Execute(StyleCommands.SetFont(style, null, path));
    }

    /// <summary>A font list entry for a style's font.</summary>
    internal static string FontName(Typography typography, FontId? font)
    {
        FontRef? reference = font is { } id && !typography.Fonts.IsDefault ? typography.Fonts.FirstOrDefault(f => f.Id == id) : null;
        return reference is null ? FontLibrary.BuiltInName
            : reference.Path.Length > 0 ? FilePrefix + Path.GetFileName(reference.Path)
            : reference.Family;
    }

    internal const string FilePrefix = "File: ";

    private bool refreshQueued;

    /// <summary>
    /// Refreshes once the current input has been handled. A change usually comes from one of this panel's own drop-downs,
    /// and changing the lists it shows while it is still committing its selection crashes Avalonia.
    /// </summary>
    private void RefreshSoon()
    {
        if (refreshQueued)
            return;
        refreshQueued = true;
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess() && Avalonia.Application.Current is null)
        {
            refreshQueued = false;
            Refresh(); // tests: no UI to wait for
            return;
        }
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            refreshQueued = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        syncing = true;
        try
        {
            Project? project = workspace.Project;
            Typography typography = project?.Visualisation.Look.Typography ?? new Typography();
            LyricDisplay display = project?.Visualisation.Look.LyricDisplay ?? new LyricDisplay();
            LyricStyle[] styles = typography.Styles.IsDefaultOrEmpty ? [StyleResolver.Style(typography, null)] : [.. typography.Styles];

            // Fonts: built in, installed, and the song's font files.
            if (Fonts.Count == 0)
            {
                Fonts.Add(FontLibrary.BuiltInName);
                foreach (string family in FontLibrary.InstalledFamilies())
                    Fonts.Add(family);
            }
            foreach (FontRef file in typography.Fonts.IsDefault ? [] : typography.Fonts.Where(f => f.Path.Length > 0))
            {
                string name = FilePrefix + Path.GetFileName(file.Path);
                if (!Fonts.Contains(name))
                    Fonts.Insert(1, name);
            }

            // Styles, in place.
            for (int i = 0; i < styles.Length; i++)
            {
                if (i < Styles.Count)
                    Styles[i].Update(styles[i], typography, isBase: i == 0);
                else
                    Styles.Add(new StyleItem(this, styles[i], typography, isBase: i == 0));
            }
            while (Styles.Count > styles.Length)
                Styles.RemoveAt(Styles.Count - 1);

            // Choices: "No change" and the styles.
            var choices = new List<StyleChoice> { new(null, NoChange) };
            choices.AddRange(styles.Select(s => new StyleChoice(s.Id, s.Name.Length > 0 ? s.Name : "Unnamed")));
            SyncChoices(Choices, choices);
            PreStyle = Choice(display.PreStyle);
            ActiveStyle = Choice(display.ActiveStyle);
            PostStyle = Choice(display.PostStyle);
            StressedStyle = Choice(display.StressedStyle);
        }
        finally
        {
            syncing = false;
        }
    }

    /// <summary>Makes <paramref name="target"/> match <paramref name="wanted"/>, changing only the entries that differ.</summary>
    internal static void SyncChoices(ObservableCollection<StyleChoice> target, IReadOnlyList<StyleChoice> wanted)
    {
        for (int i = 0; i < wanted.Count; i++)
        {
            if (i >= target.Count)
                target.Add(wanted[i]);
            else if (target[i] != wanted[i])
                target[i] = wanted[i];
        }
        while (target.Count > wanted.Count)
            target.RemoveAt(target.Count - 1);
    }

    internal StyleChoice Choice(StyleId? id) => Choices.FirstOrDefault(c => c.Id == id) ?? Choices[0];
}

/// <summary>One style in the Styles inspector.</summary>
public sealed partial class StyleItem : ObservableObject
{
    private readonly StylesViewModel owner;
    private LyricStyle style;
    private string font;

    internal StyleItem(StylesViewModel owner, LyricStyle style, Typography typography, bool isBase)
    {
        this.owner = owner;
        this.style = style;
        font = StylesViewModel.FontName(typography, style.Font);
        IsBase = isBase;
    }

    public StyleId Id => style.Id;

    /// <summary>The first style: every syllable uses it unless something says otherwise. It can't be deleted.</summary>
    public bool IsBase { get; private set; }

    public bool CanDelete => !IsBase;

    public string Header => IsBase ? $"{style.Name} (base)" : style.Name;

    public string Name
    {
        get => style.Name;
        set
        {
            string name = value.Trim();
            if (name.Length > 0 && name != style.Name)
                Edit(s => s with { Name = name }, "Rename style");
        }
    }

    public string Font
    {
        get => font;
        set
        {
            if (value is null || value == font)
                return;
            if (value == FontLibrary.BuiltInName)
                owner.Execute(StyleCommands.SetFont(Id, null));
            else if (!value.StartsWith(StylesViewModel.FilePrefix, StringComparison.Ordinal))
                owner.Execute(StyleCommands.SetFont(Id, value));
            // A font file already in the list is picked again with "Font file…".
        }
    }

    public decimal SizePercent
    {
        get => Math.Round((decimal)style.Size * 100, 2);
        set => Edit(s => s with { Size = (double)value / 100 }, "Set text size");
    }

    public string Colour
    {
        get => style.Fill;
        set
        {
            if (Avalonia.Media.Color.TryParse(value, out _) && !string.Equals(value, style.Fill, StringComparison.OrdinalIgnoreCase))
                Edit(s => s with { Fill = value }, "Set text colour");
        }
    }

    public decimal Weight
    {
        get => (decimal)style.Weight;
        set => Edit(s => s with { Weight = (double)value }, "Set weight");
    }

    public bool AxisFitting
    {
        get => style.AxisFitting;
        set => Edit(s => s with { AxisFitting = value }, value ? "Turn on axis fitting" : "Turn off axis fitting");
    }

    public decimal FitCurve
    {
        get => (decimal)style.FitCurve;
        set => Edit(s => s with { FitCurve = (double)value }, "Set fitting curve");
    }

    public decimal MaxStretch
    {
        get => (decimal)style.MaxScaleX;
        set => Edit(s => s with { MaxScaleX = (double)value }, "Set stretch limit");
    }

    [RelayCommand]
    private void Delete() => owner.Execute(StyleCommands.DeleteStyle(Id));

    [RelayCommand]
    private Task PickFontFile() => owner.PickFontFileAsync(Id);

    private void Edit(Func<LyricStyle, LyricStyle> change, string name)
    {
        if (change(style) != style)
            owner.Execute(StyleCommands.UpdateStyle(Id, change, name));
    }

    internal void Update(LyricStyle next, Typography typography, bool isBase)
    {
        style = next;
        font = StylesViewModel.FontName(typography, next.Font);
        IsBase = isBase;
        OnPropertyChanged(string.Empty);
    }
}
