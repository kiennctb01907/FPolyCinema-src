using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một đơn nghỉ kèm tên người xin, người ghi, người quyết định và quyền hủy.</summary>
public sealed record LeaveRow(LeaveRequest Request, string UserName, string? CreatorName, string? DeciderName, bool CanCancelSelf, bool CanCancelManager);

/// <summary>Một đơn đang chờ ở trang duyệt: số dư phép năm, các ca sẽ gỡ, các lý do sẽ chặn nếu duyệt lúc này.</summary>
public sealed record PendingLeave(LeaveRow Row, LeaveBalance? Balance, List<ShiftSlot> Shifts, List<string> Problems);

/// <summary>Số dư phép năm của một nhân viên (rỗng là chưa có hồ sơ).</summary>
public sealed record LeaveBalanceRow(User User, LeaveBalance? Balance);

/// <summary>Trang Nghỉ phép của nhân viên (UI P10).</summary>
/// <summary>Nhãn nghỉ của một ô lịch tuần; Blocks là nghỉ cả ngày đã duyệt nên không xếp thêm ca (SPEC 3.18-14).</summary>
public sealed record LeaveMark(string Label, bool Blocks);
public sealed record MyLeave(int Year, LeaveBalance? Balance, List<LeaveRow> Requests, DateTime Today);

/// <summary>Trang duyệt nghỉ phép của rạp (UI A21).</summary>
public sealed record LeaveReview(int CinemaId, int Year, string? Status, List<PendingLeave> Pending, List<LeaveRow> Requests, List<LeaveBalanceRow> Balances,
    List<User> Staff, DateTime Today);

/// <summary>Kết quả tạo hoặc duyệt đơn: đơn và các ca đã gỡ khỏi lịch (SPEC 3.18-13).</summary>
public sealed record LeaveResult(LeaveRequest Request, List<string> RemovedShifts);

/// <summary>
/// Nghỉ phép (SPEC 3.18-07..17). Tạo, duyệt chạy trong transaction có khóa theo nhân viên (cùng khóa với xếp ca), nên đơn và ca không cùng lọt qua kiểm trùng.
/// </summary>
public class LeaveService
{
    public const string Article115Note = "Nghỉ theo BLLĐ Điều 115, không cần duyệt.";

    private readonly IClock _clock;

    public LeaveService(IClock clock) => _clock = clock;

    private DateTime Today => WorkShiftRules.WorkDate(_clock.Now);

    public static LeaveSpan Span(LeaveRequest r) => new(r.Id, r.LeaveType, r.Status, r.FromDate, r.ToDate, r.HalfDay, r.Days);

    private static readonly DateTime MinDate = new(2000, 1, 1), MaxDate = new(2100, 12, 31);

    /// <summary>Ngày nghỉ cả ngày đã duyệt theo (người, ngày) giao với [from, to], kèm loại nghỉ; userId rỗng là mọi người.</summary>
    public static Dictionary<(int UserId, DateTime Day), string> ApprovedFullDays(int? userId, DateTime from, DateTime to, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var map = new Dictionary<(int, DateTime), string>();
        foreach (var r in LeaveRequestDAL.Overlapping(null, userId, from, to, LeaveStatus.Approved, conn, tx).Where(r => !r.HalfDay))
            foreach (var d in LeaveRules.Dates(r.FromDate, r.ToDate)) map[(r.UserId, d)] = r.LeaveType;
        return map;
    }

    /// <summary>Nhãn loại nghỉ trên lịch tuần theo (người, ngày): đơn đã duyệt và đang chờ (SPEC 3.18-14).</summary>
    public static Dictionary<(int UserId, DateTime Day), LeaveMark> Labels(DateTime from, DateTime to)
    {
        var map = new Dictionary<(int, DateTime), LeaveMark>();
        foreach (var r in LeaveRequestDAL.Overlapping(null, null, from, to).Where(r => r.Status is LeaveStatus.Approved or LeaveStatus.Pending).OrderBy(r => r.Status == LeaveStatus.Approved))
        {
            string label = StatusDisplay.Of(StatusDisplay.LeaveTypes, r.LeaveType).Label + (r.HalfDay ? " (nửa ngày)" : null) + (r.Status == LeaveStatus.Pending ? " – chờ duyệt" : null);
            bool blocks = r.Status == LeaveStatus.Approved && !r.HalfDay;
            foreach (var d in LeaveRules.Dates(r.FromDate, r.ToDate)) map[(r.UserId, d)] = new LeaveMark(label, blocks);
        }
        return map;
    }

    /// <summary>Dữ liệu để xét một đơn; excludeId là chính đơn đang duyệt.</summary>
    private LeaveContext Context(User u, DateTime from, DateTime to, int? excludeId, SqlConnection? conn, SqlTransaction? tx)
    {
        var jan1 = new DateTime(from.Year, 1, 1);
        var dec31 = new DateTime(to.Year, 12, 31);
        var others = LeaveRequestDAL.Overlapping(null, u.Id, jan1, dec31, null, conn, tx).Where(r => r.Id != excludeId).Select(Span).ToList();
        var worked = AttendanceDAL.InBetween(null, u.Id, BusinessDayRules.DayStart(from), BusinessDayRules.DayStart(to.AddDays(1)), conn, tx)
            .Select(a => WorkShiftRules.WorkDate(AttendanceService.Effective(a).In)).ToList();
        return new LeaveContext(Today, EmploymentService.Holidays(conn, tx), EmploymentService.TermsOf(u.Id, conn, tx), u.BirthDate, others, worked,
            LeaveAdjustmentDAL.ByYear(from.Year, u.Id, conn, tx).Sum(a => a.Days));
    }

    private LeaveCheck Check(User u, LeaveInput x, int? excludeId, SqlConnection? conn, SqlTransaction? tx)
    {
        var from = (x.From ?? Today).Date;
        var to = x.To is DateTime t && t.Date >= from ? t.Date : from;
        return LeaveRules.Validate(x, Context(u, from, to, excludeId, conn, tx));
    }

    private static void ThrowIfBlocked(LeaveCheck check, string action)
    {
        if (check.Fields.Count > 0) throw FieldErrors.Of(check.Fields);
        if (check.Reasons.Count > 0)
            throw new BusinessRuleException(ErrorCodes.LeaveNotAllowed, $"Không {action} được đơn này: " + string.Join(" ", check.Reasons), new { reasons = check.Reasons });
    }

    public LeaveBalance? BalanceOf(User u, int year, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var contracts = EmploymentService.TermsOf(u.Id, conn, tx);
        if (contracts.Count == 0) return null;
        var spans = LeaveRequestDAL.Overlapping(null, u.Id, new DateTime(year, 1, 1), new DateTime(year, 12, 31), null, conn, tx).Select(Span);
        return LeaveRules.Balance(year, LeaveRules.AsOfMonth(year, Today), u.BirthDate, contracts, LeaveAdjustmentDAL.ByYear(year, u.Id, conn, tx).Sum(a => a.Days), spans);
    }

    private LeaveRow Row(LeaveRequest r, IReadOnlyDictionary<int, User> users)
    {
        string? Name(int? id) => id is int i ? users.TryGetValue(i, out var u) ? u.FullName : UserDAL.GetById(i)?.FullName : null;
        var today = Today;
        return new LeaveRow(r, Name(r.UserId) ?? $"#{r.UserId}", r.CreatedBy == r.UserId ? null : Name(r.CreatedBy), Name(r.DecidedBy),
            LeaveRules.CanCancelBySelf(r.Status, r.FromDate, today), LeaveRules.CanCancelByManager(r.Status, r.FromDate, today));
    }

    // ------------------------------------------------------------------ nhân viên

    public MyLeave Me(int userId, int? year)
    {
        var u = UserDAL.GetById(userId)!;
        int y = year ?? Today.Year;
        var users = new Dictionary<int, User> { [u.Id] = u };
        return new MyLeave(y, BalanceOf(u, y), LeaveRequestDAL.ByUser(userId).Select(r => Row(r, users)).ToList(), Today);
    }

    /// <summary>
    /// Tạo đơn (SPEC 3.18-11, 3.18-12). byManager là quản lý rạp ghi thay: đơn duyệt ngay, người duyệt là người ghi.
    /// Loại theo Điều 115 khoản 1, 2 duyệt ngay khi nhân viên tự tạo.
    /// </summary>
    public LeaveResult Create(int userId, int cinemaId, LeaveInput x, int by, bool byManager, int? scopeCinemaId)
    {
        var u = UserDAL.GetById(userId);
        if (u == null || u.Role == Roles.Customer) throw FieldErrors.Of("userId", "Bạn chọn nhân viên.");
        if (byManager)
        {
            CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
            if (u.CinemaId != cinemaId || !u.Active) throw FieldErrors.Of("userId", "Bạn chọn nhân viên của rạp này.");
            ApprovalRules.EnsureDifferentApprover(u.Id, by);
        }
        else if (u.Id != by) throw new BusinessRuleException(ErrorCodes.AccessDenied, "Bạn chỉ tạo đơn cho chính mình.");
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            UserDAL.LockForSchedule(u.Id, conn, tx);
            var check = Check(u, x, null, conn, tx);
            ThrowIfBlocked(check, "tạo");
            bool auto = !byManager && LeaveRules.AutoApproved(x.LeaveType!);
            var r = new LeaveRequest
            {
                UserId = u.Id, CinemaId = cinemaId, LeaveType = x.LeaveType!, FromDate = x.From!.Value.Date, ToDate = x.To!.Value.Date, HalfDay = x.HalfDay,
                Days = check.Days, Reason = string.IsNullOrWhiteSpace(x.Reason) ? null : x.Reason.Trim(), CreatedBy = by, CreatedAt = now,
                Status = byManager || auto ? LeaveStatus.Approved : LeaveStatus.Pending,
                DecidedBy = byManager ? by : null, DecidedAt = byManager || auto ? now : null, DecisionNote = auto ? Article115Note : byManager ? "Quản lý ghi thay, duyệt ngay." : null,
            };
            LeaveRequestDAL.Insert(r, conn, tx);
            Audit(r, by, AuditAction.LeaveRequested, $"{u.FullName}: {Describe(r)}" + (byManager ? " (quản lý ghi thay, duyệt ngay)" : auto ? " (Điều 115, duyệt ngay)" : null), now, conn, tx);
            var removed = r.Status == LeaveStatus.Approved ? RemoveShifts(r, u, by, now, conn, tx) : new List<string>();
            return new LeaveResult(r, removed);
        });
    }

    public static string Describe(LeaveRequest r) =>
        $"{StatusDisplay.Of(StatusDisplay.LeaveTypes, r.LeaveType).Label} {Fmt.Date(r.FromDate)}" + (r.ToDate != r.FromDate ? $" – {Fmt.Date(r.ToDate)}" : null) +
        $", {Fmt.Decimal(r.Days)} ngày";

    /// <summary>Gỡ các ca chưa bắt đầu, chưa có chấm công trong khoảng nghỉ cả ngày (SPEC 3.18-13).</summary>
    private static List<string> RemoveShifts(LeaveRequest r, User u, int by, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        var removed = new List<string>();
        foreach (var s in AffectedShifts(r, now, conn, tx))
        {
            WorkShiftDAL.Delete(s.Id, conn, tx);
            ShiftSwapService.VoidForShift(s.Id, $"Ca đã gỡ do đơn nghỉ #{r.Id}.", now, conn, tx);
            string text = $"{u.FullName}, {StatusDisplay.Of(StatusDisplay.Positions, s.Position).Label}: {Fmt.DateTime(s.StartAt)} – {Fmt.DateTime(s.EndAt)}";
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.WorkShiftDeleted, EntityType = "WorkShifts", EntityId = s.Id.ToString(), Detail = $"{text} (gỡ do đơn nghỉ #{r.Id})", CreatedAt = now,
            }, conn, tx);
            removed.Add(text);
        }
        return removed;
    }

    private static List<ShiftSlot> AffectedShifts(LeaveRequest r, DateTime now, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        if (r.HalfDay) return new List<ShiftSlot>();
        return WorkShiftDAL.ByUserBetween(r.UserId, BusinessDayRules.DayStart(r.FromDate), BusinessDayRules.DayStart(r.ToDate.AddDays(1)), conn, tx)
            .Where(s => s.StartAt > now && WorkShiftRules.WorkDate(s.StartAt) >= r.FromDate.Date && WorkShiftRules.WorkDate(s.StartAt) <= r.ToDate.Date
                        && !WorkShiftDAL.HasAttendance(s.Id, conn, tx))
            .Select(s => new ShiftSlot(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt)).ToList();
    }

    // ------------------------------------------------------------------ quản lý

    private LeaveRequest Load(int id, int? scopeCinemaId, SqlConnection conn, SqlTransaction tx)
    {
        var r = LeaveRequestDAL.GetById(id, conn, tx);
        if (r == null || !CinemaScopeRules.CanAccess(scopeCinemaId, r.CinemaId)) throw CategoryService.NotFound("Không tìm thấy đơn nghỉ.");
        return r;
    }

    /// <summary>Duyệt đơn đang chờ: kiểm lại mọi điều kiện, gỡ ca trong khoảng nghỉ cả ngày (SPEC 3.18-12, 3.18-13).</summary>
    public LeaveResult Approve(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var r = Load(id, scopeCinemaId, conn, tx);
            if (r.Status != LeaveStatus.Pending) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Đơn không còn chờ duyệt.");
            ApprovalRules.EnsureDifferentApprover(r.UserId, by);
            // Tháng đã chốt bảng công thì không duyệt đơn có ngày trong tháng đó (SPEC 3.21-08)
            for (var m = new DateTime(r.FromDate.Year, r.FromDate.Month, 1); m <= r.ToDate; m = m.AddMonths(1))
                AttendanceService.EnsureMonthOpen(r.CinemaId, m, conn, tx);
            var u = UserDAL.GetById(r.UserId, conn, tx)!;
            UserDAL.LockForSchedule(u.Id, conn, tx);
            var check = Check(u, new LeaveInput(r.LeaveType, r.FromDate, r.ToDate, r.HalfDay, r.Reason), r.Id, conn, tx);
            ThrowIfBlocked(check, "duyệt");
            r.Days = check.Days;
            r.Status = LeaveStatus.Approved;
            r.DecidedBy = by;
            r.DecidedAt = now;
            LeaveRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.LeaveApproved, $"{u.FullName}: {Describe(r)}", now, conn, tx);
            return new LeaveResult(r, RemoveShifts(r, u, by, now, conn, tx));
        });
    }

    public void Reject(int id, string? note, int by, int? scopeCinemaId)
    {
        if (LeaveRules.NoteError(note) is { } err) throw FieldErrors.Of("note", err);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var r = Load(id, scopeCinemaId, conn, tx);
            if (r.Status != LeaveStatus.Pending) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Đơn không còn chờ duyệt.");
            ApprovalRules.EnsureDifferentApprover(r.UserId, by);
            r.Status = LeaveStatus.Rejected;
            r.DecidedBy = by;
            r.DecidedAt = now;
            r.DecisionNote = note!.Trim();
            LeaveRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.LeaveRejected, $"{UserDAL.GetById(r.UserId, conn, tx)?.FullName}: {Describe(r)}; lý do: {r.DecisionNote}", now, conn, tx);
        });
    }

    /// <summary>
    /// Hủy đơn (SPEC 3.18-16): người xin hủy đơn đang chờ hoặc đã duyệt chưa tới ngày bắt đầu; quản lý rạp hủy đơn đã duyệt chưa tới ngày bắt đầu, có lý do.
    /// Ca đã gỡ không tự thêm lại.
    /// </summary>
    public LeaveRequest Cancel(int id, string? note, int by, bool asManager, int? scopeCinemaId)
    {
        var now = _clock.Now;
        var today = Today;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var r = LeaveRequestDAL.GetById(id, conn, tx);
            bool self = r != null && r.UserId == by;
            if (r == null || (!self && (!asManager || !CinemaScopeRules.CanAccess(scopeCinemaId, r.CinemaId)))) throw CategoryService.NotFound("Không tìm thấy đơn nghỉ.");
            if (self)
            {
                if (!LeaveRules.CanCancelBySelf(r.Status, r.FromDate, today))
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Chỉ hủy được đơn đang chờ hoặc đơn đã duyệt chưa tới ngày bắt đầu.");
                if ((note?.Trim().Length ?? 0) > LeaveRules.MaxReasonLength) throw FieldErrors.Of("note", "Lý do tối đa 300 ký tự.");
            }
            else
            {
                if (!LeaveRules.CanCancelByManager(r.Status, r.FromDate, today))
                    throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Quản lý chỉ hủy được đơn đã duyệt chưa tới ngày bắt đầu; đơn đang chờ thì bạn từ chối.");
                if (LeaveRules.NoteError(note) is { } err) throw FieldErrors.Of("note", err);
            }
            r.Status = LeaveStatus.Cancelled;
            r.DecidedBy = by;
            r.DecidedAt = now;
            r.DecisionNote = string.IsNullOrWhiteSpace(note) ? (self ? "Người xin tự hủy." : null) : note.Trim();
            LeaveRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.LeaveCancelled, $"{UserDAL.GetById(r.UserId, conn, tx)?.FullName}: {Describe(r)}" + (r.DecisionNote != null ? $"; {r.DecisionNote}" : null), now, conn, tx);
            return r;
        });
    }

    /// <summary>Điều chỉnh phép năm (SPEC 3.18-10).</summary>
    public int Adjust(int cinemaId, int? userId, int? year, decimal? days, string? reason, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var u = userId is int uid ? UserDAL.GetById(uid) : null;
        if (u == null || u.Role == Roles.Customer || u.CinemaId != cinemaId) throw FieldErrors.Of("userId", "Bạn chọn nhân viên của rạp này.");
        ApprovalRules.EnsureDifferentApprover(u.Id, by);
        var errors = LeaveRules.ValidateAdjust(year, days, reason, Today);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var a = new LeaveAdjustment { UserId = u.Id, Year = year!.Value, Days = days!.Value, Reason = reason!.Trim(), CreatedBy = by, CreatedAt = now };
            LeaveAdjustmentDAL.Insert(a, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.LeaveAdjusted, EntityType = "LeaveAdjustments", EntityId = a.Id.ToString(),
                Detail = $"{u.FullName}: phép năm {a.Year} {(a.Days > 0 ? "+" : null)}{Fmt.Decimal(a.Days)} ngày; lý do: {a.Reason}", CreatedAt = now,
            }, conn, tx);
            return a.Id;
        });
    }

    private static void Audit(LeaveRequest r, int by, string action, string detail, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = action, EntityType = "LeaveRequests", EntityId = r.Id.ToString(), Detail = detail, CreatedAt = now }, conn, tx);

    /// <summary>Trang duyệt của một rạp (SPEC 3.18-12, 3.18-17).</summary>
    public LeaveReview Review(int cinemaId, int? year, string? status, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var today = Today;
        int y = year ?? today.Year;
        string? st = LeaveStatus.All.Contains(status) ? status : null;
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        var staff = users.Values.Where(u => u.CinemaId == cinemaId && u.Active && u.Role != Roles.Customer)
            .OrderBy(u => Array.IndexOf(Roles.All, u.Role)).ThenBy(u => u.FullName).ToList();
        var now = _clock.Now;
        var pending = LeaveRequestDAL.Overlapping(cinemaId, null, MinDate, MaxDate, LeaveStatus.Pending).Select(r =>
        {
            var u = users[r.UserId];
            var check = Check(u, new LeaveInput(r.LeaveType, r.FromDate, r.ToDate, r.HalfDay, r.Reason), r.Id, null, null);
            return new PendingLeave(Row(r, users), r.LeaveType == LeaveType.Annual ? BalanceOf(u, r.FromDate.Year) : null, AffectedShifts(r, now),
                check.Reasons.Concat(check.Fields.Values).ToList());
        }).ToList();
        var requests = LeaveRequestDAL.Overlapping(cinemaId, null, new DateTime(y, 1, 1), new DateTime(y, 12, 31), st)
            .OrderByDescending(r => r.FromDate).ThenByDescending(r => r.Id).Select(r => Row(r, users)).ToList();
        var balances = staff.Select(u => new LeaveBalanceRow(u, BalanceOf(u, y))).ToList();
        return new LeaveReview(cinemaId, y, st, pending, requests, balances, staff, today);
    }

    /// <summary>Số ngày nghỉ có lương và không lương đã duyệt trong tháng theo người, của các đơn ở rạp (SPEC 3.18-15).</summary>
    public static Dictionary<int, (decimal Paid, decimal Unpaid)> MonthDays(int cinemaId, DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var holidays = EmploymentService.Holidays();
        var terms = EmploymentService.AllTerms();
        return LeaveRequestDAL.Overlapping(cinemaId, null, first, last, LeaveStatus.Approved).GroupBy(r => r.UserId).ToDictionary(g => g.Key, g =>
        {
            var contracts = terms.GetValueOrDefault(g.Key) ?? Array.Empty<ContractTerms>();
            decimal paid = 0, unpaid = 0;
            foreach (var r in g)
            {
                decimal d = LeaveRules.DaysWithin(Span(r), first, last, holidays, contracts);
                if (LeaveRules.IsPaid(r.LeaveType)) paid += d; else unpaid += d;
            }
            return (paid, unpaid);
        });
    }
}
