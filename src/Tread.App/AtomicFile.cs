using System.Text;

namespace Tread.App;

/// <summary>Replaces a file in one move, with the new content already on the disk: after a power cut the file is
/// the old one or the new one, never an empty or half-written one.</summary>
internal static class AtomicFile
{
    public static void Write(string path, string text)
    {
        var temp = path + ".tmp";
        // The access token is in here: only the user the app runs as reads it.
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        // A leftover of an interrupted write would keep its own permissions.
        File.Delete(temp);
        using (var stream = new FileStream(temp, options))
        {
            stream.Write(new UTF8Encoding(false).GetBytes(text));
            stream.Flush(flushToDisk: true);
        }
        File.Move(temp, path, overwrite: true);
    }
}
