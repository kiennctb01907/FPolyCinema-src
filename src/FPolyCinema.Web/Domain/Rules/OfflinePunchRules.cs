using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Cách xử lý một lần chấm gửi bù (SPEC 3.25-09).</summary>
public static class OfflineOutcome
{
    /// <summary>Ghi vào ca tại giờ chấm.</summary>
    public const string In = "IN";
    /// <summary>Ghi ra ca vào lượt đang mở tại giờ chấm.</summary>
    public const string Out = "OUT";
    /// <summary>Thành lượt chờ quản lý duyệt.</summary>
    public const string Pending = "PENDING";
    /// <summary>Bỏ, kèm lý do.</summary>
    public const string Drop = "DROP";
}

/// <summary>Trạng thái chấm công của một người khi xét lần chấm gửi bù tại giờ chấm at.</summary>
/// <param name="OpenIn">Giờ vào của lượt đang mở (null là không có lượt mở).</param>
/// <param name="HoldsCash">Người đó còn giữ ca két mở.</param>
/// <param name="LastBefore">Lần chấm gần nhất tại hoặc trước giờ chấm (giờ vào hoặc giờ ra).</param>
/// <param name="LaterPunch">Có giờ vào hoặc giờ ra nào sau giờ chấm (trạng thái đã khác so với lúc chấm).</param>
public sealed record OfflineState(DateTime? OpenIn, bool HoldsCash, AttendanceRules.LastPunch? LastBefore, bool LaterPunch);

/// <summary>Kết quả xét: cách xử lý, chiều (IN/OUT, cho lượt chờ duyệt) và lý do (bỏ hoặc chờ duyệt).</summary>
public sealed record OfflineDecision(string Outcome, string? Direction, string? Reason);

/// <summary>
/// Lần chấm lưu trên máy chấm công khi mất mạng rồi gửi bù (SPEC 3.25-08, 3.25-09). Máy chủ không tin giờ của máy: giờ chấm bằng giờ máy ghi
/// cộng độ lệch giữa giờ máy chủ và giờ máy lúc gửi. Logic thuần, có unit test.
/// </summary>
public static class OfflinePunchRules
{
    public const int ClientIdMax = 40;

    /// <summary>Giờ chấm đã hiệu chỉnh: clientAt + (serverNow − clientNow), làm tròn tới giây.</summary>
    public static DateTime AdjustedAt(DateTime clientAt, DateTime clientNow, DateTime serverNow)
    {
        var t = clientAt + (serverNow - clientNow);
        return new DateTime(t.Ticks - t.Ticks % TimeSpan.TicksPerSecond, t.Kind);
    }

    /// <summary>Mã lần chấm do máy tạo: 8–40 ký tự chữ, số, gạch ngang, gạch dưới.</summary>
    public static bool ValidClientId(string? id) =>
        id != null && id.Length >= 8 && id.Length <= ClientIdMax && id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Lý do bỏ vì giờ chấm (ở tương lai, quá OfflinePunchMaxHours giờ, tháng đã chốt bảng công), hoặc null.</summary>
    public static string? TimeProblem(DateTime at, DateTime serverNow, bool monthClosed, CinemaRules rules)
    {
        if (at > serverNow) return "Giờ chấm ở tương lai (đồng hồ của máy sai).";
        if (at < serverNow.AddHours(-rules.OfflinePunchMaxHours)) return $"Lần chấm cũ hơn {rules.OfflinePunchMaxHours} giờ.";
        if (monthClosed) return "Bảng công tháng đó đã chốt.";
        return null;
    }

    /// <summary>
    /// Chọn cách xử lý khi đã biết người (chọn tên hoặc nhận ra): lần chấm lặp lại thì bỏ; không khớp mặt, còn giữ két hoặc trạng thái đã khác
    /// thì chờ duyệt; còn lại không có lượt mở (hoặc lượt mở đã quá AttendanceStaleHours giờ) là vào ca, có lượt mở vào trước giờ chấm là ra ca.
    /// </summary>
    public static OfflineDecision Decide(bool matched, DateTime at, OfflineState s, CinemaRules rules)
    {
        bool active = s.OpenIn is DateTime oi && oi < at && !AttendanceRules.IsStale(oi, at, rules);
        string direction = active ? FacePunchDirection.Out : FacePunchDirection.In;
        if (AttendanceRules.RepeatPunch(s.LastBefore, at, rules) is { } repeat) return new OfflineDecision(OfflineOutcome.Drop, null, repeat);
        if (!matched) return new OfflineDecision(OfflineOutcome.Pending, direction, "Khuôn mặt chưa khớp với tên đã chọn.");
        if (s.LaterPunch || (s.OpenIn is DateTime o && o >= at))
            return new OfflineDecision(OfflineOutcome.Pending, direction, "Đã có lượt chấm sau giờ này, trạng thái đã khác lúc chấm.");
        if (active && s.HoldsCash) return new OfflineDecision(OfflineOutcome.Pending, direction, "Người này còn giữ ca két nên chưa ghi ra ca được.");
        return new OfflineDecision(active ? OfflineOutcome.Out : OfflineOutcome.In, direction, null);
    }
}
