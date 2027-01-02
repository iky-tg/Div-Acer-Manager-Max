using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia.Platform;

namespace DivAcerManagerMax;

/// <summary>
///     Limits the frame rate of Vulkan games with a layer that Vulkan loads into each of them (see FpsLayer/).
///     Files and settings are shared with the standalone Battery FPS Limiter, so that a game is only limited once.
/// </summary>
public static class FpsLimiter
{
    public const string Auto = "auto";
    public const string Off = "0";

    // Raise it when FpsLayer/ changes, as in Battery FPS Limiter: the newest layer stays
    private const int LayerVersion = 1;

    public static readonly string[] Rates = [Auto, "30", "40", "45", "50", "60", "90", "120", Off];

    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string SettingsPath = Path.Combine(Home, ".config", "battery-fps-limiter.conf");
    private static readonly string DataPath = Path.Combine(Home, ".local", "share", "battery-fps-limiter");
    private static readonly string GamesPath = Path.Combine(DataPath, "games");
    private static readonly string VersionPath = Path.Combine(DataPath, "layer-version");
    private static readonly string LayersPath = Path.Combine(Home, ".local", "share", "vulkan", "implicit_layer.d");

    private static bool IsInstalled => File.Exists(ManifestPath("64"));

    /// <summary>
    ///     False in a build made without the compiled layer, if Battery FPS Limiter is not there either.
    /// </summary>
    public static bool IsAvailable => IsInstalled || AssetLoader.Exists(LayerUri("64"));

    public static string RateName(string rate)
    {
        return rate switch { Auto => Tr.Get("Auto"), Off => Tr.Get("Off", "frame rate"), _ => rate };
    }

    public static Settings Read()
    {
        var settings = new Settings();
        if (!IsInstalled || !File.Exists(SettingsPath)) return settings;

        foreach (var line in File.ReadAllLines(SettingsPath))
        {
            var separator = line.LastIndexOf('=');
            if (separator < 0) continue;
            var key = line[..separator];
            var value = line[(separator + 1)..];
            var isNumber = int.TryParse(value, out var number) && number >= 0;
            if (!isNumber && value != Auto) continue;

            if (key == "global") settings.Limit = value;
            else if (key == "auto-min" && isNumber) settings.AutoMin = number;
            else if (key == "auto-max" && isNumber) settings.AutoMax = number;
            else if (key == "auto-loss" && isNumber) settings.AutoLoss = number;
            else if (key.StartsWith("game:")) settings.Games[key[5..]] = value;
        }

        return settings;
    }

    /// <summary>
    ///     Running games follow within a second. Installs the layer the first time.
    /// </summary>
    public static void Write(Settings settings)
    {
        Install();
        var lines = new List<string>
        {
            $"global={settings.Limit}", $"auto-min={settings.AutoMin}", $"auto-max={settings.AutoMax}",
            $"auto-loss={settings.AutoLoss}"
        };
        lines.AddRange(settings.Games.OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"game:{g.Key}={g.Value}"));
        Replace(SettingsPath, System.Text.Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
    }

    /// <summary>
    ///     After an update of DAMX, brings the layer up to date if it is in use.
    /// </summary>
    public static void Update()
    {
        if (IsInstalled) Install();
    }

    /// <summary>
    ///     The games seen so far, with their state such as "running: 47 FPS (auto: 47)".
    /// </summary>
    public static SortedDictionary<string, string> ReadGames(Settings settings)
    {
        var games = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in settings.Games.Keys) games[name] = Tr.Get("closed");
        if (!Directory.Exists(GamesPath)) return games;

        foreach (var file in Directory.GetFiles(GamesPath))
            try
            {
                games[Path.GetFileName(file)] = ReadState(file);
            }
            catch (IOException)
            {
                // removed meanwhile
            }

        return games;
    }

    private static string ReadState(string file)
    {
        // The layer writes the frame rate every 2 seconds, then the rate chosen by the auto mode
        if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromSeconds(5)) return Tr.Get("closed");
        var parts = File.ReadAllText(file).Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return Tr.Get("running");
        var auto = parts.Length < 2 ? "" : parts[1] == "-1" ? " " + Tr.Get("(auto: battery unreadable)")
            : " " + Tr.Format("(auto: {0})", parts[1]);
        return Tr.Format("running: {0} FPS", parts[0]) + auto;
    }

    private static void Install()
    {
        // Tells Battery FPS Limiter to leave these files when it is uninstalled
        Directory.CreateDirectory(DataPath);
        File.WriteAllText(Path.Combine(DataPath, "used-by-damx"), "");

        if (!AssetLoader.Exists(LayerUri("64"))) return;
        var installed = File.Exists(VersionPath) && int.TryParse(File.ReadAllText(VersionPath), out var v) ? v : 0;
        if (IsInstalled && installed >= LayerVersion) return;

        Directory.CreateDirectory(GamesPath);
        Directory.CreateDirectory(Path.Combine(DataPath, "auto"));
        foreach (var bits in new[] { "64", "32" })
        {
            var library = Path.Combine(DataPath, $"battery-fps-limiter-{bits}.so");
            using var layer = new MemoryStream();
            using (var asset = AssetLoader.Open(LayerUri(bits))) asset.CopyTo(layer);
            Replace(library, layer.ToArray());
            // Same content as written by Battery FPS Limiter
            Replace(ManifestPath(bits), System.Text.Encoding.UTF8.GetBytes($$"""
                {
                  "file_format_version": "1.0.0",
                  "layer": {
                    "name": "VK_LAYER_IKYTG_battery_fps_limiter_{{bits}}",
                    "type": "GLOBAL",
                    "library_path": "{{JsonEncodedText.Encode(library)}}",
                    "api_version": "1.3.0",
                    "implementation_version": "1",
                    "description": "Battery FPS Limiter",
                    "disable_environment": {
                      "DISABLE_BATTERY_FPS_LIMITER": "1"
                    }
                  }
                }
                """));
        }

        Replace(VersionPath, System.Text.Encoding.UTF8.GetBytes($"{LayerVersion}\n"));
    }

    private static string ManifestPath(string bits)
    {
        return Path.Combine(LayersPath, $"battery-fps-limiter-{bits}.json");
    }

    private static Uri LayerUri(string bits)
    {
        return new Uri($"avares://DivAcerManagerMax/Assets/FpsLayer/battery-fps-limiter-{bits}.so");
    }

    // In one go: running games keep the old layer, and never read half a settings file
    private static void Replace(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".damx";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, true);
    }

    public class Settings
    {
        public string Limit { get; set; } = Off;
        public int AutoMin { get; set; } = 30;
        public int AutoMax { get; set; } = 60;
        public int AutoLoss { get; set; }

        /// <summary>The games with their own limit</summary>
        public Dictionary<string, string> Games { get; } = new();

        /// <summary>To see whether another program changed them</summary>
        public string Signature => string.Join('|', Games.OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"{g.Key}={g.Value}").Prepend($"{Limit} {AutoMin} {AutoMax} {AutoLoss}"));
    }
}
