using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintShifter.Dialogs;

public enum SaveChoice
{
    Save,
    DontSave,
    Cancel
}

// "Do you want to save changes?" - shown before New, Open and closing when there are unsaved changes
public class SaveChangesDialog : Window
{
    public SaveChangesDialog(string fileName)
    {
        Title = "PaintShifter";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        Button Make(string text, SaveChoice choice, bool primary = false)
        {
            var b = new Button
            {
                Content = text,
                MinWidth = 100,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Background = primary ? new SolidColorBrush(Color.Parse("#0E639C")) : null,
                Foreground = Brushes.White
            };
            b.Click += (_, _) => Close(choice);
            return b;
        }

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock
                {
                    Text = $"Do you want to save changes to {fileName}?",
                    FontSize = 15,
                    FontWeight = FontWeight.Bold,
                    TextWrapping = TextWrapping.Wrap
                },
                new TextBlock
                {
                    Text = "If you don't save, your changes will be lost.",
                    Foreground = Brushes.Gray
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children =
                    {
                        Make("Save", SaveChoice.Save, primary: true),
                        Make("Don't save", SaveChoice.DontSave),
                        Make("Cancel", SaveChoice.Cancel)
                    }
                }
            }
        };

    }
}
