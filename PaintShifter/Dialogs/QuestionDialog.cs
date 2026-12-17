using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace PaintShifter.Dialogs;

// Simple question with 2 or 3 buttons.
// ShowDialog<bool>: true = first (blue) button.  ShowDialog<int?>: 0, 1 or 2 = which button (null = closed)
public class QuestionDialog : Window
{
    public QuestionDialog(string heading, string text, string yesText, string noText, string? middleText = null)
    {
        Title = "PaintShifter";
        Width = 520;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;

        var yes = new Button
        {
            Content = yesText, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.Parse("#0E639C")), Foreground = Brushes.White
        };
        bool asNumber = middleText != null;
        yes.Click += (_, _) => Close(asNumber ? 0 : true);

        var no = new Button { Content = noText, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center };
        no.Click += (_, _) => Close(asNumber ? 2 : false);

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right
        };
        buttons.Children.Add(yes);
        if (middleText != null)
        {
            var middle = new Button { Content = middleText, MinWidth = 100, HorizontalContentAlignment = HorizontalAlignment.Center };
            middle.Click += (_, _) => Close(1);
            buttons.Children.Add(middle);
        }
        buttons.Children.Add(no);

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = heading, FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = text, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap },
                buttons
            }
        };
    }
}
