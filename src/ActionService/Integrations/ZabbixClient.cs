using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ActionService.Integrations;

public sealed class ZabbixOptions
{
    /// <summary>เช่น http://10.0.0.21/api_jsonrpc.php</summary>
    public string BaseUrl { get; set; } = "";
    /// <summary>API token (Zabbix 6.4 ขึ้นไปรองรับ Authorization: Bearer)</summary>
    public string Token { get; set; } = "";
}

/// <summary>Zabbix JSON-RPC: นับปัญหาที่ยังเปิดอยู่ ใช้ประเมินผลกระทบและตรวจผลหลังทำ action</summary>
public sealed class ZabbixClient(HttpClient http, ZabbixOptions opt)
{
    public async Task<int> OpenProblemCountAsync(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrEmpty(opt.BaseUrl)) return 0;
        var hosts = await CallAsync("host.get", new { output = new[] { "hostid" }, filter = new { host = new[] { host } } });
        if (hosts.GetArrayLength() == 0)
            hosts = await CallAsync("host.get", new { output = new[] { "hostid" }, filter = new { name = new[] { host } } });
        if (hosts.GetArrayLength() == 0) return 0;

        var id = hosts[0].GetProperty("hostid").GetString();
        var count = await CallAsync("problem.get", new { hostids = new[] { id }, severities = new[] { 3, 4, 5 }, countOutput = true });
        return int.TryParse(count.ToString(), out var n) ? n : 0;
    }

    /// <summary>
    /// รอให้ระบบนิ่งตามเวลาที่กำหนด แล้วตรวจว่าทุก host ใน checks ไม่มีปัญหาระดับ Average ขึ้นไป
    /// รูปแบบ check: "zabbix:ERP-01"
    /// </summary>
    public async Task<bool> AllHealthyAsync(IEnumerable<string> checks, TimeSpan wait, CancellationToken ct = default)
    {
        var hosts = checks.Select(c => c.StartsWith("zabbix:", StringComparison.OrdinalIgnoreCase) ? c[7..] : c).ToArray();
        if (hosts.Length == 0) return true;
        await Task.Delay(wait, ct);
        foreach (var h in hosts)
            if (await OpenProblemCountAsync(h) > 0) return false;
        return true;
    }

    async Task<JsonElement> CallAsync(string method, object @params)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, opt.BaseUrl)
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", method, @params, id = 1 })
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", opt.Token);
        using var res = await http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadFromJsonAsync<JsonElement>();
        if (json.TryGetProperty("error", out var err))
            throw new InvalidOperationException($"Zabbix {method}: {err.GetRawText()}");
        return json.GetProperty("result").Clone();
    }
}
