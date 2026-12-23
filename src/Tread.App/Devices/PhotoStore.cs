using System.Globalization;

namespace Tread.App.Devices;

/// <summary>A device's photo on disk.</summary>
/// <param name="Path">The file.</param>
/// <param name="ContentType">Its media type.</param>
/// <param name="Bytes">Its size.</param>
/// <param name="UpdatedAt">When it was last written.</param>
/// <param name="Version">Changes whenever the photo does: the HTTP entity tag, and what the page compares.</param>
internal sealed record DevicePhoto(string Path, string ContentType, long Bytes, DateTimeOffset UpdatedAt, string Version);

/// <summary>A file that is not a photo the app keeps, or too big.</summary>
/// <param name="message">Why, in words for the user.</param>
/// <param name="tooBig">It is over <see cref="PhotoStore.MaxBytes"/>.</param>
internal sealed class PhotoRejectedException(string message, bool tooBig = false) : Exception(message)
{
    public bool TooBig { get; } = tooBig;
}

/// <summary>
/// Each device's photo, as a file of the user's data: "&lt;data&gt;/devices/&lt;id&gt;/photo.&lt;ext&gt;". Never in the
/// repository. JPEG, PNG, WebP and HEIC up to <see cref="MaxBytes"/>, told by their first bytes (not by a name or a
/// declared type), and kept byte for byte as they came: nothing is re-encoded.
/// </summary>
internal sealed class PhotoStore(string dataDirectory)
{
    public const long MaxBytes = 10 * 1024 * 1024;
    /// <summary>The refusal of a photo over <see cref="MaxBytes"/>, the same however it was sent.</summary>
    public const string TooBigMessage = "The photo is too big: at most 10 MB.";
    public const string FolderName = "devices";

    private static readonly (string Extension, string ContentType)[] Kinds =
        [("jpg", "image/jpeg"), ("png", "image/png"), ("webp", "image/webp"), ("heic", "image/heic")];

    // HEIF's major brands for HEVC images; "mif1"/"msf1" are generic HEIF (AVIF uses them too), so they count only
    // with an HEVC brand among the compatible ones.
    private static readonly string[] HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis"];
    private static readonly string[] GenericHeifBrands = ["mif1", "msf1"];

    private readonly Lock writing = new();

    /// <summary>The file name extensions a photo may come with (the imports folder).</summary>
    public static IReadOnlyList<string> Extensions { get; } = ["jpg", "jpeg", "png", "webp", "heic"];

    public string Folder(long deviceId) => System.IO.Path.Combine(dataDirectory, FolderName, deviceId.ToString(CultureInfo.InvariantCulture));

    /// <summary>The device's photo, or null.</summary>
    public DevicePhoto? Find(long deviceId)
    {
        foreach (var (extension, type) in Kinds)
        {
            var file = new FileInfo(System.IO.Path.Combine(Folder(deviceId), "photo." + extension));
            if (!file.Exists) continue;
            var written = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero);
            var version = string.Create(CultureInfo.InvariantCulture, $"{extension}-{file.Length:x}-{written.ToUnixTimeMilliseconds():x}");
            return new DevicePhoto(file.FullName, type, file.Length, written, version);
        }
        return null;
    }

    /// <summary>Keeps <paramref name="content"/> as the device's photo, in place of any before it.</summary>
    /// <exception cref="PhotoRejectedException">Too big, empty, or not a JPEG, PNG, WebP or HEIC image.</exception>
    public async Task<DevicePhoto> SaveAsync(long deviceId, Stream content, CancellationToken cancellationToken)
    {
        var bytes = await ReadBoundedAsync(content, cancellationToken);
        var extension = Sniff(bytes) ?? throw new PhotoRejectedException("That is not a photo Tread keeps: send a JPEG, PNG, WebP or HEIC image.");
        var folder = Folder(deviceId);
        lock (writing)
        {
            Directory.CreateDirectory(folder);
            var target = System.IO.Path.Combine(folder, "photo." + extension);
            var temp = target + ".tmp";
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, target, overwrite: true);
            foreach (var (other, _) in Kinds)
                if (other != extension) File.Delete(System.IO.Path.Combine(folder, "photo." + other));
        }
        return Find(deviceId)!;
    }

    /// <summary>Copies a photo file to the device (the source stays where it is).</summary>
    /// <exception cref="PhotoRejectedException">The file is not a photo Tread keeps.</exception>
    public async Task<DevicePhoto> AdoptAsync(long deviceId, string file, CancellationToken cancellationToken)
    {
        await using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return await SaveAsync(deviceId, source, cancellationToken);
    }

    /// <summary>Removes the device's photo; false when it had none.</summary>
    public bool Delete(long deviceId)
    {
        lock (writing)
        {
            var any = false;
            foreach (var (extension, _) in Kinds)
            {
                var file = System.IO.Path.Combine(Folder(deviceId), "photo." + extension);
                if (!File.Exists(file)) continue;
                File.Delete(file);
                any = true;
            }
            return any;
        }
    }

    /// <summary>The kind of image the bytes are, by their signature: "jpg", "png", "webp" or "heic"; null for
    /// anything else.</summary>
    public static string? Sniff(ReadOnlySpan<byte> head)
    {
        if (head is [0xFF, 0xD8, 0xFF, ..]) return "jpg";
        if (head is [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A, ..]) return "png";
        if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return "webp";
        if (IsHeic(head)) return "heic";
        return null;
    }

    // An ISO base media file: a first box "ftyp" with a major brand, a minor version and compatible brands.
    private static bool IsHeic(ReadOnlySpan<byte> head)
    {
        if (head.Length < 16 || !head[4..8].SequenceEqual("ftyp"u8)) return false;
        var boxLength = (int)Math.Min(head.Length, (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(head));
        if (boxLength < 16) return false;
        var major = Brand(head[8..12]);
        if (HeicBrands.Contains(major)) return true;
        if (!GenericHeifBrands.Contains(major)) return false;
        for (var at = 16; at + 4 <= boxLength; at += 4)
            if (HeicBrands.Contains(Brand(head[at..(at + 4)]))) return true;
        return false;
    }

    private static string Brand(ReadOnlySpan<byte> bytes) => System.Text.Encoding.ASCII.GetString(bytes);

    private static async Task<byte[]> ReadBoundedAsync(Stream content, CancellationToken ct)
    {
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await content.ReadAsync(buffer, ct)) > 0)
        {
            if (memory.Length + read > MaxBytes) throw new PhotoRejectedException(TooBigMessage, tooBig: true);
            memory.Write(buffer, 0, read);
        }
        if (memory.Length == 0) throw new PhotoRejectedException("The photo is empty.");
        return memory.ToArray();
    }
}
