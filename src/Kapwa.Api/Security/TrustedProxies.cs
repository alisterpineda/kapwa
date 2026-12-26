using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;

using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

using IPNetwork = System.Net.IPNetwork;

namespace Kapwa.Api.Security;

// The proxies in front of Kapwa whose forwarded scheme and client address it takes, from ReverseProxy:TrustedProxies:
// addresses and ranges such as 172.18.0.0/16, separated by commas or whitespace.
public static partial class TrustedProxies
{
    public const string Setting = "ReverseProxy:TrustedProxies";

    // Reads ReverseProxy:TrustedProxies, refusing an entry that is neither an address nor a range.
    public static IServiceCollection AddTrustedProxies(this IServiceCollection services, IConfiguration configuration)
    {
        (List<IPAddress> addresses, List<IPNetwork> ranges, List<string> unreadable) = Parse(configuration[Setting]);
        if (unreadable.Count > 0)
        {
            throw new InvalidOperationException(string.Join(
                " ",
                unreadable.Select(entry =>
                    $"{Setting} has `{entry}`, which is neither an IP address nor a range such as 172.18.0.0/16.")));
        }

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            // The proxy must keep Host as the client sent it: only the scheme and the client address are taken.
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;

            // Naming proxies replaces the framework's default trust of loopback, so a proxy on loopback is listed too.
            if (addresses.Count > 0 || ranges.Count > 0)
            {
                options.KnownProxies.Clear();
                options.KnownIPNetworks.Clear();
                foreach (IPAddress address in addresses)
                {
                    options.KnownProxies.Add(address);
                }

                foreach (IPNetwork range in ranges)
                {
                    options.KnownIPNetworks.Add(range);
                }
            }
        });

        services.AddSingleton<UntrustedProxyLog>();

        return services;
    }

    // Takes the scheme and client address a trusted proxy forwards, so everything after it sees the client's own.
    public static WebApplication UseTrustedProxies(this WebApplication app)
    {
        // The framework's own variable makes its startup filter run the middleware ahead of this pipeline, and a
        // second pass would consume a second X-Forwarded-For value, taking the client's own as its address.
        if (string.Equals(app.Configuration["ForwardedHeaders_Enabled"], "true", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(app.Configuration[Setting]))
            {
                LogTrustsAnySender(app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TrustedProxies).FullName!));
            }
        }
        else
        {
            app.UseForwardedHeaders();
        }

        // A request that still holds the forwarded headers came from a peer the middleware did not trust.
        app.Use(async (context, next) =>
        {
            IPAddress? peer = context.Connection.RemoteIpAddress;
            IHeaderDictionary headers = context.Request.Headers;
            bool forwardedHeadersLeftAlone =
                (headers.ContainsKey("X-Forwarded-For") || headers.ContainsKey("X-Forwarded-Proto"))
                && !headers.ContainsKey("X-Original-For") && !headers.ContainsKey("X-Original-Proto");
            if (peer is not null && forwardedHeadersLeftAlone
                && !IsTrusted(context.RequestServices.GetRequiredService<IOptions<ForwardedHeadersOptions>>().Value, peer))
            {
                context.RequestServices.GetRequiredService<UntrustedProxyLog>().Warn(peer);
            }

            await next(context);
        });

        return app;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "ASPNETCORE_FORWARDEDHEADERS_ENABLED is set, so Kapwa trusts forwarded headers from any sender. Set ReverseProxy:TrustedProxies to your proxy's address instead.")]
    private static partial void LogTrustsAnySender(ILogger logger);

    // An IPv4-mapped IPv6 address as the IPv4 address it stands for, and any other address as it is.
    internal static IPAddress InIPv4Form(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    // The network of this prefix that an address is in. IPNetwork refuses an address with bits set past the prefix, so
    // they are cleared here.
    internal static IPNetwork NetworkOf(IPAddress address, int prefix)
    {
        byte[] bytes = address.GetAddressBytes();
        for (int bit = prefix; bit < bytes.Length * 8; bit++)
        {
            bytes[bit / 8] &= (byte)~(0x80 >> (bit % 8));
        }

        return new IPNetwork(new IPAddress(bytes), prefix);
    }

    // Reads the lists the middleware reads: with both empty everyone is trusted.
    private static bool IsTrusted(ForwardedHeadersOptions options, IPAddress peer)
    {
        if (options.KnownProxies.Count == 0 && options.KnownIPNetworks.Count == 0)
        {
            return true;
        }

        peer = InIPv4Form(peer);
        return options.KnownProxies.Any(proxy => proxy.Equals(peer))
            || options.KnownIPNetworks.Any(range => range.Contains(peer));
    }

    // Splits the setting into its addresses, its ranges and the entries that are neither.
    private static (List<IPAddress> Addresses, List<IPNetwork> Ranges, List<string> Unreadable) Parse(string? value)
    {
        List<IPAddress> addresses = [];
        List<IPNetwork> ranges = [];
        List<string> unreadable = [];

        string[] entries = (value ?? "").Split([',', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string entry in entries)
        {
            if (TryParseRange(entry, out IPNetwork range))
            {
                ranges.Add(range);
            }
            else if (!entry.Contains('/') && TryParseAddress(entry, out IPAddress? address))
            {
                // The middleware compares a peer in IPv4 form with the address as listed, so a listed
                // IPv4-mapped address is kept in IPv4 form too.
                addresses.Add(InIPv4Form(address));
            }
            else
            {
                unreadable.Add(entry);
            }
        }

        return (addresses, ranges, unreadable);
    }

    // IPAddress.TryParse takes shorthand such as 172.18, as 172.0.0.18, and reads 010 as octal, so an IPv4 entry must
    // be written the way the address it parses to is.
    private static bool TryParseAddress(string text, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IPAddress? address)
    {
        if (IPAddress.TryParse(text, out IPAddress? parsed) && (text.Contains(':') || parsed.ToString() == text))
        {
            address = parsed;
            return true;
        }

        address = null;
        return false;
    }

    private static bool TryParseRange(string text, out IPNetwork range)
    {
        range = default;
        int slash = text.IndexOf('/');
        if (slash < 0 || !TryParseAddress(text[..slash], out IPAddress? address))
        {
            return false;
        }

        string prefixText = text[(slash + 1)..];
        int bits = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefixText.Length == 0 || !prefixText.All(char.IsAsciiDigit)
            || !int.TryParse(prefixText, out int prefix) || prefix > bits)
        {
            return false;
        }

        range = NetworkOf(address, prefix);
        return true;
    }
}

// The peers already warned about, so a proxy Kapwa does not trust is named once, and a burst of callers cannot
// grow the list without bound.
public sealed partial class UntrustedProxyLog(ILogger<UntrustedProxyLog> logger)
{
    private const int Capacity = 100;

    private readonly ConcurrentDictionary<IPAddress, byte> warned = new();

    // Warns about the peer the first time, naming it in its IPv4 form when it arrives IPv4-mapped.
    public void Warn(IPAddress peer)
    {
        IPAddress address = TrustedProxies.InIPv4Form(peer);
        if (warned.Count < Capacity && warned.TryAdd(address, 0))
        {
            LogUntrustedProxy(address.ToString());
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "A request came through a proxy at {Address} that Kapwa does not trust, so Kapwa ignored its X-Forwarded headers. If that is your reverse proxy, add {Address} to ReverseProxy:TrustedProxies.")]
    private partial void LogUntrustedProxy(string address);
}
