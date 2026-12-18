using System.Globalization;
using System.Text.RegularExpressions;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Tóm tắt đánh giá của một phim: điểm trung bình (một chữ số thập phân), số lượt, số lượt theo từng mức sao (chỉ số 1..5).</summary>
public sealed record ReviewSummary(decimal Average, int Count, int[] ByStars)
{
    public static readonly ReviewSummary Empty = new(0, 0, new int[6]);

    /// <summary>Phần trăm số lượt của một mức sao (0–100), để vẽ thanh phân bố.</summary>
    public int Percent(int stars) => Count == 0 ? 0 : (int)Math.Round(ByStars[stars] * 100m / Count, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Quy tắc đánh giá phim (SPEC 3.22-04..07): kiểm số sao và nhận xét, rút gọn tên khách, tóm tắt điểm, lý do ẩn.
/// Logic thuần, có unit test.
/// </summary>
public static class ReviewRules
{
    public const int MinRating = 1;
    public const int MaxRating = 5;
    public const int MaxContentLength = 1000;
    public const int MinHideReasonLength = 5;
    public const int MaxHideReasonLength = 300;
    public const int PageSize = 10;

    /// <summary>Nhãn từng mức sao (UI C2-12).</summary>
    public static readonly string[] RatingLabels = { string.Empty, "Rất tệ", "Chưa hay", "Tạm được", "Hay", "Tuyệt vời" };

    private static readonly Regex Link = new(@"(https?://|www\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Spaces = new(@"[ \t]+", RegexOptions.CultureInvariant);
    private static readonly Regex BlankLines = new(@"\n{3,}", RegexOptions.CultureInvariant);

    /// <summary>Bỏ khoảng trắng thừa (đầu, cuối, nhiều dấu cách liền nhau, quá hai dòng trống); chuỗi rỗng thành null.</summary>
    public static string? NormalizeContent(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var lines = content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(l => Spaces.Replace(l, " ").Trim());
        var text = BlankLines.Replace(string.Join('\n', lines), "\n\n").Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>Lỗi theo ô (Rating, Content) của một đánh giá; rỗng là hợp lệ. Nhận xét đã chuẩn hóa bằng NormalizeContent.</summary>
    public static Dictionary<string, string> Validate(int rating, string? normalizedContent)
    {
        var errors = new Dictionary<string, string>();
        if (rating < MinRating || rating > MaxRating) errors["Rating"] = "Bạn chọn từ 1 đến 5 sao.";
        if (normalizedContent != null)
        {
            if (normalizedContent.Length > MaxContentLength) errors["Content"] = $"Nhận xét tối đa {MaxContentLength} ký tự (đang có {normalizedContent.Length}).";
            else if (Link.IsMatch(normalizedContent)) errors["Content"] = "Nhận xét không được chứa đường dẫn trang web.";
        }
        return errors;
    }

    /// <summary>Lý do ẩn đánh giá: 5–300 ký tự sau khi bỏ khoảng trắng đầu cuối; trả câu lỗi hoặc null.</summary>
    public static string? HideReasonError(string? reason)
    {
        var r = reason?.Trim() ?? string.Empty;
        return r.Length < MinHideReasonLength || r.Length > MaxHideReasonLength
            ? $"Lý do ẩn cần từ {MinHideReasonLength} đến {MaxHideReasonLength} ký tự."
            : null;
    }

    /// <summary>
    /// Tên rút gọn để hiện công khai (tối thiểu hóa dữ liệu): tên (từ cuối) và chữ cái đầu của họ (từ đầu), ví dụ "Nguyễn Thị Hà" → "Hà N.".
    /// Tên một từ giữ nguyên; tên rỗng thành "Khách hàng".
    /// </summary>
    public static string ShortName(string? fullName)
    {
        var parts = (fullName ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0) return "Khách hàng";
        if (parts.Length == 1) return parts[0];
        var initial = StringInfo.GetNextTextElement(parts[0]).ToUpperInvariant();
        return $"{parts[^1]} {initial}.";
    }

    /// <summary>Tóm tắt các số sao (bỏ qua giá trị ngoài 1–5); trung bình làm tròn một chữ số thập phân, nửa thì làm tròn lên.</summary>
    public static ReviewSummary Summarize(IEnumerable<int> ratings)
    {
        var by = new int[6];
        int count = 0, sum = 0;
        foreach (var r in ratings)
        {
            if (r < MinRating || r > MaxRating) continue;
            by[r]++;
            count++;
            sum += r;
        }
        return count == 0 ? ReviewSummary.Empty : new ReviewSummary(Math.Round((decimal)sum / count, 1, MidpointRounding.AwayFromZero), count, by);
    }

    /// <summary>Điểm hiện trên giao diện theo kiểu Việt Nam: "4,3".</summary>
    public static string FormatScore(decimal average) => average.ToString("0.0", CultureInfo.GetCultureInfo("vi-VN"));
}
