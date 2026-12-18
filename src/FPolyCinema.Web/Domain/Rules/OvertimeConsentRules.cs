using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Giờ làm thêm mà một ca gây ra cho người được xếp (SPEC 3.24-01): số phút và các lý do.</summary>
public sealed record ShiftOvertime(int Minutes, List<string> Reasons)
{
    public bool Any => Minutes > 0;
    public string ReasonText => string.Join(", ", Reasons);
}

/// <summary>Trạng thái đồng ý làm thêm của một ca sau khi lưu.</summary>
public sealed record ConsentState(string? Status, int? Minutes, string? Reasons, DateTime? ConsentAt, string? Note);

/// <summary>
/// Đồng ý làm thêm khi quản lý xếp ca (BLLĐ 2019 Điều 107 khoản 1 điểm a; SPEC 3.24-01..04). Logic thuần, có unit test.
/// Giờ làm thêm của một ca = phần tăng lớn hơn giữa giờ làm thêm theo hồ sơ của ngày làm việc (ngày lễ, ngày nghỉ hằng tuần, vượt giờ bình thường)
/// và giờ vượt NormalWeeklyHours của tuần khi thêm ca đó; lấy số lớn hơn để không đếm trùng.
/// </summary>
public static class OvertimeConsentRules
{
    public const int MaxNoteLength = 300;
    public const string SelfNote = "Quản lý tự xếp ca cho mình.";
    public const string SwapNote = "Đồng ý khi nhận ca qua đổi ca.";

    public static ShiftOvertime OfShift(StaffInfo staff, ShiftSlot shift, IEnumerable<ShiftSlot> others, CinemaRules rules, IReadOnlySet<DateTime> holidays)
    {
        var mine = others.Where(o => shift.Id == 0 || o.Id != shift.Id).ToList();
        var day = WorkShiftRules.WorkDate(shift.StartAt);
        var reasons = new List<string>();

        double profile = 0;
        var sameDay = mine.Where(o => WorkShiftRules.WorkDate(o.StartAt) == day).ToList();
        if (WorkShiftRules.OvertimeOfDay(staff, day, sameDay, holidays) is { } before
            && WorkShiftRules.OvertimeOfDay(staff, day, sameDay.Append(shift), holidays) is { } after)
        {
            profile = after.Total - before.Total;
            if (after.Holiday - before.Holiday > 1e-9) reasons.Add("ngày lễ");
            if (after.RestDay - before.RestDay > 1e-9) reasons.Add("ngày nghỉ hằng tuần");
            if (after.Excess - before.Excess > 1e-9) reasons.Add("vượt giờ thỏa thuận");
        }

        var ws = WorkShiftRules.WeekStart(day);
        double weekBefore = mine.Where(o => WorkShiftRules.WeekStart(WorkShiftRules.WorkDate(o.StartAt)) == ws).Sum(o => o.Hours);
        double weekly = Math.Max(0, weekBefore + shift.Hours - rules.NormalWeeklyHours) - Math.Max(0, weekBefore - rules.NormalWeeklyHours);
        if (weekly > 1e-9) reasons.Add($"vượt {rules.NormalWeeklyHours} giờ/tuần");

        int minutes = (int)Math.Round(Math.Max(profile, weekly) * 60);
        return minutes > 0 ? new ShiftOvertime(minutes, reasons) : new ShiftOvertime(0, new List<string>());
    }

    /// <summary>
    /// Trạng thái sau khi quản lý lưu ca (SPEC 3.24-01): không làm thêm thì rỗng; quản lý tự xếp cho mình thì ACCEPTED;
    /// giữ nguyên người và giờ thì giữ câu trả lời cũ (chỉ cập nhật số giờ); còn lại chờ nhân viên đồng ý.
    /// </summary>
    public static ConsentState AfterSave(ShiftOvertime ot, bool selfScheduled, bool sameAssignment, ConsentState? old, DateTime now)
    {
        if (!ot.Any) return new ConsentState(null, null, null, null, null);
        if (selfScheduled) return new ConsentState(OvertimeConsentStatus.Accepted, ot.Minutes, ot.ReasonText, now, SelfNote);
        if (sameAssignment && old?.Status != null) return old with { Minutes = ot.Minutes, Reasons = ot.ReasonText };
        return new ConsentState(OvertimeConsentStatus.Pending, ot.Minutes, ot.ReasonText, null, null);
    }

    /// <summary>Trạng thái của ca người nhận sau khi duyệt đổi ca (SPEC 3.24-04): người nhận đã tích đồng ý khi gửi hoặc nhận yêu cầu.</summary>
    public static ConsentState AfterSwap(ShiftOvertime ot, DateTime now) => ot.Any
        ? new ConsentState(OvertimeConsentStatus.Accepted, ot.Minutes, ot.ReasonText, now, SwapNote)
        : new ConsentState(null, null, null, null, null);

    /// <summary>Lý do không trả lời được (SPEC 3.24-02); rỗng là trả lời được.</summary>
    public static List<string> CanRespond(int shiftUserId, DateTime shiftStart, string? status, int userId, DateTime now, string? note)
    {
        var r = new List<string>();
        if (shiftUserId != userId) r.Add("Chỉ người được xếp ca mới trả lời được.");
        if (status == null) r.Add("Ca này không có giờ làm thêm nên không cần đồng ý.");
        if (shiftStart <= now) r.Add("Ca đã bắt đầu nên không đổi câu trả lời được.");
        if ((note?.Trim().Length ?? 0) > MaxNoteLength) r.Add($"Lý do tối đa {MaxNoteLength} ký tự.");
        return r;
    }

    /// <summary>Ca cần quản lý xem lại (SPEC 3.24-03): bị từ chối, hoặc còn chờ khi đã bắt đầu.</summary>
    public static bool NeedsAttention(string? status, DateTime shiftStart, DateTime now) =>
        status == OvertimeConsentStatus.Declined || (status == OvertimeConsentStatus.Pending && shiftStart <= now);

    /// <summary>"1 giờ 30 phút làm thêm".</summary>
    public static string MinutesText(int minutes) => WorkShiftRules.Hours(minutes / 60.0);
}
