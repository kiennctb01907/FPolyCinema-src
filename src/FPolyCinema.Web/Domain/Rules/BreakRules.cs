using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một lần nghỉ: EndAt rỗng là đang nghỉ.</summary>
public sealed record BreakSpan(DateTime StartAt, DateTime? EndAt);

/// <summary>
/// Kết quả xét nghỉ giữa giờ của một lượt (SPEC 3.24-07): tổng phút nghỉ, lần nghỉ liên tục dài nhất, có bắt buộc nghỉ không và cần bao nhiêu phút,
/// cờ "Thiếu nghỉ giữa giờ", cờ "Nghỉ dài", đang nghỉ.
/// </summary>
public sealed record BreakCheck(int Count, int TotalMinutes, int LongestMinutes, bool Required, int RequiredMinutes, bool Night, bool Missing, bool TooLong, bool OnBreak)
{
    public static readonly BreakCheck None = new(0, 0, 0, false, 0, false, false, false, false);
}

/// <summary>
/// Nghỉ giữa giờ (BLLĐ 2019 Điều 109; SPEC 3.24-05..08). Logic thuần, có unit test. Thời gian nghỉ được trả lương (ca liên tục),
/// nên quy tắc chỉ đánh dấu tuân thủ, không trừ giờ công.
/// </summary>
public static class BreakRules
{
    public const int ReasonMin = 5;
    public const int ReasonMax = 300;

    /// <summary>Phút của lần nghỉ nằm trong lượt [inAt, outAt); lần đang nghỉ tính tới outAt.</summary>
    public static int MinutesWithin(BreakSpan b, DateTime inAt, DateTime outAt)
    {
        var a = b.StartAt > inAt ? b.StartAt : inAt;
        var e = (b.EndAt ?? outAt) < outAt ? b.EndAt ?? outAt : outAt;
        return e > a ? (int)Math.Round((e - a).TotalMinutes) : 0;
    }

    /// <summary>Lượt làm ban đêm khi ít nhất một nửa giờ có mặt nằm trong 22:00–06:00 (cách hiểu dự án chọn, PROGRESS quyết định 194).</summary>
    public static bool IsNight(DateTime inAt, DateTime outAt)
    {
        int presence = (int)Math.Round((outAt - inAt).TotalMinutes);
        return presence > 0 && WorkShiftRules.NightMinutes(inAt, outAt) * 2 >= presence;
    }

    /// <summary>Xét một lượt. Lượt chưa có giờ ra chỉ có số lần nghỉ và cờ đang nghỉ.</summary>
    public static BreakCheck Evaluate(DateTime inAt, DateTime? outAt, IEnumerable<BreakSpan> breaks, CinemaRules rules)
    {
        var list = breaks.ToList();
        bool onBreak = outAt == null && list.Any(b => b.EndAt == null);
        if (outAt is not DateTime o || o <= inAt) return BreakCheck.None with { Count = list.Count, OnBreak = onBreak };
        var minutes = list.Select(b => MinutesWithin(b, inAt, o)).ToList();
        int total = minutes.Sum(), longest = minutes.DefaultIfEmpty(0).Max();
        bool required = (o - inAt).TotalMinutes >= rules.BreakRequiredAfterHours * 60;
        bool night = IsNight(inAt, o);
        int need = night ? rules.NightBreakMinutes : rules.BreakMinutes;
        return new BreakCheck(list.Count, total, longest, required, required ? need : 0, night, required && longest < need, total > rules.BreakMaxMinutes, false);
    }

    /// <summary>Kiểm lần nghỉ quản lý thêm cho lượt đã có giờ ra (SPEC 3.24-08); trả lỗi theo ô.</summary>
    public static Dictionary<string, string> ValidateManual(DateTime inAt, DateTime? outAt, DateTime? start, DateTime? end, IEnumerable<BreakSpan> existing, string? reason)
    {
        var f = new Dictionary<string, string>();
        if (outAt == null) f["startAt"] = "Lượt chưa có giờ ra; nhân viên tự bấm nghỉ khi đang trong ca.";
        if (start == null) f["startAt"] = "Bạn nhập giờ bắt đầu nghỉ.";
        if (end == null) f["endAt"] = "Bạn nhập giờ kết thúc nghỉ.";
        else if (start != null && end <= start) f["endAt"] = "Giờ kết thúc phải sau giờ bắt đầu.";
        var r = reason?.Trim() ?? string.Empty;
        if (r.Length < ReasonMin || r.Length > ReasonMax) f["reason"] = $"Lý do từ {ReasonMin} đến {ReasonMax} ký tự.";
        if (f.Count > 0) return f;
        if (start < inAt || end > outAt) f["startAt"] = "Lần nghỉ phải nằm trong lượt chấm công.";
        else if (existing.Any(b => b.StartAt < end && start < (b.EndAt ?? outAt))) f["startAt"] = "Trùng với một lần nghỉ khác của lượt này.";
        return f;
    }
}
