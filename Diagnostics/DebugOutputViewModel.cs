using Avalonia.Threading;
using System.Windows.Input;

namespace rapdrumMAUI.ViewModels;

public sealed class DebugOutputViewModel : ViewModelBase, IDisposable
{
    private string output = string.Empty;

    public DebugOutputViewModel()
    {
        ClearCommand = new RelayCommand(DebugOutput.Clear);
        DebugOutput.Changed += HandleDebugOutputChanged;
        Refresh();
    }

    public string Output { get => output; private set => SetProperty(ref output, value); }
    public ICommand ClearCommand { get; }

    private void HandleDebugOutputChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(Refresh);

    private void Refresh() => Output = string.Join(Environment.NewLine, DebugOutput.Entries);

    public void Dispose() => DebugOutput.Changed -= HandleDebugOutputChanged;
}
