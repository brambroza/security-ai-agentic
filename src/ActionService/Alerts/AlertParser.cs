using System.Text.Json;
using ActionService.Domain;

namespace ActionService.Alerts;

/// <summary>แปลง payload จาก Wazuh integration และ Zabbix webhook ให้เป็น <see cref="Alert"/></summary>
public static class AlertParser
{
    public static Alert Parse(string source, JsonElement json) => source.ToLowerInvariant() switch
    {
        "wazuh" => FromWazuh(json),
        "zabbix" => FromZabbix(json),
        _ => throw new ArgumentException($"source '{source}' ไม่รองรับ")
    };

    static Alert FromWazuh(JsonElement j)
    {
        var rule = j.Obj("rule");
        var agent = j.Obj("agent");
        var data = j.Obj("data");

        var ruleId = int.TryParse(rule?.Str("id"), out var rid) ? rid : (int?)null;
        var level = rule?.Int("level") ?? 0;
        var desc = rule?.Str("description") ?? "";
        var groups = rule?.Arr("groups") ?? [];
        var agentName = agent?.Str("name");
        var srcIp = data?.Str("srcip") ?? data?.Str("src_ip");
        var dstIp = data?.Str("dstip") ?? data?.Str("dst_ip");
        var reference = j.Str("id") ?? $"{j.Str("timestamp")}:{ruleId}:{agent?.Str("id")}";

        var summary = $"{desc} (rule {ruleId}, level {level})"
                      + (agentName is null ? "" : $" ที่ {agentName}")
                      + (srcIp is null ? "" : $" จาก {srcIp}")
                      + (dstIp is null ? "" : $" ไป {dstIp}");

        return new Alert("wazuh", reference, ruleId, level, groups, desc,
            agent?.Str("id"), agentName, agent?.Str("ip"), srcIp, dstIp, null, false, summary);
    }

    static Alert FromZabbix(JsonElement j)
    {
        var severity = j.Str("severity") ?? "";
        var level = severity.ToLowerInvariant() switch
        {
            "disaster" => 13,
            "high" => 10,
            "average" => 7,
            "warning" => 5,
            "information" => 3,
            _ => 0
        };
        var trigger = j.Str("trigger") ?? "";
        var host = j.Str("host");
        var resolved = string.Equals(j.Str("status"), "RESOLVED", StringComparison.OrdinalIgnoreCase);
        var value = j.Str("value");

        var summary = $"{trigger} ที่ {host} (severity {severity})" + (value is null ? "" : $" ค่า {value}");
        return new Alert("zabbix", j.Str("event_id") ?? Guid.NewGuid().ToString(), null, level, ["zabbix"],
            trigger, null, host, null, null, null, host, resolved, summary);
    }
}

internal static class JsonExt
{
    public static JsonElement? Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object
            ? v : null;

    public static string? Str(this JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        return v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            _ => null
        };
    }

    public static string? Str(this JsonElement? e, string name) => e?.Str(name);

    public static int? Int(this JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i)) return i;
        return v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out var s) ? s : null;
    }

    public static string[] Arr(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray()
            : [];
}
