using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một ca được đem ra đổi, kèm việc đã có lượt chấm công hay chưa.</summary>
public sealed record SwapShift(ShiftSlot Slot, bool HasAttendance)
{
    public int Id => Slot.Id;
    public DateTime StartAt => Slot.StartAt;
}

/// <summary>Dữ liệu tạo yêu cầu đổi ca (SPEC 3.19-01).</summary>
public sealed record ShiftSwapInput(int? ShiftId, string? Kind, int? TargetUserId, int? TargetShiftId, string? Reason, bool OvertimeConsent);

/// <summary>Lịch của một người nhận ca: hồ sơ, các ca quanh ca nhận, ngày nghỉ cả ngày đã duyệt.</summary>
public sealed record SwapReceiver(StaffInfo Staff, IReadOnlyList<ShiftSlot> Schedule, IReadOnlyDictionary<DateTime, string>? LeaveDays);

/// <summary>Kết quả kiểm một người nhận ca: lý do chặn và lý do cần đồng ý làm thêm.</summary>
public sealed record SwapReceiveCheck(List<string> Conflicts, List<string> Overtime);

/// <summary>
/// Nhân viên tự đổi ca (SPEC 3.19-01..09). Logic thuần, có unit test. Đổi ca không được bỏ qua quy tắc xếp ca: mỗi người nhận một ca
/// được kiểm như xếp ca mới (WorkShiftRules.Validate) với lịch đã bỏ ca mình nhường đi.
/// </summary>
public static class ShiftSwapRules
{
    public const int MaxReasonLength = 300;
    public const int MinNoteLength = 5;

    /// <summary>Lỗi theo ô khi tạo yêu cầu (thiếu dữ liệu).</summary>
    public static Dictionary<string, string> Fields(ShiftSwapInput x)
    {
        var f = new Dictionary<string, string>();
        if (x.ShiftId == null) f["shiftId"] = "Bạn chọn ca muốn đổi.";
        if (!ShiftSwapKind.All.Contains(x.Kind)) f["kind"] = "Bạn chọn kiểu đổi ca.";
        else
        {
            if (x.Kind != ShiftSwapKind.Open && x.TargetUserId == null) f["targetUserId"] = "Bạn chọn người nhận.";
            if (x.Kind == ShiftSwapKind.Swap && x.TargetShiftId == null) f["targetShiftId"] = "Bạn chọn ca của người nhận.";
        }
        if ((x.Reason?.Trim().Length ?? 0) > MaxReasonLength) f["reason"] = $"Lý do tối đa {MaxReasonLength} ký tự.";
        return f;
    }

    /// <summary>
    /// Lý do một ca không đem ra đổi được (SPEC 3.19-02): không phải của người đó hoặc khác rạp, đã bắt đầu, đã có chấm công,
    /// còn dưới ShiftSwapCutoffHours giờ, đã có yêu cầu khác đang chờ. who là "Ca của bạn" hoặc "Ca của {tên}".
    /// </summary>
    public static List<string> ShiftProblems(SwapShift? shift, int ownerId, int cinemaId, bool hasOtherPending, DateTime now, CinemaRules rules, string who)
    {
        var c = new List<string>();
        if (shift == null) { c.Add($"{who} không còn trong lịch."); return c; }
        if (shift.Slot.UserId != ownerId) c.Add($"{who}: ca này không phải của người đó.");
        if (shift.Slot.CinemaId != cinemaId) c.Add($"{who}: ca thuộc rạp khác, không đổi giữa hai rạp.");
        if (shift.StartAt <= now) c.Add($"{who}: ca đã bắt đầu hoặc đã qua.");
        else if (shift.StartAt.AddHours(-rules.ShiftSwapCutoffHours) <= now)
            c.Add($"{who}: còn dưới {rules.ShiftSwapCutoffHours} giờ trước giờ vào ca ({Fmt.DateTime(shift.StartAt)}), không đổi được nữa.");
        if (shift.HasAttendance) c.Add($"{who}: ca đã có lượt chấm công.");
        if (hasOtherPending) c.Add($"{who}: ca đang có yêu cầu đổi khác chờ xử lý.");
        return c;
    }

    /// <summary>Người nhận hợp lệ: đồng nghiệp đang làm của cùng rạp, khác người tạo, không phải quản lý toàn chuỗi hay khách hàng.</summary>
    public static List<string> TargetProblems(StaffInfo? target, int requesterId, int cinemaId)
    {
        var c = new List<string>();
        if (target == null) { c.Add("Không tìm thấy người nhận."); return c; }
        if (target.Id == requesterId) c.Add("Không tự đổi ca với chính mình.");
        if (target.Role == Roles.Customer || (target.Role == Roles.Manager && target.CinemaId == null)) c.Add($"{target.FullName} không nhận ca qua chức năng này.");
        else if (target.CinemaId != cinemaId) c.Add($"{target.FullName} thuộc rạp khác.");
        if (!target.Active) c.Add($"Tài khoản của {target.FullName} đang bị khóa.");
        return c;
    }

    /// <summary>Lịch của người nhận sau khi đổi: bỏ ca nhường đi (nếu có) và ca nhận về, thêm ca nhận về với người nhận là người giữ.</summary>
    public static List<ShiftSlot> ScheduleAfter(SwapReceiver r, ShiftSlot incoming, int? outgoingId) =>
        r.Schedule.Where(s => s.Id != outgoingId && s.Id != incoming.Id).Append(incoming with { UserId = r.Staff.Id }).ToList();

    /// <summary>
    /// Kiểm một người nhận ca (SPEC 3.19-03, 3.19-04): mọi quy tắc xếp ca với lịch đã bỏ ca mình nhường đi, và các lý do cần đồng ý làm thêm
    /// (giờ tuần vượt NormalWeeklyHours, giờ làm thêm theo hồ sơ của ngày đó).
    /// </summary>
    public static SwapReceiveCheck Receive(SwapReceiver r, ShiftSlot incoming, int? outgoingId, DateTime now, CinemaRules rules, IReadOnlySet<DateTime> holidays)
    {
        var others = r.Schedule.Where(s => s.Id != outgoingId && s.Id != incoming.Id).ToList();
        var input = new WorkShiftInput(incoming.Id, incoming.CinemaId, r.Staff.Id, incoming.Position, incoming.StartAt, incoming.EndAt, null);
        var check = WorkShiftRules.Validate(input, r.Staff, others, now, rules, r.LeaveDays);
        var conflicts = check.Fields.Values.Concat(check.Conflicts).Select(m => m.Contains(r.Staff.FullName) ? m : $"{r.Staff.FullName}: {m}").ToList();
        return new SwapReceiveCheck(conflicts, OvertimeReasons(r, incoming, outgoingId, rules, holidays));
    }

    /// <summary>Lý do người nhận phải đồng ý làm thêm khi nhận ca này (SPEC 3.19-04); rỗng là không cần.</summary>
    public static List<string> OvertimeReasons(SwapReceiver r, ShiftSlot incoming, int? outgoingId, CinemaRules rules, IReadOnlySet<DateTime> holidays)
    {
        var reasons = new List<string>();
        var after = ScheduleAfter(r, incoming, outgoingId);
        var day = WorkShiftRules.WorkDate(incoming.StartAt);
        var ws = WorkShiftRules.WeekStart(day);
        double week = after.Where(s => WorkShiftRules.WeekStart(WorkShiftRules.WorkDate(s.StartAt)) == ws).Sum(s => s.Hours);
        if (week > rules.NormalWeeklyHours + 1e-9)
            reasons.Add($"{r.Staff.FullName}: tuần từ {Fmt.Date(ws)} có {WorkShiftRules.Hours(week)}, vượt {rules.NormalWeeklyHours} giờ bình thường.");
        var ot = WorkShiftRules.OvertimeOfDay(r.Staff, day, after.Where(s => WorkShiftRules.WorkDate(s.StartAt) == day), holidays);
        if (ot != null && ot.Total > 1e-9)
        {
            var parts = new List<string>();
            if (ot.Holiday > 0) parts.Add($"ngày lễ {WorkShiftRules.Hours(ot.Holiday)}");
            if (ot.RestDay > 0) parts.Add($"ngày nghỉ hằng tuần {WorkShiftRules.Hours(ot.RestDay)}");
            if (ot.Excess > 0) parts.Add($"vượt giờ thỏa thuận {WorkShiftRules.Hours(ot.Excess)}");
            reasons.Add($"{r.Staff.FullName}: ngày {Fmt.Date(day)} có làm thêm theo hồ sơ ({string.Join(", ", parts)}).");
        }
        return reasons;
    }

    /// <summary>Hạn của yêu cầu: giờ bắt đầu sớm nhất của các ca trong yêu cầu trừ ShiftSwapCutoffHours (SPEC 3.19-01).</summary>
    public static DateTime ExpiresAt(DateTime shiftStart, DateTime? targetShiftStart, CinemaRules rules)
    {
        var earliest = targetShiftStart is DateTime t && t < shiftStart ? t : shiftStart;
        return earliest.AddHours(-rules.ShiftSwapCutoffHours);
    }

    /// <summary>Ca còn đúng bản chụp lúc tạo yêu cầu (người giữ, giờ bắt đầu, giờ kết thúc) (SPEC 3.19-08).</summary>
    public static bool MatchesSnapshot(ShiftSlot? shift, int userId, DateTime startAt, DateTime endAt) =>
        shift != null && shift.UserId == userId && shift.StartAt == startAt && shift.EndAt == endAt;

    /// <summary>Lý do quản lý từ chối: 5–300 ký tự (SPEC 3.19-07).</summary>
    public static string? NoteError(string? note)
    {
        int n = (note ?? string.Empty).Trim().Length;
        return n < MinNoteLength || n > MaxReasonLength ? $"Bạn ghi lý do ({MinNoteLength}–{MaxReasonLength} ký tự)." : null;
    }

    /// <summary>Người duyệt phải khác người tạo và người nhận (SPEC 3.19-07).</summary>
    public static bool IsSelfApproval(int approverId, int requesterId, int? targetUserId) => approverId == requesterId || approverId == targetUserId;

    /// <summary>Đã quá hạn (chỉ áp cho yêu cầu còn chờ).</summary>
    public static bool IsExpired(string status, DateTime expiresAt, DateTime now) => ShiftSwapStatus.IsPending(status) && expiresAt <= now;
}
