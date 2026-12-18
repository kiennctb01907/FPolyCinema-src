using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using Microsoft.Extensions.Caching.Memory;

namespace FPolyCinema.Web.Services;

/// <summary>Số liệu một ngày vận hành: các phim (chưa xếp), ba số tổng và số tổng của ngày trước; Revenue null khi không bật doanh thu.</summary>
public sealed record BoxOfficeDay(DateTime Day, int? CinemaId, List<BoxOfficeMovieRow> Rows, int Tickets, int Showtimes, long? Revenue,
    int PrevTickets, int PrevShowtimes, long? PrevRevenue, DateTime UpdatedAt);

/// <summary>Khối "Phim bán chạy nhất hôm nay" (SPEC 3.23-26): phim, ngày của số liệu (IsToday = false khi lấy ngày gần nhất có vé), tổng vé từ khởi chiếu.</summary>
public sealed record BoxOfficeHero(BoxOfficeMovieRow Movie, DateTime Day, bool IsToday, int DayNumber, int TotalTickets);

/// <summary>
/// Xếp hạng phòng vé (SPEC 3.23-25..30). Ngày vận hành bắt đầu lúc CinemaRules.OperatingDayStart: suất 01:00 thuộc ngày hôm trước.
/// Số liệu đọc qua BoxOfficeDAL, cache trong bộ nhớ BoxOffice:CacheSeconds giây cho mỗi cặp (ngày, rạp). Doanh thu chỉ tính khi BoxOffice:ShowRevenue.
/// </summary>
public class BoxOfficeService
{
    private readonly IClock _clock;
    private readonly CinemaRules _rules;
    private readonly BoxOfficeOptions _options;
    private readonly IMemoryCache _cache;

    public BoxOfficeService(IClock clock, CinemaRules rules, BoxOfficeOptions options, IMemoryCache cache)
    {
        _clock = clock;
        _rules = rules;
        _options = options;
        _cache = cache;
    }

    public bool ShowRevenue => _options.ShowRevenue;

    /// <summary>Ngày vận hành hiện tại: trước OperatingDayStart thì vẫn là ngày hôm trước.</summary>
    public DateTime Today
    {
        get
        {
            var now = _clock.Now;
            return now.TimeOfDay < _rules.OperatingDayStart ? now.Date.AddDays(-1) : now.Date;
        }
    }

    /// <summary>Mốc bắt đầu của ngày vận hành.</summary>
    public DateTime Start(DateTime day) => day.Date + _rules.OperatingDayStart;

    /// <summary>Dải 7 ngày vận hành gần nhất tính tới hôm nay, cũ trước (SPEC 3.23-27).</summary>
    public List<DateTime> LastSevenDays()
    {
        var today = Today;
        return Enumerable.Range(0, 7).Select(i => today.AddDays(i - 6)).ToList();
    }

    /// <summary>Số liệu một ngày và ngày trước đó (để tính phần trăm tăng giảm), có cache theo (ngày, rạp).</summary>
    public BoxOfficeDay Day(DateTime day, int? cinemaId)
    {
        day = day.Date;
        return Cached($"box-office:day:{day:yyyyMMdd}:{cinemaId}", () =>
        {
            var rows = BoxOfficeDAL.Lines(Start(day), Start(day.AddDays(1)), cinemaId, _options.ShowRevenue);
            var prev = BoxOfficeDAL.Lines(Start(day.AddDays(-1)), Start(day), cinemaId, _options.ShowRevenue);
            return new BoxOfficeDay(day, cinemaId, rows, rows.Sum(r => r.Tickets), rows.Sum(r => r.Showtimes), _options.ShowRevenue ? rows.Sum(r => r.Revenue) : null,
                prev.Sum(r => r.Tickets), prev.Sum(r => r.Showtimes), _options.ShowRevenue ? prev.Sum(r => r.Revenue) : null, _clock.Now);
        });
    }

    /// <summary>Các phim của ngày xếp theo tiêu chí (vé, suất, doanh thu khi được bật); bằng nhau theo BoxOfficeRules.Rank.</summary>
    public List<BoxOfficeMovieRow> Ranked(BoxOfficeDay day, string? by)
    {
        if (by == BoxOfficeRules.ByRevenue && !_options.ShowRevenue) by = BoxOfficeRules.ByTickets;
        var byId = day.Rows.ToDictionary(r => r.MovieId);
        return BoxOfficeRules.Rank(day.Rows.Select(r => new BoxOfficeLine(r.MovieId, r.Title, r.Tickets, r.Showtimes, r.Revenue)), by)
            .Select(l => byId[l.MovieId]).ToList();
    }

    /// <summary>
    /// Phim bán chạy nhất trong ngày vận hành hiện tại (nhiều vé nhất; bằng nhau thì ít suất hơn, rồi theo tên). Hôm nay chưa có vé thì dùng
    /// ngày gần nhất có vé. Chưa từng có vé thì null.
    /// </summary>
    public BoxOfficeHero? Hero(int? cinemaId)
    {
        var today = Today;
        var day = Day(today, cinemaId);
        if (day.Tickets == 0)
        {
            var last = Cached($"box-office:last:{today:yyyyMMdd}:{cinemaId}", () => BoxOfficeDAL.LastTicketDay(Start(today), (int)_rules.OperatingDayStart.TotalMinutes, cinemaId));
            if (last is not DateTime l) return null;
            day = Day(l, cinemaId);
        }
        var top = Ranked(day, BoxOfficeRules.ByTickets).FirstOrDefault(r => r.Tickets > 0);
        if (top == null) return null;
        var total = Cached($"box-office:total:{top.MovieId}:{cinemaId}", () => BoxOfficeDAL.TicketsOfMovie(top.MovieId, cinemaId));
        return new BoxOfficeHero(top, day.Day, day.Day == today, BoxOfficeRules.DayNumber(top.ReleaseDate, day.Day), total);
    }

    /// <summary>Cộng dồn phim đang chiếu (SPEC 3.23-28): phim có suất trong 7 ngày tới, tổng vé giảm dần (bằng nhau theo tên).</summary>
    public List<BoxOfficeMovieRow> Cumulative(int? cinemaId)
    {
        var now = _clock.Now;
        return Cached($"box-office:cumulative:{Today:yyyyMMdd}:{cinemaId}", () =>
        {
            var rows = BoxOfficeDAL.Cumulative(now, now.AddDays(7), cinemaId).ToDictionary(r => r.MovieId);
            return BoxOfficeRules.Rank(rows.Values.Select(r => new BoxOfficeLine(r.MovieId, r.Title, r.Tickets, r.Showtimes, 0)), BoxOfficeRules.ByTickets)
                .Select(l => rows[l.MovieId]).ToList();
        });
    }

    /// <summary>Số vé 7 ngày vận hành gần nhất theo phim, mọi rạp (sắp xếp "Bán chạy" ở trang chủ và trang phim, SPEC 3.23-30).</summary>
    public Dictionary<int, int> TicketsLastSevenDays()
    {
        var today = Today;
        return Cached($"box-office:hot:{today:yyyyMMdd}", () =>
            BoxOfficeDAL.Lines(Start(today.AddDays(-6)), Start(today.AddDays(1)), null, false).ToDictionary(r => r.MovieId, r => r.Tickets));
    }

    private T Cached<T>(string key, Func<T> load)
    {
        if (_options.CacheSeconds <= 0) return load();
        return _cache.GetOrCreate(key, e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(_options.CacheSeconds);
            return load();
        })!;
    }
}
