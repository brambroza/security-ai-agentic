using System.Text.Json;
using ActionService.Data;
using ActionService.Domain;
using ActionService.Integrations;
using ActionService.Policy;

namespace ActionService.Services;

/// <summary>
/// ทำ action จริง: snapshot → ทำ → ตรวจผล → rollback ถ้าไม่ผ่าน
/// action ที่ไม่อยู่ใน switch จะไม่ถูกทำ (allowlist)
/// </summary>
public sealed class ActionRunner(
    RequestStore store, FortiGateClient fgt, WazuhClient wazuh, WazuhOptions wazuhOpt,
    ZabbixClient zabbix, ActionPolicy policy, ILogger<ActionRunner> log)
{
    public async Task<(bool Ok, string Message)> ExecuteAsync(Guid id, string actor, CancellationToken ct = default)
    {
        var r = await store.GetAsync(id);
        if (r is null) return (false, "ไม่พบรายการ");
        if (r.Status != Status.Approved) return (false, $"สถานะ {r.Status} ทำต่อไม่ได้");

        await store.MarkAsync(r.Id, Status.Running, actor);
        try
        {
            if (r.Action == "change_fw_policy")
                await store.SaveSnapshotAsync(r.Id, await fgt.GetPolicyJsonAsync(r.Target));

            object result = r.Action switch
            {
                "block_external_ip" or "block_internal_ip" => await fgt.BlockIpAsync(r.Target),
                "isolate_host" => await wazuh.RunActiveResponseAsync(
                    await wazuh.ResolveAgentIdAsync(r.Target), wazuhOpt.IsolateCommand),
                "restart_service" => await wazuh.RunActiveResponseAsync(
                    await wazuh.ResolveAgentIdAsync(r.Target), wazuhOpt.RestartServiceCommand,
                    r.Params.GetValueOrDefault("service") ?? throw new InvalidOperationException("ไม่ระบุ service")),
                "change_fw_policy" => await fgt.UpdatePolicyAsync(r.Target,
                    r.Params.GetValueOrDefault("changes") ?? throw new InvalidOperationException("ไม่ระบุ changes")),
                _ => throw new InvalidOperationException($"action {r.Action} ไม่อยู่ใน allowlist")
            };
            await store.AuditAsync(r.Id, actor, "executed", result);

            if (r.TtlHours is { } h && r.Action is "block_external_ip" or "block_internal_ip")
                await store.AddBlockTtlAsync(r.Target, r.Id, h);

            if (r.VerifyChecks.Length > 0)
            {
                var wait = TimeSpan.FromSeconds(policy.Defaults.VerifyWaitSeconds);
                if (!await zabbix.AllHealthyAsync(r.VerifyChecks, wait, ct))
                {
                    log.LogWarning("verify failed for {Id}, rolling back", r.Id);
                    await RollbackAsync(r.Id, "system:verify-failed");
                    return (false, $"ตรวจผลไม่ผ่าน ({string.Join(", ", r.VerifyChecks)}) ระบบย้อนกลับให้แล้ว");
                }
                await store.AuditAsync(r.Id, "system", "verified", new { checks = r.VerifyChecks });
            }

            await store.MarkAsync(r.Id, Status.Done, actor, result);
            return (true, SuccessText(r));
        }
        catch (Exception ex)
        {
            log.LogError(ex, "action {Id} failed", r.Id);
            await store.MarkAsync(r.Id, Status.Failed, actor, new { error = ex.Message });
            return (false, ex.Message);
        }
    }

    public async Task<(bool Ok, string Message)> RollbackAsync(Guid id, string actor)
    {
        var r = await store.GetAsync(id);
        if (r is null) return (false, "ไม่พบรายการ");
        if (!r.Reversible) return (false, "action นี้ย้อนกลับไม่ได้");
        if (r.Status is not (Status.Done or Status.Running or Status.Failed))
            return (false, $"สถานะ {r.Status} ย้อนกลับไม่ได้");

        try
        {
            switch (r.Action)
            {
                case "block_external_ip" or "block_internal_ip":
                    await fgt.UnblockIpAsync(r.Target);
                    await store.RemoveBlockTtlAsync(r.Target);
                    break;
                case "isolate_host":
                    await wazuh.RunActiveResponseAsync(
                        await wazuh.ResolveAgentIdAsync(r.Target), wazuhOpt.UnisolateCommand);
                    break;
                case "change_fw_policy":
                    if (r.SnapshotJson is null) return (false, "ไม่มี snapshot ให้ย้อนกลับ");
                    await fgt.RestorePolicyAsync(r.Target, r.SnapshotJson);
                    break;
                default:
                    return (false, "action นี้ไม่มีขั้นตอนย้อนกลับ");
            }
            await store.MarkAsync(r.Id, Status.RolledBack, actor);
            return (true, $"ย้อนกลับแล้ว: {r.Title}");
        }
        catch (Exception ex)
        {
            log.LogError(ex, "rollback {Id} failed", r.Id);
            await store.AuditAsync(r.Id, actor, "rollback_failed", new { error = ex.Message });
            return (false, $"ย้อนกลับไม่สำเร็จ: {ex.Message}");
        }
    }

    static string SuccessText(ActionRequest r) => r.Action switch
    {
        "block_external_ip" or "block_internal_ip" =>
            $"บล็อก {r.Target} แล้ว" + (r.TtlHours is { } h ? $" ปลดเองใน {h} ชั่วโมง" : ""),
        "isolate_host" => $"ตัด {r.Title} ออกจาก network แล้ว",
        "restart_service" => $"restart {r.Params.GetValueOrDefault("service")} แล้ว",
        "change_fw_policy" => $"แก้ policy {r.Target} แล้ว ตรวจผลผ่าน",
        _ => "สำเร็จ"
    };
}
