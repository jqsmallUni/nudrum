using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia.Media;
using Wordrum.App.Legacy.Models;
using Wordrum.App.Legacy.State;
using Wordrum.App.ViewModels;

namespace Wordrum.App.Legacy.ViewModels;

public sealed class VerseDisplayViewModel : ViewModelBase
{
    private readonly VerseRenderState renderState;
    private readonly VerseDocument document;
    private string sampleText;
    private string inputMode = "text";
    private string jsonInput = string.Empty;
    private string statusMessage = string.Empty;
    private int weight;
    private float width;
    private float paddingLeft;
    private float paddingRight;
    private float barsPerRow;
    private float wordSpacing;
    private float scaleFactor;
    private string typefaceMode;
    private int unstressedWeight;
    private int stressedWeight;
    private float pushExtent;
    private float rhymeColourPadding;
    private float rhymeRectVerticalOffset;
    private string rhymeRectVerticalMode;
    private string backgroundColor;
    private string textColor;
    private string hoverTextColor;
    private Color backgroundPickerColor;
    private Color textPickerColor;
    private Color hoverTextPickerColor;
    private float fontSize;
    private float linePadding;
    private float lineHorizontalOffset;
    private float barLoopExtent;
    private uint syllableLimit;
    private string rendererType;

    public VerseDisplayViewModel(VerseRenderState renderState)
    {
        this.renderState = renderState;
        document = this.renderState.Document;
        VerseRenderSettings currentSettings = this.renderState.Settings;
        sampleText = document.SourceText;
        weight = currentSettings.Weight;
        width = currentSettings.Width;
        paddingLeft = currentSettings.PaddingLeft;
        paddingRight = currentSettings.PaddingRight;
        barsPerRow = currentSettings.BarsPerRow;
        wordSpacing = currentSettings.WordSpacing;
        scaleFactor = currentSettings.ScaleFactor;
        typefaceMode = currentSettings.TypefaceMode;
        unstressedWeight = currentSettings.UnstressedWeight;
        stressedWeight = currentSettings.StressedWeight;
        pushExtent = currentSettings.PushExtent;
        rhymeColourPadding = currentSettings.RhymeColourPadding;
        rhymeRectVerticalOffset = currentSettings.RhymeRectVerticalOffset;
        rhymeRectVerticalMode = currentSettings.RhymeRectVerticalMode;
        backgroundColor = currentSettings.BackgroundColor;
        textColor = currentSettings.TextColor;
        hoverTextColor = currentSettings.HoverTextColor;
        backgroundPickerColor = ParseColor(backgroundColor);
        textPickerColor = ParseColor(textColor);
        hoverTextPickerColor = ParseColor(hoverTextColor);
        fontSize = currentSettings.FontSize;
        linePadding = currentSettings.LinePadding;
        lineHorizontalOffset = currentSettings.LineHorizontalOffset;
        barLoopExtent = currentSettings.BarLoopExtent;
        syllableLimit = currentSettings.SyllableLimit;
        rendererType = currentSettings.RendererType;
        RhymeColours = new ObservableCollection<RhymeColourViewModel>(this.renderState.RhymeColours.Select(CreateRhymeColour));

        LoadTextCommand = new RelayCommand(LoadVerse);
        LoadJsonCommand = new RelayCommand(LoadVerse);
        OpenJsonCommand = new RelayCommand(async () => await OpenJsonAsync());
        AddRhymeColourCommand = new RelayCommand(AddRhymeColour);
        SelectRhymeColourCommand = new RelayCommand<RhymeColourViewModel>(SelectRhymeColour);
        Publish();
    }

    public string[] InputModes { get; } = ["text", "json"];
    public string[] TypefaceModes { get; } = ["scaling", "stress"];
    public string[] RhymeRectangleModes { get; } = ["text", "descenders", "individual"];
    public string[] RendererTypes { get; } = ["byRows", "byPosition"];
    public ObservableCollection<RhymeColourViewModel> RhymeColours { get; }
    public Func<Task<string?>>? SelectJsonFileAsync { get; set; }
    public ICommand LoadTextCommand { get; }
    public ICommand LoadJsonCommand { get; }
    public ICommand OpenJsonCommand { get; }
    public ICommand AddRhymeColourCommand { get; }
    public ICommand SelectRhymeColourCommand { get; }

    public string SampleText { get => sampleText; set { if (SetProperty(ref sampleText, value)) document.UpdateSourceText(value); } }
    public string InputMode { get => inputMode; set { if (SetProperty(ref inputMode, value)) { RaisePropertyChanged(nameof(IsTextInput)); RaisePropertyChanged(nameof(IsJsonInput)); } } }
    public bool IsTextInput => InputMode == "text";
    public bool IsJsonInput => InputMode == "json";
    public string StatusMessage { get => statusMessage; private set => SetProperty(ref statusMessage, value); }
    public int Weight { get => weight; set => SetSetting(ref weight, value); }
    public float Width { get => width; set => SetSetting(ref width, value); }
    public float PaddingLeft { get => paddingLeft; set => SetSetting(ref paddingLeft, value); }
    public float PaddingRight { get => paddingRight; set => SetSetting(ref paddingRight, value); }
    public float BarsPerRow { get => barsPerRow; set => SetSetting(ref barsPerRow, value); }
    public float WordSpacing { get => wordSpacing; set => SetSetting(ref wordSpacing, value); }
    public float ScaleFactor { get => scaleFactor; set => SetSetting(ref scaleFactor, value); }
    public string TypefaceMode { get => typefaceMode; set { if (SetSetting(ref typefaceMode, value)) { RaisePropertyChanged(nameof(IsScalingMode)); RaisePropertyChanged(nameof(IsStressMode)); } } }
    public bool IsScalingMode => TypefaceMode == "scaling";
    public bool IsStressMode => TypefaceMode == "stress";
    public int UnstressedWeight { get => unstressedWeight; set => SetSetting(ref unstressedWeight, value); }
    public int StressedWeight { get => stressedWeight; set => SetSetting(ref stressedWeight, value); }
    public float PushExtent { get => pushExtent; set => SetSetting(ref pushExtent, value); }
    public float RhymeColourPadding { get => rhymeColourPadding; set => SetSetting(ref rhymeColourPadding, value); }
    public float RhymeRectVerticalOffset { get => rhymeRectVerticalOffset; set => SetSetting(ref rhymeRectVerticalOffset, value); }
    public string RhymeRectVerticalMode { get => rhymeRectVerticalMode; set => SetSetting(ref rhymeRectVerticalMode, value); }
    public string BackgroundColor { get => backgroundColor; set => SetSetting(ref backgroundColor, value); }
    public string TextColor { get => textColor; set => SetSetting(ref textColor, value); }
    public string HoverTextColor { get => hoverTextColor; set => SetSetting(ref hoverTextColor, value); }
    public Color BackgroundPickerColor { get => backgroundPickerColor; set { if (SetProperty(ref backgroundPickerColor, value)) BackgroundColor = value.ToString(); } }
    public Color TextPickerColor { get => textPickerColor; set { if (SetProperty(ref textPickerColor, value)) TextColor = value.ToString(); } }
    public Color HoverTextPickerColor { get => hoverTextPickerColor; set { if (SetProperty(ref hoverTextPickerColor, value)) HoverTextColor = value.ToString(); } }
    public float FontSize { get => fontSize; set => SetSetting(ref fontSize, value); }
    public float LinePadding { get => linePadding; set => SetSetting(ref linePadding, value); }
    public float LineHorizontalOffset { get => lineHorizontalOffset; set => SetSetting(ref lineHorizontalOffset, value); }
    public float BarLoopExtent { get => barLoopExtent; set => SetSetting(ref barLoopExtent, value); }
    public uint SyllableLimit { get => syllableLimit; set => SetSetting(ref syllableLimit, value); }
    public string RendererType { get => rendererType; set { if (SetSetting(ref rendererType, value)) RaisePropertyChanged(nameof(IsByPositionRenderer)); } }
    public bool IsByPositionRenderer => RendererType == "byPosition";

    private bool SetSetting<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? propertyName = null)
    {
        if (value is float floatValue)
            value = (T)(object)MathF.Round(floatValue, 2, MidpointRounding.AwayFromZero);

        if (!SetProperty(ref field, value, propertyName))
            return false;
        Publish();
        return true;
    }

    private static Color ParseColor(string value) => Color.TryParse(value, out Color color) ? color : Colors.White;

    private async Task OpenJsonAsync()
    {
        if (SelectJsonFileAsync is null)
            return;

        string? content = await SelectJsonFileAsync();
        if (content is null)
            return;

        jsonInput = content;
        InputMode = "json";
        StatusMessage = "JSON file selected.";
    }

    private void LoadVerse()
    {
        try
        {
            VerseStream verse = IsJsonInput ? VerseJsonParse.Parse(jsonInput) : VerseTextParse.ParseTaggedVerse(SampleText);
            if (verse.Syllables.Count == 0)
                throw new InvalidOperationException("The verse does not contain any syllables.");

            if (IsJsonInput)
            {
                SampleText = VerseTextParse.VerseStreamToParsedText(verse);
                if (verse.RhymeColours.Count > 0)
                {
                    RhymeColours.Clear();
                    foreach (string colour in verse.RhymeColours)
                        RhymeColours.Add(CreateRhymeColour(colour));
                }
            }

            Publish();
            renderState.SetLoadedVerse(verse);
            StatusMessage = $"Loaded {verse.Syllables.Count} syllables.";
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }

    private void AddRhymeColour()
    {
        RhymeColours.Add(CreateRhymeColour("#" + Random.Shared.Next(0x1000000).ToString("X6")));
        SelectRhymeColour(RhymeColours[^1]);
        Publish();
    }

    private void SelectRhymeColour(RhymeColourViewModel? selected)
    {
        foreach (RhymeColourViewModel colour in RhymeColours)
            colour.IsSelected = colour == selected;
        Publish();
    }

    private RhymeColourViewModel CreateRhymeColour(string value)
    {
        var colour = new RhymeColourViewModel(value);
        colour.Changed += (_, _) => Publish();
        return colour;
    }

    private VerseRenderSettings CreateSettings() => new()
    {
        Weight = Weight, Width = Width, PaddingLeft = PaddingLeft, PaddingRight = PaddingRight,
        BarsPerRow = BarsPerRow, WordSpacing = WordSpacing, ScaleFactor = ScaleFactor,
        TypefaceMode = TypefaceMode, UnstressedWeight = UnstressedWeight, StressedWeight = StressedWeight,
        PushExtent = PushExtent, RhymeColourPadding = RhymeColourPadding,
        RhymeRectVerticalOffset = RhymeRectVerticalOffset, RhymeRectVerticalMode = RhymeRectVerticalMode,
        BackgroundColor = BackgroundColor, TextColor = TextColor, HoverTextColor = HoverTextColor,
        FontSize = FontSize, LinePadding = LinePadding,
        LineHorizontalOffset = LineHorizontalOffset, BarLoopExtent = BarLoopExtent,
        SyllableLimit = SyllableLimit, RendererType = RendererType
    };

    private void Publish()
    {
        VerseRenderSettings settings = CreateSettings();
        int selectedIndex = Math.Max(0, RhymeColours.Select((colour, index) => (colour, index)).FirstOrDefault(item => item.colour.IsSelected).index);
        document.UpdateSourceText(SampleText);
        renderState.Update(document, settings, RhymeColours.Select(colour => colour.Value), selectedIndex);
    }
}

public sealed class RhymeColourViewModel(string value) : ViewModelBase
{
    private string value = value;
    private Color pickerColor = ParseColor(value);
    private bool isSelected;
    public event EventHandler? Changed;
    public string Value { get => value; set { if (SetProperty(ref this.value, value)) Changed?.Invoke(this, EventArgs.Empty); } }
    public Color PickerColor { get => pickerColor; set { if (SetProperty(ref pickerColor, value)) Value = value.ToString(); } }
    public bool IsSelected { get => isSelected; set => SetProperty(ref isSelected, value); }

    private static Color ParseColor(string value) => Color.TryParse(value, out Color color) ? color : Colors.White;
}
