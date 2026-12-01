using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ActionService.Domain;

namespace ActionService.Integrations;

public sealed class NetBoxOptions
{
    public string BaseUrl { get; set; } = "";
    public string Token { get; set; } = "";
}

/// <summary>
/// อ่านทะเบียนอุปกรณ์จาก NetBox ใช้ custom fields:
/// criticality (text/select), users_count (integer), business_services (text คั่นด้วย comma),
/// owner (text), depends_on (text: ชื่อเครื่องที่พึ่งพา คั่นด้วย comma)
/// </summary>
public sealed class NetBoxClient(HttpClient http)
{
    public async Task<Asset?> FindAsync(string key)
    {
        JsonElement? device = null;
        if (IPAddress.TryParse(key, out _))
        {
            var ips = await GetAsync($"/api/ipam/ip-addresses/?address={Uri.EscapeDataString(key)}");
            var first = First(ips);
            if (first is { } ip && ip.TryGetProperty("assigned_object", out var ao) && ao.ValueKind == JsonValueKind.Object
                && ao.TryGetProperty("device", out var dev) && dev.ValueKind == JsonValueKind.Object)
                device = await GetAsync($"/api/dcim/devices/{dev.GetProperty("id").GetInt32()}/");
        }
        else
        {
            device = First(await GetAsync($"/api/dcim/devices/?name={Uri.EscapeDataString(key)}"));
        }
        return device is { } d ? Map(d) : null;
    }

    public async Task<string[]> GetDependentsAsync(string deviceName)
    {
        var list = await GetAsync($"/api/dcim/devices/?cf_depends_on__ic={Uri.EscapeDataString(deviceName)}&limit=50");
        return list.TryGetProperty("results", out var r)
            ? r.EnumerateArray().Select(x => x.GetProperty("name").GetString() ?? "").Where(n => n != "").ToArray()
            : [];
    }

    static Asset Map(JsonElement d)
    {
        var cf = d.TryGetProperty("custom_fields", out var c) ? c : default;
        string? S(string n) => cf.ValueKind == JsonValueKind.Object && cf.TryGetProperty(n, out var v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Number => v.GetRawText(),
                JsonValueKind.Object when v.TryGetProperty("label", out var l) => l.GetString(),
                JsonValueKind.Array => string.Join(",", v.EnumerateArray().Select(x => x.ToString())),
                _ => null
            }
            : null;

        return new Asset(
            d.GetProperty("id").GetInt32(),
            d.GetProperty("name").GetString() ?? "",
            S("criticality"),
            int.TryParse(S("users_count"), out var u) ? u : null,
            (S("business_services") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            S("owner"));
    }

    async Task<JsonElement> GetAsync(string path)
    {
        using var res = await http.GetAsync(path);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    static JsonElement? First(JsonElement list) =>
        list.TryGetProperty("results", out var r) && r.GetArrayLength() > 0 ? r[0] : null;
}
