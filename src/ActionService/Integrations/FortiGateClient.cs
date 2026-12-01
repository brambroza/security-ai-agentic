using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace ActionService.Integrations;

public sealed class FortiGateOptions
{
    public string BaseUrl { get; set; } = "";
    public string Token { get; set; } = "";
    public string BlockGroup { get; set; } = "WAZUH_BLOCK";
    public string Vdom { get; set; } = "root";
}

/// <summary>
/// FortiOS REST API v2: บล็อก IP ผ่าน address group เดียว และแก้ policy พร้อม snapshot
/// ต้องใช้ API user ที่มีสิทธิ์แค่ firewall address + policy (ดู deploy/fortigate)
/// </summary>
public sealed class FortiGateClient(HttpClient http, FortiGateOptions opt)
{
    string Q => $"?vdom={Uri.EscapeDataString(opt.Vdom)}";
    static string AddrName(string ip) => $"wz-{ip}";

    public async Task<object> BlockIpAsync(string ip)
    {
        var name = AddrName(ip);
        using (var exists = await http.GetAsync($"/api/v2/cmdb/firewall/address/{Uri.EscapeDataString(name)}{Q}"))
        {
            if (exists.StatusCode == HttpStatusCode.NotFound)
            {
                var mask = ip.Contains(':') ? "/128" : " 255.255.255.255";
                await Ensure(await http.PostAsJsonAsync($"/api/v2/cmdb/firewall/address{Q}",
                    new { name, subnet = ip + mask, comment = "security-ai-agentic" }), "create address");
            }
            else await Ensure(exists, "read address");
        }

        using var member = await http.PostAsJsonAsync(
            $"/api/v2/cmdb/firewall/addrgrp/{Uri.EscapeDataString(opt.BlockGroup)}/member{Q}", new { name });
        // member ซ้ำ = บล็อกอยู่แล้ว ถือว่าสำเร็จ
        if (!member.IsSuccessStatusCode && !(await member.Content.ReadAsStringAsync()).Contains("-5"))
            await Ensure(member, "add member");
        return new { blocked = ip, group = opt.BlockGroup };
    }

    public async Task UnblockIpAsync(string ip)
    {
        using var res = await http.DeleteAsync(
            $"/api/v2/cmdb/firewall/addrgrp/{Uri.EscapeDataString(opt.BlockGroup)}/member/{Uri.EscapeDataString(AddrName(ip))}{Q}");
        if (res.StatusCode != HttpStatusCode.NotFound) await Ensure(res, "remove member");
    }

    /// <summary>คืน policy ปัจจุบันเป็น JSON string ใช้เป็น snapshot ก่อนแก้</summary>
    public async Task<string> GetPolicyJsonAsync(string policyId)
    {
        using var res = await http.GetAsync($"/api/v2/cmdb/firewall/policy/{Uri.EscapeDataString(policyId)}{Q}");
        await Ensure(res, "read policy");
        var doc = await res.Content.ReadFromJsonAsync<JsonElement>();
        return doc.GetProperty("results")[0].GetRawText();
    }

    public async Task<object> UpdatePolicyAsync(string policyId, string changesJson)
    {
        using var res = await http.PutAsync($"/api/v2/cmdb/firewall/policy/{Uri.EscapeDataString(policyId)}{Q}",
            new StringContent(changesJson, Encoding.UTF8, "application/json"));
        await Ensure(res, "update policy");
        return new { policyId };
    }

    public Task RestorePolicyAsync(string policyId, string snapshotJson) => UpdatePolicyAsync(policyId, snapshotJson);

    static async Task Ensure(HttpResponseMessage res, string what)
    {
        if (res.IsSuccessStatusCode) return;
        var body = await res.Content.ReadAsStringAsync();
        throw new HttpRequestException($"FortiGate {what}: HTTP {(int)res.StatusCode} {body[..Math.Min(body.Length, 300)]}");
    }
}
