using System.Net.Http.Json;
using System.Text.Json;

namespace ActionService.Integrations;

public sealed class LlmOptions
{
    /// <summary>ollama (ค่าเริ่มต้น) หรือ none เพื่อใช้ template อย่างเดียว</summary>
    public string Provider { get; set; } = "ollama";
    public string BaseUrl { get; set; } = "http://ollama:11434";
    public string Model { get; set; } = "qwen2.5:7b";
}

/// <summary>เรียก LLM แบบ local ผ่าน Ollama ใช้แค่เรียบเรียงข้อความ ไม่มีสิทธิ์เลือก action</summary>
public sealed class LlmClient(HttpClient http, LlmOptions opt)
{
    public bool Enabled => opt.Provider.Equals("ollama", StringComparison.OrdinalIgnoreCase);

    public async Task<string> CompleteAsync(string prompt, CancellationToken ct = default)
    {
        if (!Enabled) throw new InvalidOperationException("LLM ถูกปิดไว้");
        using var res = await http.PostAsJsonAsync($"{opt.BaseUrl.TrimEnd('/')}/api/generate",
            new { model = opt.Model, prompt, stream = false, options = new { temperature = 0.1 } }, ct);
        res.EnsureSuccessStatusCode();
        var json = await res.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        var text = json.GetProperty("response").GetString()?.Trim();
        return string.IsNullOrEmpty(text) ? throw new InvalidOperationException("LLM ตอบว่าง") : text;
    }
}
