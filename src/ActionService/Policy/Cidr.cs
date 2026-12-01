using System.Net;
using System.Net.Sockets;

namespace ActionService.Policy;

/// <summary>ตรวจ IP กับช่วง CIDR โดยไม่พึ่ง library ภายนอก</summary>
public static class Cidr
{
    static readonly string[] PrivateRanges =
    [
        "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "127.0.0.0/8",
        "169.254.0.0/16", "100.64.0.0/10", "fc00::/7", "fe80::/10", "::1/128"
    ];

    public static bool IsIp(string? value) => value is not null && IPAddress.TryParse(value, out _);

    public static bool IsPrivate(string ip) => PrivateRanges.Any(r => Contains(r, ip));

    public static bool InAny(string ip, IEnumerable<string> ranges) => ranges.Any(r => Contains(r, ip));

    public static bool Contains(string cidr, string ip)
    {
        if (!IPAddress.TryParse(ip, out var addr)) return false;
        var parts = cidr.Split('/');
        if (!IPAddress.TryParse(parts[0], out var net)) return false;
        if (addr.IsIPv4MappedToIPv6) addr = addr.MapToIPv4();
        if (net.AddressFamily != addr.AddressFamily) return false;

        var maxBits = net.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        var bits = parts.Length > 1 && int.TryParse(parts[1], out var b) ? b : maxBits;
        if (bits < 0 || bits > maxBits) return false;

        var a = addr.GetAddressBytes();
        var n = net.GetAddressBytes();
        var full = bits / 8;
        for (var i = 0; i < full; i++)
            if (a[i] != n[i]) return false;

        var rem = bits % 8;
        if (rem == 0) return true;
        var mask = (byte)(0xFF << (8 - rem));
        return (a[full] & mask) == (n[full] & mask);
    }
}
