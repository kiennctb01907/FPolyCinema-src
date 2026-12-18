using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.Background;

/// <summary>
/// Chạy ngay khi app khởi động rồi mỗi 6 giờ: xóa các cuộc trò chuyện với trợ lý không cập nhật quá Assistant:HistoryDays ngày (SPEC 4.4-11),
/// qua AgentHistoryService.DeleteStale.
/// </summary>
public class AgentHistoryCleaner : BackgroundService
{
    private static readonly TimeSpan Period = TimeSpan.FromHours(6);
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<AgentHistoryCleaner> _log;

    public AgentHistoryCleaner(IServiceScopeFactory scopes, ILogger<AgentHistoryCleaner> log)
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
                var n = scope.ServiceProvider.GetRequiredService<AgentHistoryService>().DeleteStale();
                if (n > 0) _log.LogInformation("Đã xóa {Count} cuộc trò chuyện cũ của trợ lý.", n);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _log.LogWarning(ex, "Dọn lịch sử trò chuyện gặp lỗi, sẽ chạy lại ở lượt sau.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }
}
