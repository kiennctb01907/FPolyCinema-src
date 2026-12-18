using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một dòng chấm công: một ca (có hoặc chưa có lượt) hoặc một lượt ngoài lịch.</summary>
public sealed record AttendanceLine(int UserId, string UserName, string Role, ShiftSlot? Shift, Attendance? Attendance, AttendanceVerdict Verdict, string? AdjusterName,
    AttendancePay Pay)
{
    public AttendanceTimes? Times => Attendance == null ? null : AttendanceService.Effective(Attendance);

    /// <summary>Các lần nghỉ giữa giờ của lượt và kết quả xét (SPEC 3.24-07, UI P9-10, A17-08).</summary>
    public List<AttendanceBreak> Breaks { get; init; } = new();
    public BreakCheck BreakCheck { get; init; } = BreakCheck.None;

    /// <summary>Các lần bấm trên điện thoại của lượt, kèm khoảng cách tới rạp lúc chấm (SPEC 3.25-10, UI A17-08).</summary>
    public List<MobilePunch> MobilePunches { get; init; } = new();
}

/// <summary>Trang chấm công của chính nhân viên (UI P9).</summary>
public sealed record MyAttendance(int CinemaId, string CinemaName, Attendance? Open, bool OpenIsStale, PosShift? CashShift, List<AttendanceLine> Today,
    List<(ShiftSlot Shift, string CinemaName)> Upcoming, List<AttendanceLine> Month)
{
    /// <summary>Tháng đang xem (ngày 1) và tháng hiện tại (SPEC 3.21-06, UI P9-06).</summary>
    public DateTime MonthStart { get; init; }
    public DateTime CurrentMonth { get; init; }

    /// <summary>Tháng đang xem đã chốt ở rạp đang làm (SPEC 3.21-08).</summary>
    public bool MonthClosed { get; init; }

    /// <summary>Đề nghị sửa giờ của chính người đó, mới nhất trước (UI P9-07).</summary>
    public List<AttendanceCorrection> Corrections { get; init; } = new();

    /// <summary>Khối xác nhận bảng công của tháng đang xem nếu đã qua (UI P9-08).</summary>
    public MyTimesheet? Timesheet { get; init; }

    /// <summary>Lần nghỉ giữa giờ đang mở của lượt đang mở (UI P9-10).</summary>
    public AttendanceBreak? OpenBreak { get; init; }
}

/// <summary>
/// Một dòng bảng công tháng (SPEC 3.17-11); thêm số ngày nghỉ có lương, không lương đã duyệt trong tháng (SPEC 3.18-15); giờ tính công, giờ đêm
/// tính công, làm thêm đã duyệt, số lượt làm thêm chờ duyệt và trạng thái xác nhận (SPEC 3.21-03).
/// </summary>
public sealed record AttendanceSummaryRow(int UserId, string UserName, string Role, int Shifts, int ScheduledMinutes, int WorkedMinutes, int NightMinutes,
    int Late, int LeftEarly, int Absent, int ForgotOut, int Unscheduled, decimal PaidLeaveDays = 0, decimal UnpaidLeaveDays = 0,
    int PaidMinutes = 0, int PaidNightMinutes = 0, int ExtraApprovedMinutes = 0, int ExtraPending = 0, ConfirmationState Confirmation = ConfirmationState.None,
    int BreakMinutes = 0, int MissingBreaks = 0);

/// <summary>Số người theo trạng thái hôm nay ở trang Vận hành ca (SPEC 3.17-17).</summary>
public sealed record AttendanceCounts(int Working, int NotIn, int ForgotOut, int Absent);

/// <summary>
/// Chấm công (SPEC 3.17-06..11). Giờ bấm gốc không đổi; quản lý sửa thì ghi giờ sửa, lý do, người sửa. Lịch không chặn vào ca;
/// thao tác bán, soát vé, bếp thì đòi đang chấm công (RequireClockedIn).
/// </summary>
public partial class AttendanceService
{
    private readonly IClock _clock;
    private readonly CinemaRules _rules;

    public AttendanceService(IClock clock, CinemaRules rules)
    {
        _clock = clock;
        _rules = rules;
    }

    public static AttendanceTimes Effective(Attendance a) => new(a.AdjustedInAt ?? a.ClockInAt, a.AdjustedOutAt ?? a.ClockOutAt);

    private static ShiftSlot Slot(WorkShift s) => new(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt);

    /// <summary>Khoảng của ngày vận hành [06:00, 06:00 hôm sau).</summary>
    public static (DateTime From, DateTime Until) DayWindow(DateTime date) => (BusinessDayRules.DayStart(date), BusinessDayRules.DayStart(date.Date.AddDays(1)));

    /// <summary>
    /// Người thao tác phải đang chấm công ở rạp này (SPEC 3.17-07). Gọi trong transaction thì khóa lượt chấm công, nên không ra ca chen giữa được.
    /// </summary>
    public static void RequireClockedIn(int userId, int cinemaId, DateTime now, CinemaRules rules, string action, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var open = AttendanceDAL.GetOpenByUser(userId, conn, tx);
        if (open != null && open.CinemaId == cinemaId && !AttendanceRules.IsStale(Effective(open).In, now, rules))
        {
            // Đang nghỉ giữa giờ thì chưa thao tác được (SPEC 3.24-06)
            if (AttendanceBreakDAL.OpenOf(open.Id, conn, tx) != null) throw new BusinessRuleException(ErrorCodes.ClockInRequired, OnBreakMessage(action));
            return;
        }
        string message = open == null || open.CinemaId != cinemaId
            ? $"Bạn cần vào ca (chấm công) ở rạp này trước khi {action}. Mở trang Chấm công và bấm Vào ca."
            : $"Lượt chấm công từ {Fmt.DateTime(Effective(open).In)} đã quá {rules.AttendanceStaleHours} giờ nên coi như quên ra ca. Bạn chấm Vào ca lại trước khi {action}; quản lý ca sẽ điền giờ ra cho lượt cũ.";
        throw new BusinessRuleException(ErrorCodes.ClockInRequired, message);
    }

    // ------------------------------------------------------------------ nhân viên tự chấm

    /// <summary>Tự bấm vào ca; mobile khác null là bấm trên điện thoại đã xét điều kiện (Source MOBILE, ghi MobilePunches, SPEC 3.25-04).</summary>
    public Attendance ClockIn(int userId, int cinemaId, MobileContext? mobile = null)
    {
        return DBUtil.InTransaction((conn, tx) =>
        {
            EnsureNotFaceOnly(userId, conn, tx);
            var now = _clock.Now;
            var a = Open(userId, cinemaId, now, mobile == null ? AttendanceSource.Self : AttendanceSource.Mobile, _rules, conn, tx);
            if (mobile != null) MobilePunchService.Record(mobile, a, MobilePunchAction.In, now, conn, tx);
            return a;
        });
    }

    /// <summary>
    /// Ra ca. Lượt đã quá AttendanceStaleHours giờ thì không ghi giờ ra bằng giờ hiện tại (sẽ thành ca vài chục giờ) mà đánh dấu quên ra ca
    /// (SPEC 3.17-20); kết quả có MissedOutAt để trang báo cho nhân viên.
    /// </summary>
    public Attendance ClockOut(int userId, MobileContext? mobile = null)
    {
        return DBUtil.InTransaction((conn, tx) =>
        {
            EnsureNotFaceOnly(userId, conn, tx);
            var a = AttendanceDAL.GetOpenByUser(userId, conn, tx) ?? throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn chưa vào ca nên không có gì để ra ca.");
            var now = _clock.Now;
            if (!IsStaleOpen(a, now, _rules))
            {
                Close(a, now, conn, tx);
                if (mobile != null) MobilePunchService.Record(mobile, a, MobilePunchAction.Out, now, conn, tx);
                return a;
            }
            if (PosShiftDAL.GetOpenByUser(a.UserId, conn, tx) is { } cash)
                throw new BusinessRuleException(ErrorCodes.CashShiftStillOpen, CashShiftOpenMessage(cash.TerminalCode), new { closeUrl = "/pos/close-shift" });
            return MarkMissed(a, now, conn, tx);
        });
    }

    /// <summary>Giờ vào của lượt đang mở nhưng đã quên ra ca (quá AttendanceStaleHours giờ), để trang báo khi người đó vào ca lại.</summary>
    public DateTime? StaleOpenFrom(int userId)
    {
        var o = AttendanceDAL.GetOpenByUser(userId);
        return o != null && IsStaleOpen(o, _clock.Now, _rules) ? Effective(o).In : null;
    }

    /// <summary>Lượt đang mở đã quá AttendanceStaleHours giờ: coi là quên ra ca, không dùng để thao tác, lần chấm tiếp theo là vào ca.</summary>
    public static bool IsStaleOpen(Attendance open, DateTime now, CinemaRules rules) => AttendanceRules.IsStale(Effective(open).In, now, rules);

    /// <summary>
    /// Đánh dấu quên ra ca (SPEC 3.17-20): không ghi giờ ra; lượt thôi là lượt đang mở và không tính công cho tới khi quản lý ca
    /// điền giờ ra đúng (SPEC 3.17-10). Giờ bấm gốc giữ nguyên.
    /// </summary>
    public static Attendance MarkMissed(Attendance open, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        open.MissedOutAt = now;
        AttendanceDAL.Update(open, conn, tx);
        return open;
    }

    /// <summary>Người đã đăng ký khuôn mặt chỉ chấm tại máy chấm công (SPEC 3.20-09).</summary>
    private static void EnsureNotFaceOnly(int userId, SqlConnection conn, SqlTransaction tx)
    {
        if (FaceEnrollmentDAL.Exists(userId, conn, tx))
            throw new BusinessRuleException(ErrorCodes.FaceNotAllowed,
                "Bạn đã đăng ký chấm công bằng khuôn mặt nên chấm công tại máy chấm công của rạp. Muốn tự bấm trên tài khoản thì rút lại đồng ý ở trang này.",
                new { reasons = new[] { "Chấm công tại máy chấm công của rạp." } });
    }

    /// <summary>
    /// Mở lượt chấm công (SPEC 3.17-06): người đó chưa có lượt mở; gắn ca được phân ở rạp đó nếu khớp giờ. Dùng chung cho tự bấm và máy chấm công.
    /// </summary>
    public static Attendance Open(int userId, int cinemaId, DateTime now, string source, CinemaRules rules, SqlConnection conn, SqlTransaction tx)
    {
        if (AttendanceDAL.GetOpenByUser(userId, conn, tx) is { } open)
        {
            // Lượt cũ quên ra ca: đánh dấu để quản lý điền giờ ra, rồi mở lượt mới (SPEC 3.17-20)
            if (IsStaleOpen(open, now, rules)) MarkMissed(open, now, conn, tx);
            else throw new BusinessRuleException(ErrorCodes.InvalidTransition, $"Bạn đang trong ca từ {Fmt.DateTime(Effective(open).In)}.");
        }
        var shifts = WorkShiftDAL.ByUserBetween(userId, now.AddHours(-24), now.AddHours(24), conn, tx).Where(s => s.CinemaId == cinemaId).Select(Slot);
        var a = new Attendance
        {
            UserId = userId, CinemaId = cinemaId, WorkShiftId = AttendanceRules.MatchShift(now, shifts, rules)?.Id, ClockInAt = now, Source = source,
        };
        AttendanceDAL.Insert(a, conn, tx);
        return a;
    }

    /// <summary>Câu báo khi người ra ca còn giữ ca két mở (SPEC 3.17-08); máy chấm công khuôn mặt báo sớm bằng đúng câu này (UI P12-04).</summary>
    public static string CashShiftOpenMessage(string terminalCode) => $"Bạn đang giữ ca két ở máy {terminalCode}. Đóng ca két (đếm và bàn giao tiền) trước khi ra ca.";

    /// <summary>Đóng lượt chấm công lúc at (SPEC 3.17-08): không ra ca khi còn giữ ca két mở.</summary>
    public static Attendance Close(Attendance a, DateTime at, SqlConnection conn, SqlTransaction tx)
    {
        if (PosShiftDAL.GetOpenByUser(a.UserId, conn, tx) is { } cash)
            throw new BusinessRuleException(ErrorCodes.CashShiftStillOpen, CashShiftOpenMessage(cash.TerminalCode), new { closeUrl = "/pos/close-shift" });
        a.ClockOutAt = at;
        AttendanceDAL.Update(a, conn, tx);
        CloseOpenBreak(a.Id, at, conn, tx);
        return a;
    }

    /// <summary>
    /// Trang chấm công của chính người đó (UI P9). month là tháng muốn xem (mặc định tháng hiện tại, không xem tháng sau); tháng đã qua có khối
    /// xác nhận bảng công của rạp đang làm (SPEC 3.21-06).
    /// </summary>
    public MyAttendance Me(int userId, int cinemaId, DateTime? month = null)
    {
        var now = _clock.Now;
        var open = AttendanceDAL.GetOpenByUser(userId);
        var today = PricingCalculator.OperatingDate(now).Date;
        var (from, until) = DayWindow(today);
        var cinemas = CinemaDAL.GetAll().ToDictionary(c => c.Id, c => c.Name);
        var current = new DateTime(today.Year, today.Month, 1);
        var first = month is DateTime m && new DateTime(m.Year, m.Month, 1) < current ? new DateTime(m.Year, m.Month, 1) : current;
        var me = UserDAL.GetById(userId)!;
        var users = new Dictionary<int, User> { [me.Id] = me };
        List<AttendanceLine> LinesOf(DateTime f, DateTime u, DateTime lastDay) =>
            Lines(WorkShiftDAL.ByUserBetween(userId, f, u).Where(s => s.StartAt >= f && s.StartAt < u).ToList(), AttendanceDAL.InBetween(null, userId, f, u), users, now,
                LeaveService.ApprovedFullDays(userId, new DateTime(lastDay.Year, lastDay.Month, 1), lastDay));
        var monthFrom = BusinessDayRules.DayStart(first);
        var monthUntil = first == current ? until : BusinessDayRules.DayStart(first.AddMonths(1));
        var lines = LinesOf(monthFrom, monthUntil, first == current ? today : first.AddMonths(1).AddDays(-1));
        var todayLines = first == current ? lines : LinesOf(from, until, today);
        var upcoming = WorkShiftDAL.ByUserBetween(userId, now, now.AddDays(14)).Where(s => s.StartAt >= until)
            .Select(s => (Slot(s), cinemas.GetValueOrDefault(s.CinemaId, string.Empty))).ToList();
        return new MyAttendance(cinemaId, cinemas.GetValueOrDefault(cinemaId, string.Empty), open, open != null && AttendanceRules.IsStale(Effective(open).In, now, _rules),
            PosShiftDAL.GetOpenByUser(userId),
            todayLines.Where(l => (l.Shift?.StartAt ?? l.Times!.In) >= from).ToList(), upcoming,
            lines.OrderByDescending(l => l.Shift?.StartAt ?? l.Times!.In).ToList())
        {
            MonthStart = first,
            CurrentMonth = current,
            MonthClosed = TimesheetCloseDAL.Active(cinemaId, first) != null,
            Corrections = AttendanceCorrectionDAL.ByUser(userId),
            Timesheet = first < current ? MyTimesheetOf(userId, cinemaId, first) : null,
            OpenBreak = open == null ? null : AttendanceBreakDAL.OpenOf(open.Id),
        };
    }

    // ------------------------------------------------------------------ quản lý xem và sửa

    /// <summary>
    /// Ghép ca với lượt chấm công: lượt gắn ca thì đi cùng ca; lượt không gắn ca là ngoài lịch. Ca không có lượt mà ngày làm việc nằm trong
    /// đơn nghỉ cả ngày đã duyệt (leave) là "Nghỉ có phép" (SPEC 3.18-15).
    /// </summary>
    private List<AttendanceLine> Lines(List<WorkShift> shifts, List<Attendance> attendances, IReadOnlyDictionary<int, User> users, DateTime now,
        IReadOnlyDictionary<(int UserId, DateTime Day), string> leave)
    {
        string Name(int id) => users.TryGetValue(id, out var u) ? u.FullName : UserDAL.GetById(id)?.FullName ?? $"#{id}";
        string Role(int id) => users.TryGetValue(id, out var u) ? u.Role : string.Empty;
        var lines = new List<AttendanceLine>();
        var used = new HashSet<int>();
        foreach (var s in shifts)
        {
            var mine = attendances.Where(a => a.WorkShiftId == s.Id).ToList();
            if (mine.Count == 0)
                lines.Add(new AttendanceLine(s.UserId, Name(s.UserId), Role(s.UserId), Slot(s), null,
                    leave.ContainsKey((s.UserId, WorkShiftRules.WorkDate(s.StartAt))) ? new AttendanceVerdict(AttendanceState.Leave, 0, 0, 0, 0) : AttendanceRules.Judge(Slot(s), null, now, _rules), null,
                    AttendancePay.None));
            foreach (var a in mine)
            {
                used.Add(a.Id);
                lines.Add(new AttendanceLine(s.UserId, Name(s.UserId), Role(s.UserId), Slot(s), a, AttendanceRules.Judge(Slot(s), Effective(a), now, _rules),
                    a.AdjustedBy is int by ? Name(by) : null, PayOf(Slot(s), a)));
            }
        }
        foreach (var a in attendances.Where(a => !used.Contains(a.Id)))
            lines.Add(new AttendanceLine(a.UserId, Name(a.UserId), Role(a.UserId), null, a, AttendanceRules.Judge(null, Effective(a), now, _rules), a.AdjustedBy is int by ? Name(by) : null,
                PayOf(null, a)));
        // Nghỉ giữa giờ của từng lượt (SPEC 3.24-07)
        var breaks = AttendanceBreakDAL.ByAttendances(attendances.Select(a => a.Id).ToList()).ToLookup(b => b.AttendanceId);
        // Lần bấm trên điện thoại (SPEC 3.25-10)
        var mobile = MobilePunchDAL.ByAttendances(attendances.Where(a => a.Source == AttendanceSource.Mobile).Select(a => a.Id)).ToLookup(m => m.AttendanceId);
        return lines.Select(l => l.Attendance is { } a
            ? l with { Breaks = breaks[a.Id].ToList(), BreakCheck = BreakRules.Evaluate(l.Times!.In, l.Times.Out, breaks[a.Id].Select(Span), _rules), MobilePunches = mobile[a.Id].ToList() }
            : l).ToList();
    }

    /// <summary>Mọi ca và lượt chấm công của rạp trong một ngày vận hành; kèm lượt còn mở từ những ngày trước.</summary>
    public List<AttendanceLine> Day(int cinemaId, DateTime date, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var (from, until) = DayWindow(date);
        var attendances = AttendanceDAL.InBetween(cinemaId, null, from, until);
        if (date.Date == PricingCalculator.OperatingDate(_clock.Now).Date)
            attendances.AddRange(AttendanceDAL.OpenAt(cinemaId).Where(o => attendances.All(a => a.Id != o.Id)));
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        return Lines(WorkShiftDAL.StartingBetween(cinemaId, from, until), attendances, users, _clock.Now, LeaveService.ApprovedFullDays(null, date, date))
            .OrderBy(l => l.Shift?.StartAt ?? l.Times!.In).ThenBy(l => l.UserName).ToList();
    }

    public AttendanceCounts TodayCounts(int cinemaId)
    {
        var lines = Day(cinemaId, PricingCalculator.OperatingDate(_clock.Now).Date, null);
        int Count(string state) => lines.Count(l => l.Verdict.State == state);
        return new AttendanceCounts(Count(AttendanceState.Working), Count(AttendanceState.NotIn), Count(AttendanceState.ForgotOut), Count(AttendanceState.Absent));
    }

    /// <summary>Sửa giờ vào, giờ ra của một lượt (SPEC 3.17-10). Tháng đã chốt thì không sửa (SPEC 3.21-08).</summary>
    public void Adjust(int attendanceId, DateTime? clockIn, DateTime? clockOut, string? reason, int adjustedBy, int? scopeCinemaId)
    {
        var a0 = AttendanceDAL.GetById(attendanceId);
        if (a0 == null || !CinemaScopeRules.CanAccess(scopeCinemaId, a0.CinemaId)) throw CategoryService.NotFound("Không tìm thấy lượt chấm công.");
        ApprovalRules.EnsureDifferentApprover(a0.UserId, adjustedBy);
        var now = _clock.Now;
        var errors = AttendanceRules.ValidateAdjust(clockIn, clockOut, reason, now);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        DBUtil.InTransaction((conn, tx) => AdjustCore(AttendanceDAL.GetById(attendanceId, conn, tx)!, clockIn!.Value, clockOut, reason!.Trim(), adjustedBy, now, conn, tx));
    }

    /// <summary>Phần ghi của sửa lượt, dùng chung cho quản lý sửa và duyệt đề nghị sửa giờ (SPEC 3.21-05). Giờ bấm gốc giữ nguyên.</summary>
    private static void AdjustCore(Attendance a, DateTime clockIn, DateTime? clockOut, string reason, int adjustedBy, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        var before = Effective(a);
        EnsureMonthOpen(a.CinemaId, AttendanceRules.MonthOf(before.In), conn, tx);
        EnsureMonthOpen(a.CinemaId, AttendanceRules.MonthOf(clockIn), conn, tx);
        // Điền giờ ra cho lượt đang mở thì người đó không được còn giữ két; lượt đã đánh dấu quên ra ca là chuyện ngày cũ, không kiểm két
        bool closing = clockOut != null && a.ClockOutAt == null && a.AdjustedOutAt == null && a.MissedOutAt == null;
        if (closing && PosShiftDAL.GetOpenByUser(a.UserId, conn, tx) is { } cash)
            throw new BusinessRuleException(ErrorCodes.CashShiftStillOpen, $"Nhân viên đang giữ ca két ở máy {cash.TerminalCode}; đóng ca két trước rồi mới điền giờ ra.");
        if (before.In == clockIn && before.Out == clockOut) throw FieldErrors.Of("clockInAt", "Giờ vào và giờ ra chưa thay đổi.");
        a.AdjustedInAt = clockIn == a.ClockInAt ? null : clockIn;
        a.AdjustedOutAt = clockOut == a.ClockOutAt ? null : clockOut;
        if (a.ClockOutAt != null && clockOut == null) throw FieldErrors.Of("clockOutAt", "Lượt này đã có giờ ra; bạn nhập giờ ra đúng.");
        a.AdjustReason = reason;
        a.AdjustedBy = adjustedBy;
        a.AdjustedAt = now;
        AttendanceDAL.Update(a, conn, tx);
        if (clockOut is DateTime co) CloseOpenBreak(a.Id, co, conn, tx);
        Audit(a, adjustedBy, $"Sửa chấm công của {UserDAL.GetById(a.UserId, conn, tx)!.FullName}: {Fmt.DateTime(before.In)} – {Fmt.DateTime(before.Out)} thành " +
                             $"{Fmt.DateTime(clockIn)} – {Fmt.DateTime(clockOut)}; lý do: {a.AdjustReason}", now, conn, tx);
    }

    /// <summary>Thêm lượt cho người quên chấm công (SPEC 3.17-10). Tháng đã chốt thì không thêm (SPEC 3.21-08).</summary>
    public int AddManual(int cinemaId, int? userId, DateTime? clockIn, DateTime? clockOut, string? reason, int addedBy, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var staff = userId is int uid ? UserDAL.GetById(uid) : null;
        if (staff == null || staff.Role == Roles.Customer || (staff.CinemaId != null && staff.CinemaId != cinemaId)) throw FieldErrors.Of("userId", "Bạn chọn nhân viên của rạp này.");
        ApprovalRules.EnsureDifferentApprover(staff.Id, addedBy);
        var now = _clock.Now;
        var errors = AttendanceRules.ValidateAdjust(clockIn, clockOut, reason, now);
        if (clockOut == null) errors.TryAdd("clockOutAt", "Bạn nhập giờ ra.");
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        return DBUtil.InTransaction((conn, tx) => AddManualCore(cinemaId, staff, clockIn!.Value, clockOut!.Value, reason!.Trim(), addedBy, now, null, conn, tx).Id);
    }

    /// <summary>
    /// Phần ghi của thêm lượt, dùng chung cho quản lý thêm và duyệt báo thiếu lượt (SPEC 3.21-05): kiểm trùng giờ; gắn ca shiftId nếu có,
    /// không thì ca khớp giờ vào.
    /// </summary>
    private Attendance AddManualCore(int cinemaId, User staff, DateTime clockIn, DateTime clockOut, string reason, int addedBy, DateTime now, int? shiftId,
        SqlConnection conn, SqlTransaction tx)
    {
        EnsureMonthOpen(cinemaId, AttendanceRules.MonthOf(clockIn), conn, tx);
        UserDAL.LockForSchedule(staff.Id, conn, tx);
        var overlap = AttendanceDAL.InBetween(null, staff.Id, clockIn.AddHours(-AttendanceRules.MaxSpanHours), clockOut, conn, tx)
            .FirstOrDefault(o => { var t = Effective(o); return t.In < clockOut && clockIn < (t.Out ?? now); });
        if (overlap != null) throw FieldErrors.Of("clockInAt", $"Trùng với lượt chấm công từ {Fmt.DateTime(Effective(overlap).In)}.");
        var shifts = WorkShiftDAL.ByUserBetween(staff.Id, clockIn.AddHours(-24), clockIn.AddHours(24), conn, tx).Where(s => s.CinemaId == cinemaId).Select(Slot).ToList();
        var a = new Attendance
        {
            UserId = staff.Id, CinemaId = cinemaId,
            WorkShiftId = shiftId is int sid && shifts.Any(s => s.Id == sid) ? sid : AttendanceRules.MatchShift(clockIn, shifts, _rules)?.Id,
            ClockInAt = clockIn, ClockOutAt = clockOut, Source = AttendanceSource.Manual, AdjustReason = reason, AdjustedBy = addedBy, AdjustedAt = now,
        };
        AttendanceDAL.Insert(a, conn, tx);
        Audit(a, addedBy, $"Thêm lượt chấm công cho {staff.FullName}: {Fmt.DateTime(clockIn)} – {Fmt.DateTime(clockOut)}; lý do: {a.AdjustReason}", now, conn, tx);
        return a;
    }

    private static void Audit(Attendance a, int by, string detail, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = AuditAction.AttendanceAdjusted, EntityType = "Attendances", EntityId = a.Id.ToString(), Detail = detail, CreatedAt = now }, conn, tx);

    /// <summary>Bảng công tháng của rạp (SPEC 3.17-11, 3.21-03).</summary>
    public List<AttendanceSummaryRow> Summary(int cinemaId, DateTime month, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        return BuildSummary(cinemaId, month, null);
    }

    /// <summary>Các dòng ca và lượt của rạp trong tháng (theo ngày vận hành), có thể lọc một người.</summary>
    private List<AttendanceLine> MonthLines(int cinemaId, DateTime month, int? userId, IReadOnlyDictionary<int, User> users)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        DateTime from = BusinessDayRules.DayStart(first), until = BusinessDayRules.DayStart(first.AddMonths(1));
        var shifts = WorkShiftDAL.StartingBetween(cinemaId, from, until).Where(s => userId == null || s.UserId == userId).ToList();
        return Lines(shifts, AttendanceDAL.InBetween(cinemaId, userId, from, until), users, _clock.Now,
            LeaveService.ApprovedFullDays(userId, first, first.AddMonths(1).AddDays(-1)));
    }

    private List<AttendanceSummaryRow> BuildSummary(int cinemaId, DateTime month, int? userId)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        var lines = MonthLines(cinemaId, first, userId, users);
        var leave = LeaveService.MonthDays(cinemaId, first).Where(k => userId == null || k.Key == userId).ToDictionary(k => k.Key, k => k.Value);
        var confirmations = TimesheetConfirmationDAL.ByCinemaMonth(cinemaId, first).ToDictionary(c => c.UserId);
        var rows = lines.GroupBy(l => l.UserId).Select(g => new AttendanceSummaryRow(g.Key, g.First().UserName, g.First().Role,
                g.Where(l => l.Shift != null).Select(l => l.Shift!.Id).Distinct().Count(),
                g.Where(l => l.Shift != null).GroupBy(l => l.Shift!.Id).Sum(x => AttendanceRules.Minutes(x.First().Shift!.StartAt, x.First().Shift!.EndAt)),
                g.Where(l => l.Attendance != null && l.Times!.Out != null).Sum(l => l.Verdict.WorkedMinutes),
                g.Where(l => l.Attendance != null && l.Times!.Out != null).Sum(l => l.Verdict.NightMinutes),
                g.Count(l => l.Verdict.LateMinutes > 0), g.Count(l => l.Verdict.EarlyMinutes > 0), g.Count(l => l.Verdict.State == AttendanceState.Absent),
                g.Count(l => l.Verdict.State == AttendanceState.ForgotOut), g.Count(l => l.Shift == null && l.Attendance != null),
                PaidMinutes: g.Sum(l => l.Pay.PaidMinutes), PaidNightMinutes: g.Sum(l => l.Pay.PaidNightMinutes),
                ExtraApprovedMinutes: g.Sum(l => l.Pay.ExtraApprovedMinutes), ExtraPending: g.Count(l => l.Pay.ExtraPending),
                BreakMinutes: g.Sum(l => l.BreakCheck.TotalMinutes), MissingBreaks: g.Count(l => l.BreakCheck.Missing)))
            .ToList();
        // Người chỉ có ngày nghỉ trong tháng (không ca, không lượt) vẫn có dòng
        foreach (var id in leave.Keys.Where(id => rows.All(r => r.UserId != id) && users.ContainsKey(id)))
            rows.Add(new AttendanceSummaryRow(id, users[id].FullName, users[id].Role, 0, 0, 0, 0, 0, 0, 0, 0, 0));
        return rows.Select(r => leave.TryGetValue(r.UserId, out var d) ? r with { PaidLeaveDays = d.Paid, UnpaidLeaveDays = d.Unpaid } : r)
            .Select(r => r with { Confirmation = StateOf(confirmations.GetValueOrDefault(r.UserId), r) })
            .OrderBy(r => r.UserName).ToList();
    }
}
