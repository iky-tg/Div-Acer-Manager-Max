using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace DivAcerManagerMax;

/// <summary>
///     Keeps a single DAMX per user: with the tray icon, DAMX often runs without a window. Starting it again (from the
///     menu, or with the NitroSense key) shows the window of the one already running.
/// </summary>
public static class SingleInstance
{
    private const byte ShowRequest = 1;
    private const byte NoRequest = 0;

    private static Socket? _listener;

    private static string SocketPath
    {
        get
        {
            var folder = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DivAcerManagerMax");
                Directory.CreateDirectory(folder);
            }

            return Path.Combine(folder, "damx-gui.sock");
        }
    }

    /// <returns>False if DAMX already runs; with <paramref name="show" />, it was asked to show its window.</returns>
    public static bool TryStart(bool show)
    {
        try
        {
            var endpoint = new UnixDomainSocketEndPoint(SocketPath);
            using (var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified))
            {
                try
                {
                    client.Connect(endpoint);
                    client.Send([show ? ShowRequest : NoRequest]);
                    return false;
                }
                catch (SocketException)
                {
                    // Nobody listens; a file may be left from a DAMX that was killed
                    File.Delete(SocketPath);
                }
            }

            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(endpoint);
            _listener.Listen(5);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Cannot check whether DAMX already runs: {ex.Message}");
            _listener = null;
        }

        return true;
    }

    /// <param name="onShow">Called from a background thread.</param>
    public static void Listen(Action onShow)
    {
        if (_listener == null) return;

        new Thread(() =>
        {
            var buffer = new byte[1];
            while (true)
                try
                {
                    using var client = _listener.Accept();
                    client.ReceiveTimeout = 1000;
                    if (client.Receive(buffer) == 1 && buffer[0] == ShowRequest) onShow();
                }
                catch (SocketException ex)
                {
                    Console.WriteLine($"Request from another DAMX failed: {ex.Message}");
                    Thread.Sleep(100);
                }
        }) { IsBackground = true, Name = "SingleInstance" }.Start();
    }
}
