using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;

namespace DivAcerManagerMax;

/// <summary>
///     The frame rate limit in the Power &amp; Performance page.
/// </summary>
public partial class FpsLimiterCard : UserControl
{
    private readonly StackPanel _autoPanel;
    private readonly Dictionary<string, TextBlock> _gameStates = new();
    private readonly StackPanel _gamesPanel;
    private readonly NumericUpDown _lossInput;
    private readonly NumericUpDown _maxInput;
    private readonly NumericUpDown _minInput;
    private readonly TextBlock _noGameText;
    private readonly StackPanel _ratesPanel;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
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
    }

    private Grid CreateGameRow(string name)
    {
        var state = new TextBlock { Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
        _gameStates[name] = state;

        var sameAsAll = Tr.Get("Same as all");
        var own = _settings.Games.GetValueOrDefault(name);
        var rates = WithCurrent(own ?? FpsLimiter.Off).ToList();
        var choice = new ComboBox { Width = 150 };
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

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        var title = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(state, 1);
        Grid.SetColumn(choice, 2);
        row.Children.AddRange([title, state, choice]);
        return row;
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
