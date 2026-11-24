using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Wordrum.Core.Model;
using Wordrum.Core.Time;

namespace Wordrum.App.Stages.BeatGrid;

/// <summary>One row of the section list. Edits become commands; <see cref="Sync"/> refreshes it without issuing any.</summary>
public sealed partial class SectionItemViewModel(BeatGridViewModel owner, SectionId id) : ObservableObject
{
    private bool syncing;

    [ObservableProperty]
    private string name = "";

    [ObservableProperty]
    private decimal startBar = 1;

    [ObservableProperty]
    private decimal lengthBars = 8;

    [ObservableProperty]
    private bool clearScreen;

    public SectionId Id { get; } = id;

    internal void Sync(Section section, TempoMap map)
    {
        syncing = true;
        try
        {
            Name = section.Name;
            int start = map.BarAt(section.Start).Bar;
            StartBar = start;
            LengthBars = Math.Max(1, map.BarAt(section.End).Bar - start);
            ClearScreen = section.DisplayBreak == DisplayBreak.Clear;
        }
        finally
        {
            syncing = false;
        }
    }

    partial void OnNameChanged(string value)
    {
        if (!syncing && !string.IsNullOrWhiteSpace(value))
            owner.UpdateSection(Id, s => s with { Name = value.Trim() }, "Rename section");
    }

    partial void OnStartBarChanged(decimal value) => MoveToBars();

    partial void OnLengthBarsChanged(decimal value) => MoveToBars();

    partial void OnClearScreenChanged(bool value)
    {
        if (!syncing)
            owner.UpdateSection(Id, s => s with { DisplayBreak = value ? DisplayBreak.Clear : DisplayBreak.Continue }, "Change section break");
    }

    [RelayCommand]
    private void Delete() => owner.DeleteSection(Id);

    private void MoveToBars()
    {
        if (syncing || owner.TempoMap is not { } map)
            return;

        int start = (int)StartBar;
        int length = Math.Max(1, (int)LengthBars);
        Tick startTick = Tick.FromBeats(map.FirstBeatOfBar(start));
        Tick endTick = Tick.FromBeats(map.FirstBeatOfBar(start + length));
        owner.UpdateSection(Id, s => s with { Start = startTick, End = endTick }, "Move section");
    }
}
