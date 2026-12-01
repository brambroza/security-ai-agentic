using ActionService.Domain;
using ActionService.Policy;

namespace ActionService.Tests;

public class PolicyTests
{
    static readonly ActionPolicy Policy = ActionPolicy.Load(Path.Combine(AppContext.BaseDirectory, "action-policy.json"));

    static Alert Wazuh(int ruleId, int level = 12, string[]? groups = null, string? srcIp = null, string? dstIp = null) =>
        new("wazuh", Guid.NewGuid().ToString(), ruleId, level, groups ?? [], "test", "007", "FS-01", "10.0.20.11",
            srcIp, dstIp, null, false, "summary");

    static Alert Zabbix(string trigger, int level = 7, bool resolved = false) =>
        new("zabbix", "e1", null, level, ["zabbix"], trigger, null, null, null, null, null, "ERP-01", resolved, "summary");

    [Fact]
    public void Canary_isolates_automatically_by_agent_id()
    {
        var plan = Policy.Classify(Wazuh(100100))!;
        Assert.Equal("isolate_host", plan.Action);
        Assert.Equal(Tier.Auto, plan.Tier);
        Assert.Equal("007", plan.Target);
        Assert.Equal("10.0.20.11", plan.LookupKey);
        Assert.Equal("Isolate เครื่อง FS-01", plan.Title);
    }

    [Fact]
    public void Mass_change_needs_approval_and_verifies_erp()
    {
        var plan = Policy.Classify(Wazuh(100101))!;
        Assert.Equal(Tier.Approve, plan.Tier);
        Assert.Contains("zabbix:ERP-01", plan.VerifyChecks);
    }

    [Fact]
    public void External_brute_force_is_dropped_with_ttl()
    {
        var plan = Policy.Classify(Wazuh(5712, 10, ["authentication_failures"], "185.220.101.4"))!;
        Assert.Equal("block_external_ip", plan.Action);
        Assert.Equal(Tier.Auto, plan.Tier);
        Assert.Equal(24, plan.TtlHours);
    }

    [Fact]
    public void Private_source_is_never_blocked_as_external()
    {
        Assert.Null(Policy.Classify(Wazuh(5712, 10, ["authentication_failures"], "10.0.10.57")));
    }

    [Fact]
    public void Customer_public_ip_is_never_blocked()
    {
        Assert.Null(Policy.Classify(Wazuh(5712, 10, ["authentication_failures"], "203.0.113.10")));
    }

    [Fact]
    public void Low_level_alert_is_ignored()
    {
        Assert.Null(Policy.Classify(Wazuh(5712, 5, ["authentication_failures"], "185.220.101.4")));
    }

    [Fact]
    public void Internal_scan_needs_approval_but_management_vlan_is_protected()
    {
        var plan = Policy.Classify(Wazuh(40101, 10, ["recon"], "10.0.10.57"))!;
        Assert.Equal("block_internal_ip", plan.Action);
        Assert.Equal(Tier.Approve, plan.Tier);
        Assert.Null(Policy.Classify(Wazuh(40101, 10, ["recon"], "10.0.0.20")));
    }

    [Fact]
    public void Restart_only_allowlisted_service()
    {
        var plan = Policy.Classify(Zabbix("Service W3SVC is not running"))!;
        Assert.Equal("restart_service", plan.Action);
        Assert.Equal("W3SVC", plan.Params["service"]);
        Assert.False(plan.Reversible);
        Assert.Null(Policy.Classify(Zabbix("Service MSSQLSERVER is not running")));
    }

    [Fact]
    public void Resolved_events_do_nothing()
    {
        Assert.Null(Policy.Classify(Zabbix("Service W3SVC is not running", resolved: true)));
    }

    [Theory]
    [InlineData(100103)]
    [InlineData(100110)]
    [InlineData(100111)]
    [InlineData(100112)]
    [InlineData(100113)]
    [InlineData(100115)]
    public void Spyware_and_service_stop_need_approval_to_isolate(int ruleId)
    {
        var plan = Policy.Classify(Wazuh(ruleId))!;
        Assert.Equal("isolate_host", plan.Action);
        Assert.Equal(Tier.Approve, plan.Tier);
        Assert.Equal("007", plan.Target);
    }

    [Fact]
    public void C2_destination_is_blocked_automatically()
    {
        var plan = Policy.Classify(Wazuh(100114, srcIp: "10.0.10.23", dstIp: "45.9.148.10"))!;
        Assert.Equal("block_external_ip", plan.Action);
        Assert.Equal("45.9.148.10", plan.Target);
        Assert.Equal(Tier.Auto, plan.Tier);
        Assert.Equal(72, plan.TtlHours);
    }

    [Fact]
    public void C2_rule_never_blocks_internal_destination()
    {
        Assert.Null(Policy.Classify(Wazuh(100114, srcIp: "10.0.10.23", dstIp: "10.0.20.11")));
    }

    [Fact]
    public void Large_upload_isolates_source_by_ip_but_not_management()
    {
        var plan = Policy.Classify(Wazuh(100116, srcIp: "10.0.10.23", dstIp: "45.9.148.10"))!;
        Assert.Equal("isolate_host", plan.Action);
        Assert.Equal("10.0.10.23", plan.Target);
        Assert.Equal("10.0.10.23", plan.LookupKey);
        Assert.Null(Policy.Classify(Wazuh(100116, srcIp: "10.0.0.20", dstIp: "45.9.148.10")));
    }

    [Fact]
    public void Unknown_action_in_policy_is_rejected_at_load()
    {
        const string json = """{ "rules": [ { "name": "x", "action": "format_disk", "tier": "auto" } ] }""";
        Assert.Throws<InvalidDataException>(() => ActionPolicy.Parse(json));
    }

    [Fact]
    public void Invalid_tier_is_rejected_at_load()
    {
        const string json = """{ "rules": [ { "name": "x", "action": "isolate_host", "tier": "yolo" } ] }""";
        Assert.Throws<InvalidDataException>(() => ActionPolicy.Parse(json));
    }
}
