using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ActionService.Services;

/// <summary>PBKDF2-SHA256 รูปแบบ: pbkdf2$iterations$saltBase64$hashBase64</summary>
public static class PinHasher
{
    const int Iterations = 210_000;

    public static string Hash(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(hash)}";
    }

    public static bool Verify(string pin, string? stored)
    {
        if (string.IsNullOrEmpty(stored) || string.IsNullOrEmpty(pin)) return false;
        var parts = stored.Split('$');
        if (parts.Length != 4 || parts[0] != "pbkdf2" || !int.TryParse(parts[1], out var iter)) return false;
        var salt = Convert.FromBase64String(parts[2]);
        var expected = Convert.FromBase64String(parts[3]);
        var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iter, HashAlgorithmName.SHA256, expected.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }
}

/// <summary>ล็อกผู้อนุมัติที่ใส่ PIN ผิดติดกัน 5 ครั้ง เป็นเวลา 15 นาที</summary>
public sealed class PinGuard(TimeProvider clock)
{
    const int MaxFailures = 5;
    static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    readonly ConcurrentDictionary<string, (int Failures, DateTimeOffset Until)> _state = new();

    public bool IsLocked(string user) =>
        _state.TryGetValue(user, out var s) && s.Failures >= MaxFailures && s.Until > clock.GetUtcNow();

    public bool Check(string user, string? pin, string? hash)
    {
        if (IsLocked(user)) return false;
        if (PinHasher.Verify(pin ?? "", hash)) { _state.TryRemove(user, out _); return true; }
        _state.AddOrUpdate(user, _ => (1, clock.GetUtcNow() + LockFor),
            (_, s) => (s.Until <= clock.GetUtcNow() && s.Failures >= MaxFailures ? 1 : s.Failures + 1, clock.GetUtcNow() + LockFor));
        return false;
    }
}
