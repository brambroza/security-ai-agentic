using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ActionService.Integrations;

public sealed class LineOptions
{
    public string ChannelSecret { get; set; } = "";
    public string AccessToken { get; set; } = "";
    /// <summary>group หรือ user ที่รับแจ้งเตือน</summary>
    public string To { get; set; } = "";
    /// <summary>Channel ID ของ LINE Login ที่ใช้กับ LIFF (ใช้ verify ID token)</summary>
    public string LoginChannelId { get; set; } = "";
    public string LiffId { get; set; } = "";
    public string PublicBaseUrl { get; set; } = "";
}

/// <summary>LINE Messaging API: push, reply, ตรวจลายเซ็น และ verify ID token ของ LIFF</summary>
public sealed class LineClient(HttpClient http, LineOptions opt)
{
    public static bool VerifySignature(byte[] body, string? signature, string channelSecret)
    {
        if (string.IsNullOrEmpty(signature) || string.IsNullOrEmpty(channelSecret)) return false;
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(channelSecret));
        var expected = Convert.ToBase64String(h.ComputeHash(body));
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(signature));
    }

    public bool VerifySignature(byte[] body, string? signature) => VerifySignature(body, signature, opt.ChannelSecret);

    public async Task PushAsync(params object[] messages)
    {
        if (string.IsNullOrEmpty(opt.To)) return;
        using var res = await http.PostAsJsonAsync("https://api.line.me/v2/bot/message/push",
            new { to = opt.To, messages });
        res.EnsureSuccessStatusCode();
    }

    public Task PushTextAsync(string text) => PushAsync(new { type = "text", text });

    public async Task ReplyTextAsync(string replyToken, string text)
    {
        using var res = await http.PostAsJsonAsync("https://api.line.me/v2/bot/message/reply",
            new { replyToken, messages = new object[] { new { type = "text", text } } });
        res.EnsureSuccessStatusCode();
    }

    /// <summary>คืน LINE userId (sub) ถ้า ID token ถูกต้อง ไม่ถูกต้องคืน null</summary>
    public async Task<string?> VerifyIdTokenAsync(string idToken)
    {
        using var res = await http.PostAsync("https://api.line.me/oauth2/v2.1/verify",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["id_token"] = idToken,
                ["client_id"] = opt.LoginChannelId
            }));
        if (!res.IsSuccessStatusCode) return null;
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        return json.TryGetProperty("sub", out var sub) ? sub.GetString() : null;
    }
}

public sealed record LinePostback(string ReplyToken, string UserId, string Data);

public static class LineEvents
{
    public static List<LinePostback> ParsePostbacks(byte[] body)
    {
        var list = new List<LinePostback>();
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("events", out var events)) return list;
        foreach (var ev in events.EnumerateArray())
        {
            if (ev.GetProperty("type").GetString() != "postback") continue;
            var token = ev.TryGetProperty("replyToken", out var t) ? t.GetString() ?? "" : "";
            var user = ev.TryGetProperty("source", out var s) && s.TryGetProperty("userId", out var u)
                ? u.GetString() ?? "" : "";
            var data = ev.GetProperty("postback").GetProperty("data").GetString() ?? "";
            list.Add(new LinePostback(token, user, data));
        }
        return list;
    }
}

/// <summary>postback ส่งแค่ act + id ข้อมูลอื่นอ่านจาก DB เสมอ กันการปลอมค่า</summary>
public sealed record PostbackData(string Act, Guid Id)
{
    static readonly string[] Allowed = ["approve", "reject", "rollback"];

    public static PostbackData? Parse(string data)
    {
        string? act = null, id = null;
        foreach (var pair in data.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            if (kv.Length != 2) continue;
            if (kv[0] == "act") act = Uri.UnescapeDataString(kv[1]);
            else if (kv[0] == "id") id = Uri.UnescapeDataString(kv[1]);
        }
        return act is not null && Allowed.Contains(act) && Guid.TryParse(id, out var g) ? new PostbackData(act, g) : null;
    }

    public static string Build(string act, Guid id) => $"act={act}&id={id}";
}
