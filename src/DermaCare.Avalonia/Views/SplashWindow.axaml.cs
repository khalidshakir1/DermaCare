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
        // Smooth 60fps-style fade-in & scale animation over ~1.8s
        const int steps = 28;
        for (int i = 1; i <= steps; i++)
        {
            double t = (double)i / steps;
            double eased = 1 - Math.Pow(1 - t, 3); // easeOutCubic

            LogoImage.Opacity = Math.Min(1.0, eased * 1.15);
            if (LogoImage.RenderTransform is ScaleTransform scale)
            {
                double s = 0.82 + 0.18 * eased;
                scale.ScaleX = s;
                scale.ScaleY = s;
            }

            if (t > 0.25)
            {
                TextPanel.Opacity = Math.Min(1.0, (t - 0.25) / 0.55);
            }

            await Task.Delay(35);
        }

        await Task.Delay(750);
        await Dispatcher.UIThread.InvokeAsync(onComplete);
    }
}
