using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;
using Wordrum.Analysis.Language;

namespace Wordrum.App.Stages.Syllables;

/// <summary>
/// Edits the selected word's sounds without knowing any phonetics: the word is shown in IPA, one button per sound.
/// Hovering a sound lists every sound it could be, each with an everyday example word ("ɑ  father"); picking one
/// swaps it. Consonant lists start with Remove, the + slots at a syllable's edges add a consonant, and the mark before
/// a syllable makes it the stressed one. The edits are a draft until applied (see <see cref="SyllablesViewModel"/>).
/// </summary>
public sealed class SoundEditor : UserControl
{
    private static readonly IBrush Text = new ImmutableSolidColorBrush(Color.Parse("#EDEDED"));
    private static readonly IBrush Muted = new ImmutableSolidColorBrush(Color.Parse("#6B6B6B"));
    private static readonly IBrush Accent = new ImmutableSolidColorBrush(Color.Parse("#E07A5F"));
    private static readonly IBrush HoverBack = new ImmutableSolidColorBrush(Color.Parse("#2A2A2A"));
    private static readonly IBrush SelectedSyllable = new ImmutableSolidColorBrush(Color.Parse("#1F2633"));
    private static readonly IBrush MenuBack = new ImmutableSolidColorBrush(Color.Parse("#1C1C1C"));
    private static readonly IBrush MenuBorder = new ImmutableSolidColorBrush(Color.Parse("#333333"));
    private static readonly IBrush CurrentRow = new ImmutableSolidColorBrush(Color.Parse("#26324A"));

    public static readonly StyledProperty<SyllablesViewModel?> ViewModelProperty =
        AvaloniaProperty.Register<SoundEditor, SyllablesViewModel?>(nameof(ViewModel));

    private readonly WrapPanel word = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock hint = new() { Foreground = Muted, FontSize = 11, TextWrapping = TextWrapping.Wrap, MinHeight = 14 };
    private readonly Popup menu;
    private readonly StackPanel menuItems = new() { Spacing = 0 };
    private readonly ScrollViewer menuScroller;
    private readonly DispatcherTimer closeTimer = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private SyllablesViewModel? attached;
    private bool overMenu;
    private Button? menuOwner;

    public SoundEditor()
    {
        menuScroller = new ScrollViewer { MaxHeight = 220, Content = menuItems };
        menu = new Popup
        {
            Placement = PlacementMode.Bottom,
            // No light dismiss: its overlay takes the pointer from the sound, which closed and reopened the menu in a loop.
            // The menu closes when the pointer leaves both the sound and the menu, on Escape, or when an option is picked.
            IsLightDismissEnabled = false,
            Child = new Border
            {
                Background = MenuBack,
                BorderBrush = MenuBorder,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(3),
                Width = 150,
                Child = menuScroller
            }
        };
        menu.Child.PointerEntered += (_, _) => overMenu = true;
        menu.Child.PointerExited += (_, _) =>
        {
            overMenu = false;
            closeTimer.Start();
        };
        closeTimer.Tick += (_, _) =>
        {
            closeTimer.Stop();
            if (!overMenu && menuOwner is not { IsPointerOver: true })
                CloseMenu();
        };

        var panel = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };
        panel.Children.Add(word);
        Grid.SetRow(hint, 1);
        hint.Margin = new Thickness(2, 2, 0, 0);
        panel.Children.Add(hint);
        panel.Children.Add(menu);
        Content = panel;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && menu.IsOpen)
        {
            CloseMenu();
            e.Handled = true;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        CloseMenu();
    }

    public SyllablesViewModel? ViewModel
    {
        get => GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ViewModelProperty)
            return;
        if (attached is not null)
            attached.DraftChanged -= OnDraftChanged;
        attached = ViewModel;
        if (attached is not null)
            attached.DraftChanged += OnDraftChanged;
        Rebuild();
    }

    private void OnDraftChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        CloseMenu();
        word.Children.Clear();
        IReadOnlyList<DraftSyllable> draft = attached?.Draft ?? [];
        if (draft.Count == 0)
        {
            hint.Text = "Select a sung note to see its word's sounds.";
            return;
        }

        word.Children.Add(Mark("/"));
        for (int si = 0; si < draft.Count; si++)
        {
            DraftSyllable s = draft[si];
            int syllable = si;
            var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // The stress mark: ˈ on the stressed syllable, a dot between the others. Click to move the stress here.
            string mark = s.Stress == 1 ? "ˈ" : s.Stress == 2 ? "ˌ" : si > 0 ? "." : "·";
            var stress = new Button
            {
                Content = mark,
                Background = Brushes.Transparent,
                Foreground = s.Stress > 0 ? Accent : Muted,
                FontSize = 18,
                Padding = new Thickness(1, 0),
                MinWidth = 8,
                MinHeight = 0
            };
            ToolTip.SetTip(stress, s.Stress > 0 ? "Stressed. Click to unstress" : "Unstressed. Click to stress this syllable");
            stress.Click += (_, _) => attached?.ToggleStress(syllable);
            group.Children.Add(stress);

            Button addFirst = AddSlot(syllable, SoundPart.Onset);
            group.Children.Add(addFirst);
            for (int i = 0; i < s.Onset.Count; i++)
                group.Children.Add(SoundButton(syllable, SoundPart.Onset, i, s.Onset[i], 1));
            group.Children.Add(SoundButton(syllable, SoundPart.Nucleus, 0, s.Nucleus, s.Stress));
            for (int i = 0; i < s.Coda.Count; i++)
                group.Children.Add(SoundButton(syllable, SoundPart.Coda, i, s.Coda[i], 1));
            Button addLast = AddSlot(syllable, SoundPart.Coda);
            group.Children.Add(addLast);

            var holder = new Border
            {
                Child = group,
                CornerRadius = new CornerRadius(4),
                Background = s.IsSelected ? SelectedSyllable : Brushes.Transparent,
                Margin = new Thickness(0, 0, 0, 2)
            };
            ToolTip.SetTip(holder, $"\"{s.Spelling}\"");
            // The + slots only show while the pointer is over their syllable, to keep the word readable.
            holder.PointerEntered += (_, _) => addFirst.Opacity = addLast.Opacity = 0.7;
            holder.PointerExited += (_, _) => addFirst.Opacity = addLast.Opacity = 0;
            word.Children.Add(holder);
        }
        word.Children.Add(Mark("/"));
        hint.Text = "Hover a sound to change it. The highlighted syllable is the selected note.";
    }

    private static TextBlock Mark(string text) => new()
    {
        Text = text,
        Foreground = Muted,
        FontSize = 20,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(1, 0, 1, 2)
    };

    private Button SoundButton(int syllable, SoundPart part, int index, string arpabet, int stress)
    {
        SoundInfo? info = arpabet.Length == 0 ? null : Ipa.Info(arpabet, stress);
        bool noVowel = arpabet.Length == 0;
        var button = new Button
        {
            Content = noVowel ? "∅" : Ipa.Of(arpabet, stress),
            Opacity = noVowel ? 0.45 : 1,
            FontSize = 20,
            Padding = new Thickness(2, 0, 2, 1),
            Background = Brushes.Transparent,
            Foreground = Text,
            MinWidth = 0,
            MinHeight = 0
        };
        AutomationPropertiesHelper(button, noVowel ? "No vowel. Hover to add one"
            : info is null ? arpabet : $"{info.Ipa} as in {info.Example}. Choose a different sound");
        button.PointerEntered += (_, _) => OpenMenu(button, syllable, part, index, arpabet, stress, adding: false);
        button.PointerExited += (_, _) => closeTimer.Start();
        button.Click += (_, _) => OpenMenu(button, syllable, part, index, arpabet, stress, adding: false);
        return button;
    }

    private Button AddSlot(int syllable, SoundPart part)
    {
        var button = new Button
        {
            Content = "+",
            FontSize = 11,
            Padding = new Thickness(1, 0),
            MinHeight = 0,
            Background = Brushes.Transparent,
            Foreground = Muted,
            Opacity = 0,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(button, part == SoundPart.Onset ? "Add a sound at the start of this syllable" : "Add a sound at the end of this syllable");
        button.PointerEntered += (_, _) => OpenMenu(button, syllable, part, -1, null, 1, adding: true);
        button.PointerExited += (_, _) => closeTimer.Start();
        button.Click += (_, _) => OpenMenu(button, syllable, part, -1, null, 1, adding: true);
        return button;
    }

    private void OpenMenu(Button owner, int syllable, SoundPart part, int index, string? current, int stress, bool adding)
    {
        closeTimer.Stop();
        if (attached is not { } vm)
            return;
        if (ReferenceEquals(menuOwner, owner) && menu.IsOpen)
            return;

        menuItems.Children.Clear();
        bool vowel = part == SoundPart.Nucleus;
        if (!adding && !(vowel && string.IsNullOrEmpty(current)))
            menuItems.Children.Add(Row("✕", "Remove this sound", null, () => vm.RemoveSound(syllable, part, index), current: false));

        SoundInfo? info = current is null ? null : Ipa.Info(current, stress);
        Button? currentRow = null;
        foreach (SoundInfo option in vowel ? Ipa.Vowels : Ipa.Consonants)
        {
            SoundInfo o = option;
            Button row = Row(o.Ipa, null, o, () =>
            {
                if (adding)
                    vm.AddSound(syllable, part, o.Arpabet);
                else if (vowel)
                    vm.SetVowel(syllable, o.Arpabet, o.Unstressed);
                else
                    vm.SetSound(syllable, part, index, o.Arpabet);
            }, current: ReferenceEquals(o, info));
            if (ReferenceEquals(o, info))
                currentRow = row;
            menuItems.Children.Add(row);
        }

        hint.Text = adding ? "Pick a sound to add."
            : vowel && string.IsNullOrEmpty(current) ? "This syllable has no vowel. Pick one to add it."
            : info is null ? "" : $"{info.Ipa}  as in  \"{info.Example}\"";
        menuOwner = owner;
        menu.PlacementTarget = owner;
        menu.IsOpen = true;

        // Start the list at the current sound, even when it's further down than the list shows.
        menuScroller.Offset = default;
        if (currentRow is not null)
            Dispatcher.UIThread.Post(() => currentRow.BringIntoView(), DispatcherPriority.Loaded);
    }

    private Button Row(string symbol, string? label, SoundInfo? example, Action pick, bool current)
    {
        var words = new TextBlock { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = Text };
        if (example is null)
        {
            words.Text = label;
        }
        else
        {
            // Every part's look set explicitly: inherited run styles can't be relied on inside a button.
            words.Inlines!.Add(new Run(example.Before) { Foreground = Text, FontWeight = FontWeight.Normal });
            words.Inlines.Add(new Run(example.Letters) { Foreground = Accent, FontWeight = FontWeight.Bold });
            words.Inlines.Add(new Run(example.After) { Foreground = Text, FontWeight = FontWeight.Normal });
        }

        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.Add(new TextBlock { Text = symbol, FontSize = 14, Width = 24, Foreground = Text, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(words);

        var row = new Button
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 1),
            MinHeight = 22,
            Background = current ? CurrentRow : Brushes.Transparent
        };
        row.Click += (_, _) =>
        {
            CloseMenu();
            pick();
        };
        return row;
    }

    private void CloseMenu()
    {
        closeTimer.Stop();
        menu.IsOpen = false;
        menuOwner = null;
        overMenu = false;
    }

    private static void AutomationPropertiesHelper(Control control, string name)
    {
        Avalonia.Automation.AutomationProperties.SetName(control, name);
        ToolTip.SetTip(control, name);
    }
}
