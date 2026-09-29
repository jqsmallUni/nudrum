using Avalonia.Controls;
using Avalonia.Platform.Storage;
using rapdrumMAUI.State;
using rapdrumMAUI.ViewModels;

namespace rapdrumMAUI.Views;

public partial class VerseDisplay : UserControl
{
    public VerseDisplay()
    {
        InitializeComponent();
        var renderState = new VerseRenderState();
        DataContext = new VerseDisplayViewModel(renderState)
        {
            SelectJsonFileAsync = SelectJsonFileAsync
        };
        VerseCanvas.SetRenderState(renderState);
    }

    private async Task<string?> SelectJsonFileAsync()
    {
        var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (provider is null)
            return null;

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open verse JSON",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }]
        });
        if (files.Count == 0)
            return null;

        await using Stream stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }
}
