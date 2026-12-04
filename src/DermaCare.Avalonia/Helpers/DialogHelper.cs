using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DermaCare.Avalonia.Helpers;

public static class DialogHelper
{
    public static Task ShowWarningAsync(string title, string message)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

            var okButton = new Button
            {
                Content = "OK",
                HorizontalAlignment = HorizontalAlignment.Right,
                MinWidth = 80
            };

            var dialog = new Window
            {
                Title = title,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner is not null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                CanResize = false,
                Content = new StackPanel
                {
                    Margin = new Thickness(20),
                    Spacing = 16,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = message,
                            TextWrapping = TextWrapping.Wrap
                        },
                        okButton
                    }
                }
            };

            okButton.Click += (_, _) => dialog.Close();

            if (owner is not null)
                await dialog.ShowDialog(owner);
            else
                dialog.Show();
        });
    }

    public static Task ShowInfoAsync(string title, string message)
    {
        return Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

            var okButton = new Button
            {
                Content = "OK",
                HorizontalAlignment = HorizontalAlignment.Right,
                MinWidth = 80
            };

            var dialog = new Window
            {
                Title = title,
                Width = 500,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = owner is not null
                    ? WindowStartupLocation.CenterOwner
                    : WindowStartupLocation.CenterScreen,
                CanResize = false,
                Content = new StackPanel
                {
                    Margin = new Thickness(20),
                    Spacing = 14,
                    Children =
                    {
                        new ScrollViewer
                        {
                            MaxHeight = 320,
                            Content = new TextBlock
                            {
                                Text = message,
                                TextWrapping = TextWrapping.Wrap
                            }
                        },
                        okButton
                    }
                }
            };

            okButton.Click += (_, _) => dialog.Close();

            if (owner is not null)
                await dialog.ShowDialog(owner);
            else
                dialog.Show();
        });
    }
}
