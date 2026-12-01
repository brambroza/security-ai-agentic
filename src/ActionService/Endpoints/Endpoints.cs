using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ActionService.Alerts;
using ActionService.Data;
using ActionService.Domain;
using ActionService.Integrations;
using ActionService.Services;

namespace ActionService.Endpoints;

public sealed record ActBody(string? ApproverId, string? Pin, string? Reason);

public sealed record FwProposal(string PolicyId, JsonElement Changes, string Reason, string ProposedBy, string[]? Verify);

public static class EndpointMap
{
    public static void MapAll(this WebApplication app)
    {
        var cfg = app.Configuration;
        app.MapGet("/health", () => Results.Ok(new { ok = true }));

        // ---------- 1) alert จาก Wazuh / Zabbix ----------
        app.MapPost("/alerts/{source}", async (string source, HttpRequest req, AlertPipeline pipeline, ILoggerFactory lf) =>
        {
            if (!KeyEquals(req.Headers["X-Api-Key"], cfg["Ingest:ApiKey"])) return Results.Unauthorized();
            JsonElement json;
            try { json = await JsonSerializer.DeserializeAsync<JsonElement>(req.Body); }
            catch (JsonException) { return Results.BadRequest(new { error = "invalid json" }); }

            Alert alert;
            try { alert = AlertParser.Parse(source, json); }
            catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }

            var result = await pipeline.HandleAsync(alert);
            lf.CreateLogger("alerts").LogInformation("{Source} {Ref} → {Outcome}", alert.Source, alert.Ref, result.Outcome);
            return Results.Ok(result);
        });

        // ---------- 2) ปุ่ม postback จาก LINE ----------
        app.MapPost("/line/webhook", async (HttpRequest req, LineClient line, ApprovalService approvals) =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms);
            var body = ms.ToArray();
            if (!line.VerifySignature(body, req.Headers["x-line-signature"])) return Results.Unauthorized();

            foreach (var ev in LineEvents.ParsePostbacks(body))
            {
                var cmd = PostbackData.Parse(ev.Data);
                if (cmd is null) continue;
                var d = cmd.Act switch
                {
                    "approve" => await approvals.ApproveAsync(cmd.Id, ev.UserId, null, ApprovalChannel.LinePostback),
                    "reject" => await approvals.RejectAsync(cmd.Id, ev.UserId, null, ApprovalChannel.LinePostback, "rejected in LINE"),
                    _ => await approvals.RollbackAsync(cmd.Id, ev.UserId, null, ApprovalChannel.LinePostback)
                };
                if (!string.IsNullOrEmpty(ev.ReplyToken)) await line.ReplyTextAsync(ev.ReplyToken, d.Message);
            }
            return Results.Ok();   // LINE ต้องได้ 200 เร็ว งานจริงทำใน ExecutionWorker
        });

        // ---------- 3) LIFF: หน้า PIN / รายละเอียดใน LINE ----------
        var liff = app.MapGroup("/liff/api");
        liff.MapGet("/config", (LineOptions o) => Results.Ok(new { liffId = o.LiffId }));

        liff.MapGet("/requests/{id:guid}", async (Guid id, HttpRequest req, LineClient line, RequestStore store) =>
        {
            var user = await LiffUserAsync(req, line);
            if (user is null) return Results.Unauthorized();
            var who = await store.GetApproverAsync(user);
            if (who is null) return Results.Forbid();
            var r = await store.GetAsync(id);
            return r is null ? Results.NotFound() : Results.Ok(new { request = Dto(r), approver = who.DisplayName });
        });

        liff.MapPost("/requests/{id:guid}/{act}", async (Guid id, string act, ActBody body, HttpRequest req,
            LineClient line, ApprovalService approvals) =>
        {
            var user = await LiffUserAsync(req, line);
            if (user is null) return Results.Unauthorized();
            var d = await Decide(approvals, act, id, user, body, ApprovalChannel.Liff);
            return Results.Json(d, statusCode: d.HttpStatus);
        });

        // ---------- 4) Action Console (ใช้ใน LAN เท่านั้น) ----------
        var api = app.MapGroup("/api").AddEndpointFilter(async (ctx, next) =>
            KeyEquals(ctx.HttpContext.Request.Headers["X-Console-Key"], cfg["Console:ApiKey"])
                ? await next(ctx) : Results.Unauthorized());

        api.MapGet("/summary", async (RequestStore store, TimeProvider clock) =>
        {
            var since = clock.GetUtcNow().UtcDateTime.AddHours(-24);
            return Results.Ok(new { since, counts = await store.CountByStatusSinceAsync(since) });
        });
        api.MapGet("/requests", async (string? status, int? limit, RequestStore store) =>
            Results.Ok((await store.ListAsync(status, limit ?? 100)).Select(Dto)));
        api.MapGet("/requests/{id:guid}", async (Guid id, RequestStore store) =>
        {
            var r = await store.GetAsync(id);
            return r is null ? Results.NotFound()
                : Results.Ok(new { request = Dto(r), audit = await store.ListAuditAsync(200, id) });
        });
        api.MapGet("/audit", async (int? limit, RequestStore store) => Results.Ok(await store.ListAuditAsync(limit ?? 200)));
        api.MapGet("/approvers", async (RequestStore store) =>
            Results.Ok((await store.ListApproversAsync()).Select(a => new { a.LineUserId, a.DisplayName, a.CanApprove })));
        // เสนอแก้ FortiGate policy จาก Console → กลายเป็นคำขอระดับ approve ที่ต้องใช้ PIN เสมอ
        api.MapPost("/proposals/fw-policy", async (FwProposal p, ImpactBuilder impact, RequestStore store,
            LineClient line, LineOptions lineOpt, ActionService.Policy.ActionPolicy policy, TimeProvider clock) =>
        {
            if (string.IsNullOrWhiteSpace(p.PolicyId) || p.Changes.ValueKind != JsonValueKind.Object)
                return Results.BadRequest(new { message = "ต้องระบุ policyId และ changes (JSON object)" });

            var alert = new Alert("console", Guid.NewGuid().ToString(), null, 0, ["console"], p.Reason,
                null, null, null, null, null, null, false, $"เสนอโดย {p.ProposedBy}: {p.Reason}");
            var plan = new ActionPlan("change_fw_policy", Tier.Approve, p.PolicyId, p.PolicyId,
                $"แก้ FortiGate policy {p.PolicyId}", true, true, p.Verify ?? [], null, null,
                new Dictionary<string, string> { ["changes"] = p.Changes.GetRawText() });

            var info = await impact.BuildAsync(plan, alert);
            var r = await store.CreateAsync(plan, alert, info,
                clock.GetUtcNow().UtcDateTime.AddMinutes(policy.Defaults.ApprovalTimeoutMin));
            if (r is null) return Results.Conflict();
            await line.PushAsync(FlexTemplates.Approval(r, AlertPipeline.LiffUrl(lineOpt)));
            return Results.Ok(Dto(r));
        });

        api.MapPost("/requests/{id:guid}/{act}", async (Guid id, string act, ActBody body, ApprovalService approvals) =>
        {
            if (string.IsNullOrEmpty(body.ApproverId)) return Results.BadRequest(new { message = "ต้องเลือกผู้อนุมัติ" });
            var d = await Decide(approvals, act, id, body.ApproverId, body, ApprovalChannel.Console);
            return Results.Json(d, statusCode: d.HttpStatus);
        });
    }

    static Task<Decision> Decide(ApprovalService a, string act, Guid id, string user, ActBody b, ApprovalChannel via) =>
        act switch
        {
            "approve" => a.ApproveAsync(id, user, b.Pin, via),
            "reject" => a.RejectAsync(id, user, b.Pin, via, b.Reason ?? "rejected"),
            "rollback" => a.RollbackAsync(id, user, b.Pin, via),
            _ => Task.FromResult(new Decision(false, "act ไม่ถูกต้อง", 400))
        };

    static async Task<string?> LiffUserAsync(HttpRequest req, LineClient line)
    {
        var auth = req.Headers.Authorization.ToString();
        return auth.StartsWith("Bearer ", StringComparison.Ordinal) ? await line.VerifyIdTokenAsync(auth[7..]) : null;
    }

    public static object Dto(ActionRequest r) => new
    {
        r.Id, r.CreatedAt, r.Source, r.SourceRef, r.Action, r.Tier, r.Target, r.Title, r.Status,
        r.RequirePin, r.Reversible, r.TtlHours, r.VerifyChecks, r.ExpiresAt, r.ApprovedBy, r.ApprovedAt,
        r.ImpactText,
        Params = r.Params,
        Impact = JsonDocument.Parse(r.ImpactJson).RootElement,
        Result = r.ResultJson is null ? (JsonElement?)null : JsonDocument.Parse(r.ResultJson).RootElement,
        HasSnapshot = r.SnapshotJson is not null
    };

    public static bool KeyEquals(string? given, string? expected)
    {
        if (string.IsNullOrEmpty(given) || string.IsNullOrEmpty(expected)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
    }
}
