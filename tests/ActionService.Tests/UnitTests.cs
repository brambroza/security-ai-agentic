using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ActionService.Alerts;
using ActionService.Domain;
using ActionService.Endpoints;
using ActionService.Integrations;
using ActionService.Policy;
using ActionService.Services;

namespace ActionService.Tests;

public class CidrTests
{
    [Theory]
    [InlineData("10.0.0.0/8", "10.20.30.40", true)]
    [InlineData("172.16.0.0/12", "172.31.255.1", true)]
    [InlineData("172.16.0.0/12", "172.32.0.1", false)]
    [InlineData("192.168.1.0/24", "192.168.2.1", false)]
    [InlineData("203.0.113.10/32", "203.0.113.10", true)]
    [InlineData("fc00::/7", "fd12:3456::1", true)]
    [InlineData("10.0.0.0/8", "not-an-ip", false)]
    public void Contains(string cidr, string ip, bool expected) => Assert.Equal(expected, Cidr.Contains(cidr, ip));

    [Fact]
    public void Private_detection()
    {
        Assert.True(Cidr.IsPrivate("192.168.10.5"));
        Assert.False(Cidr.IsPrivate("8.8.8.8"));
    }
}

public class AlertParserTests
{
    [Fact]
    public void Parses_wazuh_alert()
    {
        var json = JsonDocument.Parse("""
        {
          "id": "1733042400.123",
          "rule": { "id": "100101", "level": 12, "description": "Mass file modification", "groups": ["ransomware"] },
          "agent": { "id": "007", "name": "FS-01", "ip": "10.0.20.11" },
          "data": { "srcip": "10.0.10.57", "dstip": "45.9.148.10" }
        }
        """).RootElement;
        var a = AlertParser.Parse("wazuh", json);
        Assert.Equal(100101, a.RuleId);
        Assert.Equal(12, a.Level);
        Assert.Equal("007", a.AgentId);
        Assert.Equal("10.0.10.57", a.SrcIp);
        Assert.Equal("45.9.148.10", a.DstIp);
        Assert.Contains("ransomware", a.Groups);
        Assert.Equal("1733042400.123", a.Ref);
    }

    [Fact]
    public void Parses_zabbix_event_and_maps_severity()
    {
        var json = JsonDocument.Parse("""
        { "source": "zabbix", "event_id": "8812", "host": "ERP-01", "severity": "High",
          "trigger": "Service W3SVC is not running", "status": "PROBLEM", "value": "0" }
        """).RootElement;
        var a = AlertParser.Parse("zabbix", json);
        Assert.Equal(10, a.Level);
        Assert.Equal("ERP-01", a.Host);
        Assert.False(a.Resolved);
    }

    [Fact]
    public void Unknown_source_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => AlertParser.Parse("splunk", JsonDocument.Parse("{}").RootElement));
    }
}

public class LineTests
{
    const string Secret = "test-channel-secret";

    [Fact]
    public void Signature_is_verified()
    {
        var body = Encoding.UTF8.GetBytes("""{"events":[]}""");
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes(Secret));
        var good = Convert.ToBase64String(h.ComputeHash(body));
        Assert.True(LineClient.VerifySignature(body, good, Secret));
        Assert.False(LineClient.VerifySignature(body, good, "other-secret"));
        Assert.False(LineClient.VerifySignature(body, null, Secret));
    }

    [Fact]
    public void Postback_accepts_only_known_acts_and_guid()
    {
        var id = Guid.NewGuid();
        Assert.Equal(new PostbackData("approve", id), PostbackData.Parse(PostbackData.Build("approve", id)));
        Assert.Null(PostbackData.Parse($"act=format&id={id}"));
        Assert.Null(PostbackData.Parse("act=approve&id=not-a-guid"));
        Assert.Null(PostbackData.Parse("garbage"));
    }

    [Fact]
    public void Parses_postback_events_only()
    {
        var body = Encoding.UTF8.GetBytes("""
        { "events": [
          { "type": "message", "replyToken": "r0", "source": { "userId": "U0" } },
          { "type": "postback", "replyToken": "r1", "source": { "userId": "U1" }, "postback": { "data": "act=reject&id=x" } }
        ] }
        """);
        var list = LineEvents.ParsePostbacks(body);
        Assert.Single(list);
        Assert.Equal("U1", list[0].UserId);
    }
}

public class PinTests
{
    [Fact]
    public void Hash_and_verify()
    {
        var hash = PinHasher.Hash("482913");
        Assert.StartsWith("pbkdf2$", hash);
        Assert.True(PinHasher.Verify("482913", hash));
        Assert.False(PinHasher.Verify("000000", hash));
        Assert.False(PinHasher.Verify("482913", null));
    }

    [Fact]
    public void Locks_after_five_wrong_pins()
    {
        var guard = new PinGuard(TimeProvider.System);
        var hash = PinHasher.Hash("1234");
        for (var i = 0; i < 5; i++) Assert.False(guard.Check("U1", "9999", hash));
        Assert.True(guard.IsLocked("U1"));
        Assert.False(guard.Check("U1", "1234", hash));   // ถูกแต่ยังล็อกอยู่
        Assert.True(guard.Check("U2", "1234", hash));    // คนอื่นไม่โดนด้วย
    }
}

public class TemplateTests
{
    static ActionRequest Req(bool pin) => new()
    {
        Id = Guid.NewGuid(), Action = "isolate_host", Title = "Isolate เครื่อง FS-01", Target = "007",
        RequirePin = pin, Reversible = true, ImpactText = "ผู้ใช้ประมาณ 25 คน", Status = Status.Pending,
        ExpiresAt = new DateTime(2026, 12, 1, 2, 55, 0, DateTimeKind.Utc)
    };

    [Fact]
    public void Approval_with_pin_has_no_direct_approve_postback()
    {
        var json = JsonSerializer.Serialize(FlexTemplates.Approval(Req(pin: true), "https://liff.line.me/x"));
        Assert.DoesNotContain("act=approve", json);
        Assert.Contains("act=reject", json);
        Assert.Contains("09:55", json);   // แสดงเวลาไทย
    }

    [Fact]
    public void Approval_without_pin_has_approve_postback()
    {
        var r = Req(pin: false);
        var json = JsonSerializer.Serialize(FlexTemplates.Approval(r, "https://liff.line.me/x"));
        Assert.Contains($"act=approve\\u0026id={r.Id}", json);
    }

    [Fact]
    public void Impact_template_is_plain_thai_and_honest_about_unknowns()
    {
        var facts = new ImpactFacts("isolate_host", "Isolate เครื่อง FS-01", "FS-01", "high", 25,
            ["Shared drive บัญชี"], ["ERP-01"], "คุณสมศรี", 0, true, "แก้ไฟล์ 312 ไฟล์");
        var text = ImpactTemplate.Render(facts);
        Assert.Contains("ผู้ใช้ประมาณ 25 คน", text);
        Assert.Contains("ย้อนกลับได้", text);

        var none = ImpactTemplate.Render(facts with { UsersAffected = null, BusinessServices = [], Dependents = [] });
        Assert.Contains("ผลกระทบ: ไม่ทราบ", none);
    }

    [Fact]
    public void Api_key_compare()
    {
        Assert.True(EndpointMap.KeyEquals("abc", "abc"));
        Assert.False(EndpointMap.KeyEquals("abc", "abd"));
        Assert.False(EndpointMap.KeyEquals("", ""));
        Assert.False(EndpointMap.KeyEquals("abc", null));
    }
}
