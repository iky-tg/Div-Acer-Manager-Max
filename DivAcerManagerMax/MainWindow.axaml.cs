using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using MsBox.Avalonia;
using MsBox.Avalonia.Dto;
using MsBox.Avalonia.Models;

namespace DivAcerManagerMax;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    private const string ProjectVersion = "1.1.0-anv16-42.11-essai1";
    private const string DefaultEffectColor = "#0078D7";
    private const string DefaultZone1Color = "#4287f5";
    private const string DefaultZone2Color = "#ff5733";
    private const string DefaultZone3Color = "#33ff57";
    private const string DefaultZone4Color = "#ffff01";
    private const string DefaultBackLogoColor = "#FFFFFF";
    private const int DirectionLeftToRight = 1;
    private const int DirectionRightToLeft = 2;
    private const string AppDataFolderName = "DivAcerManagerMax";
    private const string KeyboardZonePresetFileName = "keyboard-zone-colors.conf";
    private const string KeyboardLightingEffectPresetFileName = "keyboard-lighting-effect.conf";

    private static readonly string AppDataFolderPath =
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            AppDataFolderName
        );

    private static readonly string KeyboardZonePresetPath =
        Path.Combine(AppDataFolderPath, KeyboardZonePresetFileName);

    private static readonly string KeyboardLightingEffectPresetPath =
        Path.Combine(AppDataFolderPath, KeyboardLightingEffectPresetFileName);

    // UI Controls (will be bound via NameScope)
    private Button? _applyBackLogoButton;
    private Button _applyKeyboardColorsButton;
    private RadioButton _autoFanSpeedRadioButton;
    private CheckBox _backlightTimeoutCheckBox;
    private int _backLogoBrightness = 100;
    private Slider? _backLogoBrightnessSlider;
    private TextBlock? _backLogoBrightnessText;
    private ColorPicker? _backLogoColorPicker;
    private CheckBox? _backLogoEnabledCheckBox;
    private TextBlock? _backLogoEffectiveText;
    private RadioButton _balancedProfileButton;
    private CheckBox _batteryLimitCheckBox;
    private CheckBox _bootAnimAndSoundCheckBox;
    private TextBlock _calibrationStatusTextBlock;
    public DAMXClient _client;
    private Slider _cpuFanSlider;
    private int _cpuFanSpeed = 50;
    private TextBlock _cpuFanTextBlock;
    private Grid _daemonErrorGrid;
    private TextBlock _daemonVersionText;
    private TextBlock _driverVersionText;
    private Slider _gpuFanSlider;
    private int _gpuFanSpeed = 70;
    private TextBlock _gpuFanTextBlock;
    private TextBlock _guiVersionTextBlock;
    private bool _isCalibrating;
    private bool _isConnected;
    private bool _isManualFanControl;
    private bool _isSettingFanSpeed;
    private bool _isShowingProfile;
    private int _keyboardBrightness = 100;
    private bool _showingKeyboardBacklight; // the time lists change because of the code, not the user
    private Slider _keyBrightnessSlider;
    private TextBlock _keyBrightnessText;
    private TextBlock _laptopTypeText;
    private CheckBox _lcdOverrideCheckBox;
    private RadioButton _leftToRightRadioButton;
    private ColorPicker _lightEffectColorPicker;
    private Button _lightingEffectsApplyButton;
    private ComboBox _lightingModeComboBox;
    private int _lightingSpeed = 5;
    private Slider _lightingSpeedSlider;
    private TextBlock _lightSpeedTextBlock;
    private RadioButton _lowPowerProfileButton;
    private RadioButton _manualFanSpeedRadioButton;
    private RadioButton _maxFanSpeedRadioButton;
    private TextBlock _modelNameText;
    private RadioButton _performanceProfileButton;
    private DispatcherTimer _profileTimer;
    private DispatcherTimer _calibrationTimer;
    private PowerSourceDetection _powerDetection;
    private ToggleSwitch _powerToggleSwitch;
    private RadioButton _quietProfileButton;
    private RadioButton _rightToLeftRadioButton;
    private Button _setManualSpeedButton;
    public DAMXSettings _settings;
    private Button _startCalibrationButton;
    private Button _stopCalibrationButton;
    private TextBlock _supportedFeaturesTextBlock;
    private TextBlock _thermalProfileInfoText;
    private RadioButton _turboProfileButton;
    private ComboBox _usbChargingComboBox;
    private ColorPicker _zone1ColorPicker;
    private ColorPicker _zone2ColorPicker;
    private ColorPicker _zone3ColorPicker;
    private ColorPicker _zone4ColorPicker;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        _client = new DAMXClient();
        Loaded += MainWindow_Loaded;
        Closing += MainWindow_Closing;
    }

    public bool IsCalibrating
    {
        get => _isCalibrating;
        set => SetField(ref _isCalibrating, value);
    }

    private void InitializeComponent()
    {
        AvaloniaXamlLoader.Load(this);
    }

    private void MainWindow_Closing(object sender, WindowClosingEventArgs e)
    {
        if (e.CloseReason != WindowCloseReason.WindowClosing) return;

        if (!DamxTrayIcon.IsEnabled || !DamxTrayIcon.IsTrayAvailable())
        {
            if (!IsCalibrating) return;
            // CalibrationTimer_Tick ends DAMX after telling the user
            DamxTrayIcon.Notify(Tr.Get("The battery is calibrating: DAMX keeps running without a window, and will tell you when it ends. Open DAMX again to see its window."));
        }

        e.Cancel = true;
        Hide();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty) AppState.IsWindowHidden = !IsVisible;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Raised again if the window is shown after being hidden in the tray
        if (_profileTimer != null) return;

        BindControls();
        AttachEventHandlers();
        ShowTrayIconSetting();
        InitializeAsync();

        _profileTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _profileTimer.Tick += ProfileTimer_Tick;
        _profileTimer.Start();

        // Not more often: each read queries the firmware
        _calibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _calibrationTimer.Tick += CalibrationTimer_Tick;
        _calibrationTimer.Start();
    }

    private void BindControls()
    {
        var nameScope = this.FindNameScope();

        // Thermal Profile controls
        _lowPowerProfileButton = nameScope.Find<RadioButton>("LowPowerProfileButton");
        _quietProfileButton = nameScope.Find<RadioButton>("QuietProfileButton");
        _balancedProfileButton = nameScope.Find<RadioButton>("BalancedProfileButton");
        _performanceProfileButton = nameScope.Find<RadioButton>("PerformanceProfileButton");
        _turboProfileButton = nameScope.Find<RadioButton>("TurboProfileButton");
        _powerToggleSwitch = nameScope.Find<ToggleSwitch>("PluggedInToggleSwitch");

        // Fan control controls
        _manualFanSpeedRadioButton = nameScope.Find<RadioButton>("ManualFanSpeedRadioButton");
        _maxFanSpeedRadioButton = nameScope.Find<RadioButton>("MaxFanSpeedRadioButton");
        _cpuFanSlider = nameScope.Find<Slider>("CpuFanSlider");
        _gpuFanSlider = nameScope.Find<Slider>("GpuFanSlider");
        _cpuFanTextBlock = nameScope.Find<TextBlock>("CpuFanTextBlock");
        _gpuFanTextBlock = nameScope.Find<TextBlock>("GpuFanTextBlock");
        _setManualSpeedButton = nameScope.Find<Button>("SetManualSpeedButton");
        _autoFanSpeedRadioButton = nameScope.Find<RadioButton>("AutoFanSpeedRadioButton");

        // Battery calibration controls
        _startCalibrationButton = nameScope.Find<Button>("StartCalibrationButton");
        _stopCalibrationButton = nameScope.Find<Button>("StopCalibrationButton");
        _calibrationStatusTextBlock = nameScope.Find<TextBlock>("CalibrationStatusTextBlock");
        _batteryLimitCheckBox = nameScope.Find<CheckBox>("BatteryLimitCheckBox");

        // USB charging controls
        _usbChargingComboBox = nameScope.Find<ComboBox>("UsbChargingComboBox");

        // Keyboard lighting zone controls
        _zone1ColorPicker = nameScope.Find<ColorPicker>("Zone1ColorPicker");
        _zone2ColorPicker = nameScope.Find<ColorPicker>("Zone2ColorPicker");
        _zone3ColorPicker = nameScope.Find<ColorPicker>("Zone3ColorPicker");
        _zone4ColorPicker = nameScope.Find<ColorPicker>("Zone4ColorPicker");
        _keyBrightnessSlider = nameScope.Find<Slider>("KeyBrightnessSlider");
        _keyBrightnessText = nameScope.Find<TextBlock>("KeyBrightnessText");
        _applyKeyboardColorsButton = nameScope.Find<Button>("ApplyKeyboardColorsButton");

        // Back logo / lightbar controls
        _backLogoColorPicker = nameScope.Find<ColorPicker>("BackLogoColorPicker");
        _backLogoBrightnessSlider = nameScope.Find<Slider>("BackLogoBrightnessSlider");
        _backLogoBrightnessText = nameScope.Find<TextBlock>("BackLogoBrightnessText");
        _backLogoEnabledCheckBox = nameScope.Find<CheckBox>("BackLogoEnabledCheckBox");
        _backLogoEffectiveText = nameScope.Find<TextBlock>("BackLogoEffectiveText");
        _applyBackLogoButton = nameScope.Find<Button>("ApplyBackLogoButton");

        // Lighting effects controls
        _lightingModeComboBox = nameScope.Find<ComboBox>("LightingModeComboBox");
        _lightingSpeedSlider = nameScope.Find<Slider>("LightingSpeedSlider");
        _lightSpeedTextBlock = nameScope.Find<TextBlock>("LightSpeedTextBlock");
        _lightEffectColorPicker = nameScope.Find<ColorPicker>("LightEffectColorPicker");
        _leftToRightRadioButton = nameScope.Find<RadioButton>("LeftToRightRadioButton");
        _rightToLeftRadioButton = nameScope.Find<RadioButton>("RightToLeftRadioButton");
        _lightingEffectsApplyButton = nameScope.Find<Button>("LightingEffectsApplyButton");

        // System settings controls
        _backlightTimeoutCheckBox = nameScope.Find<CheckBox>("BacklightTimeoutCheckBox");
        _lcdOverrideCheckBox = nameScope.Find<CheckBox>("LcdOverrideCheckBox");
        _bootAnimAndSoundCheckBox = nameScope.Find<CheckBox>("BootAnimAndSoundCheckBox");

        // Info Texts
        _thermalProfileInfoText = nameScope.Find<TextBlock>("ThermalProfileInfoText");
        _modelNameText = nameScope.Find<TextBlock>("ModelNameText");
        _laptopTypeText = nameScope.Find<TextBlock>("LaptopTypeText");
        _supportedFeaturesTextBlock = nameScope.Find<TextBlock>("SupportedFeaturesTextBlock");
        _daemonVersionText = nameScope.Find<TextBlock>("DaemonVersionText");
        _driverVersionText = nameScope.Find<TextBlock>("DriverVersionText");
        _guiVersionTextBlock = nameScope.Find<TextBlock>("ProjectVersionText");
        _daemonErrorGrid = nameScope.Find<Grid>("DaemonErrorGrid");

        // Set initial GUI version
        if (_guiVersionTextBlock != null)
            _guiVersionTextBlock.Text = $"v{ProjectVersion}";
        UpdateBackLogoEffectiveText();
    }

    private void AttachEventHandlers()
    {
        // Thermal Profile handlers
        if (_lowPowerProfileButton != null) _lowPowerProfileButton.IsCheckedChanged += ProfileButton_Checked;
        if (_quietProfileButton != null) _quietProfileButton.IsCheckedChanged += ProfileButton_Checked;
        if (_balancedProfileButton != null) _balancedProfileButton.IsCheckedChanged += ProfileButton_Checked;
        if (_performanceProfileButton != null) _performanceProfileButton.IsCheckedChanged += ProfileButton_Checked;
        if (_turboProfileButton != null) _turboProfileButton.IsCheckedChanged += ProfileButton_Checked;

        // Power toggle switch
        if (_powerToggleSwitch != null)
        {
            _powerDetection = new PowerSourceDetection(_powerToggleSwitch);
            _powerToggleSwitch.PropertyChanged += (s, args) =>
            {
                if (args.Property.Name == "IsChecked") UpdateUIBasedOnPowerSource();
            };
            UpdateUIBasedOnPowerSource();
        }

        // Fan control handlers
        if (_manualFanSpeedRadioButton != null) _manualFanSpeedRadioButton.Click += ManualFanControlRadioBox_Click;
        if (_cpuFanSlider != null) _cpuFanSlider.PropertyChanged += CpuFanSlider_ValueChanged;
        if (_gpuFanSlider != null) _gpuFanSlider.PropertyChanged += GpuFanSlider_ValueChanged;
        if (_autoFanSpeedRadioButton != null) _autoFanSpeedRadioButton.Click += AutoFanSpeedRadioButtonClick;
        if (_setManualSpeedButton != null) _setManualSpeedButton.Click += SetManualSpeedButton_OnClick;

        // Battery calibration handlers
        if (_startCalibrationButton != null) _startCalibrationButton.Click += StartCalibrationButton_Click;
        if (_stopCalibrationButton != null) _stopCalibrationButton.Click += StopCalibrationButton_Click;
        if (_batteryLimitCheckBox != null) _batteryLimitCheckBox.Click += BatteryLimitCheckBox_Click;


        // Keyboard lighting handlers
        if (_keyBrightnessSlider != null) _keyBrightnessSlider.PropertyChanged += KeyboardBrightnessSlider_ValueChanged;
        if (_applyKeyboardColorsButton != null) _applyKeyboardColorsButton.Click += ApplyKeyboardColorsButton_Click;

        // Back logo / lightbar handlers
        if (_backLogoBrightnessSlider != null) _backLogoBrightnessSlider.PropertyChanged += BackLogoBrightnessSlider_ValueChanged;
        if (_backLogoEnabledCheckBox != null) _backLogoEnabledCheckBox.Click += BackLogoEnabledCheckBox_Click;
        if (_applyBackLogoButton != null) _applyBackLogoButton.Click += ApplyBackLogoButton_Click;

        // Lighting effects handlers
        if (_lightingSpeedSlider != null) _lightingSpeedSlider.PropertyChanged += LightingSpeedSlider_ValueChanged;
        if (_lightingEffectsApplyButton != null) _lightingEffectsApplyButton.Click += LightingEffectsApplyButton_Click;

        // System settings handlers
        if (_backlightTimeoutCheckBox != null) _backlightTimeoutCheckBox.Click += BacklightTimeoutCheckBox_Click;
        if (_lcdOverrideCheckBox != null) _lcdOverrideCheckBox.Click += LcdOverrideCheckBox_Click;
        Activated += async (_, _) => await RefreshNitroButtonAsync();
        if (_bootAnimAndSoundCheckBox != null) _bootAnimAndSoundCheckBox.Click += BootSoundCheckBox_Click;
    }

    private void UpdateUIElementVisibility()
    {
        if (_settings == null) return;

        var nameScope = this.FindNameScope();
        var thermalProfilePanel = nameScope.Find<Border>("ThermalProfilePanel");
        var fanControlPanel = nameScope.Find<Border>("FanControlPanel");
        var batteryTab = nameScope.Find<TabItem>("BatteryPanel");
        var usbChargingPanel = nameScope.Find<Border>("UsbChargingPanel");
        var keyboardLightingTab = nameScope.Find<TabItem>("KeyboardLightingPanel");
        var zoneColorControlPanel = nameScope.Find<Border>("ZoneColorControlPanel");
        var keyboardEffectsPanel = nameScope.Find<Border>("KeyboardEffectsPanel");
        var systemSettingsTab = nameScope.Find<TabItem>("SystemSettingsPanel");

        if (thermalProfilePanel != null)
            thermalProfilePanel.IsVisible = _client.IsFeatureAvailable("thermal_profile") || AppState.DevMode;

        if (fanControlPanel != null)
            fanControlPanel.IsVisible = _client.IsFeatureAvailable("fan_speed") || AppState.DevMode;

        if (batteryTab != null)
        {
            var hasBatteryFeatures = _client.IsFeatureAvailable("battery_calibration") ||
                                     _client.IsFeatureAvailable("battery_limiter");
            batteryTab.IsVisible = hasBatteryFeatures;

            var calibrationControls = nameScope.Find<Border>("CalibrationControls");
            var limiterControls = nameScope.Find<Border>("LimiterControls");

            if (calibrationControls != null)
                calibrationControls.IsVisible = _client.IsFeatureAvailable("battery_calibration") || AppState.DevMode;

            if (limiterControls != null)
                limiterControls.IsVisible = _client.IsFeatureAvailable("battery_limiter") || AppState.DevMode;
        }

        var hasKeyboardFeatures = _client.IsFeatureAvailable("backlight_timeout") ||
                                  _client.IsFeatureAvailable("keyboard_backlight") ||
                                  _client.IsFeatureAvailable("per_zone_mode") ||
                                  _client.IsFeatureAvailable("four_zone_mode") ||
                                  _client.IsFeatureAvailable("enek5130_hid_rgb") ||
                                  _client.IsFeatureAvailable("back_logo");

        if (keyboardLightingTab != null)
            keyboardLightingTab.IsVisible = hasKeyboardFeatures;

        if (zoneColorControlPanel != null)
            zoneColorControlPanel.IsVisible = _client.IsFeatureAvailable("per_zone_mode") ||
                                              _client.IsFeatureAvailable("enek5130_hid_rgb") ||
                                              AppState.DevMode;

        if (keyboardEffectsPanel != null)
            keyboardEffectsPanel.IsVisible = _client.IsFeatureAvailable("four_zone_mode") ||
                                             _client.IsFeatureAvailable("enek5130_hid_rgb") ||
                                             AppState.DevMode;

        var backLogoControls = nameScope.Find<Border>("BackLogoControls");
        if (backLogoControls != null)
            backLogoControls.IsVisible = _client.IsFeatureAvailable("back_logo") || AppState.DevMode;

        if (usbChargingPanel != null)
            usbChargingPanel.IsVisible = _client.IsFeatureAvailable("usb_charging") || AppState.DevMode;

        if (systemSettingsTab != null)
        {
            var hasSystemSettings = _client.IsFeatureAvailable("lcd_override") ||
                                    _client.IsFeatureAvailable("boot_animation_sound") || HasBootLogoSwitch;

            var backlightControls = nameScope.Find<Border>("BacklightTimeoutControls");
            var lcdControls = nameScope.Find<Border>("LcdOverrideControls");
            var bootSoundControls = nameScope.Find<Border>("BootSoundControls");

            if (backlightControls != null)
                backlightControls.IsVisible = _client.IsFeatureAvailable("backlight_timeout") || AppState.DevMode;

            if (lcdControls != null)
                lcdControls.IsVisible = _client.IsFeatureAvailable("lcd_override") || AppState.DevMode;

            if (bootSoundControls != null)
                bootSoundControls.IsVisible = _client.IsFeatureAvailable("boot_animation_sound") ||
                                              HasBootLogoSwitch || AppState.DevMode;

            if (HasBootLogoSwitch)
            {
                SetText(nameScope.Find<TextBlock>("BootSoundTitleText"), Tr.Get("Boot Logo"));
                SetText(nameScope.Find<TextBlock>("BootSoundDescriptionText"),
                    Tr.Get("Show your own logo at power-on, or Acer's when unchecked"));
                SetText(nameScope.Find<TextBlock>("BootLogoSubtitleText"), Tr.Get("Image"));
                SetText(nameScope.Find<TextBlock>("BootLogoDescriptionText"),
                    Tr.Get("JPEG (recommended) or GIF, under 35 MB, at most 40% of the screen resolution."));
                if (_bootAnimAndSoundCheckBox != null) _bootAnimAndSoundCheckBox.Content = Tr.Get("Show custom boot logo");
            }
        }
    }

    private void UpdateUIBasedOnPowerSource()
    {
        UpdateBacklightSlotAvailability();

        UpdateProfileButtons();

        // Unplugged: leave the profiles meant for AC power
        if (_powerToggleSwitch?.IsChecked == false && _balancedProfileButton != null &&
            (_quietProfileButton?.IsChecked == true || _performanceProfileButton?.IsChecked == true ||
             _turboProfileButton?.IsChecked == true))
            _balancedProfileButton.IsChecked = true;
    }

    public async void InitializeAsync()
    {
        try
        {
            _isConnected = await _client.ConnectAsync();
            if (_isConnected)
            {
                _daemonErrorGrid.IsVisible = false;
                await LoadSettingsAsync();
            }
            else
            {
                await ShowMessageBox(
                    Tr.Get("Error Connecting to Daemon"),
                    Tr.Get("Failed to connect to DAMX daemon. The Daemon may be initializing please wait."));
                _daemonErrorGrid.IsVisible = true;
            }
        }
        catch (Exception ex)
        {
            await ShowMessageBox(Tr.Get("Error while initializing"), Tr.Format("Error initializing: {0}", Tr.Error(ex.Message)));
            _daemonErrorGrid.IsVisible = true;
        }
    }

    private async Task LoadSettingsAsync()
    {
        try
        {
            _settings = await _client.GetAllSettingsAsync() ?? new DAMXSettings();
            ApplySettingsToUI();
            if (_client.IsFeatureAvailable("boot_animation_sound") || HasBootLogoSwitch) await RunBootLogoAsync("get_boot_logo");
        }
        catch (Exception ex)
        {
            await ShowMessageBox(Tr.Get("Error while loading settings"),
                Tr.Format("Error loading settings: {0}", Tr.Error(ex.Message)));
            _settings = new DAMXSettings();
            ApplySettingsToUI();
        }
    }

    private void UpdateProfileButtons()
    {
        if (_settings?.ThermalProfile == null) return;

        var isPluggedIn = _powerToggleSwitch?.IsChecked ?? false;
        var profileConfigs =
            new Dictionary<string, (RadioButton button, string description, bool showOnBattery, bool showOnAC)>
            {
                {
                    "low-power",
                    (_lowPowerProfileButton,
                        Tr.Get("Prioritizes energy efficiency, reduces performance to extend battery life."), true, false)
                },
                { "quiet", (_quietProfileButton, Tr.Get("Minimizes noise, prioritizes low power and cooling."), false, true) },
                {
                    "balanced",
                    (_balancedProfileButton, Tr.Get("Optimal mix of performance and noise for everyday tasks."), true, true)
                },
                {
                    "balanced-performance",
                    (_performanceProfileButton, Tr.Get("Maximizes speed for demanding workloads, higher fan noise"), false,
                        true)
                },
                {
                    "performance",
                    (_turboProfileButton, Tr.Get("Unleashes peak power for extreme tasks, loudest fans."), false, true)
                }
            };

        foreach (var config in profileConfigs.Values)
            if (config.button != null)
            {
                config.button.IsVisible = false;
                config.button.IsEnabled = false;
            }

        foreach (var profile in _settings.ThermalProfile.Available)
        {
            var profileKey = profile.ToLower();
            if (profileConfigs.TryGetValue(profileKey, out var config) && config.button != null)
            {
                var shouldShow = isPluggedIn ? config.showOnAC : config.showOnBattery;
                config.button.IsEnabled = true;
                // The desktop's power menu can select any profile, such as Eco on AC: always show the active one
                config.button.IsVisible = shouldShow || AppState.DevMode ||
                                          profileKey == _settings.ThermalProfile.Current?.ToLower();
            }
        }

        if (!string.IsNullOrEmpty(_settings.ThermalProfile.Current))
        {
            var currentProfileKey = _settings.ThermalProfile.Current.ToLower();
            if (profileConfigs.TryGetValue(currentProfileKey, out var config) && config.button?.IsEnabled == true)
            {
                // Only shows the active profile: ProfileButton_Checked must not apply it again
                _isShowingProfile = true;
                // Avalonia does not uncheck the previous one while this page is not on screen
                foreach (var other in profileConfigs.Values)
                    if (other.button != null && other.button != config.button)
                        other.button.IsChecked = false;
                config.button.IsChecked = true;
                _isShowingProfile = false;
                if (_thermalProfileInfoText != null)
                    _thermalProfileInfoText.Text = config.description;
            }
        }
    }

    /// <summary>
    ///     Follows profile changes made outside the GUI, such as the laptop's mode key.
    ///     Reads sysfs directly, because the daemon logs every command it receives.
    /// </summary>
    private async void ProfileTimer_Tick(object sender, EventArgs e)
    {
        if (!_isConnected || _settings?.ThermalProfile == null) return;

        _profileTimer.Stop();
        try
        {
            var current = (await File.ReadAllTextAsync("/sys/firmware/acpi/platform_profile")).Trim();
            // "custom": the profile handlers disagree for now, the daemon is about to fix it
            if (current != "custom" && current != _settings.ThermalProfile.Current)
            {
                _settings = await _client.GetAllSettingsAsync();
                ApplySettingsToUI();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to refresh the thermal profile: {ex.Message}");
        }
        finally
        {
            _profileTimer.Start();
        }
    }

    /// <summary>
    ///     Notices the end of the battery calibration, which the driver stops by itself.
    /// </summary>
    private async void CalibrationTimer_Tick(object sender, EventArgs e)
    {
        if (!_isConnected || !IsCalibrating) return;

        _calibrationTimer.Stop();
        try
        {
            var settings = await _client.GetAllSettingsAsync();
            ShowBatteryLimit(settings);
            ShowLastCalibration(settings.LastCalibration);
            // IsCalibrating: the user may have pressed Stop in the meantime
            if (settings.BatteryCalibration?.Trim() != "0" || !IsCalibrating) return;

            var level = ReadBatteryLevel();
            var message = level == null
                ? Tr.Get("Calibration ended")
                : Tr.Format("Calibration ended (battery at {0}%)", level);
            ShowCalibration(false);
            SetText(_calibrationStatusTextBlock, Tr.Format("Status: {0}", message));
            await DamxTrayIcon.Notify(Tr.Format("Battery: {0}", message));
            // Without the tray icon, DAMX only kept running for the calibration. With it, the window stays hidden.
            if (!IsVisible) Close();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to check the battery calibration: {ex.Message}");
        }
        finally
        {
            _calibrationTimer.Start();
        }
    }

    /// <summary>
    ///     The daemon pauses the limit during a calibration.
    /// </summary>
    private void ShowBatteryLimit(DAMXSettings settings)
    {
        if (_settings != null) _settings.BatteryLimiter = settings.BatteryLimiter;
        SetCheckBox(_batteryLimitCheckBox, IsEnabledSetting(settings.BatteryLimiter));
    }

    private async Task RefreshBatteryLimitAsync()
    {
        try
        {
            ShowBatteryLimit(await _client.GetAllSettingsAsync());
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to refresh the battery limit: {ex.Message}");
        }
    }

    private static string? ReadBatteryLevel()
    {
        return Directory.GetDirectories("/sys/class/power_supply", "BAT*")
            .Select(battery => Path.Combine(battery, "capacity"))
            .Where(File.Exists)
            .Select(file => File.ReadAllText(file).Trim())
            .FirstOrDefault();
    }

    private void ShowCalibration(bool isCalibrating)
    {
        IsCalibrating = isCalibrating;
        SetEnabled(_startCalibrationButton, !isCalibrating);
        SetEnabled(_stopCalibrationButton, isCalibrating);
        SetText(_calibrationStatusTextBlock, Tr.Get(isCalibrating ? "Status: Calibrating" : "Status: Not calibrating"));
    }

    private void ShowLastCalibration(string? date)
    {
        var text = this.FindControl<TextBlock>("LastCalibrationText");
        if (text == null) return;

        text.IsVisible = date != null;
        text.Text = DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day)
            ? Tr.Format("Last calibration: {0}", Tr.Date(day))
            : Tr.Get("Last calibration: none recorded");
    }

    private void ApplySettingsToUI()
    {
        UpdateProfileButtons();

        SetCheckBox(_backlightTimeoutCheckBox, IsEnabledSetting(_settings.BacklightTimeout));
        SetCheckBox(_batteryLimitCheckBox, IsEnabledSetting(_settings.BatteryLimiter));

        // A calibration that has just ended is left to CalibrationTimer_Tick, which tells the user
        if (!IsCalibrating && IsEnabledSetting(_settings.BatteryCalibration)) ShowCalibration(true);
        ShowLastCalibration(_settings.LastCalibration);

        if (!HasBootLogoSwitch)
            SetCheckBox(_bootAnimAndSoundCheckBox, IsEnabledSetting(_settings.BootAnimationSound));
        SetCheckBox(_lcdOverrideCheckBox, IsEnabledSetting(_settings.LcdOverride));
        ShowNitroButton(_settings.NitroButton);
        ShowKeyboardBacklight(_settings.KeyboardBacklight);

        if (_usbChargingComboBox != null)
            _usbChargingComboBox.SelectedIndex = GetUsbChargingIndex(_settings.UsbCharging);

        var cpuSpeed = ApplyFanSpeed(_settings.FanSpeed?.Cpu, ref _cpuFanSpeed, _cpuFanSlider, _cpuFanTextBlock);
        var gpuSpeed = ApplyFanSpeed(_settings.FanSpeed?.Gpu, ref _gpuFanSpeed, _gpuFanSlider, _gpuFanTextBlock);

        var isAutoMode = cpuSpeed == 0 && gpuSpeed == 0;
        var isMaxMode = cpuSpeed == 100 && gpuSpeed == 100;
        var isManualMode = !isAutoMode && !isMaxMode;

        _isManualFanControl = isManualMode;

        if (_autoFanSpeedRadioButton != null)
            _autoFanSpeedRadioButton.IsChecked = isAutoMode;

        if (_maxFanSpeedRadioButton != null)
            _maxFanSpeedRadioButton.IsChecked = isMaxMode;

        if (_manualFanSpeedRadioButton != null)
            _manualFanSpeedRadioButton.IsChecked = isManualMode;

        ApplyKeyboardSettings();
        ApplyBackLogoSettingsToUI();

        SetText(_keyBrightnessText, $"{_keyboardBrightness}%");
        SetText(_lightSpeedTextBlock, _lightingSpeed.ToString());
        SetText(_daemonVersionText, $"v{Tr.Get(_settings.Version)}");
        SetText(_driverVersionText, $"v{Tr.Get(_settings.DriverVersion)}");
        SetText(_laptopTypeText, Tr.Get(_settings.LaptopType));
        SetText(_supportedFeaturesTextBlock, string.Join(", ", _settings.AvailableFeatures));
        SetText(_modelNameText, GetLinuxLaptopModel());

        UpdateUIElementVisibility();
    }

    private static bool IsEnabledSetting(string? value)
    {
        return (value ?? "0").Equals("1", StringComparison.OrdinalIgnoreCase);
    }

    private static int GetUsbChargingIndex(string? value)
    {
        return value switch
        {
            "10" => 1,
            "20" => 2,
            "30" => 3,
            _ => 0
        };
    }

    private static int ApplyFanSpeed(
        string? value,
        ref int backingField,
        Slider? slider,
        TextBlock? textBlock)
    {
        if (!int.TryParse(value ?? "0", out var speed))
            return 0;

        backingField = speed;

        if (slider != null)
            slider.Value = speed;

        SetText(textBlock, FormatFanSpeed(speed));

        return speed;
    }

    private static string FormatFanSpeed(int speed)
    {
        return speed == 0 ? Tr.Get("Auto") : $"{speed}%";
    }

    private static void SetCheckBox(CheckBox? checkBox, bool value)
    {
        if (checkBox != null)
            checkBox.IsChecked = value;
    }

    private static void SetRadioButton(RadioButton? radioButton, bool value)
    {
        if (radioButton != null)
            radioButton.IsChecked = value;
    }

    private static void SetEnabled(Control? control, bool value)
    {
        if (control != null)
            control.IsEnabled = value;
    }

    private static void SetText(TextBlock? textBlock, string? value)
    {
        if (textBlock != null)
            textBlock.Text = value ?? string.Empty;
    }

    private string GetLinuxLaptopModel()
    {
        try
        {
            if (File.Exists("/sys/class/dmi/id/product_name"))
                return File.ReadAllText("/sys/class/dmi/id/product_name").Trim();

            var startInfo = new ProcessStartInfo
            {
                FileName = "dmidecode",
                Arguments = "-s system-product-name",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = Process.Start(startInfo);
            process?.WaitForExit();
            return process?.StandardOutput.ReadToEnd().Trim() ?? Tr.Get("Unknown");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error getting laptop model: {ex.Message}");
            return Tr.Get("Unknown");
        }
    }

    private void ApplyKeyboardSettings()
    {
        if (!HasKeyboardRgbControl())
            return;

        ApplySavedZonePresetToUI();

        if (!HasSavedZonePreset())
            ApplyPerZoneSettingsToUI();

        ApplyFourZoneSettingsToUI();
        ApplySavedLightingEffectPresetToUI();
    }

    private bool HasKeyboardRgbControl()
    {
        return _settings.HasFourZoneKb || _client.IsFeatureAvailable("enek5130_hid_rgb");
    }

    private void ApplyPerZoneSettingsToUI()
    {
        if (!TryParsePerZoneMode(
                _settings.PerZoneMode,
                out var zone1,
                out var zone2,
                out var zone3,
                out var zone4,
                out var brightness))
            return;

        SetColorPicker(_zone1ColorPicker, zone1);
        SetColorPicker(_zone2ColorPicker, zone2);
        SetColorPicker(_zone3ColorPicker, zone3);
        SetColorPicker(_zone4ColorPicker, zone4);

        SetKeyboardBrightness(brightness);
    }

    private void ApplyFourZoneSettingsToUI()
    {
        if (!TryParseFourZoneMode(
                _settings.FourZoneMode,
                out var mode,
                out var speed,
                out var brightness,
                out var direction,
                out var red,
                out var green,
                out var blue))
            return;

        if (_lightingModeComboBox != null)
            _lightingModeComboBox.SelectedIndex = mode;

        SetLightingSpeed(speed);
        SetKeyboardBrightness(brightness);

        SetDirectionRadioButtons(direction);

        // Static colors live in the zone registers, not the global effect RGB.
        if (mode == 0)
        {
            if (TryParsePerZoneMode(_settings.PerZoneMode,
                    out var zone1, out var zone2, out var zone3, out var zone4, out _) &&
                zone1 == zone2 && zone1 == zone3 && zone1 == zone4)
                SetColorPicker(_lightEffectColorPicker, zone1);
        }
        // Neon often reports 0,0,0; preserve the user's selected color.
        else if (mode != 2 || red != 0 || green != 0 || blue != 0)
            SetColorPicker(_lightEffectColorPicker, $"{red:X2}{green:X2}{blue:X2}");
    }


    private void ApplyBackLogoSettingsToUI()
    {
        if (string.IsNullOrWhiteSpace(_settings.BackLogoColor))
            return;

        if (!TryParseBackLogoColor(
                _settings.BackLogoColor,
                out var color,
                out var brightness,
                out var enabled))
            return;

        SetColorPicker(_backLogoColorPicker, color);
        // The driver normalizes a disabled state to RRGGBB,0,0. Preserve the
        // useful slider value so enabling the logo does not immediately send 0%.
        if (enabled || brightness > 0)
            SetBackLogoBrightness(brightness);
        SetCheckBox(_backLogoEnabledCheckBox, enabled);
        UpdateBackLogoEffectiveText();
    }

    private async Task ShowMessageBox(string title, string message)
    {
        var box = MessageBoxManager.GetMessageBoxStandard(title, message);
        await box.ShowWindowDialogAsync(this);
    }

    public void DeveloperMode_OnClick(object? sender, RoutedEventArgs e)
    {
        EnableDevMode(true);
    }

    public void EnableDevMode(bool toEnable)
    {
        AppState.DevMode = toEnable;
        if (_powerToggleSwitch != null)
            _powerToggleSwitch.IsHitTestVisible = toEnable;
        ApplySettingsToUI();
    }

    private void RetryConnectionButton_OnClick(object? sender, RoutedEventArgs e)
    {
        InitializeAsync();
    }

    private void UpdatesButton_OnClick(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("xdg-open", "https://github.com/iky-tg/Div-Acer-Manager-Max/releases")
            { UseShellExecute = true });
    }

    private void StarProject_OnClick(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("xdg-open", "https://github.com/PXDiv/Div-Acer-Manager-Max/")
            { UseShellExecute = true });
    }

    private void IssuePageButton_OnClick(object? sender, RoutedEventArgs e)
    {
        Process.Start(new ProcessStartInfo("xdg-open", "https://github.com/iky-tg/Div-Acer-Manager-Max/issues")
            { UseShellExecute = true });
    }

    private void InternalsMangerWindow_OnClick(object? sender, RoutedEventArgs e)
    {
        var internalsManagerWindow = new InternalsManager(this);
        internalsManagerWindow.ShowDialog(this);
    }


    private async void ProfileButton_Checked(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || sender is not RadioButton button || button.IsChecked != true) return;

        var chosenByUser = !_isShowingProfile;
        var profile = button.Name switch
        {
            "LowPowerProfileButton" => "low-power",
            "QuietProfileButton" => "quiet",
            "BalancedProfileButton" => "balanced",
            "PerformanceProfileButton" => "balanced-performance",
            "TurboProfileButton" => "performance",
            _ => "balanced"
        };

        if (chosenByUser) await _client.SetThermalProfileAsync(profile);

        if (profile == "quiet")
        {
            if (chosenByUser) await _client.SetFanSpeedAsync(0, 0);
            _isManualFanControl = false;
            if (!AppState.DevMode)
            {
                if (_manualFanSpeedRadioButton != null) _manualFanSpeedRadioButton.IsChecked = false;
                if (_autoFanSpeedRadioButton != null) _autoFanSpeedRadioButton.IsChecked = true;
                if (_manualFanSpeedRadioButton != null) _manualFanSpeedRadioButton.IsEnabled = false;
                if (_maxFanSpeedRadioButton != null) _maxFanSpeedRadioButton.IsEnabled = false;
            }

            if (_thermalProfileInfoText != null)
                _thermalProfileInfoText.Text = Tr.Get("Minimizes noise, prioritizes low power and cooling.");
        }
        else
        {
            if (_maxFanSpeedRadioButton != null) _maxFanSpeedRadioButton.IsEnabled = true;
            if (_manualFanSpeedRadioButton != null) _manualFanSpeedRadioButton.IsEnabled = true;
            if (_thermalProfileInfoText != null)
                _thermalProfileInfoText.Text = profile switch
                {
                    "low-power" => Tr.Get("Prioritizes energy efficiency, reduces performance to extend battery life."),
                    "balanced" => Tr.Get("Optimal mix of performance and noise for everyday tasks."),
                    "balanced-performance" => Tr.Get("Maximizes speed for demanding workloads, higher fan noise"),
                    "performance" => Tr.Get("Unleashes peak power for extreme tasks, loudest fans."),
                    _ => _thermalProfileInfoText.Text
                };
        }

        if (!chosenByUser) return;

        await Task.Delay(1000);
        await LoadSettingsAsync();
    }

    private void ManualFanControlRadioBox_Click(object sender, RoutedEventArgs e)
    {
        _isManualFanControl = true;
        if (_manualFanSpeedRadioButton != null) _manualFanSpeedRadioButton.IsChecked = true;
        if (_autoFanSpeedRadioButton != null) _autoFanSpeedRadioButton.IsChecked = false;
    }

    private void CpuFanSlider_ValueChanged(object sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Slider.ValueProperty)
        {
            _cpuFanSpeed = Convert.ToInt32(e.NewValue);
            if (_cpuFanTextBlock != null)
                _cpuFanTextBlock.Text = _cpuFanSpeed == 0 ? Tr.Get("Auto") : $"{_cpuFanSpeed}%";
        }
    }

    private void GpuFanSlider_ValueChanged(object sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Slider.ValueProperty)
        {
            _gpuFanSpeed = Convert.ToInt32(e.NewValue);
            if (_gpuFanTextBlock != null)
                _gpuFanTextBlock.Text = _gpuFanSpeed == 0 ? Tr.Get("Auto") : $"{_gpuFanSpeed}%";
        }
    }

    private async void SetManualSpeedButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || _isSettingFanSpeed)
            return;

        _isSettingFanSpeed = true;

        if (_setManualSpeedButton != null)
            _setManualSpeedButton.IsEnabled = false;

        try
        {
            await _client.SetFanSpeedAsync(_cpuFanSpeed, _gpuFanSpeed);
        }
        catch (Exception ex)
        {
            await ShowMessageBox(
                Tr.Get("Fan Speed Error"),
                Tr.Format("Failed to set fan speed: {0}", Tr.Error(ex.Message))
            );
        }
        finally
        {
            _isSettingFanSpeed = false;

            if (_setManualSpeedButton != null)
                _setManualSpeedButton.IsEnabled = true;
        }
    }

    private async void AutoFanSpeedRadioButtonClick(object sender, RoutedEventArgs e)
    {
        if (_isConnected)
        {
            await _client.SetFanSpeedAsync(0, 0);
            _isManualFanControl = false;
            if (_manualFanSpeedRadioButton != null) _manualFanSpeedRadioButton.IsChecked = false;
            await LoadSettingsAsync();
        }
    }

    private async void MaxFanSpeedRadioButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_isConnected)
            return;

        _cpuFanSpeed = 100;
        _gpuFanSpeed = 100;
        _isManualFanControl = false;

        if (_cpuFanSlider != null)
            _cpuFanSlider.Value = 100;

        if (_gpuFanSlider != null)
            _gpuFanSlider.Value = 100;

        if (_cpuFanTextBlock != null)
            _cpuFanTextBlock.Text = "100%";

        if (_gpuFanTextBlock != null)
            _gpuFanTextBlock.Text = "100%";

        await _client.SetFanSpeedAsync(100, 100);
    }

    private async void StartCalibrationButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        ShowCalibration(true);
        if (!await _client.SetBatteryCalibrationAsync(true)) ShowCalibration(false);
        await RefreshBatteryLimitAsync();
    }

    private async void StopCalibrationButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        ShowCalibration(false);
        if (!await _client.SetBatteryCalibrationAsync(false)) ShowCalibration(true);
        await RefreshBatteryLimitAsync();
    }

    private async void BatteryLimitCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnected && sender is CheckBox checkBox)
            await _client.SetBatteryLimiterAsync(checkBox.IsChecked ?? false);
    }

    private void KeyboardBrightnessSlider_ValueChanged(object sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Slider.ValueProperty)
            SetKeyboardBrightness(Convert.ToInt32(e.NewValue), false);
    }

    private async void ApplyKeyboardColorsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnected && HasKeyboardRgbControl())
        {
            await _client.SetPerZoneModeAsync(
                ToRgbHex(_zone1ColorPicker?.Color ?? Color.Parse(DefaultZone1Color)),
                ToRgbHex(_zone2ColorPicker?.Color ?? Color.Parse(DefaultZone2Color)),
                ToRgbHex(_zone3ColorPicker?.Color ?? Color.Parse(DefaultZone3Color)),
                ToRgbHex(_zone4ColorPicker?.Color ?? Color.Parse(DefaultZone4Color)),
                _keyboardBrightness
            );

            SaveZonePresetFromUI();
        }
    }

    private void LightingSpeedSlider_ValueChanged(object sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Slider.ValueProperty)
            SetLightingSpeed(Convert.ToInt32(e.NewValue), false);
    }

    private void BackLogoBrightnessSlider_ValueChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Slider.ValueProperty)
            SetBackLogoBrightness(Convert.ToInt32(e.NewValue), false);
    }

    private async void ApplyBackLogoButton_Click(object? sender, RoutedEventArgs e)
    {
        if (!_isConnected || (!_client.IsFeatureAvailable("back_logo") && !AppState.DevMode))
            return;

        await ApplyBackLogoStaticAsync();
    }

    private async void BackLogoEnabledCheckBox_Click(object? sender, RoutedEventArgs e)
    {
        if (!_isConnected || (!_client.IsFeatureAvailable("back_logo") && !AppState.DevMode))
            return;

        await ApplyBackLogoStaticAsync();
    }

    private async Task ApplyBackLogoStaticAsync()
    {
        var color = _backLogoColorPicker?.Color ?? Color.Parse(DefaultBackLogoColor);
        var enabled = _backLogoEnabledCheckBox?.IsChecked ?? true;
        var brightness = Math.Clamp(_backLogoBrightness, 0, 100);

        // Avoid the confusing "enabled but dark" state when the user enables
        // a logo whose previous disabled readback was normalized to 0%.
        if (enabled && brightness == 0)
        {
            brightness = 100;
            SetBackLogoBrightness(brightness);
        }

        var success = await _client.SetBackLogoColorAsync(
            ToRgbHex(color),
            brightness,
            enabled
        );

        if (!success)
        {
            await ShowMessageBox(Tr.Get("Back Logo Error"), Tr.Get("Failed to apply the back logo/lightbar setting."));
            return;
        }

        UpdateBackLogoEffectiveText();
    }

    private async void LightingEffectsApplyButton_Click(object sender, RoutedEventArgs e)
    {
        if ((_isConnected && HasKeyboardRgbControl()) || AppState.DevMode)
        {
            var mode = _lightingModeComboBox?.SelectedIndex ?? 0;

            var direction = GetSelectedDirection();

            var color = _lightEffectColorPicker?.Color ?? Color.Parse(DefaultEffectColor);

            if (mode == 0)
            {
                var rgb = ToRgbHex(color);

                var success = await _client.SetPerZoneModeAsync(
                    rgb,
                    rgb,
                    rgb,
                    rgb,
                    _keyboardBrightness
                );

                if (!success)
                {
                    await ShowMessageBox(Tr.Get("Keyboard Lighting Error"),
                        Tr.Get("Failed to apply static keyboard lighting."));
                    return;
                }

                SaveLightingEffectPresetFromUI(mode, direction, color);

                return;
            }

            await _client.SetFourZoneModeAsync(
                mode,
                _lightingSpeed,
                _keyboardBrightness,
                direction,
                color.R,
                color.G,
                color.B
            );

            SaveLightingEffectPresetFromUI(mode, direction, color);
        }
    }

    private async void BacklightTimeoutCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnected && sender is CheckBox checkBox)
        {
            UpdateBacklightSlotAvailability();
            await _client.SetBacklightTimeoutAsync(checkBox.IsChecked ?? false);
        }
    }

    private void ShowKeyboardBacklight(KeyboardBacklightSettings? rules)
    {
        var card = this.FindControl<Border>("KeyboardBacklightControls");
        if (card == null) return;

        card.IsVisible = rules != null || AppState.DevMode;
        if (rules == null) return;

        _showingKeyboardBacklight = true;
        SetCheckBox(this.FindControl<CheckBox>("BacklightAlwaysOffCheckBox"), rules.AlwaysOff);
        SetCheckBox(this.FindControl<CheckBox>("BacklightOffOnBatteryCheckBox"), rules.OffOnBattery);
        SetCheckBox(this.FindControl<CheckBox>("BacklightOnInSlotCheckBox"), rules.OnInSlot);
        ShowSlotTime(this.FindControl<ComboBox>("BacklightSlotStartComboBox"), rules.SlotStart);
        ShowSlotTime(this.FindControl<ComboBox>("BacklightSlotEndComboBox"), rules.SlotEnd);
        SetCheckBox(this.FindControl<CheckBox>("TimeoutOffInSlotCheckBox"), rules.TimeoutOffInSlot);
        ShowSlotTime(this.FindControl<ComboBox>("TimeoutSlotStartComboBox"), rules.TimeoutSlotStart);
        ShowSlotTime(this.FindControl<ComboBox>("TimeoutSlotEndComboBox"), rules.TimeoutSlotEnd);
        _showingKeyboardBacklight = false;
        UpdateBacklightSlotAvailability();

        SetText(this.FindControl<TextBlock>("BacklightSlotNoteText"), SlotNote(rules.SlotStart, rules.SlotEnd));
        SetText(this.FindControl<TextBlock>("TimeoutSlotNoteText"),
            SlotNote(rules.TimeoutSlotStart, rules.TimeoutSlotEnd));
    }

    private static string SlotNote(string start, string end)
    {
        var order = string.CompareOrdinal(start, end);
        return order == 0 ? Tr.Get("Choose two different times") : order > 0 ? Tr.Get("(the next day)") : "";
    }

    private static void ShowSlotTime(ComboBox? box, string time)
    {
        if (box == null) return;

        // Every quarter of an hour, and the saved time if it is another one
        if (box.ItemsSource is not List<string> times || !times.Contains(time))
            box.ItemsSource = Enumerable.Range(0, 24 * 4).Select(i => $"{i / 4:00}:{i % 4 * 15:00}")
                .Append(time).Distinct().Order().ToList();
        box.SelectedItem = time;
    }

    /// <summary>
    ///     The time slot does nothing while the backlight is off because of one of the two other options. While it
    ///     applies, the daemon pauses the timeout, which would switch the light off during the slot. Same when the
    ///     backlight is always off.
    /// </summary>
    private void UpdateBacklightSlotAvailability()
    {
        var rules = _settings?.KeyboardBacklight;
        if (rules == null) return;

        var onBattery = _powerToggleSwitch?.IsChecked == false;
        var available = !rules.AlwaysOff && !(rules.OffOnBattery && onBattery);
        SetEnabled(this.FindControl<CheckBox>("BacklightOnInSlotCheckBox"), available);
        SetEnabled(this.FindControl<ComboBox>("BacklightSlotStartComboBox"), available && rules.OnInSlot);
        SetEnabled(this.FindControl<ComboBox>("BacklightSlotEndComboBox"), available && rules.OnInSlot);

        var slotApplies = available && rules.OnInSlot && rules.SlotStart != rules.SlotEnd;
        var timeoutUsed = !rules.AlwaysOff && !slotApplies;
        SetEnabled(_backlightTimeoutCheckBox, timeoutUsed);
        var note = this.FindControl<TextBlock>("BacklightTimeoutNoteText");
        if (note != null)
        {
            note.IsVisible = !timeoutUsed;
            note.Text = rules.AlwaysOff
                ? Tr.Get("Not used while the backlight is turned off")
                : Tr.Get("Not used while the backlight follows a time slot");
        }

        // It only makes sense with the timeout on
        var timeoutSlotAvailable = timeoutUsed && _backlightTimeoutCheckBox?.IsChecked == true;
        var timeoutSlotControls = this.FindControl<StackPanel>("TimeoutSlotControls");
        if (timeoutSlotControls != null) timeoutSlotControls.IsVisible = true;
        SetEnabled(this.FindControl<CheckBox>("TimeoutOffInSlotCheckBox"), timeoutSlotAvailable);
        SetEnabled(this.FindControl<ComboBox>("TimeoutSlotStartComboBox"), timeoutSlotAvailable && rules.TimeoutOffInSlot);
        SetEnabled(this.FindControl<ComboBox>("TimeoutSlotEndComboBox"), timeoutSlotAvailable && rules.TimeoutOffInSlot);
    }

    private async void KeyboardBacklightCheckBox_OnClick(object sender, RoutedEventArgs e)
    {
        await SaveKeyboardBacklightAsync();
    }

    private async void BacklightSlotComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_showingKeyboardBacklight) await SaveKeyboardBacklightAsync();
    }

    private async Task SaveKeyboardBacklightAsync()
    {
        if (!_isConnected || _settings?.KeyboardBacklight == null) return;

        var previous = _settings.KeyboardBacklight;
        try
        {
            _settings.KeyboardBacklight = await _client.SetKeyboardBacklightAsync(new KeyboardBacklightSettings
            {
                AlwaysOff = this.FindControl<CheckBox>("BacklightAlwaysOffCheckBox")?.IsChecked ?? false,
                OffOnBattery = this.FindControl<CheckBox>("BacklightOffOnBatteryCheckBox")?.IsChecked ?? false,
                OnInSlot = this.FindControl<CheckBox>("BacklightOnInSlotCheckBox")?.IsChecked ?? false,
                SlotStart = this.FindControl<ComboBox>("BacklightSlotStartComboBox")?.SelectedItem as string ?? previous.SlotStart,
                SlotEnd = this.FindControl<ComboBox>("BacklightSlotEndComboBox")?.SelectedItem as string ?? previous.SlotEnd,
                TimeoutOffInSlot = this.FindControl<CheckBox>("TimeoutOffInSlotCheckBox")?.IsChecked ?? false,
                TimeoutSlotStart = this.FindControl<ComboBox>("TimeoutSlotStartComboBox")?.SelectedItem as string ?? previous.TimeoutSlotStart,
                TimeoutSlotEnd = this.FindControl<ComboBox>("TimeoutSlotEndComboBox")?.SelectedItem as string ?? previous.TimeoutSlotEnd
            });
        }
        catch (Exception ex)
        {
            await ShowMessageBox(Tr.Get("Keyboard Backlight"),
                Tr.Format("The setting was not changed: {0}", Tr.Error(ex.Message)));
        }

        ShowKeyboardBacklight(_settings.KeyboardBacklight);
    }

    private async void LcdOverrideCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (_isConnected && sender is CheckBox checkBox)
            await _client.SetLcdOverrideAsync(checkBox.IsChecked ?? false);
    }

    private void ShowNitroButton(NitroButtonSettings? button)
    {
        var card = this.FindControl<Border>("NitroButtonControls");
        var toggle = this.FindControl<ToggleSwitch>("NitroButtonToggleSwitch");
        if (card == null || toggle == null) return;

        card.IsVisible = button != null;
        toggle.IsEnabled = button?.Configured ?? false;
        toggle.IsChecked = button?.Enabled ?? false;
        SetText(this.FindControl<TextBlock>("NitroButtonDescriptionText"), toggle.IsEnabled
            ? Tr.Get("Open DAMX with the NitroSense / PredatorSense key of the keyboard")
            : Tr.Get("The key is not set up. Open \"Manage DAMX\" from the applications menu to set it up."));
    }

    private void ShowTrayIconSetting()
    {
        var enabled = DamxTrayIcon.IsEnabled;
        this.FindControl<ToggleSwitch>("TrayIconToggleSwitch")!.IsChecked = enabled;
        SetText(this.FindControl<TextBlock>("TrayIconDescriptionText"), enabled
            ? Tr.Get("Show DAMX in the system tray. Closing the window keeps DAMX running there.")
            : Tr.Get("DAMX is not shown in the system tray. Closing the window ends DAMX, and it does not start at login."));
    }

    private async void TrayIconToggleSwitch_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch toggle) return;
        try
        {
            (Application.Current as App)?.TrayIcon?.SetEnabled(toggle.IsChecked ?? true);
        }
        catch (Exception ex)
        {
            await ShowMessageBox(Tr.Get("System Tray Icon"),
                Tr.Format("The setting was not saved: {0}", Tr.Error(ex.Message)));
        }

        ShowTrayIconSetting();
    }

    private async void NitroButtonToggleSwitch_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || sender is not ToggleSwitch toggle) return;
        try
        {
            ShowNitroButton(await _client.NitroButtonAsync(toggle.IsChecked ?? false));
        }
        catch (Exception ex)
        {
            await ShowMessageBox(Tr.Get("NitroSense Key"),
                Tr.Format("The key was not changed: {0}", Tr.Error(ex.Message)));
            await RefreshNitroButtonAsync();
        }
    }

    /// <summary>
    ///     "Manage DAMX" can set up or remove the key while this window is open.
    /// </summary>
    private async Task RefreshNitroButtonAsync()
    {
        if (!_isConnected || _settings?.NitroButton == null) return;
        try
        {
            ShowNitroButton(await _client.NitroButtonAsync());
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Could not read the NitroSense key setting: {ex.Message}");
        }
    }

    private async void BootSoundCheckBox_Click(object sender, RoutedEventArgs e)
    {
        if (!_isConnected || sender is not CheckBox checkBox) return;
        var enabled = checkBox.IsChecked ?? false;
        if (HasBootLogoSwitch)
            await RunBootLogoAsync(enabled ? "show_boot_logo" : "hide_boot_logo");
        else
            await _client.SetBootAnimationSoundAsync(enabled);
    }

    /// <summary>
    ///     On models without a working boot animation setting, that check box switches the custom logo on and off.
    /// </summary>
    private bool HasBootLogoSwitch => _client.IsFeatureAvailable("boot_logo_switch");

    private async Task RunBootLogoAsync(string command, string path = null)
    {
        var status = this.FindControl<TextBlock>("BootLogoStatusText");
        try
        {
            var (custom, hidden, preview) = await _client.BootLogoAsync(command, path);
            ShowBootLogoPreview(preview, custom);
            if (status != null)
                status.Text = custom != "" ? Tr.Format("Current logo: custom ({0})", custom.ToUpperInvariant())
                    : hidden != "" ? Tr.Format("Current logo: Acer default (your {0} is kept)", hidden.ToUpperInvariant())
                    : Tr.Get("Current logo: Acer default");
            if (HasBootLogoSwitch && _bootAnimAndSoundCheckBox != null)
            {
                _bootAnimAndSoundCheckBox.IsChecked = custom != "";
                _bootAnimAndSoundCheckBox.IsEnabled = custom != "" || hidden != "";
            }
            if (command != "get_boot_logo")
                await ShowMessageBox(Tr.Get("Boot Logo"), Tr.Get("Done. The change shows from the next boot."));
        }
        catch (Exception ex)
        {
            if (command == "get_boot_logo")
            {
                if (status != null) status.Text = Tr.Format("Current logo: unknown ({0})", Tr.Error(ex.Message));
                return;
            }

            await ShowMessageBox(Tr.Get("Boot Logo"),
                Tr.Format("The boot logo was not changed: {0}", Tr.Error(ex.Message)));
            if (_isConnected) await RunBootLogoAsync("get_boot_logo");
        }
    }

    /// <summary>
    ///     Shows the current logo next to its settings, or its name when there is no image of it.
    /// </summary>
    private void ShowBootLogoPreview(string path, string custom)
    {
        var image = this.FindControl<Image>("BootLogoPreviewImage");
        var text = this.FindControl<TextBlock>("BootLogoPreviewText");
        if (image == null || text == null) return;

        Bitmap? bitmap = null;
        try
        {
            if (path != "") bitmap = new Bitmap(path);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Cannot preview the boot logo: {ex.Message}");
        }

        var previous = image.Source as Bitmap;
        image.Source = bitmap;
        previous?.Dispose();
        text.Text = Tr.Get(custom != "" ? "No preview" : "Acer default");
        text.IsVisible = bitmap == null;
    }

    private async void ChooseBootLogoButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!_isConnected) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Tr.Get("Choose a boot logo"),
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType(Tr.Get("JPEG or GIF image")) { Patterns = ["*.jpg", "*.jpeg", "*.gif"] }]
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (path != null) await SetBootLogoAsync(path);
    }

    /// <summary>
    ///     Installs the image as the boot logo. For a GIF, asks first and offers to install a JPEG copy instead.
    /// </summary>
    private async Task SetBootLogoAsync(string path)
    {
        string? jpegPath = null;
        try
        {
            if (BootLogoGif.IsGif(path))
            {
                var choice = await AskAboutGifAsync();
                if (choice != ConvertGif && choice != UseGif) return;
                if (choice == ConvertGif)
                {
                    jpegPath = Path.Combine(Path.GetTempPath(), $"damx-boot-logo-{Guid.NewGuid():N}.jpg");
                    BootLogoGif.ConvertToJpeg(path, jpegPath);
                }
            }

            await RunBootLogoAsync("set_boot_logo", jpegPath ?? path);
        }
        catch (Exception ex)
        {
            await ShowMessageBox(Tr.Get("Boot Logo"),
                Tr.Format("The boot logo was not changed: {0}", Tr.Error(ex.Message)));
        }
        finally
        {
            if (jpegPath != null) File.Delete(jpegPath);
        }
    }

    private static readonly string ConvertGif = Tr.Get("Convert to JPEG");
    private static readonly string UseGif = Tr.Get("Use the GIF anyway");

    /// <summary>
    ///     Returns ConvertGif, UseGif, or anything else when the user backs out (Escape and closing the window included).
    /// </summary>
    private async Task<string> AskAboutGifAsync()
    {
        var box = MessageBoxManager.GetMessageBoxCustom(new MessageBoxCustomParams
        {
            ContentTitle = Tr.Get("GIF Boot Logo"),
            ContentMessage =
                Tr.Get("Some Acer owners report that their PC froze on the logo at power-on, and no longer started, after they set a GIF. The cause is not known, and DAMX cannot tell whether your PC is affected.") +
                "\n\n" +
                Tr.Get("A still JPEG is the safer choice. DAMX can convert the first frame of this GIF; your file is not changed."),
            ButtonDefinitions =
            [
                new ButtonDefinition { Name = ConvertGif, IsDefault = true },
                new ButtonDefinition { Name = UseGif },
                new ButtonDefinition { Name = Tr.Get("Cancel"), IsCancel = true }
            ],
            MaxWidth = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        });
        return await box.ShowWindowDialogAsync(this);
    }

    private async void RestoreBootLogoButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_isConnected) await RunBootLogoAsync("restore_boot_logo");
    }

    private async void UsbChargingComboBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_isConnected && _usbChargingComboBox != null)
        {
            var level = _usbChargingComboBox.SelectedIndex switch
            {
                1 => 10,
                2 => 20,
                3 => 30,
                _ => 0
            };
            await _client.SetUsbChargingAsync(level);
        }
    }

    private void SetKeyboardBrightness(int brightness, bool updateSlider = true)
    {
        _keyboardBrightness = brightness;

        if (updateSlider && _keyBrightnessSlider != null)
            _keyBrightnessSlider.Value = brightness;

        SetText(_keyBrightnessText, $"{brightness}%");
    }

    private void SetLightingSpeed(int speed, bool updateSlider = true)
    {
        _lightingSpeed = speed;

        if (updateSlider && _lightingSpeedSlider != null)
            _lightingSpeedSlider.Value = speed;

        SetText(_lightSpeedTextBlock, speed.ToString());
    }

    private void SetBackLogoBrightness(int brightness, bool updateSlider = true)
    {
        _backLogoBrightness = Math.Clamp(brightness, 0, 100);

        if (updateSlider && _backLogoBrightnessSlider != null)
            _backLogoBrightnessSlider.Value = _backLogoBrightness;

        SetText(_backLogoBrightnessText, $"{_backLogoBrightness}%");
        UpdateBackLogoEffectiveText();
    }

    private void UpdateBackLogoEffectiveText()
    {
        var color = _backLogoColorPicker?.Color ?? Color.Parse(DefaultBackLogoColor);
        var enabled = _backLogoEnabledCheckBox?.IsChecked ?? true;

        SetText(_backLogoEffectiveText, enabled
            ? Tr.Format("Effective output: RGB #{0}, brightness {1}%", ToRgbHex(color), _backLogoBrightness)
            : Tr.Get("Effective output: logo/lightbar disabled"));
    }

    private static string ToRgbHex(Color color)
    {
        return $"{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static void SetColorPicker(ColorPicker? picker, string rgbHex)
    {
        if (picker == null)
            return;

        var normalized = NormalizeRgbHex(rgbHex);
        if (normalized == null)
            return;

        picker.Color = Color.Parse($"#{normalized}");
    }

    private static string? NormalizeRgbHex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var hex = value.Trim();

        if (hex.StartsWith('#'))
            hex = hex[1..];

        if (hex.Length != 6)
            return null;

        foreach (var c in hex)
            if (!Uri.IsHexDigit(c))
                return null;

        return hex.ToUpperInvariant();
    }

    private static bool TryParsePerZoneMode(
        string? value,
        out string zone1,
        out string zone2,
        out string zone3,
        out string zone4,
        out int brightness)
    {
        zone1 = "";
        zone2 = "";
        zone3 = "";
        zone4 = "";
        brightness = 100;

        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Trim().Split(',', StringSplitOptions.TrimEntries);

        if (parts.Length != 5)
            return false;

        zone1 = NormalizeRgbHex(parts[0]) ?? "";
        zone2 = NormalizeRgbHex(parts[1]) ?? "";
        zone3 = NormalizeRgbHex(parts[2]) ?? "";
        zone4 = NormalizeRgbHex(parts[3]) ?? "";

        if (zone1.Length != 6 ||
            zone2.Length != 6 ||
            zone3.Length != 6 ||
            zone4.Length != 6)
            return false;

        if (!int.TryParse(parts[4], out brightness))
            return false;

        return brightness is >= 0 and <= 100;
    }


    private static bool TryParseBackLogoColor(
        string? value,
        out string color,
        out int brightness,
        out bool enabled)
    {
        color = "FFFFFF";
        brightness = 100;
        enabled = true;

        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Trim().Split(',', StringSplitOptions.TrimEntries);

        if (parts.Length < 2 || parts.Length > 3)
            return false;

        color = NormalizeRgbHex(parts[0]) ?? "";
        if (color.Length != 6)
            return false;

        if (!int.TryParse(parts[1], out brightness) || brightness is < 0 or > 100)
            return false;

        if (parts.Length == 3)
        {
            if (!int.TryParse(parts[2], out var enableValue) || enableValue is < 0 or > 1)
                return false;

            enabled = enableValue == 1;
        }
        else
        {
            enabled = brightness > 0;
        }

        return true;
    }

    private static bool TryParseFourZoneMode(
        string? value,
        out int mode,
        out int speed,
        out int brightness,
        out int direction,
        out int red,
        out int green,
        out int blue)
    {
        mode = 0;
        speed = 5;
        brightness = 100;
        direction = DirectionRightToLeft;
        red = 0;
        green = 0;
        blue = 0;

        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Trim().Split(',', StringSplitOptions.TrimEntries);

        if (parts.Length != 7)
            return false;

        return int.TryParse(parts[0], out mode) &&
               mode is >= 0 and <= 7 &&
               int.TryParse(parts[1], out speed) &&
               speed is >= 0 and <= 9 &&
               int.TryParse(parts[2], out brightness) &&
               brightness is >= 0 and <= 100 &&
               int.TryParse(parts[3], out direction) &&
               direction is >= DirectionLeftToRight and <= DirectionRightToLeft &&
               int.TryParse(parts[4], out red) &&
               red is >= 0 and <= 255 &&
               int.TryParse(parts[5], out green) &&
               green is >= 0 and <= 255 &&
               int.TryParse(parts[6], out blue) &&
               blue is >= 0 and <= 255;
    }

    private static bool HasSavedZonePreset()
    {
        return File.Exists(KeyboardZonePresetPath);
    }

    private void ApplySavedZonePresetToUI()
    {
        if (!File.Exists(KeyboardZonePresetPath))
            return;

        try
        {
            var value = File.ReadAllText(KeyboardZonePresetPath).Trim();

            if (!TryParsePerZoneMode(
                    value,
                    out var zone1,
                    out var zone2,
                    out var zone3,
                    out var zone4,
                    out var brightness))
                return;

            SetColorPicker(_zone1ColorPicker, zone1);
            SetColorPicker(_zone2ColorPicker, zone2);
            SetColorPicker(_zone3ColorPicker, zone3);
            SetColorPicker(_zone4ColorPicker, zone4);

            _keyboardBrightness = brightness;

            if (_keyBrightnessSlider != null)
                _keyBrightnessSlider.Value = brightness;

            if (_keyBrightnessText != null)
                _keyBrightnessText.Text = $"{brightness}%";
        }
        catch
        {
            // Ignore broken preset file and let daemon settings win.
        }
    }

    private void SaveZonePresetFromUI()
    {
        try
        {
            WritePresetFile(KeyboardZonePresetPath, CreateZonePresetValueFromUI());
        }
        catch
        {
            // Failing to save a UI preset should not break keyboard control.
        }
    }

    private string CreateZonePresetValueFromUI()
    {
        var zone1 = ToRgbHex(_zone1ColorPicker?.Color ?? Color.Parse(DefaultZone1Color));
        var zone2 = ToRgbHex(_zone2ColorPicker?.Color ?? Color.Parse(DefaultZone2Color));
        var zone3 = ToRgbHex(_zone3ColorPicker?.Color ?? Color.Parse(DefaultZone3Color));
        var zone4 = ToRgbHex(_zone4ColorPicker?.Color ?? Color.Parse(DefaultZone4Color));

        return $"{zone1},{zone2},{zone3},{zone4},{_keyboardBrightness}";
    }

    private void ApplySavedLightingEffectPresetToUI()
    {
        if (!File.Exists(KeyboardLightingEffectPresetPath))
            return;

        try
        {
            var value = File.ReadAllText(KeyboardLightingEffectPresetPath).Trim();

            if (!TryParseFourZoneMode(
                    value,
                    out var mode,
                    out var speed,
                    out var brightness,
                    out var direction,
                    out var red,
                    out var green,
                    out var blue))
                return;

            if (_lightingModeComboBox != null)
                _lightingModeComboBox.SelectedIndex = mode;

            SetLightingSpeed(speed);
            SetKeyboardBrightness(brightness);
            SetDirectionRadioButtons(direction);

            SetColorPicker(_lightEffectColorPicker, $"{red:X2}{green:X2}{blue:X2}");
        }
        catch
        {
            // Ignore broken preset file and let daemon settings win.
        }
    }

    private void SaveLightingEffectPresetFromUI(int mode, int direction, Color color)
    {
        try
        {
            WritePresetFile(
                KeyboardLightingEffectPresetPath,
                $"{mode},{_lightingSpeed},{_keyboardBrightness},{direction},{color.R},{color.G},{color.B}"
            );
        }
        catch
        {
            // Failing to save a UI preset should not break keyboard control.
        }
    }

    private static void WritePresetFile(string path, string value)
    {
        Directory.CreateDirectory(AppDataFolderPath);
        File.WriteAllText(path, value);
    }

    private int GetSelectedDirection()
    {
        if (_leftToRightRadioButton?.IsChecked == true)
            return DirectionLeftToRight;

        if (_rightToLeftRadioButton?.IsChecked == true)
            return DirectionRightToLeft;

        return DirectionLeftToRight;
    }

    private void SetDirectionRadioButtons(int direction)
    {
        if (_leftToRightRadioButton != null)
            _leftToRightRadioButton.IsChecked = direction == DirectionLeftToRight;

        if (_rightToLeftRadioButton != null)
            _rightToLeftRadioButton.IsChecked = direction == DirectionRightToLeft;
    }

    public static class AppState
    {
        public static bool DevMode { get; set; }
        public static bool IsWindowHidden { get; set; }
    }

    #region INotifyPropertyChanged

    public event PropertyChangedEventHandler PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected bool SetField<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    #endregion
}
