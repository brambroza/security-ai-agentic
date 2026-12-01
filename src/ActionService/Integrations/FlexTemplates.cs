using ActionService.Domain;

namespace ActionService.Integrations;

/// <summary>ข้อความ Flex ของ LINE สำหรับแต่ละสถานะ</summary>
public static class FlexTemplates
{
    const string Red = "#E8251A", Green = "#157A42", Gray = "#5A646C";
    static readonly TimeZoneInfo Bangkok = FindTz();

    public static string Local(DateTime? utc) =>
        utc is null ? "-" : TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc.Value, DateTimeKind.Utc), Bangkok).ToString("HH:mm");

    public static object Approval(ActionRequest r, string liffUrl)
    {
        var buttons = new List<object>();
        if (r.RequirePin)
            buttons.Add(Uri("อนุมัติด้วย PIN", $"{liffUrl}?id={r.Id}", primary: true));
        else
            buttons.Add(Postback("อนุมัติ", PostbackData.Build("approve", r.Id), $"อนุมัติ: {r.Title}", primary: true));
        buttons.Add(Postback("ปฏิเสธ", PostbackData.Build("reject", r.Id), "ปฏิเสธ"));
        buttons.Add(Uri("รายละเอียด", $"{liffUrl}?id={r.Id}"));

        return Bubble($"ขออนุญาต: {r.Title}", "ขออนุญาตดำเนินการ", r.Title, Red,
            [
                Text("ผลกระทบ", Gray, "xs"),
                Text(r.ImpactText),
                Text($"{(r.Reversible ? "ย้อนกลับได้" : "ย้อนกลับไม่ได้")} · หมดอายุ {Local(r.ExpiresAt)}", Gray, "xs")
            ], buttons);
    }

    public static object Done(ActionRequest r, string summary)
    {
        var buttons = r.Reversible
            ? new List<object> { Postback("Rollback", PostbackData.Build("rollback", r.Id), $"Rollback: {r.Title}") }
            : [];
        var who = r.ApprovedBy is null or "system" ? "ทำอัตโนมัติ" : "ทำแล้ว";
        return Bubble($"{who}: {r.Title}", who, r.Title, Green, [Text(summary), Text(r.ImpactText, Gray, "xs")], buttons);
    }

    public static object Failed(ActionRequest r, string error) =>
        Bubble($"ไม่สำเร็จ: {r.Title}", "ดำเนินการไม่สำเร็จ", r.Title, Red,
            [Text(error), Text("ระบบไม่ได้ลองซ้ำ กรุณาตรวจสอบใน Action Console", Gray, "xs")], []);

    public static object RolledBack(ActionRequest r, string actor) =>
        Bubble($"ย้อนกลับแล้ว: {r.Title}", "ย้อนกลับแล้ว", r.Title, Gray, [Text($"โดย {actor}")], []);

    public static object Ticket(ActionRequest r) =>
        Bubble($"ต้องให้คนจัดการ: {r.Title}", "ระบบไม่ทำ action นี้อัตโนมัติ", r.Title, Gray,
            [Text(r.ImpactText), Text("เปิด Action Console เพื่อดูหลักฐานและสั่งงานเอง", Gray, "xs")], []);

    public static object Expired(ActionRequest r) =>
        Bubble($"หมดเวลาอนุมัติ: {r.Title}", "หมดเวลา · escalate", r.Title, Red,
            [Text("ไม่มีผู้อนุมัติภายในเวลาที่กำหนด ระบบไม่ได้ทำ action นี้ กรุณาติดต่อผู้อนุมัติลำดับถัดไป")], []);

    // ---------- building blocks ----------

    static object Bubble(string alt, string kicker, string title, string color, object[] body, List<object> buttons)
    {
        var bubble = new Dictionary<string, object>
        {
            ["type"] = "bubble",
            ["header"] = new
            {
                type = "box", layout = "vertical", backgroundColor = color, paddingAll = "12px",
                contents = new object[]
                {
                    new { type = "text", text = kicker, color = "#FFFFFF", size = "sm" },
                    new { type = "text", text = title, color = "#FFFFFF", weight = "bold", size = "md", wrap = true }
                }
            },
            ["body"] = new { type = "box", layout = "vertical", spacing = "md", contents = body }
        };
        if (buttons.Count > 0)
            bubble["footer"] = new { type = "box", layout = "vertical", spacing = "sm", contents = buttons };
        return new { type = "flex", altText = Trim(alt, 380), contents = bubble };
    }

    static object Text(string text, string? color = null, string size = "sm") =>
        color is null
            ? new { type = "text", text = Trim(text, 1800), wrap = true, size }
            : new { type = "text", text = Trim(text, 1800), wrap = true, size, color };

    static object Postback(string label, string data, string displayText, bool primary = false) => new
    {
        type = "button",
        style = primary ? "primary" : "secondary",
        color = primary ? Red : "#E9EDF1",
        height = "sm",
        action = new { type = "postback", label, data, displayText = Trim(displayText, 300) }
    };

    static object Uri(string label, string uri, bool primary = false) => new
    {
        type = "button",
        style = primary ? "primary" : "link",
        color = primary ? Red : Gray,
        height = "sm",
        action = new { type = "uri", label, uri }
    };

    static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    static TimeZoneInfo FindTz()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Asia/Bangkok"); }
        catch { return TimeZoneInfo.CreateCustomTimeZone("ICT", TimeSpan.FromHours(7), "ICT", "ICT"); }
    }
}
