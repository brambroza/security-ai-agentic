using System.Threading.Channels;
using ActionService.Data;
using ActionService.Domain;
using ActionService.Integrations;

namespace ActionService.Services;

/// <summary>คิวงาน: webhook ตอบ LINE ทันที แล้วให้ worker ทำ action ที่อาจใช้เวลาตรวจผลนาน</summary>
public sealed class ActionQueue
{
    readonly Channel<ExecJob> _ch = Channel.CreateBounded<ExecJob>(new BoundedChannelOptions(500)
    {
        FullMode = BoundedChannelFullMode.Wait
    });

    public ValueTask EnqueueAsync(ExecJob job) => _ch.Writer.WriteAsync(job);
    public IAsyncEnumerable<ExecJob> ReadAllAsync(CancellationToken ct) => _ch.Reader.ReadAllAsync(ct);
}

public sealed class ExecutionWorker(ActionQueue queue, IServiceScopeFactory scopes, ILogger<ExecutionWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await foreach (var job in queue.ReadAllAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var runner = scope.ServiceProvider.GetRequiredService<ActionRunner>();
                var store = scope.ServiceProvider.GetRequiredService<RequestStore>();
                var line = scope.ServiceProvider.GetRequiredService<LineClient>();

                var (ok, msg) = job.Kind == JobKind.Execute
                    ? await runner.ExecuteAsync(job.RequestId, job.Actor, ct)
                    : await runner.RollbackAsync(job.RequestId, job.Actor);

                var r = await store.GetAsync(job.RequestId);
                if (r is null) continue;
                var message = (job.Kind, ok) switch
                {
                    (JobKind.Execute, true) => FlexTemplates.Done(r, msg),
                    (JobKind.Rollback, true) => FlexTemplates.RolledBack(r, job.Actor),
                    _ => FlexTemplates.Failed(r, msg)
                };
                await line.PushAsync(message);
            }
            catch (Exception ex) { log.LogError(ex, "job {Job} crashed", job); }
        }
    }
}

/// <summary>ทุก 30 วินาที: คำขอที่หมดเวลา → expired + แจ้ง escalate, IP ที่ครบ TTL → ปลดบล็อก</summary>
public sealed class ExpiryWorker(IServiceScopeFactory scopes, ILogger<ExpiryWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var store = scope.ServiceProvider.GetRequiredService<RequestStore>();
                var line = scope.ServiceProvider.GetRequiredService<LineClient>();
                var fgt = scope.ServiceProvider.GetRequiredService<FortiGateClient>();

                foreach (var r in await store.ExpireDueAsync())
                    await line.PushAsync(FlexTemplates.Expired(r));

                foreach (var (ip, rid) in await store.TakeDueBlocksAsync())
                {
                    await fgt.UnblockIpAsync(ip);
                    await store.AuditAsync(rid, "system", "ttl_unblocked", new { ip });
                }
            }
            catch (Exception ex) { log.LogError(ex, "expiry tick failed"); }
        }
    }
}
