using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace DivAcerManagerMax;

/// <summary>
///     The system tray icon: shows the active thermal profile, changes it, and warns when the driver is not active.
///     Works on its own, as the main window may never have been opened.
/// </summary>
public class DamxTrayIcon
{
    private const string DriverPath = "/sys/module/linuwu_sense";
    private const string ProfilePath = "/sys/firmware/acpi/platform_profile";
    private const string ProfileChoicesPath = "/sys/firmware/acpi/platform_profile_choices";

    // Contains "off" when the user switched the icon off
    private static readonly string SettingPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DivAcerManagerMax", "tray-icon.conf");

    // The daemon reloads the driver when it does not detect the laptop: do not warn about a short absence
    private static readonly TimeSpan DriverGracePeriod = TimeSpan.FromSeconds(15);

    // Same names, and same choice on battery and on AC, as in the main window
    private static readonly (string Key, string Name, bool OnBattery, bool OnAc)[] Profiles =
    [
        ("low-power", Tr.Get("Eco"), true, false),
        ("quiet", Tr.Get("Quiet"), false, true),
        ("balanced", Tr.Get("Balanced"), true, true),
        ("balanced-performance", Tr.Get("Performance"), false, true),
        ("performance", Tr.Get("Turbo"), false, true)
    ];

    private readonly DAMXClient _client = new();
    private readonly Stopwatch _driverMissing = new();
    private readonly Dictionary<string, WindowIcon> _icons = new();
    private readonly Action _quit;
    private readonly Action _showWindow;
    private readonly DispatcherTimer _timer;
    private readonly TrayIcon _trayIcon;

    private bool _isRefreshing;
    private string? _shownMenu;
    private string? _shownIcon;

    public DamxTrayIcon(Action showWindow, Action quit)
    {
        _showWindow = showWindow;
        _quit = quit;

        _trayIcon = new TrayIcon
        {
            ToolTipText = "DAMX", Icon = LoadIcon("iconTransparent.png"), Menu = new NativeMenu(), IsVisible = IsEnabled
        };
        _trayIcon.Clicked += (_, _) => _showWindow();
        TrayIcon.SetIcons(Application.Current!, [_trayIcon]);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    /// <summary>
    ///     Whether the user wants the icon. Without it, DAMX ends with its window.
    /// </summary>
    public static bool IsEnabled => ReadFile(SettingPath) != "off";

    public void SetEnabled(bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingPath)!);
        File.WriteAllText(SettingPath, enabled ? "on" : "off");
        _trayIcon.IsVisible = enabled;
    }

    /// <summary>
    ///     Whether the desktop shows tray icons. Without one, a hidden window would look like DAMX was closed.
    /// </summary>
    public static bool IsTrayAvailable()
    {
        return Run("busctl", "--user", "status", "org.kde.StatusNotifierWatcher");
    }

    private async void Refresh()
    {
        if (_isRefreshing) return;
        _isRefreshing = true;
        try
        {
            Show(await Task.Run(ReadState));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to refresh the tray icon: {ex.Message}");
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private static State ReadState()
    {
        return new State(
            Directory.Exists(DriverPath),
            ReadFile(ProfilePath),
            ReadFile(ProfileChoicesPath).Split(' ', StringSplitOptions.RemoveEmptyEntries),
            PowerSourceDetection.IsLaptopPluggedIn() ?? true,
            Autostart.IsEnabled,
            FpsLimiter.IsAvailable ? FpsLimiter.Read().Limit : null);
    }

    private static string ReadFile(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private void Show(State state)
    {
        if (state.HasDriver)
        {
            _driverMissing.Reset();
        }
        else
        {
            _driverMissing.Start();
            if (_driverMissing.Elapsed < DriverGracePeriod) return;
        }

        // "custom": the profile handlers disagree for now, the daemon is about to fix it
        if (state is { HasDriver: true, Profile: "custom" } && _shownIcon != null) return;

        ShowIcon(state);
        ShowMenu(state);
    }

    private void ShowIcon(State state)
    {
        var profile = Profiles.FirstOrDefault(p => p.Key == state.Profile);
        var icon = !state.HasDriver ? "Assets/Tray/driver-inactive.png"
            : profile.Key != null ? $"Assets/Tray/{profile.Key}.png"
            : "iconTransparent.png";
        if (icon == _shownIcon) return;

        _trayIcon.Icon = LoadIcon(icon);
        _trayIcon.ToolTipText = !state.HasDriver ? Tr.Get("DAMX: driver not active")
            : profile.Key != null ? $"DAMX: {profile.Name}"
            : "DAMX";
        _shownIcon = icon;

        if (!state.HasDriver)
            Notify(Tr.Get("The Acer driver (linuwu_sense) is not active. Profiles and fans cannot be controlled."));
    }

    private void ShowMenu(State state)
    {
        // Rebuilding the menu closes it on some desktops: only do it when something changed
        var profiles = Profiles.Where(p => state.HasDriver && state.Choices.Contains(p.Key) &&
                                           ((state.IsPluggedIn ? p.OnAc : p.OnBattery) || p.Key == state.Profile))
            .ToArray();
        var content = $"{state.HasDriver} {state.Profile} {state.Autostart} {state.FpsLimit} {string.Join(' ', profiles.Select(p => p.Key))}";
        if (content == _shownMenu) return;
        _shownMenu = content;

        var items = _trayIcon.Menu!.Items;
        items.Clear();

        if (!state.HasDriver)
            items.Add(new NativeMenuItem("⚠ " + Tr.Get("Driver not active")) { IsEnabled = false });

        foreach (var profile in profiles)
            items.Add(Item(profile.Name, () => SetProfile(profile.Key), MenuItemToggleType.Radio,
                profile.Key == state.Profile));

        if (items.Count > 0) items.Add(new NativeMenuItemSeparator());
        if (state.FpsLimit != null)
        {
            items.Add(FpsLimitItem(state.FpsLimit));
            items.Add(new NativeMenuItemSeparator());
        }

        items.Add(Item(Tr.Get("Open DAMX"), _showWindow));
        items.Add(Item(Tr.Get("Start minimized at login"), () => SetAutostart(!state.Autostart), MenuItemToggleType.CheckBox,
            state.Autostart));
        items.Add(new NativeMenuItemSeparator());
        items.Add(Item(Tr.Get("Quit"), _quit));
    }

    private NativeMenuItem FpsLimitItem(string current)
    {
        var item = new NativeMenuItem(Tr.Format("Frame rate limit: {0}", FpsLimiter.RateName(current))) { Menu = new NativeMenu() };
        foreach (var rate in FpsLimiter.Rates)
            item.Menu.Items.Add(Item(FpsLimiter.RateName(rate), () => SetFpsLimit(rate), MenuItemToggleType.Radio,
                rate == current));
        return item;
    }

    private void SetFpsLimit(string rate)
    {
        try
        {
            var settings = FpsLimiter.Read();
            settings.Limit = rate;
            FpsLimiter.Write(settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify(Tr.Format("The frame rate limit was not changed: {0}", ex.Message));
        }

        RefreshMenu();
    }

    private static NativeMenuItem Item(string text, Action onClick,
        MenuItemToggleType toggleType = MenuItemToggleType.None, bool isChecked = false)
    {
        var item = new NativeMenuItem(text) { ToggleType = toggleType, IsChecked = isChecked };
        item.Click += (_, _) => onClick();
        return item;
    }

    private async void SetProfile(string profile)
    {
        var done = false;
        try
        {
            done = await _client.ConnectAsync() && await _client.SetThermalProfileAsync(profile);
            // As in the main window: Quiet comes with automatic fans
            if (done && profile == "quiet") await _client.SetFanSpeedAsync(0, 0);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to set the thermal profile: {ex.Message}");
        }

        if (!done) Notify(Tr.Get("The profile was not changed: the DAMX service refused it or is not running."));
        RefreshMenu();
    }

    private void SetAutostart(bool enabled)
    {
        try
        {
            Autostart.Set(enabled);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Notify(Tr.Format("The start at login was not changed: {0}", ex.Message));
        }

        RefreshMenu();
    }

    private void RefreshMenu()
    {
        _shownMenu = null; // the desktop may have moved the check mark by itself
        Refresh();
    }

    private WindowIcon LoadIcon(string path)
    {
        if (_icons.TryGetValue(path, out var icon)) return icon;
        using var stream = AssetLoader.Open(new Uri($"avares://DivAcerManagerMax/{path}"));
        return _icons[path] = new WindowIcon(stream);
    }

    internal static Task Notify(string message)
    {
        return Task.Run(() => Run("notify-send", "--app-name=DAMX", "--icon=damx", "--urgency=critical", "DAMX", message));
    }

    private static bool Run(string program, params string[] arguments)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program, arguments)
                { RedirectStandardOutput = true, RedirectStandardError = true });
            process!.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process.WaitForExit(2000) && process.ExitCode == 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"{program} failed: {ex.Message}");
            return false;
        }
    }

    private record State(bool HasDriver, string Profile, string[] Choices, bool IsPluggedIn, bool Autostart,
        string? FpsLimit);
}
