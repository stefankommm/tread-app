using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using Microsoft.AspNetCore.Connections;

namespace Tread.App;

/// <summary>A start that failed is written down and shown: the app started from the Dock or at login has no
/// console, so without this it would simply not be there.</summary>
internal static class StartFailure
{
    /// <summary>Writes the failure to the log and, unless the app runs without a window, shows it.</summary>
    public static void Report(Exception e, string dataDirectory, bool windowless)
    {
        var log = Log(e, dataDirectory);
        var text = $"{Program.Title} could not start.\n\n{Explain(e)}" + (log is null ? "" : $"\n\nThe details are in {log}");
        try
        {
            Console.Error.WriteLine(text);
            if (windowless || !OperatingSystem.IsMacOS()) return;
            // The texts go as arguments, so nothing in them is read as script.
            Process.Start("osascript", ["-e", "on run argv", "-e", "display alert (item 1 of argv) message (item 2 of argv) as critical", "-e", "end run", Program.Title, text])
                .WaitForExit();
        }
        catch (Exception)
        {
            // Reporting a failure must not fail itself.
        }
    }

    /// <summary>The failure in words a person at the computer can act on.</summary>
    public static string Explain(Exception e)
    {
        for (var cause = e; cause is not null; cause = cause.InnerException)
        {
            if (cause is AddressInUseException or SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse })
                return $"Another program is already using this app's address. Close that program, or give this app another port (--Tread:Listen=http://127.0.0.1:port). ({e.Message})";
            if (cause is UnauthorizedAccessException)
                return $"{cause.Message} Give the app a data folder you can write to (--data-dir).";
        }
        return e.Message;
    }

    // The log's path, or null when it could be written nowhere.
    private static string? Log(Exception e, string dataDirectory)
    {
        var entry = $"{DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)} Critical    Tread: The app could not start{Environment.NewLine}{e}{Environment.NewLine}";
        // The data folder, where the rest of the log is; when that cannot be written, the temporary folder.
        foreach (var folder in new[] { dataDirectory, Path.GetTempPath() })
        {
            try
            {
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, FileLog.FileName);
                File.AppendAllText(path, entry);
                return path;
            }
            catch (Exception)
            {
                // The next folder.
            }
        }
        return null;
    }
}
