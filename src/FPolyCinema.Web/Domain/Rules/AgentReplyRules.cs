using System.Net;
using System.Text.RegularExpressions;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Chip gợi ý của server (SPEC 4.4-09): chữ gửi đi khi bấm, kèm suất hoặc rạp nếu chip gắn với một suất hay một rạp cụ thể.</summary>
public sealed record AgentChip(string Text, int? ShowtimeId = null, int? CinemaId = null);

/// <summary>Một rạp đứng đầu thẻ rạp gần nhất (dùng cho chip "Xem suất tại {rạp}").</summary>
public sealed record AgentChipCinema(int Id, string Name);

/// <summary>
/// Trạng thái hội thoại để chọn chip (SPEC 4.4-09): đã có thẻ đặt vé; suất đầu của danh sách suất vừa trả (kèm số ghế muốn chọn);
/// đã có phim; đã chọn rạp; các rạp của thẻ rạp gần nhất.
/// </summary>
public sealed record AgentChipState(bool HasCard, int? FirstShowtimeId, int Quantity, bool HasMovie, bool HasCinema, IReadOnlyList<AgentChipCinema> TopCinemas);

/// <summary>Một bước trợ lý đã làm trong lượt trả lời (SPEC 4.4-08): tên công cụ và câu tiếng Việt kèm số kết quả. Không chứa tham số, kể cả vị trí.</summary>
public sealed record AgentStep(string Tool, string Text);

/// <summary>
/// Quy tắc thuần của câu trả lời dạng khối (SPEC 4.4-01, 4.4-08, 4.4-09, 4.4-11), có unit test:
/// - FormatText: mã hóa HTML rồi mới đổi **…** thành chữ đậm và xuống dòng thành &lt;br&gt;, nên chữ của LLM không chèn được thẻ HTML.
/// - StepLabel, StepText: câu tiếng Việt của từng công cụ theo CONTRACTS C3-60.
/// - Chips: tối đa 4 chip theo trạng thái hội thoại, không để LLM tự tạo.
/// - ConversationTitle: 60 ký tự đầu của câu hỏi đầu tiên; Relative: thời gian tương đối trong danh sách cuộc trò chuyện.
/// </summary>
public static class AgentReplyRules
{
    public const int MaxChips = 4;
    public const int TitleLength = 60;
    public const int MaxTopCinemaChips = 2;

    private static readonly Regex DistanceNote = new(@"\s*\((?:cách (?:bạn|mình) )?[\d.,]+\s?k?m\)", RegexOptions.IgnoreCase);
    private static readonly Regex DistanceValue = new(@"\s*(?:[·–-]\s*)?(?:cách (?:bạn|mình)\s+)?\b\d{1,4}(?:[.,]\d+)?\s?k?m\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// Bỏ các số khoảng cách ("(cách bạn 2,3 km)", "7,5 km", "850 m") khỏi chữ trả lời trước khi lưu lịch sử (SPEC 4.4-06): số km suy ra từ vị trí của khách
    /// nên không được ghi vào DB.
    /// </summary>
    public static string StripDistances(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var s = DistanceNote.Replace(text, string.Empty);
        return DistanceValue.Replace(s, string.Empty);
    }

    /// <summary>Cắt chữ cho vừa cột (dùng cho AgentMessages.Content NVARCHAR(2000)).</summary>
    public static string Clip(string? text, int max) =>
        string.IsNullOrEmpty(text) ? string.Empty : text.Length <= max ? text : text[..(max - 1)] + "…";

    public static string FormatText(string? text)
    {
        // Chỉ mã hóa 5 ký tự đặc biệt của HTML, giữ nguyên chữ tiếng Việt
        var html = Regex.Replace((text ?? string.Empty).Trim(), "[&<>\"']", m => m.Value switch
        {
            "&" => "&amp;", "<" => "&lt;", ">" => "&gt;", "\"" => "&quot;", _ => "&#39;",
        });
        html = Regex.Replace(html, @"\*\*(.+?)\*\*", "<strong>$1</strong>", RegexOptions.Singleline);
        return html.Replace("\r\n", "\n").Replace("\n", "<br>");
    }

    /// <summary>Câu tiếng Việt cho một công cụ (CONTRACTS C3-60). Tên công cụ của bộ công cụ chung (get_best_seats, find_combo, build_preview) dùng cùng câu với tên trong bảng.</summary>
    public static string StepLabel(string tool, bool located) => tool switch
    {
        "list_movies" => "Tìm phim",
        "get_movie_detail" => "Xem thông tin phim",
        "find_cinemas" => located ? "Tìm rạp gần bạn" : "Tìm rạp",
        "request_location" => "Hỏi vị trí của bạn",
        "search_showtimes" => "Tìm suất chiếu",
        "get_seat_map" => "Xem sơ đồ ghế",
        "recommend_seats" or "get_best_seats" => "Chọn ghế đẹp",
        "get_combos" or "find_combo" => "Xem combo",
        "build_booking_card" or "build_preview" => "Tạo thẻ đặt vé",
        _ => "Tra cứu dữ liệu",
    };

    /// <summary>"Tìm rạp gần bạn · 5 kết quả"; công cụ không trả danh sách (count null) thì chỉ có câu.</summary>
    public static AgentStep Step(string tool, bool located, int? count) =>
        new(tool, count is int n ? $"{StepLabel(tool, located)} · {n} kết quả" : StepLabel(tool, located));

    public static readonly IReadOnlyList<string> StartChipTexts = new[] { "Phim đang hot", "Phim sắp chiếu", "Rạp gần tôi" };
    public static readonly IReadOnlyList<string> CardChipTexts = new[] { "Thêm combo", "Đổi sang suất sau đó", "Làm lại" };
    public const string NearestCinemaChip = "Chọn rạp gần mình nhất";

    /// <summary>
    /// Chip theo trạng thái: có thẻ đặt vé thì "Thêm combo", "Đổi sang suất sau đó", "Làm lại"; có danh sách suất thì "Chọn {n} ghế đẹp nhất" cho suất đầu;
    /// đã có phim mà chưa có rạp thì "Chọn rạp gần mình nhất" và "Xem suất tại {rạp}" cho tối đa 2 rạp đầu thẻ rạp; chưa có phim thì "Phim đang hot",
    /// "Phim sắp chiếu", "Rạp gần tôi".
    /// </summary>
    public static List<AgentChip> Chips(AgentChipState s)
    {
        List<AgentChip> list;
        if (s.HasCard) list = CardChipTexts.Select(t => new AgentChip(t)).ToList();
        else if (s.FirstShowtimeId is int id) list = new() { new AgentChip($"Chọn {Math.Clamp(s.Quantity, 1, 10)} ghế đẹp nhất", ShowtimeId: id) };
        else if (s.HasMovie && !s.HasCinema)
        {
            list = new() { new AgentChip(NearestCinemaChip) };
            list.AddRange(s.TopCinemas.Take(MaxTopCinemaChips).Select(c => new AgentChip($"Xem suất tại {c.Name}", CinemaId: c.Id)));
        }
        else list = StartChipTexts.Select(t => new AgentChip(t)).ToList();
        return list.Take(MaxChips).ToList();
    }

    /// <summary>Rút gọn mô tả còn tối đa max ký tự (cắt ở khoảng trắng gần nhất, thêm "…"); null thành chuỗi rỗng.</summary>
    public static string Shorten(string? text, int max)
    {
        var t = Regex.Replace(text ?? string.Empty, @"\s+", " ").Trim();
        if (t.Length <= max) return t;
        var cut = t[..(max - 1)];
        var space = cut.LastIndexOf(' ');
        if (space > max / 2) cut = cut[..space];
        return cut.TrimEnd(' ', ',', '.', ';', ':') + "…";
    }

    /// <summary>Tiêu đề cuộc trò chuyện: 60 ký tự đầu của câu hỏi đầu tiên (gộp khoảng trắng); câu rỗng thì "Cuộc trò chuyện".</summary>
    public static string ConversationTitle(string? firstQuestion)
    {
        var t = Regex.Replace(firstQuestion ?? string.Empty, @"\s+", " ").Trim();
        if (t.Length == 0) return "Cuộc trò chuyện";
        return t.Length <= TitleLength ? t : t[..TitleLength].TrimEnd();
    }

    /// <summary>Thời gian tương đối: "Vừa xong", "5 phút trước", "3 giờ trước", "Hôm qua", "4 ngày trước", từ 7 ngày thì ngày dd/MM/yyyy.</summary>
    public static string Relative(DateTime at, DateTime now)
    {
        var d = now - at;
        if (d < TimeSpan.FromMinutes(1)) return "Vừa xong";
        if (d < TimeSpan.FromHours(1)) return $"{(int)d.TotalMinutes} phút trước";
        if (at.Date == now.Date) return $"{(int)d.TotalHours} giờ trước";
        var days = (now.Date - at.Date).Days;
        if (days == 1) return "Hôm qua";
        if (days < 7) return $"{days} ngày trước";
        return at.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }
}
