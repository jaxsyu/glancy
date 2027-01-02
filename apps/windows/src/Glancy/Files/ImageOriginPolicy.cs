using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Glancy.Files;

// Parsing is pure. No DNS, system proxy or network discovery is needed while
// preparing the document, collecting alt text or reading with images off.
internal static class ImageOriginPolicy
{
    internal static Uri? Parse(string raw)
    {
        if (raw.Length > 8192 || Encoding.UTF8.GetByteCount(raw) > 8192 ||
            !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            raw.Any(c => char.IsControl(c) || c == '\\') ||
            DocumentLink.Parse("", raw).Kind != LinkKind.Web) return null;
        var address = new Uri(raw.Split('#')[0], UriKind.Absolute);
        if (address.Port < 1) return null;
        var authority = raw[8..].Split('/', '?', '#')[0];
        var host = address.IdnHost;
        // Uri may canonicalize octal, hex, short numeric IPv4 and zone ids.
        // A literal must have been written as an ordinary address.
        if (IPAddress.TryParse(host, out var ip))
        {
            var spelling = ip.AddressFamily == AddressFamily.InterNetworkV6
                ? authority[..(authority.IndexOf(']') + 1)] : authority.Split(':')[0];
            if (ip.AddressFamily == AddressFamily.InterNetwork && spelling != ip.ToString() ||
                ip.AddressFamily == AddressFamily.InterNetworkV6 && !spelling.StartsWith('[') ||
                !Public(ip)) return null;
        }
        else
        {
            var labels = host.Split('.');
            if (host.Length > 253 || labels.Length < 2 || !labels[^1].Any(char.IsAsciiLetter) ||
                labels[^1].ToLowerInvariant() is "local" or "localhost" or "localdomain" or "internal"
                    or "home" or "lan" or "corp" or "invalid" or "onion" or "arpa" or "test" or "example" or "alt" ||
                labels.Any(label => label.Length is < 1 or > 63 || label[0] == '-' || label[^1] == '-' ||
                    label.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))) return null;
        }
        return address;
    }

    internal static Uri? Redirect(Uri from, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 8192 || target.StartsWith('#') ||
            target.Any(c => c == '\\' || char.IsControl(c)) || target.Trim() != target) return null;
        if (target.StartsWith("//", StringComparison.Ordinal)) return Parse("https:" + target);
        if (target.StartsWith("https:", StringComparison.OrdinalIgnoreCase)) return Parse(target);
        if (target.Split('/', '?', '#')[0].Contains(':')) return null;
        return Uri.TryCreate(from, target, out var next) ? Parse(next.AbsoluteUri) : null;
    }

    // Restrict origins to global unicast, excluding special-purpose blocks
    // including transition, mapped, documentation and benchmark addresses.
    internal static bool Public(IPAddress address)
    {
        Span<byte> b = stackalloc byte[16];
        if (!address.TryWriteBytes(b, out var length)) return false;
        if (length == 4)
            return (b[0], b[1], b[2]) is not ((0 or 10 or 127 or >= 224, _, _) or
                (100, >= 64 and <= 127, _) or (169, 254, _) or (172, >= 16 and <= 31, _) or
                (192, 0, 0 or 2) or (192, 31, 196) or (192, 52, 193) or (192, 88, 99) or
                (192, 168, _) or (192, 175, 48) or (198, 18 or 19, _) or (198, 51, 100) or (203, 0, 113));
        return length == 16 && address.ScopeId == 0 && (b[0] & 0xe0) == 0x20 &&
            (b[0], b[1], b[2], b[3]) is not ((0x20, 1, 0 or 1, _) or (0x20, 1, 0x0d, 0xb8) or
                (0x20, 2, _, _) or (0x26, 0x20, 0, 0x4f) or (0x3f, 0xff, <= 0x0f, _));
    }

    // Transparent DNS proxies may map every answer into the benchmark
    // range. Limit this exception to fixed public content hosts on TLS 443.
    // Neither the authority nor a numeric endpoint can be chosen by the
    // document here. The transport still pins the peer and verifies SNI.
    internal static bool Allowed(Uri origin, IPAddress[] addresses, IEnumerable<IPAddress> local)
    {
        if (origin.Scheme == "https" && origin.Port == 443 &&
            origin.IdnHost is "raw.githubusercontent.com" or "user-images.githubusercontent.com" or
                "private-user-images.githubusercontent.com" or "avatars.githubusercontent.com" &&
            addresses.Length is > 0 and <= 64 &&
            addresses.All(ip => ip.GetAddressBytes() is [198, 18 or 19, _, _]))
            return !local.Any(ip => addresses.Contains(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip));
        return Allowed(addresses, local);
    }

    internal static bool Allowed(IPAddress[] addresses, IEnumerable<IPAddress> local)
    {
        if (addresses.Length is 0 or > 64 || !addresses.All(Public)) return false;
        var offered = new HashSet<IPAddress>(addresses);
        return !local.Any(address => offered.Contains(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address));
    }
}
