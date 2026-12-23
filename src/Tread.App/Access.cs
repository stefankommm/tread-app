using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace Tread.App;

/// <summary>The token every request to the local API must carry. Without it any program on this computer, or a web
/// page open in a browser, could start the belt. A new one is made at every start; the app's own window and menu
/// bar view get it in their address, a browser gets it from <c>access-token.txt</c> in the data folder. The page
/// sends it as a request header: a cookie would also go to every other web server on 127.0.0.1, whatever its port.</summary>
internal sealed class Access(string? pinned = null)
{
    public const string FileName = "access-token.txt";
    public const string HeaderName = "X-Tread-Access";
    public const string FragmentName = "access";
    public const string ProofPath = "/access-proof";

    /// <summary>The token; the one given with --access-token while developing, so a dev server's page keeps working
    /// across restarts.</summary>
    public string Token { get; } = pinned ?? Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public bool Accepts(string? offered) => Same(offered, Token);

    /// <summary>Compares in constant time, so the time taken does not tell how much of a guess was right.</summary>
    public static bool Same(string? offered, string? expected) =>
        offered is not null && expected is not null
        && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(offered), Encoding.UTF8.GetBytes(expected));

    /// <summary>The address that lets a window or browser in. The token is after the '#': that part of an address is
    /// never sent to a server or logged; the page takes it from there and out of the address.</summary>
    public static string Link(string listen, string token, string pathAndQuery = "/") =>
        $"{listen.TrimEnd('/')}{pathAndQuery}#{FragmentName}={token}";

    /// <summary>Shows that the token is known without sending it: a second start asks the app on the address for
    /// this, with a number it made up, before it trusts it with anything.</summary>
    public static string Proof(string token, string nonce) =>
        Base64Url.EncodeToString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(nonce)));

    /// <summary>Writes the token where a second start, and the developer of an app without a window, find it.</summary>
    public void Save(string dataDirectory, string listen, ILogger log)
    {
        var path = Path.Combine(dataDirectory, FileName);
        try
        {
            AtomicFile.Write(path, Token);
            // Where it is, never the token itself.
            log.LogInformation("The page needs its access token. In a browser open {Link}", Link(listen, $"<the contents of {path}>"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log.LogError("The access token could not be written to {Path}: the page cannot be opened in a browser, and starting the app again cannot bring this one forward. {Error}", path, e.Message);
        }
    }
}
