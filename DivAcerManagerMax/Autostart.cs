using System;
using System.IO;
using System.Linq;

namespace DivAcerManagerMax;

/// <summary>
///     Starts DAMX in the tray when the user logs in, with an XDG autostart entry.
/// </summary>
public static class Autostart
{
    public const string MinimizedArgument = "--minimized";

    private static readonly string EntryPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "autostart", "damx.desktop");

    public static bool IsEnabled
    {
        get
        {
            try
            {
                // Desktop settings may switch an entry off without deleting it
                return File.Exists(EntryPath) && !File.ReadLines(EntryPath).Any(line =>
                    line.Trim() is "Hidden=true" or "X-GNOME-Autostart-enabled=false");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    public static void Set(bool enabled)
    {
        if (!enabled)
        {
            File.Delete(EntryPath);
            return;
        }

        var program = Environment.ProcessPath ?? "/opt/damx/gui/DivAcerManagerMax";
        Directory.CreateDirectory(Path.GetDirectoryName(EntryPath)!);
        // TryExec: ignored by the desktop once DAMX is uninstalled
        File.WriteAllText(EntryPath,
            $"""
             [Desktop Entry]
             Type=Application
             Name=DAMX
             Comment=Div Acer Manager Max, in the system tray
             Comment[fr]=Div Acer Manager Max, dans la barre système
             TryExec={program}
             Exec="{program}" {MinimizedArgument}
             Icon=damx
             Terminal=false

             """);
    }
}
