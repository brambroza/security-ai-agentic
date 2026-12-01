using System.Text.Json;
using System.Text.Json.Serialization;
using ActionService.Domain;

namespace ActionService.Policy;

public sealed class PolicyDefaults
{
    public int ApprovalTimeoutMin { get; set; } = 15;
    public int MaxAutoActionsPerHour { get; set; } = 20;
    public string UnknownAssetTier { get; set; } = "approve";
    public int VerifyWaitSeconds { get; set; } = 90;
}

public sealed class Condition
{
    public string? Source { get; set; }
    public int[] RuleIds { get; set; } = [];
    public string[] RuleGroups { get; set; } = [];
    public int? MinLevel { get; set; }
    public string? DescriptionContains { get; set; }
}

public sealed class ActionRule
{
    public string Name { get; set; } = "";
    public string Action { get; set; } = "";
    public string Tier { get; set; } = "approve";
    public string Title { get; set; } = "{action} {target}";
    public List<Condition> When { get; set; } = [];
    /// <summary>srcip | dstip | agent_id | host</summary>
    public string Target { get; set; } = "srcip";
    public bool ExternalOnly { get; set; }
    public bool InternalOnly { get; set; }
    public string[] NeverTouch { get; set; } = [];
    public bool RequirePin { get; set; }
    public bool Reversible { get; set; } = true;
    public string[] Verify { get; set; } = [];
    public int? TtlHours { get; set; }
    public int? MaxPerHour { get; set; }
    public string[] AllowServices { get; set; } = [];
}

public sealed class PolicyFile
{
    public PolicyDefaults Defaults { get; set; } = new();
    public List<ActionRule> Rules { get; set; } = [];
}

/// <summary>
/// ตัดสินว่า alert หนึ่งตัวควรทำ action อะไร ระดับไหน
/// กฎแรกที่ตรงจะถูกใช้ ถ้าไม่มีกฎไหนตรง หรือติดตัวกัน จะไม่ทำอะไร
/// </summary>
public sealed class ActionPolicy(PolicyFile file)
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static readonly string[] KnownActions =
    [
        "block_external_ip", "block_internal_ip", "isolate_host", "restart_service", "change_fw_policy"
    ];

    public PolicyDefaults Defaults => file.Defaults;
    public IReadOnlyList<ActionRule> Rules => file.Rules;

    public static ActionPolicy Load(string path) => Parse(File.ReadAllText(path));

    public static ActionPolicy Parse(string json)
    {
        var file = JsonSerializer.Deserialize<PolicyFile>(json, JsonOptions)
                   ?? throw new InvalidDataException("action policy ว่าง");
        foreach (var r in file.Rules)
        {
            if (string.IsNullOrWhiteSpace(r.Action)) r.Action = r.Name;
            if (!KnownActions.Contains(r.Action))
                throw new InvalidDataException($"rule '{r.Name}': action '{r.Action}' ไม่รู้จัก");
            _ = ParseTier(r.Tier);
        }
        return new ActionPolicy(file);
    }

    public static Tier ParseTier(string s) => s.ToLowerInvariant() switch
    {
        "auto" => Tier.Auto,
        "approve" => Tier.Approve,
        "never" => Tier.Never,
        _ => throw new InvalidDataException($"tier '{s}' ไม่ถูกต้อง")
    };

    public ActionRule? FindRule(string action) => file.Rules.FirstOrDefault(r => r.Action == action);

    public ActionPlan? Classify(Alert alert)
    {
        if (alert.Resolved) return null;

        foreach (var rule in file.Rules)
        {
            if (rule.When.Count == 0 || !rule.When.Any(c => Matches(c, alert))) continue;

            var target = rule.Target switch
            {
                "srcip" => alert.SrcIp,
                "dstip" => alert.DstIp,
                "agent_id" => alert.AgentId,
                "host" => alert.Host ?? alert.AgentName,
                _ => null
            };
            if (string.IsNullOrWhiteSpace(target)) continue;
            if (!PassesGuards(rule, target)) continue;

            var parameters = new Dictionary<string, string>();
            if (rule.Action == "restart_service")
            {
                var svc = rule.AllowServices.FirstOrDefault(s =>
                    alert.Description.Contains(s, StringComparison.OrdinalIgnoreCase));
                if (svc is null) continue;               // service ไม่อยู่ใน allowlist
                parameters["service"] = svc;
            }

            var lookup = rule.Target is "srcip" or "dstip" ? target : alert.AgentIp ?? alert.AgentName ?? alert.Host ?? target;
            var display = rule.Target == "agent_id" ? alert.AgentName ?? target : target;

            return new ActionPlan(
                Action: rule.Action,
                Tier: ParseTier(rule.Tier),
                Target: target,
                LookupKey: lookup,
                Title: rule.Title.Replace("{target}", display).Replace("{action}", rule.Action)
                    .Replace("{service}", parameters.GetValueOrDefault("service", "")),
                Reversible: rule.Reversible,
                RequirePin: rule.RequirePin,
                VerifyChecks: rule.Verify,
                TtlHours: rule.TtlHours,
                MaxPerHour: rule.MaxPerHour,
                Params: parameters);
        }
        return null;
    }

    static bool Matches(Condition c, Alert a)
    {
        if (c.Source is not null && !c.Source.Equals(a.Source, StringComparison.OrdinalIgnoreCase)) return false;
        if (c.RuleIds.Length > 0 && (a.RuleId is null || !c.RuleIds.Contains(a.RuleId.Value))) return false;
        if (c.RuleGroups.Length > 0 && !c.RuleGroups.Intersect(a.Groups, StringComparer.OrdinalIgnoreCase).Any()) return false;
        if (c.MinLevel is not null && a.Level < c.MinLevel) return false;
        if (c.DescriptionContains is not null &&
            !a.Description.Contains(c.DescriptionContains, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    static bool PassesGuards(ActionRule rule, string target)
    {
        var isIp = Cidr.IsIp(target);
        if (rule.ExternalOnly && (!isIp || Cidr.IsPrivate(target))) return false;
        if (rule.InternalOnly && (!isIp || !Cidr.IsPrivate(target))) return false;
        if (isIp && Cidr.InAny(target, rule.NeverTouch)) return false;
        if (!isIp && rule.NeverTouch.Contains(target, StringComparer.OrdinalIgnoreCase)) return false;
        return true;
    }
}
