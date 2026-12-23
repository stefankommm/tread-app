using System.Globalization;
using System.Security.Cryptography;

namespace Tread.Health;

/// <summary>Reads a JSON upload into memory, refusing one that is too large before it is all read.</summary>
internal static class Body
{
    public static async Task<byte[]> ReadAsync(Stream body, long maxBytes, string tooLargeHint, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = await body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + n > maxBytes)
            {
                const long mb = 1024 * 1024;
                var limit = maxBytes >= mb
                    ? string.Create(CultureInfo.InvariantCulture, $"{maxBytes / mb} MB")
                    : string.Create(CultureInfo.InvariantCulture, $"{maxBytes} bytes");
                throw new HealthFormatException($"The body is larger than the {limit} limit. {tooLargeHint}");
            }
            buffer.Write(chunk, 0, n);
        }
        if (buffer.Length == 0) throw new HealthFormatException("The body is empty.");
        return buffer.ToArray();
    }

    /// <summary>The idempotency key of a sender that gave none: the same body sent twice gives the same key.</summary>
    public static string Hash(byte[] body) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(body));
}
