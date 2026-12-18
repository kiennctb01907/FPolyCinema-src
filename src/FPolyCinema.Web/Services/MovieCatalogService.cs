using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Danh sách phim của web khách dùng chung cho trang khách và trợ lý (SPEC 3.23-30, 4.4-02): phim đang chiếu, sắp chiếu và cách sắp
/// "Bán chạy" / "Đánh giá cao" / "Mới nhất". Số vé 7 ngày lấy qua BoxOfficeService (có cache theo BoxOffice:CacheSeconds).
/// </summary>
public class MovieCatalogService
{
    /// <summary>Số ngày xét phim đang chiếu (có suất trong 7 ngày tới).</summary>
    public const int ScheduleDays = 7;

    private readonly IClock _clock;
    private readonly BoxOfficeService _boxOffice;

    public MovieCatalogService(IClock clock, BoxOfficeService boxOffice)
    {
        _clock = clock;
        _boxOffice = boxOffice;
    }

    /// <summary>Phim đang chiếu (có suất trong 7 ngày tới) và sắp chiếu (khởi chiếu sau hôm nay, chưa có suất); bỏ phim ngưng và nhãn C.</summary>
    public (List<Movie> Now, List<Movie> Soon) Movies()
    {
        var now = _clock.Now;
        var today = PricingCalculator.OperatingDate(now);
        var ids = ShowtimeDAL.MoviesWithShowtimes(now, today.AddDays(ScheduleDays).Add(PricingCalculator.NightCutoff));
        var all = MovieDAL.GetAll().Where(m => m.Active && m.AgeRating != AgeRating.C).ToList();
        var nowShowing = ids.Select(id => all.FirstOrDefault(m => m.Id == id)).Where(m => m != null).Select(m => m!).ToList();
        var soon = all.Where(m => m.ReleaseDate.Date > today && !ids.Contains(m.Id)).OrderBy(m => m.ReleaseDate).ToList();
        return (nowShowing, soon);
    }

    /// <summary>
    /// Sắp phim đang chiếu (SPEC 3.23-30): "Bán chạy" theo số vé 7 ngày vận hành gần nhất, có số thứ hạng cho 10 phim đầu đã có vé;
    /// "Đánh giá cao", "Mới nhất" không có số thứ hạng.
    /// </summary>
    public List<RankedMovie> SortedNow(IEnumerable<Movie> movies, string? sort, IReadOnlyDictionary<int, ReviewSummary> scores)
    {
        var s = BoxOfficeRules.NormalizeSort(sort);
        var hot = _boxOffice.TicketsLastSevenDays();
        int T(Movie m) => hot.TryGetValue(m.Id, out var t) ? t : 0;
        var sorted = BoxOfficeRules.SortMovies(movies, s, T, m => scores.TryGetValue(m.Id, out var r) && r.Count > 0 ? r.Average : null, m => m.ReleaseDate, m => m.Title);
        return sorted.Select((m, i) => new RankedMovie(m, s == BoxOfficeRules.SortHot && i < BoxOfficeRules.RankedCards && T(m) > 0 ? i + 1 : null)).ToList();
    }

    /// <summary>Điểm đã định dạng ("4,3") của một phim, null nếu chưa có đánh giá đang hiện.</summary>
    public static string? ScoreOf(IReadOnlyDictionary<int, ReviewSummary>? scores, int movieId) =>
        scores != null && scores.TryGetValue(movieId, out var s) && s.Count > 0 ? ReviewRules.FormatScore(s.Average) : null;
}

/// <summary>Phim kèm số thứ hạng "Bán chạy" (null khi không gắn số).</summary>
public sealed record RankedMovie(Movie Movie, int? Rank);
