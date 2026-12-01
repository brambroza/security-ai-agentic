using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ActionService.Integrations;

public sealed class WazuhOptions
{
    public string BaseUrl { get; set; } = "";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>ชื่อ command ใน ossec.conf ของ manager</summary>
    public string IsolateCommand { get; set; } = "isolate-host";
    public string UnisolateCommand { get; set; } = "unisolate-host";
    public string RestartServiceCommand { get; set; } = "restart-service";
}

/// <summary>Wazuh server API: สั่ง active response ไปที่ agent</summary>
public sealed class WazuhClient(HttpClient http, WazuhOptions opt)
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static string? _jwt;
    static DateTime _exp;

    async Task<string> TokenAsync()
    {
        if (_jwt is not null && DateTime.UtcNow < _exp) return _jwt;
        await Gate.WaitAsync();
        try
        {
            if (_jwt is not null && DateTime.UtcNow < _exp) return _jwt;
            using var req = new HttpRequestMessage(HttpMethod.Post, "/security/user/authenticate");
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{opt.User}:{opt.Password}")));
            using var res = await http.SendAsync(req);
            res.EnsureSuccessStatusCode();
            var json = await res.Content.ReadFromJsonAsync<JsonElement>();
            _jwt = json.GetProperty("data").GetProperty("token").GetString();
            _exp = DateTime.UtcNow.AddMinutes(12);   // token อายุ 15 นาทีโดย default
            return _jwt!;
        }
        finally { Gate.Release(); }
    }

    /// <summary>
    /// target เป็น agent id (ตัวเลข) ใช้ได้เลย ถ้าเป็นชื่อเครื่อง (จาก Zabbix) หรือ IP (จาก FortiGate) จะค้นหา id ให้
    /// </summary>
    public async Task<string> ResolveAgentIdAsync(string target)
    {
        if (target.All(char.IsDigit)) return target;
        var filter = System.Net.IPAddress.TryParse(target, out _) ? "ip" : "name";
        using var req = new HttpRequestMessage(HttpMethod.Get,
            $"/agents?{filter}={Uri.EscapeDataString(target)}&select=id");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync());
        using var res = await http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        var items = json.GetProperty("data").GetProperty("affected_items");
        return items.GetArrayLength() > 0
            ? items[0].GetProperty("id").GetString()!
            : throw new InvalidOperationException($"ไม่พบ Wazuh agent ชื่อ {target}");
    }

    /// <summary>
    /// command ต้องตรงกับ &lt;command&gt;&lt;name&gt; ใน ossec.conf ของ manager
    /// ตรวจรูปแบบ body กับ docs ของเวอร์ชันที่ใช้ (4.x)
    /// </summary>
    public async Task<object> RunActiveResponseAsync(string agentId, string command, params string[] arguments)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put,
            $"/active-response?agents_list={Uri.EscapeDataString(agentId)}")
        {
            Content = JsonContent.Create(new { command, arguments })
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await TokenAsync());
        using var res = await http.SendAsync(req);
        var body = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
            throw new HttpRequestException($"Wazuh active-response: HTTP {(int)res.StatusCode} {body[..Math.Min(body.Length, 300)]}");

        // Wazuh ตอบ 200 แม้บาง agent ล้มเหลว ต้องดู failed_items
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("data", out var data) &&
            data.TryGetProperty("total_failed_items", out var failed) && failed.GetInt32() > 0)
            throw new InvalidOperationException($"Wazuh active-response ล้มเหลวที่ agent {agentId}: {data.GetProperty("failed_items").GetRawText()}");

        return new { agentId, command };
    }
}
