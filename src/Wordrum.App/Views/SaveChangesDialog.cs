using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Wordrum.App.Workspace;

namespace Wordrum.App.Views;

/// <summary>"Save changes to X?" with Save, Don't save and Cancel. Closing the window counts as Cancel.</summary>
public sealed class SaveChangesDialog : Window
{
    public SaveChangesDialog(string projectName)
    {
        Title = "Unsaved changes";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = $"Save changes to \"{projectName}\" first?", TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 8,
                    Children =
                    {
                        Choice("Save", SaveChoice.Save, isDefault: true),
                        Choice("Don't save", SaveChoice.Discard),
                        Choice("Cancel", SaveChoice.Cancel, isCancel: true)
                    }
                }
            }
        };
    }

    private Button Choice(string text, SaveChoice choice, bool isDefault = false, bool isCancel = false)
    {
        var button = new Button { Content = text, IsDefault = isDefault, IsCancel = isCancel };
        button.Click += (_, _) => Close(choice);
        return button;
    }
}
