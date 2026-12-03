using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace DermaCare.Avalonia.Views;

public partial class SplashWindow : Window
{
    public SplashWindow()
    {
        InitializeComponent();
    }

    public async void StartAndTransition(Action onComplete)
    {
        try
        {
            // Smooth fade-in & scale animation over ~1.4s
            const int steps = 24;
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                double eased = 1 - Math.Pow(1 - t, 3);

                LogoImage.Opacity = Math.Min(1.0, eased * 1.15);
                if (LogoImage.RenderTransform is ScaleTransform scale)
                {
                    double s = 0.82 + 0.18 * eased;
                    scale.ScaleX = s;
                    scale.ScaleY = s;
                }

                if (t > 0.25)
                    TextPanel.Opacity = Math.Min(1.0, (t - 0.25) / 0.55);

                await Task.Delay(30);
            }

            await Task.Delay(500);
        }
        catch
        {
            // Ignore animation errors and still transition to main window
        }

        await Dispatcher.UIThread.InvokeAsync(onComplete);
    }
}
