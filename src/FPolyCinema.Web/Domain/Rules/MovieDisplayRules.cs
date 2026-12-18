using System.Globalization;
using System.Text.RegularExpressions;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Hiển thị chi tiết phim cho khách (SPEC 3.23-21..24): thời lượng "2 giờ 3 phút", tách mã video YouTube cho trailer trong trang,
/// mốc đếm ngược tới khởi chiếu, nhãn chữ theo điểm đánh giá. Logic thuần, có unit test.
/// </summary>
public static class MovieDisplayRules
{
    public const int TaglineMaxLength = 150;
    /// <summary>Số đánh giá đang hiện tối thiểu để có nhãn chữ (SPEC 3.23-24).</summary>
    public const int MinReviewsForLabel = 5;

    private static readonly Regex YoutubeId = new(@"^[A-Za-z0-9_-]{11}$", RegexOptions.CultureInvariant);

    /// <summary>125 → "2 giờ 5 phút", 120 → "2 giờ", 45 → "45 phút".</summary>
    public static string Duration(int minutes)
    {
        if (minutes < 0) minutes = 0;
        int h = minutes / 60, m = minutes % 60;
        if (h == 0) return m.ToString(CultureInfo.InvariantCulture) + " phút";
        return m == 0 ? $"{h} giờ" : $"{h} giờ {m} phút";
    }

    /// <summary>Mã video từ liên kết youtube.com/watch?v=, youtu.be/, youtube.com/embed/ (có hoặc không www, m.); liên kết khác trả null.</summary>
    public static string? YouTubeVideoId(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u)) return null;
        if (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp) return null;
        var host = u.Host.ToLowerInvariant();
        string? id = null;
        if (host == "youtu.be") id = u.AbsolutePath.Trim('/');
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com")
        {
            if (u.AbsolutePath == "/watch")
            {
                foreach (var part in u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = part.Split('=', 2);
                    if (kv.Length == 2 && kv[0] == "v") id = Uri.UnescapeDataString(kv[1]);
                }
            }
            else if (u.AbsolutePath.StartsWith("/embed/", StringComparison.Ordinal)) id = u.AbsolutePath["/embed/".Length..].Trim('/');
        }
        return id != null && YoutubeId.IsMatch(id) ? id : null;
    }

    /// <summary>Địa chỉ nhúng trailer (youtube-nocookie, tự phát) hoặc null.</summary>
    public static string? TrailerEmbedUrl(string? url) =>
        YouTubeVideoId(url) is string id ? $"https://www.youtube-nocookie.com/embed/{id}?autoplay=1" : null;

    /// <summary>
    /// Mốc đếm ngược của phim sắp chiếu (SPEC 3.23-23): giờ bắt đầu suất chiếu sớm đầu tiên nếu có, ngược lại 00:00 ngày khởi chiếu.
    /// Mốc đã qua thì null (không hiện khối đếm ngược).
    /// </summary>
    public static DateTime? CountdownTarget(DateTime releaseDate, DateTime? firstEarlyShowStart, DateTime now)
    {
        var target = firstEarlyShowStart is DateTime e && e < releaseDate.Date ? e : releaseDate.Date;
        return target > now ? target : null;
    }

    /// <summary>"Thứ Sáu, 11 tháng 12".</summary>
    public static string LongDate(DateTime d)
    {
        var dow = d.DayOfWeek switch
        {
            DayOfWeek.Monday => "Thứ Hai", DayOfWeek.Tuesday => "Thứ Ba", DayOfWeek.Wednesday => "Thứ Tư", DayOfWeek.Thursday => "Thứ Năm",
            DayOfWeek.Friday => "Thứ Sáu", DayOfWeek.Saturday => "Thứ Bảy", _ => "Chủ Nhật",
        };
        return $"{dow}, {d.Day} tháng {d.Month}";
    }

    /// <summary>Nhãn chữ theo điểm trung bình khi có ít nhất 5 đánh giá: từ 4,5 "Siêu phẩm", từ 4,0 "Rất đáng xem", từ 3,0 "Đáng xem"; còn lại null.</summary>
    public static string? RatingLabel(decimal average, int count)
    {
        if (count < MinReviewsForLabel) return null;
        if (average >= 4.5m) return "Siêu phẩm";
        if (average >= 4.0m) return "Rất đáng xem";
        if (average >= 3.0m) return "Đáng xem";
        return null;
    }
}
