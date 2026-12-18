using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.Background;

/// <summary>Chạy ngay khi app khởi động rồi mỗi 10 phút: tặng quà sinh nhật cho khách đến lượt (SPEC 3.22-09, 3.22-11), qua BirthdayGiftService.IssueDue.</summary>
public class BirthdayGiftWorker : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(10);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<BirthdayGiftWorker> _log;

    public BirthdayGiftWorker(IServiceScopeFactory scopes, ILogger<BirthdayGiftWorker> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period);
        do
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var n = scope.ServiceProvider.GetRequiredService<BirthdayGiftService>().IssueDue();
                if (n > 0) _log.LogInformation("Đã tặng {Count} quà sinh nhật.", n);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogWarning(ex, "Tặng quà sinh nhật gặp lỗi, sẽ chạy lại ở lượt sau.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
