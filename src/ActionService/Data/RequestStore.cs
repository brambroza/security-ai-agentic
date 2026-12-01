using System.Data.Common;
using System.Text.Json;
using ActionService.Domain;

namespace ActionService.Data;

/// <summary>อ่าน/เขียนตาราง action_request, approver, block_ttl, audit_log (PostgreSQL)</summary>
public sealed class RequestStore(DbDataSource db)
{
    const string Cols = """
        id, created_at, source, source_ref, action, tier, target, title, params::text, verify_checks,
        require_pin, reversible, ttl_hours, impact::text, impact_text, status, expires_at,
        approved_by, approved_at, snapshot::text, result::text
        """;

    // ---------- action_request ----------

    public async Task<ActionRequest?> CreateAsync(ActionPlan plan, Alert alert, Impact impact, DateTime? expiresAt)
    {
        var status = plan.Tier switch
        {
            Tier.Auto => Status.Approved,
            Tier.Approve => Status.Pending,
            _ => Status.Ticket
        };
        var r = await QuerySingleAsync($"""
            insert into action_request (source, source_ref, action, tier, target, title, params, verify_checks,
                require_pin, reversible, ttl_hours, impact, impact_text, status, expires_at)
            values (@source, @ref, @action, @tier, @target, @title, @params::jsonb, @verify,
                @pin, @rev, @ttl, @impact::jsonb, @itext, @status, @exp)
            on conflict (source, source_ref, action) do nothing
            returning {Cols}
            """,
            ("source", alert.Source), ("ref", alert.Ref), ("action", plan.Action),
            ("tier", plan.Tier.ToString().ToLowerInvariant()), ("target", plan.Target), ("title", plan.Title),
            ("params", JsonSerializer.Serialize(plan.Params)), ("verify", plan.VerifyChecks),
            ("pin", plan.RequirePin), ("rev", plan.Reversible), ("ttl", plan.TtlHours),
            ("impact", JsonSerializer.Serialize(new { impact.Facts, alert.Summary, alert.Level })),
            ("itext", impact.Text), ("status", status), ("exp", expiresAt));

        if (r is not null)
            await AuditAsync(r.Id, "system", "created", new { alert.Source, alert.Ref, alert.Summary, plan.Tier });
        return r;
    }

    public Task<ActionRequest?> GetAsync(Guid id) =>
        QuerySingleAsync($"select {Cols} from action_request where id = @id", ("id", id));

    public Task<List<ActionRequest>> ListAsync(string? status, int limit) =>
        QueryAsync($"""
            select {Cols} from action_request
            where (@status::text is null or status = @status)
            order by created_at desc limit @limit
            """, ("status", status), ("limit", Math.Clamp(limit, 1, 500)));

    public async Task MarkAsync(Guid id, string status, string actor, object? result = null)
    {
        await ExecAsync("""
            update action_request set status = @status, result = coalesce(@result::jsonb, result)
            where id = @id
            """, ("id", id), ("status", status),
            ("result", result is null ? null : JsonSerializer.Serialize(result)));
        await AuditAsync(id, actor, status, result ?? new { });
    }

    public Task SaveSnapshotAsync(Guid id, string snapshotJson) =>
        ExecAsync("update action_request set snapshot = @s::jsonb where id = @id", ("id", id), ("s", snapshotJson));

    /// <summary>pending → approved แบบ atomic กดซ้ำหรือกดหลังหมดเวลาจะได้ null</summary>
    public async Task<ActionRequest?> TryApproveAsync(Guid id, string approver)
    {
        var r = await QuerySingleAsync($"""
            update action_request set status = 'approved', approved_by = @by, approved_at = now()
            where id = @id and status = 'pending' and (expires_at is null or expires_at > now())
            returning {Cols}
            """, ("id", id), ("by", approver));
        if (r is not null) await AuditAsync(id, approver, "approved", new { });
        return r;
    }

    public async Task<bool> RejectAsync(Guid id, string approver, string reason)
    {
        var n = await ExecAsync("""
            update action_request set status = 'rejected', approved_by = @by, approved_at = now()
            where id = @id and status = 'pending'
            """, ("id", id), ("by", approver));
        if (n > 0) await AuditAsync(id, approver, "rejected", new { reason });
        return n > 0;
    }

    public async Task<List<ActionRequest>> ExpireDueAsync()
    {
        var list = await QueryAsync($"""
            update action_request set status = 'expired'
            where status = 'pending' and expires_at is not null and expires_at <= now()
            returning {Cols}
            """);
        foreach (var r in list) await AuditAsync(r.Id, "system", "expired", new { escalate = true });
        return list;
    }

    public async Task<int> CountAutoLastHourAsync() => Convert.ToInt32(await ScalarAsync("""
        select count(*) from action_request
        where tier = 'auto' and created_at > now() - interval '1 hour'
          and status in ('approved','running','done','failed','rolled_back')
        """));

    public async Task<int> CountActionLastHourAsync(string action) => Convert.ToInt32(await ScalarAsync("""
        select count(*) from action_request
        where action = @a and created_at > now() - interval '1 hour'
          and status in ('approved','running','done','failed','rolled_back')
        """, ("a", action)));

    public async Task<Dictionary<string, int>> CountByStatusSinceAsync(DateTime since)
    {
        var result = new Dictionary<string, int>();
        await using var cmd = Command("""
            select status, count(*) from action_request where created_at >= @since group by status
            """, ("since", since));
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync()) result[rd.GetString(0)] = Convert.ToInt32(rd.GetInt64(1));
        return result;
    }

    // ---------- block_ttl ----------

    public Task AddBlockTtlAsync(string ip, Guid requestId, int hours) => ExecAsync("""
        insert into block_ttl (ip, request_id, expires_at) values (@ip::inet, @rid, now() + make_interval(hours => @h))
        on conflict (ip) do update set request_id = excluded.request_id, expires_at = excluded.expires_at
        """, ("ip", ip), ("rid", requestId), ("h", hours));

    public Task RemoveBlockTtlAsync(string ip) =>
        ExecAsync("delete from block_ttl where ip = @ip::inet", ("ip", ip));

    public async Task<List<(string Ip, Guid? RequestId)>> TakeDueBlocksAsync()
    {
        var list = new List<(string, Guid?)>();
        await using var cmd = Command("""
            delete from block_ttl where expires_at <= now() returning host(ip), request_id
            """);
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
            list.Add((rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetGuid(1)));
        return list;
    }

    // ---------- approver ----------

    public async Task<Approver?> GetApproverAsync(string lineUserId)
    {
        var list = await ApproversAsync("where line_user_id = @id", ("id", lineUserId));
        return list.FirstOrDefault();
    }

    public Task<List<Approver>> ListApproversAsync() => ApproversAsync("order by display_name");

    async Task<List<Approver>> ApproversAsync(string where, params (string, object?)[] p)
    {
        var list = new List<Approver>();
        await using var cmd = Command($"select line_user_id, display_name, pin_hash, can_approve from approver {where}", p);
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
            list.Add(new Approver(rd.GetString(0), rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2),
                rd.GetFieldValue<string[]>(3)));
        return list;
    }

    // ---------- audit_log ----------

    public Task AuditAsync(Guid? requestId, string actor, string ev, object detail) => ExecAsync("""
        insert into audit_log (request_id, actor, event, detail) values (@rid, @actor, @ev, @d::jsonb)
        """, ("rid", requestId), ("actor", actor), ("ev", ev), ("d", JsonSerializer.Serialize(detail)));

    public async Task<List<AuditEntry>> ListAuditAsync(int limit, Guid? requestId = null)
    {
        var list = new List<AuditEntry>();
        await using var cmd = Command("""
            select id, at, request_id, actor, event, detail::text from audit_log
            where (@rid::uuid is null or request_id = @rid)
            order by id desc limit @limit
            """, ("rid", requestId), ("limit", Math.Clamp(limit, 1, 1000)));
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync())
            list.Add(new AuditEntry(rd.GetInt64(0), rd.GetDateTime(1), rd.IsDBNull(2) ? null : rd.GetGuid(2),
                rd.GetString(3), rd.GetString(4), rd.GetString(5)));
        return list;
    }

    // ---------- helpers ----------

    DbCommand Command(string sql, params (string Name, object? Value)[] p)
    {
        var cmd = db.CreateCommand(sql);
        foreach (var (name, value) in p)
        {
            var prm = cmd.CreateParameter();
            prm.ParameterName = name;
            prm.Value = value ?? DBNull.Value;
            cmd.Parameters.Add(prm);
        }
        return cmd;
    }

    async Task<int> ExecAsync(string sql, params (string, object?)[] p)
    {
        await using var cmd = Command(sql, p);
        return await cmd.ExecuteNonQueryAsync();
    }

    async Task<object?> ScalarAsync(string sql, params (string, object?)[] p)
    {
        await using var cmd = Command(sql, p);
        return await cmd.ExecuteScalarAsync();
    }

    async Task<ActionRequest?> QuerySingleAsync(string sql, params (string, object?)[] p) =>
        (await QueryAsync(sql, p)).FirstOrDefault();

    async Task<List<ActionRequest>> QueryAsync(string sql, params (string, object?)[] p)
    {
        var list = new List<ActionRequest>();
        await using var cmd = Command(sql, p);
        await using var rd = await cmd.ExecuteReaderAsync();
        while (await rd.ReadAsync()) list.Add(Map(rd));
        return list;
    }

    static ActionRequest Map(DbDataReader r) => new()
    {
        Id = r.GetGuid(0),
        CreatedAt = r.GetDateTime(1),
        Source = r.GetString(2),
        SourceRef = r.GetString(3),
        Action = r.GetString(4),
        Tier = r.GetString(5),
        Target = r.GetString(6),
        Title = r.GetString(7),
        ParamsJson = r.GetString(8),
        VerifyChecks = r.GetFieldValue<string[]>(9),
        RequirePin = r.GetBoolean(10),
        Reversible = r.GetBoolean(11),
        TtlHours = r.IsDBNull(12) ? null : r.GetInt32(12),
        ImpactJson = r.GetString(13),
        ImpactText = r.GetString(14),
        Status = r.GetString(15),
        ExpiresAt = r.IsDBNull(16) ? null : r.GetDateTime(16),
        ApprovedBy = r.IsDBNull(17) ? null : r.GetString(17),
        ApprovedAt = r.IsDBNull(18) ? null : r.GetDateTime(18),
        SnapshotJson = r.IsDBNull(19) ? null : r.GetString(19),
        ResultJson = r.IsDBNull(20) ? null : r.GetString(20)
    };
}
