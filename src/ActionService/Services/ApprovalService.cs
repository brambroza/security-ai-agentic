using ActionService.Data;
using ActionService.Domain;

namespace ActionService.Services;

public enum ApprovalChannel { LinePostback, Liff, Console }

public sealed record Decision(bool Ok, string Message, int HttpStatus = 200);

/// <summary>
/// กฎการอนุมัติที่ใช้ร่วมกันทุกช่องทาง
/// - ต้องเป็นผู้อนุมัติใน allowlist และมีสิทธิ์กับ action นั้น
/// - LIFF และ Console ต้องใส่ PIN เสมอ, ปุ่มใน LINE ใช้ได้เฉพาะ action ที่ไม่ require_pin
/// - เปลี่ยนสถานะแบบ atomic กันกดซ้ำ แล้วส่งงานเข้าคิว
/// </summary>
public sealed class ApprovalService(RequestStore store, ActionQueue queue, PinGuard pins)
{
    public async Task<Decision> ApproveAsync(Guid id, string approverId, string? pin, ApprovalChannel via)
    {
        var (r, who, deny) = await LoadAsync(id, approverId);
        if (deny is not null) return deny;
        if (r!.Status != Status.Pending) return new(false, "รายการนี้ถูกดำเนินการแล้วหรือหมดอายุ", 409);

        var needPin = via != ApprovalChannel.LinePostback || r.RequirePin;
        if (needPin && via == ApprovalChannel.LinePostback) return new(false, "รายการนี้ต้องยืนยันด้วย PIN ผ่านปุ่ม 'อนุมัติด้วย PIN'", 403);
        if (needPin && !pins.Check(who!.LineUserId, pin, who.PinHash))
            return new(false, pins.IsLocked(who.LineUserId) ? "PIN ผิดหลายครั้ง ถูกล็อก 15 นาที" : "PIN ไม่ถูกต้อง", 403);

        var ok = await store.TryApproveAsync(id, who!.DisplayName);
        if (ok is null) return new(false, "รายการนี้ถูกดำเนินการแล้วหรือหมดอายุ", 409);

        await queue.EnqueueAsync(new ExecJob(id, who.DisplayName, JobKind.Execute));
        return new(true, $"อนุมัติแล้ว กำลังดำเนินการ: {r.Title}");
    }

    public async Task<Decision> RejectAsync(Guid id, string approverId, string? pin, ApprovalChannel via, string reason)
    {
        var (r, who, deny) = await LoadAsync(id, approverId);
        if (deny is not null) return deny;
        if (via != ApprovalChannel.LinePostback && !pins.Check(who!.LineUserId, pin, who.PinHash))
            return new(false, "PIN ไม่ถูกต้อง", 403);

        return await store.RejectAsync(id, who!.DisplayName, reason)
            ? new(true, $"บันทึกว่าไม่อนุมัติ: {r!.Title}")
            : new(false, "รายการนี้ถูกดำเนินการแล้วหรือหมดอายุ", 409);
    }

    public async Task<Decision> RollbackAsync(Guid id, string approverId, string? pin, ApprovalChannel via)
    {
        var (r, who, deny) = await LoadAsync(id, approverId);
        if (deny is not null) return deny;
        if (via != ApprovalChannel.LinePostback && !pins.Check(who!.LineUserId, pin, who.PinHash))
            return new(false, "PIN ไม่ถูกต้อง", 403);
        if (!r!.Reversible || r.Status != Status.Done) return new(false, "รายการนี้ย้อนกลับไม่ได้", 409);

        await queue.EnqueueAsync(new ExecJob(id, who!.DisplayName, JobKind.Rollback));
        return new(true, $"กำลังย้อนกลับ: {r.Title}");
    }

    async Task<(ActionRequest?, Approver?, Decision?)> LoadAsync(Guid id, string approverId)
    {
        var r = await store.GetAsync(id);
        if (r is null) return (null, null, new(false, "ไม่พบรายการ", 404));
        var who = await store.GetApproverAsync(approverId);
        if (who is null || !who.Can(r.Action))
        {
            await store.AuditAsync(id, approverId, "denied", new { reason = "not an approver" });
            return (r, null, new(false, "คุณไม่มีสิทธิ์ดำเนินการรายการนี้", 403));
        }
        return (r, who, null);
    }
}
