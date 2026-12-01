using System.Text.Json;
using ActionService.Domain;
using ActionService.Integrations;

namespace ActionService.Services;

/// <summary>
/// สร้างข้อความแจ้งผลกระทบ ข้อเท็จจริงมาจาก NetBox และ Zabbix เท่านั้น
/// LLM ทำแค่เรียบเรียง ถ้า LLM ใช้ไม่ได้ จะใช้ template แทน
/// </summary>
public sealed class ImpactBuilder(NetBoxClient netbox, ZabbixClient zabbix, LlmClient llm, ILogger<ImpactBuilder> log)
{
    const string Prompt = """
        คุณเขียนข้อความแจ้งผลกระทบให้เจ้าของโรงงานที่ไม่ใช่สาย IT
        ใช้เฉพาะข้อมูลใน FACTS ห้ามเดาหรือเพิ่มตัวเลข ถ้าไม่มีข้อมูลให้เขียนว่า "ไม่ทราบ"
        ตอบ 3 บรรทัดสั้นๆ: (1) จะทำอะไร (2) ใครหรือระบบไหนได้รับผลกระทบ (3) ย้อนกลับได้หรือไม่
        FACTS:
        """;

    public async Task<Impact> BuildAsync(ActionPlan plan, Alert alert)
    {
        Asset? asset = null;
        string[] dependents = [];
        var open = 0;
        try
        {
            asset = await netbox.FindAsync(plan.LookupKey);
            if (asset is not null) dependents = await netbox.GetDependentsAsync(asset.Name);
        }
        catch (Exception ex) { log.LogWarning(ex, "NetBox lookup failed for {Key}", plan.LookupKey); }

        try { open = await zabbix.OpenProblemCountAsync(asset?.Name ?? alert.Host ?? alert.AgentName); }
        catch (Exception ex) { log.LogWarning(ex, "Zabbix lookup failed"); }

        var facts = new ImpactFacts(
            Action: plan.Action,
            Target: plan.Title,
            AssetName: asset?.Name,
            Criticality: asset?.Criticality,
            UsersAffected: asset?.UsersCount,
            BusinessServices: asset?.BusinessServices ?? [],
            Dependents: dependents,
            Owner: asset?.Owner,
            OpenProblems: open,
            Reversible: plan.Reversible,
            Evidence: alert.Summary);

        // บล็อก IP ภายนอกและแก้ policy ไม่ต้องหาในทะเบียน
        var unknown = asset is null && plan.Action is not ("block_external_ip" or "change_fw_policy");

        string text;
        if (llm.Enabled)
        {
            try { text = await llm.CompleteAsync(Prompt + JsonSerializer.Serialize(facts)); }
            catch (Exception ex)
            {
                log.LogWarning(ex, "LLM unavailable, using template");
                text = ImpactTemplate.Render(facts);
            }
        }
        else text = ImpactTemplate.Render(facts);

        if (unknown) text += "\nคำเตือน: ไม่พบเครื่องนี้ในทะเบียน NetBox จึงประเมินผลกระทบไม่ได้";
        return new Impact(facts, text, unknown);
    }
}

public static class ImpactTemplate
{
    static readonly Dictionary<string, string> Verbs = new()
    {
        ["block_external_ip"] = "บล็อก IP ภายนอก",
        ["block_internal_ip"] = "บล็อก IP ภายใน",
        ["isolate_host"] = "ตัดเครื่องออกจาก network",
        ["restart_service"] = "restart service",
        ["change_fw_policy"] = "แก้ firewall policy"
    };

    public static string Render(ImpactFacts f)
    {
        var verb = Verbs.GetValueOrDefault(f.Action, f.Action);
        var who = new List<string>();
        if (f.UsersAffected is { } u) who.Add($"ผู้ใช้ประมาณ {u} คน");
        if (f.BusinessServices.Length > 0) who.Add($"ระบบ {string.Join(", ", f.BusinessServices)}");
        if (f.Dependents.Length > 0) who.Add($"เครื่องที่พึ่งพา {string.Join(", ", f.Dependents)}");

        var line2 = f.Action == "block_external_ip"
            ? "ผลกระทบ: ไม่กระทบผู้ใช้ภายใน"
            : who.Count > 0 ? $"ผลกระทบ: {string.Join(" / ", who)}" : "ผลกระทบ: ไม่ทราบ";
        if (f.Criticality is not null) line2 += $" (ความสำคัญ {f.Criticality})";

        return string.Join('\n',
            $"จะ{verb}: {f.Target}",
            line2,
            f.Reversible ? "ย้อนกลับได้ด้วยปุ่ม Rollback" : "ย้อนกลับไม่ได้",
            $"หลักฐาน: {f.Evidence}");
    }
}
