using ActionService.Data;
using ActionService.Domain;
using ActionService.Integrations;
using ActionService.Policy;

namespace ActionService.Services;

public sealed record PipelineResult(string Outcome, Guid? RequestId = null);

/// <summary>alert → จัดระดับ → ประเมินผลกระทบ → บันทึก → ส่งเข้าคิวหรือขออนุญาตทาง LINE</summary>
public sealed class AlertPipeline(
    ActionPolicy policy, ImpactBuilder impact, RequestStore store, ActionQueue queue,
    LineClient line, LineOptions lineOpt, TimeProvider clock, ILogger<AlertPipeline> log)
{
    public async Task<PipelineResult> HandleAsync(Alert alert)
    {
        var plan = policy.Classify(alert);
        if (plan is null) return new PipelineResult("ignored");

        var info = await impact.BuildAsync(plan, alert);
        plan = Escalate(plan, info);

        if (plan.Tier == Tier.Auto)
        {
            var overGlobal = await store.CountAutoLastHourAsync() >= policy.Defaults.MaxAutoActionsPerHour;
            var overAction = plan.MaxPerHour is { } max && await store.CountActionLastHourAsync(plan.Action) >= max;
            if (overGlobal || overAction)
            {
                log.LogWarning("auto quota exceeded for {Action}, asking a human", plan.Action);
                plan = plan with { Tier = Tier.Approve };
            }
        }

        DateTime? expires = plan.Tier == Tier.Approve
            ? clock.GetUtcNow().UtcDateTime.AddMinutes(policy.Defaults.ApprovalTimeoutMin)
            : null;

        var r = await store.CreateAsync(plan, alert, info, expires);
        if (r is null) return new PipelineResult("duplicate");

        switch (plan.Tier)
        {
            case Tier.Auto:
                await queue.EnqueueAsync(new ExecJob(r.Id, "system", JobKind.Execute));
                break;
            case Tier.Approve:
                await line.PushAsync(FlexTemplates.Approval(r, LiffUrl(lineOpt)));
                await store.AuditAsync(r.Id, "system", "notified", new { channel = "line" });
                break;
            default:
                await line.PushAsync(FlexTemplates.Ticket(r));
                break;
        }
        return new PipelineResult(plan.Tier.ToString().ToLowerInvariant(), r.Id);
    }

    /// <summary>เครื่องที่ไม่อยู่ในทะเบียนห้ามทำอัตโนมัติ ต้องให้คนอนุมัติเสมอ</summary>
    ActionPlan Escalate(ActionPlan plan, Impact info)
    {
        if (!info.AssetUnknown || plan.Tier != Tier.Auto) return plan;
        var tier = ActionPolicy.ParseTier(policy.Defaults.UnknownAssetTier);
        return tier == Tier.Auto ? plan : plan with { Tier = tier };
    }

    public static string LiffUrl(LineOptions o) =>
        string.IsNullOrEmpty(o.LiffId) ? $"{o.PublicBaseUrl.TrimEnd('/')}/liff/" : $"https://liff.line.me/{o.LiffId}";
}
