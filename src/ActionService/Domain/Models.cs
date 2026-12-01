namespace ActionService.Domain;

public enum Tier { Auto, Approve, Never }

public static class Status
{
    public const string Pending = "pending";      // รออนุมัติ
    public const string Approved = "approved";    // อนุมัติแล้ว รอคิวทำงาน
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";
    public const string Rejected = "rejected";
    public const string Expired = "expired";      // หมดเวลา → escalate ไม่ทำเอง
    public const string RolledBack = "rolled_back";
    public const string Ticket = "ticket";        // tier never: ให้คนจัดการเอง
}

/// <summary>Alert ที่แปลงจาก Wazuh / Zabbix ให้อยู่ในรูปแบบเดียวกัน</summary>
public sealed record Alert(
    string Source,
    string Ref,
    int? RuleId,
    int Level,
    string[] Groups,
    string Description,
    string? AgentId,
    string? AgentName,
    string? AgentIp,
    string? SrcIp,
    string? DstIp,
    string? Host,
    bool Resolved,
    string Summary);

/// <summary>ผลจาก policy: จะทำ action อะไร กับเป้าหมายไหน ระดับไหน</summary>
public sealed record ActionPlan(
    string Action,
    Tier Tier,
    string Target,
    string LookupKey,
    string Title,
    bool Reversible,
    bool RequirePin,
    string[] VerifyChecks,
    int? TtlHours,
    int? MaxPerHour,
    Dictionary<string, string> Params);

public sealed class ActionRequest
{
    public Guid Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public string Source { get; set; } = "";
    public string SourceRef { get; set; } = "";
    public string Action { get; set; } = "";
    public string Tier { get; set; } = "";
    public string Target { get; set; } = "";
    public string Title { get; set; } = "";
    public string ParamsJson { get; set; } = "{}";
    public string[] VerifyChecks { get; set; } = [];
    public bool RequirePin { get; set; }
    public bool Reversible { get; set; }
    public int? TtlHours { get; set; }
    public string ImpactJson { get; set; } = "{}";
    public string ImpactText { get; set; } = "";
    public string Status { get; set; } = "";
    public DateTime? ExpiresAt { get; set; }
    public string? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? SnapshotJson { get; set; }
    public string? ResultJson { get; set; }

    public Dictionary<string, string> Params =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(ParamsJson) ?? [];
}

public sealed record Approver(string LineUserId, string DisplayName, string? PinHash, string[] CanApprove)
{
    public bool Can(string action) => CanApprove.Contains("*") || CanApprove.Contains(action);
}

public sealed record AuditEntry(long Id, DateTime At, Guid? RequestId, string Actor, string Event, string Detail);

public sealed record Asset(
    int Id,
    string Name,
    string? Criticality,
    int? UsersCount,
    string[] BusinessServices,
    string? Owner);

public sealed record ImpactFacts(
    string Action,
    string Target,
    string? AssetName,
    string? Criticality,
    int? UsersAffected,
    string[] BusinessServices,
    string[] Dependents,
    string? Owner,
    int OpenProblems,
    bool Reversible,
    string Evidence);

public sealed record Impact(ImpactFacts Facts, string Text, bool AssetUnknown);

public enum JobKind { Execute, Rollback }

public sealed record ExecJob(Guid RequestId, string Actor, JobKind Kind);
