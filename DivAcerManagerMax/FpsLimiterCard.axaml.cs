using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;

namespace DivAcerManagerMax;

/// <summary>
///     The frame rate limit in the Power &amp; Performance page.
/// </summary>
public partial class FpsLimiterCard : UserControl
{
    // "auto", or as in the kernel. Eco is left out: DAMX does not offer it on AC
    private static readonly (string Key, string Name)[] Profiles =
    [
        ("auto", Tr.Get("Auto")), ("quiet", Tr.Get("Quiet")), ("balanced", Tr.Get("Balanced")),
        ("balanced-performance", Tr.Get("Performance")), ("performance", Tr.Get("Turbo"))
    ];

    private readonly StackPanel _autoPanel;
    private readonly DAMXClient _client = new();
    private readonly Dictionary<string, TextBlock> _gameStates = new();
    private readonly StackPanel _gamesPanel;
    private readonly NumericUpDown _lossInput;
    private readonly NumericUpDown _maxInput;
    private readonly NumericUpDown _minInput;
    private readonly TextBlock _noGameText;
    private readonly TextBlock _profilesHint;
    private readonly StackPanel _ratesPanel;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<string, string>? _gameProfiles; // null: the daemon did not answer yet
    private bool _isLoadingProfiles;
    private FpsLimiter.Settings _settings = new();
    private bool _isShowing; // the controls change because of the code, not the user
    private string? _shown;

    public FpsLimiterCard()
    {
        AvaloniaXamlLoader.Load(this);
        _autoPanel = this.FindControl<StackPanel>("AutoPanel")!;
        _gamesPanel = this.FindControl<StackPanel>("GamesPanel")!;
        _ratesPanel = this.FindControl<StackPanel>("RatesPanel")!;
        _noGameText = this.FindControl<TextBlock>("NoGameText")!;
        _profilesHint = this.FindControl<TextBlock>("ProfilesHint")!;
        _minInput = this.FindControl<NumericUpDown>("MinInput")!;
        _maxInput = this.FindControl<NumericUpDown>("MaxInput")!;
        _lossInput = this.FindControl<NumericUpDown>("LossInput")!;

        IsVisible = FpsLimiter.IsAvailable;
        _minInput.ValueChanged += (_, _) => AutoChanged(_minInput);
        _maxInput.ValueChanged += (_, _) => AutoChanged(_maxInput);
        _lossInput.ValueChanged += (_, _) => AutoChanged(_lossInput);
        _timer.Tick += (_, _) => Refresh();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Refresh();
        _timer.Start();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _timer.Stop();
    }

    private void Refresh()
    {
        if (MainWindow.AppState.IsWindowHidden && _shown != null) return;
        try
        {
            // The tray icon or Battery FPS Limiter may have changed them
            var settings = FpsLimiter.Read();
            if (settings.Signature != _shown) ShowSettings(settings);
            ShowGames();
            if (_gameProfiles == null) LoadGameProfiles();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Failed to read the frame rate limit: {ex.Message}");
        }
    }

    private void ShowSettings(FpsLimiter.Settings settings)
    {
        _settings = settings;
        _shown = settings.Signature;
        _isShowing = true;

        _ratesPanel.Children.Clear();
        foreach (var rate in WithCurrent(settings.Limit))
        {
            var button = new RadioButton
                { Content = FpsLimiter.RateName(rate), GroupName = "FpsLimitGroup", IsChecked = rate == settings.Limit };
            button.Click += (_, _) =>
            {
                _settings.Limit = rate;
                Save();
            };
            _ratesPanel.Children.Add(button);
        }

        _minInput.Value = settings.AutoMin;
        _maxInput.Value = settings.AutoMax;
        _lossInput.Value = settings.AutoLoss;
        ShowAutoPanel();

        _gamesPanel.Children.Clear();
        _gameStates.Clear();
        _isShowing = false;
    }

    private void ShowAutoPanel()
    {
        _autoPanel.IsVisible = _settings.Limit == FpsLimiter.Auto || _settings.Games.ContainsValue(FpsLimiter.Auto);
    }

    private void ShowGames()
    {
        var games = FpsLimiter.ReadGames(_settings);
        var index = 0;
        foreach (var (name, state) in games)
        {
            if (!_gameStates.ContainsKey(name)) _gamesPanel.Children.Insert(index, CreateGameRow(name));
            _gameStates[name].Text = state;
            index++;
        }

        _noGameText.IsVisible = games.Count == 0;
        _profilesHint.IsVisible = games.Count > 0 && _gameProfiles != null;
    }

    private async void LoadGameProfiles()
    {
        if (_isLoadingProfiles) return;
        _isLoadingProfiles = true;
        try
        {
            if (await _client.ConnectAsync()) _gameProfiles = await _client.GetGameProfilesAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to read the profiles of the games: {ex.Message}");
        }

        _isLoadingProfiles = false;
        if (_gameProfiles != null) _shown = null; // show the games again, with their profile
    }

    private async void SetGameProfile(string game, string? profile)
    {
        try
        {
            _gameProfiles = await _client.SetGameProfileAsync(game, profile);
        }
        catch (Exception ex)
        {
            DamxTrayIcon.Notify(Tr.Format("The profile of the game was not changed: {0}", ex.Message));
            _gameProfiles = null; // show what is really set
        }
    }

    private Grid CreateGameRow(string name)
    {
        var state = new TextBlock { Opacity = 0.7, FontSize = 13 };
        _gameStates[name] = state;

        var sameAsAll = Tr.Get("Same as all");
        var own = _settings.Games.GetValueOrDefault(name);
        var rates = WithCurrent(own ?? FpsLimiter.Off).ToList();
        var choice = new ComboBox { Width = 165 };
        choice.Items.Add(sameAsAll);
        foreach (var rate in rates)
            choice.Items.Add(rate is FpsLimiter.Auto or FpsLimiter.Off ? FpsLimiter.RateName(rate) : $"{rate} FPS");
        choice.SelectedIndex = own == null ? 0 : rates.IndexOf(own) + 1;
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex < 0) return;
            if (choice.SelectedIndex == 0) _settings.Games.Remove(name);
            else _settings.Games[name] = rates[choice.SelectedIndex - 1];
            Save();
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
        var title = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis };
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { title, state } };
        var limit = WithLabel(Tr.Get("Frame rate"), choice);
        Grid.SetColumn(limit, 1);
        row.Children.AddRange([texts, limit]);
        if (_gameProfiles != null)
        {
            var profile = WithLabel(Tr.Get("Profile"), CreateProfileChoice(name, _gameProfiles.GetValueOrDefault(name)));
            Grid.SetColumn(profile, 2);
            row.Children.Add(profile);
        }

        return row;
    }

    private ComboBox CreateProfileChoice(string game, string? current)
    {
        var choice = new ComboBox { Width = 165 };
        choice.Items.Add(Tr.Get("No change"));
        foreach (var profile in Profiles) choice.Items.Add(profile.Name);
        choice.SelectedIndex = Array.FindIndex(Profiles, p => p.Key == current) + 1;
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex >= 0)
                SetGameProfile(game, choice.SelectedIndex == 0 ? null : Profiles[choice.SelectedIndex - 1].Key);
        };
        return choice;
    }

    private static StackPanel WithLabel(string label, Control control)
    {
        return new StackPanel { Spacing = 3, Children = { new TextBlock { Text = label, Opacity = 0.7, FontSize = 12 }, control } };
    }

    private void AutoChanged(NumericUpDown changed)
    {
        if (_isShowing || _minInput.Value is not { } min || _maxInput.Value is not { } max ||
            _lossInput.Value is not { } loss) return;

        if (min > max)
        {
            // The other value follows; this method runs again for it
            (changed == _minInput ? _maxInput : _minInput).Value = changed.Value;
            return;
        }

        (_settings.AutoMin, _settings.AutoMax, _settings.AutoLoss) = ((int)min, (int)max, (int)loss);
        Save();
    }

    private void Save()
    {
        try
        {
            FpsLimiter.Write(_settings);
            _shown = _settings.Signature;
            ShowAutoPanel();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            DamxTrayIcon.Notify(Tr.Format("The frame rate limit was not changed: {0}", ex.Message));
            _shown = null; // show what is really set
        }
    }

    // A rate typed in the settings file is not one of ours: show it too
    private static IEnumerable<string> WithCurrent(string rate)
    {
        return FpsLimiter.Rates.Contains(rate) ? FpsLimiter.Rates : FpsLimiter.Rates.Prepend(rate);
    }
}
