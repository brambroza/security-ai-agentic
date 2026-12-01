using ActionService.Data;
using ActionService.Endpoints;
using ActionService.Integrations;
using ActionService.Policy;
using ActionService.Services;

// ใช้สร้าง hash ของ PIN สำหรับตาราง approver:  dotnet ActionService.dll hash-pin 123456
if (args is ["hash-pin", var pinArg])
{
    Console.WriteLine(PinHasher.Hash(pinArg));
    return;
}

var b = WebApplication.CreateBuilder(args);
var cfg = b.Configuration;

T Bind<T>(string section) where T : new()
{
    var o = new T();
    cfg.GetSection(section).Bind(o);
    return o;
}

var line = Bind<LineOptions>("Line");
var fgt = Bind<FortiGateOptions>("FortiGate");
var wazuh = Bind<WazuhOptions>("Wazuh");
var netbox = Bind<NetBoxOptions>("NetBox");
var zabbix = Bind<ZabbixOptions>("Zabbix");
var llm = Bind<LlmOptions>("Llm");

b.Services.AddSingleton(line).AddSingleton(fgt).AddSingleton(wazuh).AddSingleton(netbox)
    .AddSingleton(zabbix).AddSingleton(llm);
b.Services.AddSingleton(TimeProvider.System);
b.Services.AddSingleton(DbSetup.Create(cfg.GetConnectionString("Db")
    ?? throw new InvalidOperationException("ต้องตั้ง ConnectionStrings__Db")));
b.Services.AddSingleton(ActionPolicy.Load(cfg["Policy:Path"] ?? Path.Combine(AppContext.BaseDirectory, "action-policy.json")));

// HTTPS ไปยังอุปกรณ์ภายใน: ติดตั้ง CA ของ FortiGate / Wazuh ลงใน container (ดู deploy/README)
// ห้ามปิดการตรวจ certificate
b.Services.AddHttpClient<LineClient>(c =>
    c.DefaultRequestHeaders.Authorization = new("Bearer", line.AccessToken));
b.Services.AddHttpClient<FortiGateClient>(c =>
{
    c.BaseAddress = new Uri(fgt.BaseUrl);
    c.DefaultRequestHeaders.Authorization = new("Bearer", fgt.Token);
    c.Timeout = TimeSpan.FromSeconds(20);
});
b.Services.AddHttpClient<WazuhClient>(c =>
{
    c.BaseAddress = new Uri(wazuh.BaseUrl);
    c.Timeout = TimeSpan.FromSeconds(20);
});
b.Services.AddHttpClient<NetBoxClient>(c =>
{
    c.BaseAddress = new Uri(netbox.BaseUrl);
    c.DefaultRequestHeaders.Authorization = new("Token", netbox.Token);
    c.Timeout = TimeSpan.FromSeconds(10);
});
b.Services.AddHttpClient<ZabbixClient>(c => c.Timeout = TimeSpan.FromSeconds(10));
b.Services.AddHttpClient<LlmClient>(c => c.Timeout = TimeSpan.FromSeconds(25));

b.Services.AddScoped<RequestStore>();
b.Services.AddScoped<ImpactBuilder>();
b.Services.AddScoped<ActionRunner>();
b.Services.AddScoped<AlertPipeline>();
b.Services.AddScoped<ApprovalService>();
b.Services.AddSingleton<ActionQueue>();
b.Services.AddSingleton<PinGuard>();
b.Services.AddHostedService<ExecutionWorker>();
b.Services.AddHostedService<ExpiryWorker>();

var app = b.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.MapAll();
app.MapFallbackToFile("/console/{*path:nonfile}", "console/index.html");

app.Run();

public partial class Program;
