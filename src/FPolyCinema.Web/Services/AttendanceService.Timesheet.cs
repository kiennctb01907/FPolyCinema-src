using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Trạng thái xác nhận bảng công của một người trong tháng (tính ra, không lưu) (SPEC 3.21-03, 3.21-06).</summary>
public enum ConfirmationState
{
    None,
    Confirmed,

    /// <summary>Đã xác nhận nhưng giờ tính công hoặc giờ đêm đã đổi sau đó.</summary>
    Changed,
}

/// <summary>Nhãn tiếng Việt và tông màu của trạng thái xác nhận (badge ở bảng công, UI A17-07, P9-08).</summary>
public static class TimesheetText
{
    public static StatusLabel Confirmation(ConfirmationState s) => s switch
    {
        ConfirmationState.Confirmed => new StatusLabel("Đã xác nhận", "success"),
        ConfirmationState.Changed => new StatusLabel("Đã thay đổi sau khi xác nhận", "warning"),
        _ => new StatusLabel("Chưa xác nhận", "neutral"),
    };
}

/// <summary>Khối "Xác nhận bảng công" của nhân viên cho một tháng đã qua ở một rạp (UI P9-08).</summary>
public sealed record MyTimesheet(DateTime Month, AttendanceSummaryRow? Row, TimesheetConfirmation? Confirmation, ConfirmationState State, List<string> Blockers, bool Closed);

/// <summary>Khối "Chốt bảng công" của quản lý cho một rạp và tháng (UI A17-07).</summary>
public sealed record TimesheetCloseView(DateTime Month, bool IsPast, TimesheetClose? Active, List<(TimesheetClose Close, string ClosedBy, string? ReopenedBy)> History,
    List<string> Blockers, int People, int Unconfirmed);

/// <summary>Lần chốt đang hiệu lực kèm tên người chốt (UI A17-05).</summary>
public sealed record TimesheetCloseInfo(TimesheetClose Close, string ClosedBy);

/// <summary>Đề nghị nhân viên gửi (SPEC 3.21-04): AttendanceId là sửa một lượt; rỗng thì WorkShiftId là báo thiếu lượt cho ca đó.</summary>
public sealed record AttendanceCorrectionInput(int? AttendanceId, int? WorkShiftId, DateTime? ClockInAt, DateTime? ClockOutAt, string? Reason);

/// <summary>Một đề nghị kèm tên người gửi và giờ hiện tại của lượt, để quản lý duyệt (UI A17-06).</summary>
public sealed record AttendanceCorrectionView(AttendanceCorrection Correction, string UserName, AttendanceTimes? Current, ShiftSlot? Shift);

/// <summary>
/// Bảng công (SPEC 3.21): làm thêm đã duyệt, đề nghị sửa giờ của nhân viên, nhân viên xác nhận và quản lý rạp chốt, mở lại bảng công tháng.
/// </summary>
public partial class AttendanceService
{
    private const string EmployeeReasonPrefix = "Theo đề nghị của nhân viên: ";

    private AttendancePay PayOf(ShiftSlot? shift, Attendance a) => AttendanceRules.Pay(shift, Effective(a), a.ExtraApprovedMinutes, _rules);

    private static ConfirmationState StateOf(TimesheetConfirmation? c, AttendanceSummaryRow r) =>
        c == null ? ConfirmationState.None
        : c.PaidMinutes == r.PaidMinutes && c.NightMinutes == r.PaidNightMinutes ? ConfirmationState.Confirmed
        : ConfirmationState.Changed;

    private static string MonthText(DateTime month) => $"{month:MM/yyyy}";

    /// <summary>
    /// Tháng đã chốt thì không thay đổi số liệu công (SPEC 3.21-08). Trong transaction thì khóa dòng chốt (hoặc khoảng trống của nó) tới hết
    /// transaction, nên chốt tháng và sửa giờ không chen nhau.
    /// </summary>
    public static void EnsureMonthOpen(int cinemaId, DateTime month, SqlConnection conn, SqlTransaction tx)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        if (TimesheetCloseDAL.Active(cinemaId, first, conn, tx) != null)
            throw new BusinessRuleException(ErrorCodes.TimesheetClosed,
                $"Bảng công tháng {MonthText(first)} của rạp đã chốt nên không thay đổi được. Quản lý rạp mở lại tháng (ghi lý do) nếu cần sửa.");
    }

    private static string? ReasonError(string? reason, string label)
    {
        var r = (reason ?? string.Empty).Trim();
        return r.Length is < 5 or > 300 ? $"Bạn ghi {label} (5–300 ký tự)." : null;
    }

    /// <summary>Lần chốt đang hiệu lực của tháng chứa ngày vận hành date, hoặc null.</summary>
    public TimesheetCloseInfo? ActiveClose(int cinemaId, DateTime date) =>
        TimesheetCloseDAL.Active(cinemaId, new DateTime(date.Year, date.Month, 1)) is { } c ? new TimesheetCloseInfo(c, UserDAL.GetById(c.ClosedBy)?.FullName ?? string.Empty) : null;

    // ------------------------------------------------------------------ làm thêm (SPEC 3.21-02)

    /// <summary>Quản lý ca hoặc quản lý rạp duyệt số phút làm thêm được tính của một lượt (0 là không tính); duyệt lại để đổi số phút.</summary>
    public void ApproveExtra(int attendanceId, int? minutes, string? reason, int by, int? scopeCinemaId)
    {
        var a0 = AttendanceDAL.GetById(attendanceId);
        if (a0 == null || !CinemaScopeRules.CanAccess(scopeCinemaId, a0.CinemaId)) throw CategoryService.NotFound("Không tìm thấy lượt chấm công.");
        ApprovalRules.EnsureDifferentApprover(a0.UserId, by);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var a = AttendanceDAL.GetById(attendanceId, conn, tx)!;
            var shift = a.WorkShiftId is int sid && WorkShiftDAL.GetById(sid, conn, tx) is { } ws ? Slot(ws) : null;
            var pay = AttendanceRules.Pay(shift, Effective(a), null, _rules);
            if (pay.ExtraCandidateMinutes == 0) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Lượt này không có giờ làm thêm để duyệt.");
            var errors = new Dictionary<string, string>();
            if (minutes is not int m || m < 0 || m > pay.ExtraCandidateMinutes) errors["minutes"] = $"Bạn nhập số phút từ 0 tới {pay.ExtraCandidateMinutes}.";
            if (ReasonError(reason, "lý do") is { } re) errors["reason"] = re;
            if (errors.Count > 0) throw FieldErrors.Of(errors);
            EnsureMonthOpen(a.CinemaId, AttendanceRules.MonthOf(Effective(a).In), conn, tx);
            a.ExtraApprovedMinutes = minutes;
            a.ExtraApprovedBy = by;
            a.ExtraApprovedAt = now;
            AttendanceDAL.Update(a, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.AttendanceExtraApproved, EntityType = "Attendances", EntityId = a.Id.ToString(), CreatedAt = now,
                Detail = $"Duyệt làm thêm cho {UserDAL.GetById(a.UserId, conn, tx)!.FullName}, lượt {Fmt.DateTime(Effective(a).In)} – {Fmt.DateTime(Effective(a).Out)}: " +
                         $"tính {AttendanceRules.HoursText(minutes!.Value)} trên {AttendanceRules.HoursText(pay.ExtraCandidateMinutes)}; lý do: {reason!.Trim()}",
            }, conn, tx);
        });
    }

    // ------------------------------------------------------------------ đề nghị sửa giờ (SPEC 3.21-04, 3.21-05)

    /// <summary>Tháng của đề nghị: tháng của lượt (giờ vào đang dùng), của ca, hoặc của giờ vào đề nghị nếu ca đã bị xóa (SPEC 3.21-09).</summary>
    private static DateTime MonthOfCorrection(AttendanceCorrection c, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        if (c.AttendanceId is int aid && AttendanceDAL.GetById(aid, conn, tx) is { } a) return AttendanceRules.MonthOf(Effective(a).In);
        if (c.WorkShiftId is int sid && WorkShiftDAL.GetById(sid, conn, tx) is { } s) return AttendanceRules.MonthOf(s.StartAt);
        return AttendanceRules.MonthOf(c.ClockInAt);
    }

    /// <summary>Nhân viên gửi đề nghị sửa giờ cho lượt của mình, hoặc báo thiếu lượt cho ca của mình (SPEC 3.21-04).</summary>
    public int CreateCorrection(int userId, AttendanceCorrectionInput x)
    {
        var now = _clock.Now;
        var errors = AttendanceRules.ValidateAdjust(x.ClockInAt, x.ClockOutAt, x.Reason, now);
        if (x.ClockOutAt == null) errors.TryAdd("clockOutAt", "Bạn nhập giờ ra.");
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        DateTime clockIn = x.ClockInAt!.Value, clockOut = x.ClockOutAt!.Value;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var c = new AttendanceCorrection
            {
                UserId = userId, ClockInAt = clockIn, ClockOutAt = clockOut, Reason = x.Reason!.Trim(), Status = AttendanceCorrectionStatus.Pending, CreatedAt = now,
            };
            if (x.AttendanceId is int aid)
            {
                var a = AttendanceDAL.GetById(aid, conn, tx);
                if (a == null || a.UserId != userId) throw CategoryService.NotFound("Không tìm thấy lượt chấm công.");
                var t = Effective(a);
                if (t.Out == null && a.MissedOutAt == null && !IsStaleOpen(a, now, _rules))
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Lượt này đang mở. Bạn bấm Ra ca khi hết ca; nếu quên thì gửi đề nghị sau.");
                if (t.In == clockIn && t.Out == clockOut) throw FieldErrors.Of("clockInAt", "Giờ đề nghị giống giờ hiện tại của lượt.");
                if (AttendanceCorrectionDAL.PendingFor(aid, null, conn, tx) != null)
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Lượt này đã có đề nghị sửa đang chờ duyệt. Bạn hủy đề nghị cũ nếu muốn gửi lại.");
                EnsureMonthOpen(a.CinemaId, AttendanceRules.MonthOf(t.In), conn, tx);
                EnsureMonthOpen(a.CinemaId, AttendanceRules.MonthOf(clockIn), conn, tx);
                c.AttendanceId = aid;
                c.WorkShiftId = a.WorkShiftId;
                c.CinemaId = a.CinemaId;
            }
            else if (x.WorkShiftId is int sid)
            {
                var s = WorkShiftDAL.GetById(sid, conn, tx);
                if (s == null || s.UserId != userId) throw CategoryService.NotFound("Không tìm thấy ca.");
                if (s.StartAt > now) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Ca chưa bắt đầu nên chưa báo thiếu lượt được.");
                if (WorkShiftDAL.HasAttendance(sid, conn, tx))
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Ca này đã có lượt chấm công. Bạn gửi đề nghị sửa ở dòng lượt đó.");
                if (AttendanceCorrectionDAL.PendingFor(null, sid, conn, tx) != null)
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Ca này đã có đề nghị đang chờ duyệt. Bạn hủy đề nghị cũ nếu muốn gửi lại.");
                EnsureMonthOpen(s.CinemaId, AttendanceRules.MonthOf(s.StartAt), conn, tx);
                EnsureMonthOpen(s.CinemaId, AttendanceRules.MonthOf(clockIn), conn, tx);
                c.WorkShiftId = sid;
                c.CinemaId = s.CinemaId;
            }
            else throw FieldErrors.Of("attendanceId", "Bạn chọn lượt hoặc ca cần sửa.");
            return AttendanceCorrectionDAL.Insert(c, conn, tx);
        });
    }

    /// <summary>Nhân viên hủy đề nghị của mình khi còn chờ (SPEC 3.21-04).</summary>
    public void CancelCorrection(int id, int userId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = AttendanceCorrectionDAL.Lock(id, conn, tx);
            if (c == null || c.UserId != userId) throw CategoryService.NotFound("Không tìm thấy đề nghị.");
            if (c.Status != AttendanceCorrectionStatus.Pending) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Đề nghị không còn chờ duyệt.");
            c.Status = AttendanceCorrectionStatus.Cancelled;
            c.DecidedBy = userId;
            c.DecidedAt = now;
            AttendanceCorrectionDAL.Update(c, conn, tx);
        });
    }

    private static AttendanceCorrection LoadPendingCorrection(int id, int? scopeCinemaId, SqlConnection conn, SqlTransaction tx)
    {
        var c = AttendanceCorrectionDAL.Lock(id, conn, tx);
        if (c == null || !CinemaScopeRules.CanAccess(scopeCinemaId, c.CinemaId)) throw CategoryService.NotFound("Không tìm thấy đề nghị.");
        if (c.Status != AttendanceCorrectionStatus.Pending) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Đề nghị không còn chờ duyệt.");
        return c;
    }

    private static string DescribeCorrection(AttendanceCorrection c, string name) =>
        $"{name} đề nghị {(c.AttendanceId == null ? "thêm lượt" : "sửa lượt")} {Fmt.DateTime(c.ClockInAt)} – {Fmt.DateTime(c.ClockOutAt)}; lý do: {c.Reason}";

    /// <summary>
    /// Duyệt đề nghị (SPEC 3.21-05): làm như quản lý sửa lượt hoặc thêm lượt, người sửa là người duyệt, lý do ghi "Theo đề nghị của nhân viên: …".
    /// </summary>
    public void ApproveCorrection(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = LoadPendingCorrection(id, scopeCinemaId, conn, tx);
            ApprovalRules.EnsureDifferentApprover(c.UserId, by);
            var staff = UserDAL.GetById(c.UserId, conn, tx)!;
            var reason = EmployeeReasonPrefix + c.Reason;
            if (reason.Length > 300) reason = reason[..300];
            if (c.AttendanceId is int aid)
            {
                var a = AttendanceDAL.GetById(aid, conn, tx) ?? throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Lượt chấm công không còn. Bạn từ chối đề nghị này.");
                AdjustCore(a, c.ClockInAt, c.ClockOutAt, reason, by, now, conn, tx);
            }
            else
            {
                if (c.WorkShiftId is int sid && WorkShiftDAL.HasAttendance(sid, conn, tx))
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Ca này đã có lượt chấm công. Bạn từ chối đề nghị và sửa lượt đó nếu cần.");
                AddManualCore(c.CinemaId, staff, c.ClockInAt, c.ClockOutAt, reason, by, now, c.WorkShiftId, conn, tx);
            }
            c.Status = AttendanceCorrectionStatus.Approved;
            c.DecidedBy = by;
            c.DecidedAt = now;
            AttendanceCorrectionDAL.Update(c, conn, tx);
            AuditCorrection(c, by, AuditAction.AttendanceCorrectionApproved, "Duyệt: " + DescribeCorrection(c, staff.FullName), now, conn, tx);
        });
    }

    /// <summary>Từ chối đề nghị, bắt buộc lý do 5–300 ký tự (SPEC 3.21-05).</summary>
    public void RejectCorrection(int id, string? note, int by, int? scopeCinemaId)
    {
        if (ReasonError(note, "lý do từ chối") is { } err) throw FieldErrors.Of("note", err);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = LoadPendingCorrection(id, scopeCinemaId, conn, tx);
            ApprovalRules.EnsureDifferentApprover(c.UserId, by);
            c.Status = AttendanceCorrectionStatus.Rejected;
            c.DecidedBy = by;
            c.DecidedAt = now;
            c.DecisionNote = note!.Trim();
            AttendanceCorrectionDAL.Update(c, conn, tx);
            AuditCorrection(c, by, AuditAction.AttendanceCorrectionRejected,
                $"Từ chối: {DescribeCorrection(c, UserDAL.GetById(c.UserId, conn, tx)?.FullName ?? string.Empty)}. Lý do từ chối: {c.DecisionNote}", now, conn, tx);
        });
    }

    private static void AuditCorrection(AttendanceCorrection c, int by, string action, string detail, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = action, EntityType = "AttendanceCorrections", EntityId = c.Id.ToString(), Detail = detail, CreatedAt = now }, conn, tx);

    /// <summary>Đề nghị đang chờ của một rạp kèm giờ hiện tại của lượt (UI A17-06).</summary>
    public List<AttendanceCorrectionView> PendingCorrections(int cinemaId, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var users = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        return AttendanceCorrectionDAL.PendingByCinema(cinemaId).Select(c =>
        {
            var a = c.AttendanceId is int aid ? AttendanceDAL.GetById(aid) : null;
            var s = c.WorkShiftId is int sid ? WorkShiftDAL.GetById(sid) : null;
            return new AttendanceCorrectionView(c, users.GetValueOrDefault(c.UserId, $"#{c.UserId}"), a == null ? null : Effective(a), s == null ? null : Slot(s));
        }).ToList();
    }

    // ------------------------------------------------------------------ xác nhận và chốt (SPEC 3.21-06..09)

    /// <summary>Lý do chưa xác nhận hoặc chưa chốt được: lượt mở hoặc quên ra ca, làm thêm chờ duyệt, đề nghị chờ, lượt khuôn mặt chờ (tùy forClose).</summary>
    private List<string> MonthBlockers(int cinemaId, DateTime month, int? userId, bool forClose)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var lines = MonthLines(cinemaId, first, userId, UserDAL.GetAll().ToDictionary(u => u.Id));
        string Who(AttendanceLine l) => userId == null ? $"{l.UserName} " : string.Empty;
        var reasons = new List<string>();
        foreach (var l in lines.Where(l => l.Attendance != null && l.Times!.Out == null))
            reasons.Add($"Lượt {Who(l)}vào {Fmt.DateTime(l.Times!.In)} chưa có giờ ra (đang mở hoặc quên ra ca).");
        foreach (var l in lines.Where(l => l.Pay.ExtraPending))
            reasons.Add($"Lượt {Who(l)}{Fmt.DateTime(l.Times!.In)} – {Fmt.DateTime(l.Times.Out)} có {AttendanceRules.HoursText(l.Pay.ExtraCandidateMinutes)} làm thêm chờ duyệt.");
        var names = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        foreach (var c in AttendanceCorrectionDAL.PendingByCinema(cinemaId).Where(c => (userId == null || c.UserId == userId) && MonthOfCorrection(c) == first))
            reasons.Add($"Đề nghị sửa giờ {(userId == null ? $"của {names.GetValueOrDefault(c.UserId)} " : string.Empty)}({Fmt.DateTime(c.ClockInAt)} – {Fmt.DateTime(c.ClockOutAt)}) đang chờ duyệt.");
        if (forClose)
        {
            int faces = FacePunchDAL.PendingBetween(cinemaId, BusinessDayRules.DayStart(first), BusinessDayRules.DayStart(first.AddMonths(1)));
            if (faces > 0) reasons.Add($"{faces} lượt chấm khuôn mặt chờ duyệt.");
        }
        return reasons;
    }

    /// <summary>Khối xác nhận bảng công của một người cho tháng đã qua ở một rạp (SPEC 3.21-06).</summary>
    public MyTimesheet MyTimesheetOf(int userId, int cinemaId, DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var row = BuildSummary(cinemaId, first, userId).FirstOrDefault(r => r.UserId == userId);
        var conf = TimesheetConfirmationDAL.Of(userId, cinemaId, first);
        return new MyTimesheet(first, row, conf, row == null ? ConfirmationState.None : StateOf(conf, row), row == null ? new() : MonthBlockers(cinemaId, first, userId, false),
            TimesheetCloseDAL.Active(cinemaId, first) != null);
    }

    /// <summary>Nhân viên xác nhận đúng bảng công tháng đã qua (SPEC 3.21-06); xác nhận lại được khi số liệu đã đổi. Tháng đã chốt vẫn xác nhận được.</summary>
    public void Confirm(int userId, int cinemaId, DateTime month)
    {
        var now = _clock.Now;
        var first = new DateTime(month.Year, month.Month, 1);
        if (!AttendanceRules.IsPastMonth(first, now)) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Chỉ xác nhận được bảng công của tháng đã qua.");
        var t = MyTimesheetOf(userId, cinemaId, first);
        if (t.Row == null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Tháng {MonthText(first)} bạn không có ca hay lượt chấm công nào ở rạp này.");
        if (t.Blockers.Count > 0)
            throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Chưa xác nhận được: " + string.Join(" ", t.Blockers), new { reasons = t.Blockers });
        if (t.State == ConfirmationState.Confirmed) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn đã xác nhận bảng công tháng này.");
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = TimesheetConfirmationDAL.Of(userId, cinemaId, first, conn, tx) ?? new TimesheetConfirmation { UserId = userId, CinemaId = cinemaId, Month = first };
            c.PaidMinutes = t.Row.PaidMinutes;
            c.NightMinutes = t.Row.PaidNightMinutes;
            c.ConfirmedAt = now;
            if (c.Id == 0) TimesheetConfirmationDAL.Insert(c, conn, tx); else TimesheetConfirmationDAL.Update(c, conn, tx);
        });
    }

    /// <summary>Khối chốt bảng công của rạp và tháng (UI A17-07).</summary>
    public TimesheetCloseView CloseView(int cinemaId, DateTime month, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var first = new DateTime(month.Year, month.Month, 1);
        var active = TimesheetCloseDAL.Active(cinemaId, first);
        bool past = AttendanceRules.IsPastMonth(first, _clock.Now);
        var rows = BuildSummary(cinemaId, first, null).Where(r => r.Shifts > 0 || r.Unscheduled > 0).ToList();
        var names = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        var history = TimesheetCloseDAL.History(cinemaId, first)
            .Select(h => (h, names.GetValueOrDefault(h.ClosedBy, string.Empty), h.ReopenedBy is int r ? names.GetValueOrDefault(r) : null)).ToList();
        return new TimesheetCloseView(first, past, active, history, past && active == null ? MonthBlockers(cinemaId, first, null, true) : new(),
            rows.Count, rows.Count(r => r.Confirmation != ConfirmationState.Confirmed));
    }

    /// <summary>Quản lý rạp chốt bảng công tháng đã qua (SPEC 3.21-07); người chưa xác nhận không chặn.</summary>
    public void CloseMonth(int cinemaId, DateTime month, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var now = _clock.Now;
        var first = new DateTime(month.Year, month.Month, 1);
        if (!AttendanceRules.IsPastMonth(first, now)) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Chỉ chốt được tháng đã qua.");
        DBUtil.InTransaction((conn, tx) =>
        {
            // Khóa trước (UPDLOCK, HOLDLOCK) để không ai sửa giờ của tháng này trong lúc xét điều kiện chốt
            if (TimesheetCloseDAL.Active(cinemaId, first, conn, tx) != null)
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Bảng công tháng {MonthText(first)} đã chốt.");
            var view = CloseView(cinemaId, first, null);
            if (view.Blockers.Count > 0)
                throw new BusinessRuleException(ErrorCodes.TimesheetCloseBlocked, $"Chưa chốt được bảng công tháng {MonthText(first)}: " + string.Join(" ", view.Blockers),
                    new { reasons = view.Blockers });
            var c = new TimesheetClose { CinemaId = cinemaId, Month = first, ClosedBy = by, ClosedAt = now };
            TimesheetCloseDAL.Insert(c, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.TimesheetClosed, EntityType = "TimesheetCloses", EntityId = c.Id.ToString(), CreatedAt = now,
                Detail = $"Chốt bảng công tháng {MonthText(first)} của {CinemaDAL.GetById(cinemaId, conn, tx)?.Name}: {view.People} người, {view.Unconfirmed} người chưa xác nhận.",
            }, conn, tx);
        });
    }

    /// <summary>Quản lý rạp mở lại tháng đã chốt, bắt buộc lý do (SPEC 3.21-08); lịch sử chốt được giữ.</summary>
    public void ReopenMonth(int cinemaId, DateTime month, string? reason, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        if (ReasonError(reason, "lý do mở lại") is { } err) throw FieldErrors.Of("reason", err);
        var now = _clock.Now;
        var first = new DateTime(month.Year, month.Month, 1);
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = TimesheetCloseDAL.Active(cinemaId, first, conn, tx)
                ?? throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Bảng công tháng {MonthText(first)} chưa chốt.");
            // Tháng đã chốt lương thì không mở lại bảng công (SPEC 3.26-12)
            if (PayrollRunDAL.Find(cinemaId, first, conn, tx) is { Status: PayrollRunStatus.Locked })
                throw new BusinessRuleException(ErrorCodes.PayrollLocked,
                    $"Bảng lương tháng {MonthText(first)} đã chốt nên không mở lại bảng công. Sai sót ghi truy lĩnh hoặc truy thu vào bảng lương tháng sau.");
            c.ReopenedBy = by;
            c.ReopenedAt = now;
            c.ReopenReason = reason!.Trim();
            TimesheetCloseDAL.Update(c, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.TimesheetReopened, EntityType = "TimesheetCloses", EntityId = c.Id.ToString(), CreatedAt = now,
                Detail = $"Mở lại bảng công tháng {MonthText(first)} của {CinemaDAL.GetById(cinemaId, conn, tx)?.Name}; lý do: {c.ReopenReason}",
            }, conn, tx);
        });
    }
}
