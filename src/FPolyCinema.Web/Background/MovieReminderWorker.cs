using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.Background;

/// <summary>Mỗi phút gửi các nhắc phim sắp chiếu đã có suất mở bán (SPEC 3.15-11), qua MovieReminderService.SendDue.</summary>
public class MovieReminderWorker : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(1);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<MovieReminderWorker> _log;

    public MovieReminderWorker(IServiceScopeFactory scopes, ILogger<MovieReminderWorker> log)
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
                var n = scope.ServiceProvider.GetRequiredService<MovieReminderService>().SendDue();
                if (n > 0) _log.LogInformation("Đã gửi {Count} nhắc phim sắp chiếu.", n);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogWarning(ex, "Gửi nhắc phim gặp lỗi, sẽ chạy lại ở lượt sau.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
