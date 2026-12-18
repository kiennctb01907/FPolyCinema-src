using System.Globalization;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Số liệu một phim trong một ngày (hoặc cộng dồn): số vé, số suất, doanh thu vé.</summary>
public sealed record BoxOfficeLine(int MovieId, string Title, int Tickets, int Showtimes, long Revenue);

/// <summary>
/// Xếp hạng phòng vé (SPEC 3.23-25..30): thứ tự theo vé hoặc suất, phần trăm so với hôm trước, ngày chiếu thứ N, rút gọn tiền.
/// Logic thuần, có unit test.
/// </summary>
public static class BoxOfficeRules
{
    public const string ByTickets = "tickets";
    public const string ByShowtimes = "showtimes";
    public const string ByRevenue = "revenue";

    /// <summary>Cách sắp xếp tab "Đang chiếu" ở trang chủ và trang phim (SPEC 3.23-30).</summary>
    public const string SortHot = "hot";
    public const string SortRating = "rating";
    public const string SortNewest = "newest";
    public static readonly string[] Sorts = { SortHot, SortRating, SortNewest };

    /// <summary>Số thẻ đầu có số thứ hạng khi sắp "Bán chạy".</summary>
    public const int RankedCards = 10;

    /// <summary>Giá trị sort hợp lệ; thiếu hoặc lạ thì "hot" (mặc định).</summary>
    public static string NormalizeSort(string? sort) => sort is SortRating or SortNewest ? sort : SortHot;

    /// <summary>"Bán chạy", "Đánh giá cao", "Mới nhất".</summary>
    public static string SortLabel(string sort) => sort == SortRating ? "Đánh giá cao" : sort == SortNewest ? "Mới nhất" : "Bán chạy";

    /// <summary>
    /// Sắp phim đang chiếu (SPEC 3.23-30): "hot" theo số vé 7 ngày giảm dần; "rating" theo điểm trung bình giảm dần, phim chưa có đánh giá xếp cuối;
    /// "newest" theo ngày khởi chiếu giảm dần. Bằng nhau thì theo số vé rồi theo tên.
    /// </summary>
    public static List<T> SortMovies<T>(IEnumerable<T> items, string? sort, Func<T, int> tickets, Func<T, decimal?> rating, Func<T, DateTime> release, Func<T, string> title)
    {
        var cmp = StringComparer.Create(Vi, true);
        var s = NormalizeSort(sort);
        IOrderedEnumerable<T> o = s switch
        {
            SortRating => items.OrderBy(x => rating(x) is null ? 1 : 0).ThenByDescending(x => rating(x) ?? 0).ThenByDescending(tickets),
            SortNewest => items.OrderByDescending(release).ThenByDescending(tickets),
            _ => items.OrderByDescending(tickets),
        };
        return o.ThenBy(title, cmp).ToList();
    }
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>
    /// Thứ tự xếp hạng: theo tiêu chí giảm dần; bằng nhau thì (khi xếp theo vé) phim có ít suất hơn trước, rồi theo tên.
    /// Tiêu chí lạ coi như "tickets".
    /// </summary>
    public static List<BoxOfficeLine> Rank(IEnumerable<BoxOfficeLine> lines, string? by)
    {
        var cmp = StringComparer.Create(Vi, true);
        return (by switch
        {
            ByShowtimes => lines.OrderByDescending(l => l.Showtimes).ThenByDescending(l => l.Tickets),
            ByRevenue => lines.OrderByDescending(l => l.Revenue).ThenByDescending(l => l.Tickets),
            _ => lines.OrderByDescending(l => l.Tickets).ThenBy(l => l.Showtimes),
        }).ThenBy(l => l.Title, cmp).ToList();
    }

    /// <summary>Phần trăm thay đổi so với ngày trước; ngày trước bằng 0 thì null (giao diện ghi "Mới").</summary>
    public static decimal? PercentChange(long today, long previous) =>
        previous == 0 ? null : Math.Round((today - previous) * 100m / previous, 1, MidpointRounding.AwayFromZero);

    /// <summary>"▲ 12,5%", "▼ 3%", "0%" hoặc "Mới".</summary>
    public static string FormatChange(decimal? pct) => pct switch
    {
        null => "Mới",
        > 0 => "▲ " + pct.Value.ToString("0.#", Vi) + "%",
        < 0 => "▼ " + Math.Abs(pct.Value).ToString("0.#", Vi) + "%",
        _ => "0%",
    };

    /// <summary>Ngày chiếu thứ N tính từ ngày khởi chiếu (ngày khởi chiếu là thứ 1); trước ngày khởi chiếu trả 0.</summary>
    public static int DayNumber(DateTime releaseDate, DateTime day) => day.Date < releaseDate.Date ? 0 : (day.Date - releaseDate.Date).Days + 1;

    /// <summary>Rút gọn tiền: dưới 1 triệu đủ số "850.000 ₫"; dưới 1 tỷ "250 triệu", "12,5 triệu"; từ 1 tỷ "1,47 tỷ".</summary>
    public static string ShortMoney(long amount)
    {
        var a = Math.Abs(amount);
        var sign = amount < 0 ? "−" : string.Empty;
        if (a < 1_000_000) return sign + a.ToString("#,##0", Vi) + " ₫";
        if (a < 1_000_000_000)
        {
            var m = Math.Round(a / 1_000_000m, 1, MidpointRounding.AwayFromZero);
            return m >= 1000 ? sign + "1 tỷ" : sign + m.ToString("0.#", Vi) + " triệu";
        }
        var b = Math.Round(a / 1_000_000_000m, 2, MidpointRounding.AwayFromZero);
        return sign + b.ToString("0.##", Vi) + " tỷ";
    }
}
