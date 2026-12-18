using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Một nhân viên trong bảng tuần kèm tổng giờ tuần.</summary>
public sealed record WeekStaffRow(StaffInfo Staff, double WeekHours);

/// <summary>Một ngày hoạt động và các khoảng giờ thiếu người theo vị trí (rỗng là đủ người).</summary>
public sealed record CoverageDay(DateTime Day, DateTime Open, DateTime Close, Dictionary<string, List<(DateTime From, DateTime Until)>> Gaps)
{
    public bool Complete => Gaps.Values.All(g => g.Count == 0);
}

/// <summary>
/// Lịch một tuần của rạp (UI A16). Leave là nhãn loại nghỉ theo (người, ngày) của đơn đã duyệt hoặc đang chờ (SPEC 3.18-14);
/// Swaps là các ca đang có yêu cầu đổi chờ xử lý kèm tên người nhận nếu đã có (SPEC 3.19-10).
/// </summary>
public sealed record WeekView(int CinemaId, DateTime WeekStart, List<WeekStaffRow> Staff, List<ShiftSlot> Shifts, List<string> Warnings, List<CoverageDay> Coverage,
    Dictionary<(int UserId, DateTime Day), LeaveMark> Leave, Dictionary<int, string?> Swaps)
{
    /// <summary>Đồng ý làm thêm theo Id ca, chỉ ca có giờ làm thêm (UI A16-06, SPEC 3.24-01).</summary>
    public Dictionary<int, ConsentState> Consent { get; init; } = new();
}

/// <summary>Ca có giờ làm thêm của chính nhân viên kèm tên rạp (UI P9-09).</summary>
public sealed record MyOvertimeShift(WorkShift Shift, string CinemaName, bool CanRespond);

/// <summary>
/// Lịch làm việc (SPEC 3.17-01..05). Kiểm quy tắc trong transaction có khóa theo nhân viên, nên hai người cùng xếp ca cho một nhân viên
/// không cùng lọt qua kiểm trùng giờ. Ca đã bắt đầu hoặc đã có chấm công thì không sửa, không xóa.
/// </summary>
public class WorkShiftService
{
    /// <summary>Vị trí cần có người suốt khung giờ hoạt động (SPEC 3.17-04).</summary>
    public static readonly string[] CoveredPositions = { WorkPosition.Supervisor, WorkPosition.BoxOffice, WorkPosition.Gate };

    private readonly IClock _clock;
    private readonly CinemaRules _rules;

    public WorkShiftService(IClock clock, CinemaRules rules)
    {
        _clock = clock;
        _rules = rules;
    }

    public static StaffInfo Info(User u, IReadOnlyList<ContractTerms>? contracts = null) => new(u.Id, u.FullName, u.Role, u.CinemaId, u.Active, u.BirthDate, contracts);

    private static ShiftSlot Slot(WorkShift s) => new(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt);

    /// <summary>Nhân viên xếp được ở rạp: nhân viên đang làm của rạp và quản lý toàn chuỗi.</summary>
    public static List<User> StaffOf(int cinemaId) => UserDAL.GetAll()
        .Where(u => u.Active && u.Role != Roles.Customer && (u.CinemaId == cinemaId || (u.Role == Roles.Manager && u.CinemaId == null)))
        .OrderBy(u => Array.IndexOf(Roles.All, u.Role)).ThenBy(u => u.FullName).ToList();

    public WeekView Week(int cinemaId, DateTime anyDay, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var weekStart = WorkShiftRules.WeekStart(anyDay);
        DateTime from = BusinessDayRules.DayStart(weekStart), until = BusinessDayRules.DayStart(weekStart.AddDays(7));
        // Đủ rộng để tính làm thêm theo tháng và 7 ngày liền
        var monthFrom = BusinessDayRules.DayStart(new DateTime(weekStart.Year, weekStart.Month, 1).AddDays(-7));
        var monthUntil = BusinessDayRules.DayStart(new DateTime(weekStart.AddDays(6).Year, weekStart.AddDays(6).Month, 1).AddMonths(1).AddDays(7));
        var aroundRows = WorkShiftDAL.StartingBetween(null, monthFrom, monthUntil);
        var around = aroundRows.Select(Slot).ToList();
        var shifts = around.Where(s => s.CinemaId == cinemaId && s.StartAt >= from && s.StartAt < until).ToList();

        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        var staff = StaffOf(cinemaId);
        foreach (var id in shifts.Select(s => s.UserId).Distinct().Where(id => staff.All(u => u.Id != id))) staff.Add(users[id]);
        var terms = EmploymentService.AllTerms();
        var holidays = EmploymentService.Holidays();
        StaffInfo InfoOf(User u) => Info(u, terms.GetValueOrDefault(u.Id));
        var rows = staff.Select(u => new WeekStaffRow(InfoOf(u), around.Where(s => s.UserId == u.Id && s.StartAt >= from && s.StartAt < until).Sum(s => s.Hours))).ToList();
        var warnings = staff.SelectMany(u => WorkShiftRules.Warnings(InfoOf(u), around.Where(s => s.UserId == u.Id).ToList(), weekStart, _rules, holidays)).ToList();
        var now = _clock.Now;
        var consent = aroundRows.Where(r => r.OvertimeConsent != null && shifts.Any(s => s.Id == r.Id)).ToDictionary(r => r.Id, State);
        // Ca bị từ chối, hoặc chưa được đồng ý mà đã bắt đầu hay còn dưới 24 giờ (SPEC 3.24-03)
        foreach (var r in aroundRows.Where(r => consent.ContainsKey(r.Id)).OrderBy(r => r.StartAt))
        {
            string who = users.GetValueOrDefault(r.UserId)?.FullName ?? "?", when = $"{Fmt.DateTime(r.StartAt)} – {Fmt.Time(r.EndAt)}";
            if (r.OvertimeConsent == OvertimeConsentStatus.Declined)
                warnings.Add($"{who} không đồng ý làm thêm ca {when} ({OvertimeConsentRules.MinutesText(r.OvertimeMinutes ?? 0)}); bạn sửa ca hoặc xếp người khác.");
            else if (r.OvertimeConsent == OvertimeConsentStatus.Pending && r.StartAt <= now.AddHours(24))
                warnings.Add($"{who} chưa đồng ý làm thêm ca {when} ({OvertimeConsentRules.MinutesText(r.OvertimeMinutes ?? 0)})" + (r.StartAt <= now ? " mà ca đã bắt đầu." : "; ca sắp bắt đầu."));
        }
        return new WeekView(cinemaId, weekStart, rows, shifts, warnings, Coverage(cinemaId, weekStart, shifts), LeaveService.Labels(weekStart, weekStart.AddDays(6)),
            ShiftSwapService.PendingShiftIds(cinemaId, from, until, now)) { Consent = consent };
    }

    /// <summary>Khung giờ hoạt động mỗi ngày (30 phút trước suất đầu tới 30 phút sau suất cuối) thiếu người ở các vị trí cần có.</summary>
    private static List<CoverageDay> Coverage(int cinemaId, DateTime weekStart, List<ShiftSlot> shifts)
    {
        var result = new List<CoverageDay>();
        var times = ShowtimeDAL.TimesOfCinema(cinemaId, BusinessDayRules.DayStart(weekStart), BusinessDayRules.DayStart(weekStart.AddDays(7)));
        foreach (var day in times.GroupBy(t => PricingCalculator.OperatingDate(t.Start).Date).OrderBy(g => g.Key))
        {
            var open = day.Min(t => t.Start).AddMinutes(-30);
            var close = day.Max(t => t.End).AddMinutes(30);
            result.Add(new CoverageDay(day.Key, open, close, CoveredPositions.ToDictionary(p => p,
                p => WorkShiftRules.CoverageGaps(open, close, shifts.Where(s => s.Position == p).Select(s => (s.StartAt, s.EndAt))))));
        }
        return result;
    }

    /// <summary>Thêm hoặc sửa ca. Trả Id.</summary>
    public int Save(WorkShiftInput x, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, x.CinemaId);
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            WorkShift? old = null;
            if (x.Id is int id)
            {
                old = WorkShiftDAL.GetById(id, conn, tx);
                if (old == null || !CinemaScopeRules.CanAccess(scopeCinemaId, old.CinemaId) || old.CinemaId != x.CinemaId) throw CategoryService.NotFound("Không tìm thấy ca.");
                EnsureEditable(old, now, conn, tx);
                UserDAL.LockForSchedule(old.UserId, conn, tx);
            }
            // Tháng đã chốt bảng công thì không thêm, sửa ca của tháng đó (SPEC 3.21-08)
            if (old != null) AttendanceService.EnsureMonthOpen(old.CinemaId, AttendanceRules.MonthOf(old.StartAt), conn, tx);
            if (x.StartAt is DateTime newStart) AttendanceService.EnsureMonthOpen(x.CinemaId, AttendanceRules.MonthOf(newStart), conn, tx);
            var staff = x.UserId is int uid ? UserDAL.GetById(uid, conn, tx) : null;
            if (staff != null) UserDAL.LockForSchedule(staff.Id, conn, tx);
            var others = staff == null || x.StartAt == null || x.EndAt == null ? new List<ShiftSlot>()
                : WorkShiftDAL.ByUserBetween(staff.Id, x.StartAt.Value.AddDays(-8), x.EndAt.Value.AddDays(8), conn, tx).Select(Slot).ToList();
            var leave = staff == null || x.StartAt == null ? new Dictionary<DateTime, string>()
                : LeaveService.ApprovedFullDays(staff.Id, WorkShiftRules.WorkDate(x.StartAt.Value), WorkShiftRules.WorkDate(x.StartAt.Value), conn, tx).ToDictionary(k => k.Key.Day, k => k.Value);
            var info = staff == null || staff.Role == Roles.Customer ? null : Info(staff, EmploymentService.TermsOf(staff.Id, conn, tx));
            var check = WorkShiftRules.Validate(x, info, others, now, _rules, leave);
            if (check.Fields.Count > 0) throw FieldErrors.Of(check.Fields);
            if (check.Conflicts.Count > 0)
                throw new BusinessRuleException(ErrorCodes.ScheduleConflict, "Không xếp được ca này: " + string.Join(" ", check.Conflicts), new { reasons = check.Conflicts });
            // Giữ câu trả lời cũ chỉ khi người và giờ không đổi (so trước khi gán giá trị mới vào ca)
            bool same = old != null && old.UserId == staff!.Id && old.StartAt == x.StartAt && old.EndAt == x.EndAt;
            var s = old ?? new WorkShift { CreatedBy = by, CreatedAt = now, CinemaId = x.CinemaId };
            s.UserId = staff!.Id;
            s.Position = x.Position!;
            s.StartAt = x.StartAt!.Value;
            s.EndAt = x.EndAt!.Value;
            s.Note = string.IsNullOrWhiteSpace(x.Note) ? null : x.Note.Trim();
            // Đồng ý làm thêm (SPEC 3.24-01): sửa giờ hoặc đổi người thì phải đồng ý lại
            var ot = OvertimeConsentRules.OfShift(info!, new ShiftSlot(old?.Id ?? 0, x.CinemaId, staff.Id, s.Position, s.StartAt, s.EndAt), others, _rules, EmploymentService.Holidays(conn, tx));
            Apply(s, OvertimeConsentRules.AfterSave(ot, staff.Id == by, same, old == null ? null : State(old), now));
            if (old == null) WorkShiftDAL.Insert(s, conn, tx); else WorkShiftDAL.Update(s, conn, tx);
            if (old != null) ShiftSwapService.VoidForShift(old.Id, "Quản lý đã sửa ca.", now, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = old == null ? AuditAction.WorkShiftCreated : AuditAction.WorkShiftUpdated, EntityType = "WorkShifts", EntityId = s.Id.ToString(),
                Detail = $"{staff.FullName}, {StatusDisplay.Of(StatusDisplay.Positions, s.Position).Label}: {Fmt.DateTime(s.StartAt)} – {Fmt.DateTime(s.EndAt)}"
                    + (ot.Any ? $"; {OvertimeConsentRules.MinutesText(ot.Minutes)} làm thêm ({ot.ReasonText}), {StatusDisplay.Of(StatusDisplay.OvertimeConsentStatuses, s.OvertimeConsent!).Label.ToLowerInvariant()}" : null),
                CreatedAt = now,
            }, conn, tx);
            return s.Id;
        });
    }

    public void Delete(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var s = WorkShiftDAL.GetById(id, conn, tx);
            if (s == null || !CinemaScopeRules.CanAccess(scopeCinemaId, s.CinemaId)) throw CategoryService.NotFound("Không tìm thấy ca.");
            EnsureEditable(s, now, conn, tx);
            AttendanceService.EnsureMonthOpen(s.CinemaId, AttendanceRules.MonthOf(s.StartAt), conn, tx);
            WorkShiftDAL.Delete(id, conn, tx);
            ShiftSwapService.VoidForShift(id, "Quản lý đã xóa ca.", now, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.WorkShiftDeleted, EntityType = "WorkShifts", EntityId = id.ToString(),
                Detail = $"{UserDAL.GetById(s.UserId, conn, tx)?.FullName}, {StatusDisplay.Of(StatusDisplay.Positions, s.Position).Label}: {Fmt.DateTime(s.StartAt)} – {Fmt.DateTime(s.EndAt)}",
                CreatedAt = now,
            }, conn, tx);
        });
    }

    /// <summary>Giờ làm thêm mà ca đang nhập sẽ gây ra, để hộp thêm, sửa ca báo trước (UI A16-06). Thiếu dữ liệu thì 0.</summary>
    public ShiftOvertime Preview(WorkShiftInput x, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, x.CinemaId);
        if (x.UserId is not int uid || x.StartAt is not DateTime start || x.EndAt is not DateTime end || end <= start || UserDAL.GetById(uid) is not { } u || u.Role == Roles.Customer)
            return new ShiftOvertime(0, new List<string>());
        var others = WorkShiftDAL.ByUserBetween(uid, start.AddDays(-8), end.AddDays(8)).Select(Slot).ToList();
        return OvertimeConsentRules.OfShift(Info(u, EmploymentService.TermsOf(uid)), new ShiftSlot(x.Id ?? 0, x.CinemaId, uid, x.Position ?? WorkPosition.BoxOffice, start, end), others, _rules, EmploymentService.Holidays());
    }

    /// <summary>Ca có giờ làm thêm của nhân viên chưa kết thúc, mọi rạp (UI P9-09).</summary>
    public List<MyOvertimeShift> MyOvertime(int userId)
    {
        var now = _clock.Now;
        var names = CinemaDAL.GetAll().ToDictionary(c => c.Id, c => c.Name);
        return WorkShiftDAL.OvertimeOfUser(userId, now)
            .Select(s => new MyOvertimeShift(s, names.GetValueOrDefault(s.CinemaId) ?? "", OvertimeConsentRules.CanRespond(s.UserId, s.StartAt, s.OvertimeConsent, userId, now, null).Count == 0)).ToList();
    }

    /// <summary>Nhân viên đồng ý hoặc không đồng ý làm thêm trên ca của mình, tới trước giờ bắt đầu ca (SPEC 3.24-02).</summary>
    public WorkShift RespondOvertime(int shiftId, int userId, bool accept, string? note)
    {
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var s = WorkShiftDAL.GetByIdLocked(shiftId, conn, tx);
            if (s == null || s.UserId != userId) throw CategoryService.NotFound("Không tìm thấy ca.");
            var reasons = OvertimeConsentRules.CanRespond(s.UserId, s.StartAt, s.OvertimeConsent, userId, now, note);
            if (reasons.Count > 0) throw new BusinessRuleException(ErrorCodes.InvalidTransition, string.Join(" ", reasons), new { reasons });
            var st = new ConsentState(accept ? OvertimeConsentStatus.Accepted : OvertimeConsentStatus.Declined, s.OvertimeMinutes, s.OvertimeReasons, now,
                string.IsNullOrWhiteSpace(note) ? null : note.Trim());
            SaveConsent(s.Id, st, conn, tx);
            Apply(s, st);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = userId, Action = accept ? AuditAction.OvertimeConsentGiven : AuditAction.OvertimeConsentDeclined, EntityType = "WorkShifts", EntityId = s.Id.ToString(), CreatedAt = now,
                Detail = $"Ca {Fmt.DateTime(s.StartAt)} – {Fmt.Time(s.EndAt)}: {OvertimeConsentRules.MinutesText(s.OvertimeMinutes ?? 0)} làm thêm ({s.OvertimeReasons})" + (st.Note != null ? $"; lý do: {st.Note}" : null),
            }, conn, tx);
            return s;
        });
    }

    /// <summary>Ca vừa chuyển sang người nhận khi duyệt đổi ca: tính lại giờ làm thêm, người nhận đã tích đồng ý (SPEC 3.24-04).</summary>
    public static void RefreshAfterSwap(int shiftId, CinemaRules rules, DateTime now, Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction tx)
    {
        var s = WorkShiftDAL.GetById(shiftId, conn, tx)!;
        var u = UserDAL.GetById(s.UserId, conn, tx)!;
        var others = WorkShiftDAL.ByUserBetween(u.Id, s.StartAt.AddDays(-8), s.EndAt.AddDays(8), conn, tx).Select(Slot).ToList();
        var ot = OvertimeConsentRules.OfShift(Info(u, EmploymentService.TermsOf(u.Id, conn, tx)), Slot(s), others, rules, EmploymentService.Holidays(conn, tx));
        SaveConsent(s.Id, OvertimeConsentRules.AfterSwap(ot, now), conn, tx);
    }

    public static ConsentState State(WorkShift s) => new(s.OvertimeConsent, s.OvertimeMinutes, s.OvertimeReasons, s.OvertimeConsentAt, s.OvertimeConsentNote);

    private static void Apply(WorkShift s, ConsentState st)
    {
        s.OvertimeConsent = st.Status;
        s.OvertimeMinutes = st.Minutes;
        s.OvertimeReasons = st.Reasons;
        s.OvertimeConsentAt = st.ConsentAt;
        s.OvertimeConsentNote = st.Note;
    }

    private static void EnsureEditable(WorkShift s, DateTime now, Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction tx)
    {
        if (s.StartAt <= now) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Ca đã bắt đầu hoặc đã qua nên không sửa, không xóa được.");
        if (WorkShiftDAL.HasAttendance(s.Id, conn, tx)) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Ca đã có lượt chấm công nên không sửa, không xóa được.");
    }

    private static void SaveConsent(int shiftId, ConsentState st, Microsoft.Data.SqlClient.SqlConnection conn, Microsoft.Data.SqlClient.SqlTransaction tx) =>
        WorkShiftDAL.SetConsent(shiftId, st.Status, st.Minutes, st.Reasons, st.ConsentAt, st.Note, conn, tx);
}
