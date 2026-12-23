using System.Buffers.Text;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using Tread.Data;

namespace Tread.App.Api;

/// <summary>The token a phone sends with the steps it pushes (Authorization: Bearer ...). Made once and kept in the
/// database, so the phone's automation keeps working across restarts, unlike the page's access token.</summary>
internal sealed class IngestToken(TreadData data)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private volatile string? token;

    public async Task<string> GetAsync(CancellationToken cancellationToken = default)
    {
        if (token is { } known) return known;
        await gate.WaitAsync(cancellationToken);
        try
        {
            token = await data.GetValueAsync<string>(SettingKeys.IngestToken, cancellationToken);
            if (string.IsNullOrEmpty(token))
            {
                token = NewToken();
                await data.SetValueAsync(SettingKeys.IngestToken, token, cancellationToken);
            }
            return token;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>Makes a new token; the old one stops working at once.</summary>
    public async Task<string> RenewAsync(CancellationToken cancellationToken = default)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var fresh = NewToken();
            await data.SetValueAsync(SettingKeys.IngestToken, fresh, cancellationToken);
            token = fresh;
            return fresh;
        }
        finally
        {
            gate.Release();
        }
    }

    // 192 bits in 32 characters that need no escaping in a header or a Shortcut's text field.
    private static string NewToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(24));

    /// <summary>Whether the request carries the token.</summary>
    public async Task<bool> AcceptsAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        const string scheme = "Bearer ";
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return false;
        return Access.Same(header[scheme.Length..].Trim(), await GetAsync(cancellationToken));
    }

    /// <summary>The address a phone on the network sends canonical batches to: this Mac's address on the local
    /// network when the port listens on all of them.</summary>
    public static string Url(Uri lan)
    {
        var host = lan.Host is "0.0.0.0" or "[::]" ? LocalNetworkAddress() ?? "localhost" : lan.Host;
        return $"http://{host}:{lan.Port}{IngestApi.SamplesPath}";
    }

    private static string? LocalNetworkAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
            // Wi-Fi and Ethernet are en0, en1, ... on a Mac; VPNs and bridges come after.
            .OrderBy(n => n.Name.StartsWith("en", StringComparison.Ordinal) ? 0 : 1).ThenBy(n => n.Name, StringComparer.Ordinal)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254.", StringComparison.Ordinal))
            ?.ToString();
}
