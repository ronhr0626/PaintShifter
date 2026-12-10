using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintShifter.Dialogs;

// Simple yes/no question. Returns true for the first (blue) button, false otherwise
public class QuestionDialog : Window
{
    public QuestionDialog(string heading, string text, string yesText, string noText)
    {
        Title = "PaintShifter";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        var yes = new Button
        {
            Content = yesText, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#0E639C")), Foreground = Brushes.White
        };
        yes.Click += (_, _) => Close(true);

        var no = new Button { Content = noText, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center };
        no.Click += (_, _) => Close(false);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = heading, FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = text, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { yes, no }
                }
            }
        };
    }
}
