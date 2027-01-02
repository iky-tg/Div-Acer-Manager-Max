using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace DivAcerManagerMax;

public class App : Application
{
    public DamxTrayIcon? TrayIcon { get; private set; }

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        var accentColor = Color.Parse("#1B89D8");
        Application.Current.Resources["SystemAccentColor"] = accentColor;
        Application.Current.Resources["SystemAccentBrush"] = new SolidColorBrush(accentColor);

    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The tray icon stays when the window is closed; its Quit entry ends DAMX
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            UpdateFpsLayer();
            TrayIcon = new DamxTrayIcon(() => ShowMainWindow(desktop), () => desktop.Shutdown());
            SingleInstance.Listen(() => Dispatcher.UIThread.Post(() => ShowMainWindow(desktop)));

            if (desktop.Args?.Contains(Autostart.MinimizedArgument) != true)
                ShowMainWindow(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void UpdateFpsLayer()
    {
        try
        {
            FpsLimiter.Update();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Failed to update the frame rate layer: {ex.Message}");
        }
    }

    private static void ShowMainWindow(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (desktop.MainWindow == null)
        {
            desktop.MainWindow = new MainWindow();
            // Only happens without the tray icon, otherwise the window hides itself
            desktop.MainWindow.Closed += (_, _) => desktop.Shutdown();
        }

        desktop.MainWindow.Show();
        if (desktop.MainWindow.WindowState == WindowState.Minimized)
            desktop.MainWindow.WindowState = WindowState.Normal;
        desktop.MainWindow.Activate();
    }
}