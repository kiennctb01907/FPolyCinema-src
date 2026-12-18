using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một yêu cầu đổi ca kèm tên người và vị trí của các ca để hiển thị.</summary>
public sealed record SwapRow(ShiftSwapRequest Request, string RequesterName, string? TargetName, string? DeciderName, string Position, string? TargetPosition);

/// <summary>Yêu cầu kèm kết quả kiểm sẵn: lý do chặn và lý do người nhận phải đồng ý làm thêm (SPEC 3.19-05, UI P11-02, A22-01).</summary>
public sealed record SwapChecked(SwapRow Row, List<string> Blocks, List<string> Overtime);

/// <summary>Một ca sắp tới của mình: các lý do không đổi được (rỗng là đổi được) và yêu cầu đang chờ trên ca này nếu có.</summary>
public sealed record MySwapShift(ShiftSlot Slot, List<string> Problems, ShiftSwapRequest? Pending);

/// <summary>Đồng nghiệp nhận được ca, kèm các ca sắp tới của họ còn đổi được (cho đổi chéo).</summary>
public sealed record SwapPeer(int Id, string FullName, string Role, List<ShiftSlot> Shifts);

/// <summary>Trang Đổi ca của nhân viên (UI P11).</summary>
public sealed record MySwaps(bool HasCinema, List<MySwapShift> Shifts, List<SwapPeer> Peers, List<SwapChecked> Incoming, List<SwapChecked> Open, List<SwapRow> Mine, int CutoffHours);

/// <summary>Trang duyệt đổi ca của một rạp (UI A22).</summary>
public sealed record SwapReview(int CinemaId, string? Status, List<SwapChecked> Pending, List<SwapRow> Requests);

/// <summary>Kết quả duyệt: đã áp dụng, hoặc yêu cầu mất hiệu lực vì ca đã đổi (Message là lý do).</summary>
public sealed record SwapApproveResult(bool Applied, string Message);

/// <summary>
/// Nhân viên tự đổi ca (SPEC 3.19). Kiểm hai lần: khi người nhận đồng ý và khi quản lý duyệt, lần sau trong transaction có khóa theo cả hai người
/// (khóa theo thứ tự Id). Áp dụng là đổi người giữ ca, giữ nguyên Id ca.
/// </summary>
public class ShiftSwapService
{
    /// <summary>Số ngày tới hiện trong bảng "Ca của tôi sắp tới" và danh sách ca của đồng nghiệp.</summary>
    public const int UpcomingDays = 21;

    /// <summary>Số ngày gần đây của bảng yêu cầu (UI P11-03, A22-02).</summary>
    public const int HistoryDays = 30;

    private readonly IClock _clock;
    private readonly CinemaRules _rules;

    public ShiftSwapService(IClock clock, CinemaRules rules)
    {
        _clock = clock;
        _rules = rules;
    }

    private sealed record Evaluation(List<string> Blocks, List<string> TargetOvertime, List<string> RequesterOvertime);

    private static ShiftSlot Slot(WorkShift s) => new(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt);

    private static SwapShift? Load(int? shiftId, SqlConnection? conn, SqlTransaction? tx)
    {
        if (shiftId is not int id || WorkShiftDAL.GetById(id, conn, tx) is not { } s) return null;
        return new SwapShift(Slot(s), WorkShiftDAL.HasAttendance(s.Id, conn, tx));
    }

    private static StaffInfo InfoOf(User u, SqlConnection? conn, SqlTransaction? tx) => WorkShiftService.Info(u, EmploymentService.TermsOf(u.Id, conn, tx));

    /// <summary>Lịch của người nhận quanh ca nhận về (đủ rộng cho trùng giờ, nghỉ 12 giờ, giờ tuần) và ngày nghỉ đã duyệt của ngày đó.</summary>
    private static SwapReceiver Receiver(User u, ShiftSlot incoming, SqlConnection? conn, SqlTransaction? tx)
    {
        var schedule = WorkShiftDAL.ByUserBetween(u.Id, incoming.StartAt.AddDays(-8), incoming.EndAt.AddDays(8), conn, tx).Select(Slot).ToList();
        var day = WorkShiftRules.WorkDate(incoming.StartAt);
        var leave = LeaveService.ApprovedFullDays(u.Id, day, day, conn, tx).ToDictionary(k => k.Key.Day, k => k.Value);
        return new SwapReceiver(InfoOf(u, conn, tx), schedule, leave);
    }

    private static string Who(User? u) => u == null ? "Ca" : $"Ca của {u.FullName}";

    /// <summary>
    /// Kiểm một yêu cầu (SPEC 3.19-02..04): ca và người nhận hợp lệ, rồi lịch sau khi đổi của từng người nhận ca.
    /// ignoreRequestId là chính yêu cầu đang xét (không tính là "yêu cầu khác đang chờ").
    /// </summary>
    private Evaluation Evaluate(int cinemaId, string kind, int requesterId, int shiftId, int? targetUserId, int? targetShiftId, int? ignoreRequestId, DateTime now,
        SqlConnection? conn, SqlTransaction? tx)
    {
        var blocks = new List<string>();
        var requester = UserDAL.GetById(requesterId, conn, tx);
        var shift = Load(shiftId, conn, tx);
        bool OtherPending(int id) => ShiftSwapRequestDAL.PendingForShift(id, conn, tx).Any(p => p.Id != ignoreRequestId);
        blocks.AddRange(ShiftSwapRules.ShiftProblems(shift, requesterId, cinemaId, shift != null && OtherPending(shift.Id), now, _rules, Who(requester)));

        User? target = targetUserId is int tid ? UserDAL.GetById(tid, conn, tx) : null;
        if (targetUserId != null) blocks.AddRange(ShiftSwapRules.TargetProblems(target == null ? null : WorkShiftService.Info(target), requesterId, cinemaId));
        SwapShift? targetShift = null;
        if (kind == ShiftSwapKind.Swap)
        {
            targetShift = Load(targetShiftId, conn, tx);
            if (target != null)
                blocks.AddRange(ShiftSwapRules.ShiftProblems(targetShift, target.Id, cinemaId, targetShift != null && OtherPending(targetShift.Id), now, _rules, Who(target)));
        }
        if (blocks.Count > 0 || target == null || requester == null || shift == null) return new Evaluation(blocks, new(), new());

        var holidays = EmploymentService.Holidays(conn, tx);
        var tc = ShiftSwapRules.Receive(Receiver(target, shift.Slot, conn, tx), shift.Slot, targetShift?.Id, now, _rules, holidays);
        blocks.AddRange(tc.Conflicts);
        var requesterOvertime = new List<string>();
        if (targetShift != null)
        {
            var rc = ShiftSwapRules.Receive(Receiver(requester, targetShift.Slot, conn, tx), targetShift.Slot, shift.Id, now, _rules, holidays);
            blocks.AddRange(rc.Conflicts);
            requesterOvertime = rc.Overtime;
        }
        return new Evaluation(blocks, tc.Overtime, requesterOvertime);
    }

    private static BusinessRuleException NotAllowed(string action, List<string> reasons) =>
        new(ErrorCodes.ShiftSwapNotAllowed, $"Không {action} được: " + string.Join(" ", reasons), new { reasons });

    private static BusinessRuleException ConsentNeeded(List<string> reasons) =>
        FieldErrors.Of("overtimeConsent", "Ca này là làm thêm, bạn cần tích \"Tôi đồng ý làm thêm\": " + string.Join(" ", reasons));

    /// <summary>Khóa lịch của các người liên quan theo thứ tự Id để hai thao tác ngược chiều không chờ nhau (SPEC 3.19-08).</summary>
    private static void Lock(SqlConnection conn, SqlTransaction tx, params int?[] userIds)
    {
        foreach (var id in userIds.Where(i => i != null).Select(i => i!.Value).Distinct().OrderBy(i => i)) UserDAL.LockForSchedule(id, conn, tx);
    }

    private static void Audit(ShiftSwapRequest r, int by, string action, string detail, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = action, EntityType = "ShiftSwapRequests", EntityId = r.Id.ToString(), Detail = detail, CreatedAt = now }, conn, tx);

    /// <summary>"Nhường ca Gate 06/12 14:00 – 22:00 cho B", dùng trong nhật ký.</summary>
    public static string Describe(ShiftSwapRequest r, string requester, string? target)
    {
        string shift = $"{Fmt.DateTime(r.ShiftStartAt)} – {Fmt.Time(r.ShiftEndAt)}";
        return r.Kind switch
        {
            ShiftSwapKind.Swap => $"{requester} đổi ca {shift} lấy ca {Fmt.DateTime(r.TargetShiftStartAt!.Value)} – {Fmt.Time(r.TargetShiftEndAt!.Value)} của {target}",
            ShiftSwapKind.Open => $"{requester} đăng ca {shift} cho người nhận" + (target != null ? $", {target} nhận" : null),
            _ => $"{requester} nhường ca {shift} cho {target}",
        };
    }

    private static string NameOf(int? id, SqlConnection? conn = null, SqlTransaction? tx = null) => id is int i ? UserDAL.GetById(i, conn, tx)?.FullName ?? "" : "";

    private ShiftSwapRequest Open(int id, SqlConnection conn, SqlTransaction tx)
    {
        ShiftSwapRequestDAL.ExpireDue(_clock.Now, conn, tx);
        return ShiftSwapRequestDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy yêu cầu đổi ca.");
    }

    private static void EnsureStatus(ShiftSwapRequest r, params string[] allowed)
    {
        if (allowed.Contains(r.Status)) return;
        string msg = r.Status == ShiftSwapStatus.Expired ? "Yêu cầu đã hết hạn." : r.Status == ShiftSwapStatus.Voided ? "Yêu cầu đã mất hiệu lực vì ca đã thay đổi." : "Yêu cầu không còn ở bước này.";
        throw new BusinessRuleException(ErrorCodes.InvalidTransition, msg);
    }

    // ------------------------------------------------------------------ nhân viên

    /// <summary>Tạo yêu cầu cho một ca của chính mình (SPEC 3.19-01..04).</summary>
    public ShiftSwapRequest Create(int by, ShiftSwapInput x)
    {
        var f = ShiftSwapRules.Fields(x);
        if (f.Count > 0) throw FieldErrors.Of(f);
        var me = UserDAL.GetById(by);
        if (me?.CinemaId is not int cinemaId || me.Role == Roles.Customer)
            throw new BusinessRuleException(ErrorCodes.AccessDenied, "Chỉ nhân viên của một rạp tạo được yêu cầu đổi ca.");
        var now = _clock.Now;
        int? targetUserId = x.Kind == ShiftSwapKind.Open ? null : x.TargetUserId;
        int? targetShiftId = x.Kind == ShiftSwapKind.Swap ? x.TargetShiftId : null;
        return DBUtil.InTransaction((conn, tx) =>
        {
            Lock(conn, tx, by, targetUserId);
            ShiftSwapRequestDAL.ExpireDue(now, conn, tx);
            var ev = Evaluate(cinemaId, x.Kind!, by, x.ShiftId!.Value, targetUserId, targetShiftId, null, now, conn, tx);
            if (ev.Blocks.Count > 0) throw NotAllowed("tạo yêu cầu", ev.Blocks);
            if (ev.RequesterOvertime.Count > 0 && !x.OvertimeConsent) throw ConsentNeeded(ev.RequesterOvertime);
            var shift = WorkShiftDAL.GetById(x.ShiftId.Value, conn, tx)!;
            var targetShift = targetShiftId is int ts ? WorkShiftDAL.GetById(ts, conn, tx) : null;
            var r = new ShiftSwapRequest
            {
                CinemaId = cinemaId, Kind = x.Kind!, ShiftId = shift.Id, ShiftUserId = by, ShiftStartAt = shift.StartAt, ShiftEndAt = shift.EndAt,
                TargetUserId = targetUserId, TargetShiftId = targetShift?.Id, TargetShiftStartAt = targetShift?.StartAt, TargetShiftEndAt = targetShift?.EndAt,
                Reason = string.IsNullOrWhiteSpace(x.Reason) ? null : x.Reason.Trim(), Status = ShiftSwapStatus.PendingPeer,
                RequesterConsent = x.Kind == ShiftSwapKind.Swap && x.OvertimeConsent, TargetConsent = false, CreatedAt = now,
                ExpiresAt = ShiftSwapRules.ExpiresAt(shift.StartAt, targetShift?.StartAt, _rules),
            };
            ShiftSwapRequestDAL.Insert(r, conn, tx);
            Audit(r, by, AuditAction.ShiftSwapRequested, Describe(r, me.FullName, NameOf(targetUserId, conn, tx)) + (r.Reason != null ? $"; lý do: {r.Reason}" : null), now, conn, tx);
            return r;
        });
    }

    /// <summary>
    /// Người nhận đồng ý (GIVE, SWAP) hoặc đồng nghiệp nhận ca đăng (OPEN): kiểm lại 3.19-02..04 rồi chuyển sang chờ duyệt (SPEC 3.19-05).
    /// </summary>
    public ShiftSwapRequest Accept(int id, int by, bool overtimeConsent)
    {
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var r = Open(id, conn, tx);
            var me = UserDAL.GetById(by, conn, tx)!;
            bool canSee = r.Kind == ShiftSwapKind.Open ? me.CinemaId == r.CinemaId && r.ShiftUserId != by : r.TargetUserId == by;
            if (!canSee) throw CategoryService.NotFound("Không tìm thấy yêu cầu đổi ca.");
            EnsureStatus(r, ShiftSwapStatus.PendingPeer);
            Lock(conn, tx, r.ShiftUserId, by);
            var ev = Evaluate(r.CinemaId, r.Kind, r.ShiftUserId, r.ShiftId, by, r.TargetShiftId, r.Id, now, conn, tx);
            if (ev.Blocks.Count > 0) throw NotAllowed(r.Kind == ShiftSwapKind.Open ? "nhận ca" : "đồng ý", ev.Blocks);
            if (ev.TargetOvertime.Count > 0 && !overtimeConsent) throw ConsentNeeded(ev.TargetOvertime);
            r.TargetUserId = by;
            r.TargetConsent = overtimeConsent && ev.TargetOvertime.Count > 0;
            r.Status = ShiftSwapStatus.PendingApproval;
            r.RespondedAt = now;
            ShiftSwapRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.ShiftSwapAccepted, Describe(r, NameOf(r.ShiftUserId, conn, tx), me.FullName) + (r.TargetConsent ? "; đồng ý làm thêm" : null), now, conn, tx);
            return r;
        });
    }

    /// <summary>Người nhận từ chối yêu cầu gửi tới mình (SPEC 3.19-05).</summary>
    public void Decline(int id, int by)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var r = Open(id, conn, tx);
            if (r.Kind == ShiftSwapKind.Open || r.TargetUserId != by) throw CategoryService.NotFound("Không tìm thấy yêu cầu đổi ca.");
            EnsureStatus(r, ShiftSwapStatus.PendingPeer);
            r.Status = ShiftSwapStatus.Declined;
            r.RespondedAt = now;
            ShiftSwapRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.ShiftSwapDeclined, Describe(r, NameOf(r.ShiftUserId, conn, tx), NameOf(by, conn, tx)), now, conn, tx);
        });
    }

    /// <summary>Người tạo hủy yêu cầu còn chờ (SPEC 3.19-06).</summary>
    public void Cancel(int id, int by)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var r = Open(id, conn, tx);
            if (r.ShiftUserId != by) throw CategoryService.NotFound("Không tìm thấy yêu cầu đổi ca.");
            EnsureStatus(r, ShiftSwapStatus.PendingPeer, ShiftSwapStatus.PendingApproval);
            r.Status = ShiftSwapStatus.Cancelled;
            r.DecidedAt = now;
            ShiftSwapRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.ShiftSwapCancelled, Describe(r, NameOf(by, conn, tx), NameOf(r.TargetUserId, conn, tx)), now, conn, tx);
        });
    }

    // ------------------------------------------------------------------ quản lý

    private ShiftSwapRequest Managed(int id, int? scopeCinemaId, SqlConnection conn, SqlTransaction tx)
    {
        var r = Open(id, conn, tx);
        if (!CinemaScopeRules.CanAccess(scopeCinemaId, r.CinemaId)) throw CategoryService.NotFound("Không tìm thấy yêu cầu đổi ca.");
        return r;
    }

    private static void EnsureNotSelf(ShiftSwapRequest r, int by)
    {
        if (ShiftSwapRules.IsSelfApproval(by, r.ShiftUserId, r.TargetUserId))
            throw new BusinessRuleException(ErrorCodes.SelfApprovalNotAllowed, "Bạn là một bên của yêu cầu đổi ca này nên không tự duyệt được.");
    }

    /// <summary>
    /// Duyệt và áp dụng (SPEC 3.19-07, 3.19-08): khóa cả hai người theo thứ tự Id; ca khác bản chụp, đã bắt đầu hoặc đã có chấm công thì yêu cầu mất hiệu lực;
    /// kiểm lại lịch lúc duyệt (vi phạm thì không duyệt, yêu cầu vẫn chờ); áp dụng bằng cách đổi người giữ ca, giữ nguyên Id.
    /// </summary>
    public SwapApproveResult Approve(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        return DBUtil.InTransaction((conn, tx) =>
        {
            var r = Managed(id, scopeCinemaId, conn, tx);
            EnsureStatus(r, ShiftSwapStatus.PendingApproval);
            EnsureNotSelf(r, by);
            Lock(conn, tx, r.ShiftUserId, r.TargetUserId);
            var shift = Load(r.ShiftId, conn, tx);
            var targetShift = r.TargetShiftId is int t ? Load(t, conn, tx) : null;
            var stale = new List<string>();
            if (!ShiftSwapRules.MatchesSnapshot(shift?.Slot, r.ShiftUserId, r.ShiftStartAt, r.ShiftEndAt)) stale.Add("Ca nhường đã bị sửa hoặc xóa.");
            if (r.Kind == ShiftSwapKind.Swap && !ShiftSwapRules.MatchesSnapshot(targetShift?.Slot, r.TargetUserId!.Value, r.TargetShiftStartAt!.Value, r.TargetShiftEndAt!.Value))
                stale.Add("Ca đổi lại đã bị sửa hoặc xóa.");
            foreach (var s in new[] { shift, targetShift }.Where(s => s != null && stale.Count == 0))
            {
                if (s!.StartAt <= now) stale.Add($"Ca {Fmt.DateTime(s.StartAt)} đã bắt đầu.");
                if (s.HasAttendance) stale.Add($"Ca {Fmt.DateTime(s.StartAt)} đã có lượt chấm công.");
            }
            if (stale.Count > 0)
            {
                string note = string.Join(" ", stale);
                r.Status = ShiftSwapStatus.Voided;
                r.DecidedAt = now;
                r.DecisionNote = note;
                ShiftSwapRequestDAL.Update(r, conn, tx);
                return new SwapApproveResult(false, "Yêu cầu đã mất hiệu lực: " + note);
            }

            var ev = Evaluate(r.CinemaId, r.Kind, r.ShiftUserId, r.ShiftId, r.TargetUserId, r.TargetShiftId, r.Id, now, conn, tx);
            var blocks = ev.Blocks.ToList();
            string requester = NameOf(r.ShiftUserId, conn, tx), target = NameOf(r.TargetUserId, conn, tx);
            if (ev.TargetOvertime.Count > 0 && !r.TargetConsent) blocks.Add($"{target} chưa đồng ý làm thêm: " + string.Join(" ", ev.TargetOvertime));
            if (ev.RequesterOvertime.Count > 0 && !r.RequesterConsent) blocks.Add($"{requester} chưa đồng ý làm thêm: " + string.Join(" ", ev.RequesterOvertime));
            if (blocks.Count > 0) throw NotAllowed("duyệt", blocks);

            Move(shift!.Slot, r.TargetUserId!.Value, requester, target, r.Id, by, now, conn, tx);
            if (targetShift != null) Move(targetShift.Slot, r.ShiftUserId, target, requester, r.Id, by, now, conn, tx);
            // Ca người nhận nhận về: ghi đồng ý làm thêm đã tích khi gửi hoặc nhận yêu cầu (SPEC 3.24-04)
            WorkShiftService.RefreshAfterSwap(shift.Slot.Id, _rules, now, conn, tx);
            if (targetShift != null) WorkShiftService.RefreshAfterSwap(targetShift.Slot.Id, _rules, now, conn, tx);
            r.Status = ShiftSwapStatus.Approved;
            r.DecidedBy = by;
            r.DecidedAt = now;
            ShiftSwapRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.ShiftSwapApproved, Describe(r, requester, target), now, conn, tx);
            return new SwapApproveResult(true, "Đã duyệt và cập nhật lịch.");
        });
    }

    /// <summary>Đổi người giữ ca, giữ nguyên Id; nhật ký ghi ca chuyển từ ai sang ai (SPEC 3.19-08).</summary>
    private static void Move(ShiftSlot s, int toUserId, string from, string to, int requestId, int by, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        WorkShiftDAL.SetUser(s.Id, toUserId, conn, tx);
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = by, Action = AuditAction.WorkShiftUpdated, EntityType = "WorkShifts", EntityId = s.Id.ToString(), CreatedAt = now,
            Detail = $"{StatusDisplay.Of(StatusDisplay.Positions, s.Position).Label}: {Fmt.DateTime(s.StartAt)} – {Fmt.DateTime(s.EndAt)}, chuyển từ {from} sang {to} (đổi ca #{requestId})",
        }, conn, tx);
    }

    /// <summary>Quản lý từ chối yêu cầu đang chờ duyệt, có lý do 5–300 ký tự (SPEC 3.19-07).</summary>
    public void Reject(int id, string? note, int by, int? scopeCinemaId)
    {
        if (ShiftSwapRules.NoteError(note) is { } err) throw FieldErrors.Of("note", err);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var r = Managed(id, scopeCinemaId, conn, tx);
            EnsureStatus(r, ShiftSwapStatus.PendingApproval);
            EnsureNotSelf(r, by);
            r.Status = ShiftSwapStatus.Rejected;
            r.DecidedBy = by;
            r.DecidedAt = now;
            r.DecisionNote = note!.Trim();
            ShiftSwapRequestDAL.Update(r, conn, tx);
            Audit(r, by, AuditAction.ShiftSwapRejected, Describe(r, NameOf(r.ShiftUserId, conn, tx), NameOf(r.TargetUserId, conn, tx)) + $"; lý do: {r.DecisionNote}", now, conn, tx);
        });
    }

    // ------------------------------------------------------------------ mất hiệu lực, hết hạn, hiển thị

    /// <summary>
    /// Ca bị quản lý sửa, xóa hoặc gỡ do nghỉ phép: mọi yêu cầu đang chờ có ca đó chuyển sang VOIDED trong cùng transaction (SPEC 3.19-09).
    /// </summary>
    public static int VoidForShift(int shiftId, string reason, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        ShiftSwapRequestDAL.VoidForShift(shiftId, now, reason, conn, tx);

    /// <summary>Chuyển các yêu cầu đang chờ đã qua hạn sang EXPIRED (SPEC 3.19-09).</summary>
    public int ExpireDue() => ShiftSwapRequestDAL.ExpireDue(_clock.Now);

    /// <summary>Số yêu cầu đang chờ chính người này trả lời (topbar POS, SPEC 3.19-10).</summary>
    public int WaitingCount(int userId) => ShiftSwapRequestDAL.WaitingFor(userId, _clock.Now);

    /// <summary>Ca đang có yêu cầu đổi chờ xử lý trong khoảng, kèm tên người nhận nếu đã có (A16, SPEC 3.19-10).</summary>
    public static Dictionary<int, string?> PendingShiftIds(int cinemaId, DateTime from, DateTime until, DateTime now)
    {
        var names = UserDAL.GetAll().ToDictionary(u => u.Id, u => u.FullName);
        var map = new Dictionary<int, string?>();
        foreach (var r in ShiftSwapRequestDAL.PendingBetween(cinemaId, from, until).Where(r => r.ExpiresAt > now))
        {
            map[r.ShiftId] = r.TargetUserId is int t ? names.GetValueOrDefault(t) : null;
            if (r.TargetShiftId is int ts) map[ts] = names.GetValueOrDefault(r.ShiftUserId);
        }
        return map;
    }

    private static SwapRow Row(ShiftSwapRequest r, IReadOnlyDictionary<int, User> users, IReadOnlyDictionary<int, WorkShift> shifts)
    {
        string Pos(int? shiftId) => shiftId is int id && shifts.TryGetValue(id, out var s) ? StatusDisplay.Of(StatusDisplay.Positions, s.Position).Label : "Ca đã xóa";
        return new SwapRow(r, users.GetValueOrDefault(r.ShiftUserId)?.FullName ?? "", r.TargetUserId is int t ? users.GetValueOrDefault(t)?.FullName : null,
            r.DecidedBy is int d ? users.GetValueOrDefault(d)?.FullName : null, Pos(r.ShiftId), r.Kind == ShiftSwapKind.Swap ? Pos(r.TargetShiftId) : null);
    }

    private static Dictionary<int, WorkShift> ShiftsOf(IEnumerable<ShiftSwapRequest> rs)
    {
        var ids = rs.SelectMany(r => new[] { (int?)r.ShiftId, r.TargetShiftId }).Where(i => i != null).Select(i => i!.Value).ToHashSet();
        var map = new Dictionary<int, WorkShift>();
        foreach (var id in ids) if (WorkShiftDAL.GetById(id) is { } s) map[id] = s;
        return map;
    }

    /// <summary>Trang Đổi ca của nhân viên (UI P11, SPEC 3.19-05, 3.19-11): mở trang thì quét hết hạn trước.</summary>
    public MySwaps Me(int userId)
    {
        ExpireDue();
        var now = _clock.Now;
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        var me = users[userId];
        if (me.CinemaId is not int cinemaId) return new MySwaps(false, new(), new(), new(), new(), new(), _rules.ShiftSwapCutoffHours);

        var requests = ShiftSwapRequestDAL.ForUser(userId, cinemaId, now.AddDays(-HistoryDays));
        var shiftMap = ShiftsOf(requests);

        var mine = WorkShiftDAL.ByUserBetween(userId, now, now.AddDays(UpcomingDays)).Where(s => s.StartAt > now).Select(Slot).ToList();
        var myShifts = mine.Select(s =>
        {
            var pending = ShiftSwapRequestDAL.PendingForShift(s.Id).FirstOrDefault();
            var problems = ShiftSwapRules.ShiftProblems(new SwapShift(s, WorkShiftDAL.HasAttendance(s.Id)), userId, cinemaId, pending != null, now, _rules, "Ca này")
                .Select(p => p.Replace("Ca này: ", "")).ToList();
            return new MySwapShift(s, problems, pending);
        }).ToList();

        var colleagues = users.Values.Where(u => u.Id != userId && u.Active && u.CinemaId == cinemaId && u.Role != Roles.Customer)
            .OrderBy(u => Array.IndexOf(Roles.All, u.Role)).ThenBy(u => u.FullName).ToList();
        var peerShifts = WorkShiftDAL.StartingBetween(cinemaId, now.AddHours(_rules.ShiftSwapCutoffHours), now.AddDays(UpcomingDays)).Select(Slot).ToList();
        var peers = colleagues.Select(u => new SwapPeer(u.Id, u.FullName, u.Role,
            peerShifts.Where(s => s.UserId == u.Id && !ShiftSwapRequestDAL.PendingForShift(s.Id).Any()).ToList())).ToList();

        SwapChecked Check(ShiftSwapRequest r)
        {
            var ev = Evaluate(r.CinemaId, r.Kind, r.ShiftUserId, r.ShiftId, userId, r.TargetShiftId, r.Id, now, null, null);
            return new SwapChecked(Row(r, users, shiftMap), ev.Blocks, ev.TargetOvertime);
        }
        var incoming = requests.Where(r => r.Status == ShiftSwapStatus.PendingPeer && r.Kind != ShiftSwapKind.Open && r.TargetUserId == userId).Select(Check).ToList();
        var open = requests.Where(r => r.Status == ShiftSwapStatus.PendingPeer && r.Kind == ShiftSwapKind.Open && r.ShiftUserId != userId).Select(Check).ToList();
        var history = requests.Where(r => r.ShiftUserId == userId || (r.TargetUserId == userId && r.RespondedAt != null))
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Select(r => Row(r, users, shiftMap)).ToList();
        return new MySwaps(true, myShifts, peers, incoming, open, history, _rules.ShiftSwapCutoffHours);
    }

    /// <summary>Trang duyệt của một rạp (UI A22, SPEC 3.19-07, 3.19-11): mở trang thì quét hết hạn trước; yêu cầu chờ duyệt có kết quả kiểm lại.</summary>
    public SwapReview Review(int cinemaId, string? status, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        ExpireDue();
        var now = _clock.Now;
        string? st = ShiftSwapStatus.All.Contains(status) ? status : null;
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        var pending = ShiftSwapRequestDAL.ByCinema(cinemaId, ShiftSwapStatus.PendingApproval, now.AddDays(-HistoryDays));
        var requests = ShiftSwapRequestDAL.ByCinema(cinemaId, st, now.AddDays(-HistoryDays));
        var shiftMap = ShiftsOf(pending.Concat(requests));
        var checkedPending = pending.OrderBy(r => r.ExpiresAt).Select(r =>
        {
            var ev = Evaluate(r.CinemaId, r.Kind, r.ShiftUserId, r.ShiftId, r.TargetUserId, r.TargetShiftId, r.Id, now, null, null);
            var blocks = ev.Blocks.ToList();
            if (!ShiftSwapRules.MatchesSnapshot(shiftMap.TryGetValue(r.ShiftId, out var s) ? Slot(s) : null, r.ShiftUserId, r.ShiftStartAt, r.ShiftEndAt))
                blocks.Insert(0, "Ca nhường đã bị sửa hoặc xóa so với lúc tạo yêu cầu.");
            var target = users.GetValueOrDefault(r.TargetUserId ?? 0)?.FullName;
            if (ev.TargetOvertime.Count > 0 && !r.TargetConsent) blocks.Add($"{target} chưa đồng ý làm thêm.");
            if (ev.RequesterOvertime.Count > 0 && !r.RequesterConsent) blocks.Add($"{users[r.ShiftUserId].FullName} chưa đồng ý làm thêm.");
            return new SwapChecked(Row(r, users, shiftMap), blocks, ev.TargetOvertime.Concat(ev.RequesterOvertime).ToList());
        }).ToList();
        return new SwapReview(cinemaId, st, checkedPending, requests.Select(r => Row(r, users, shiftMap)).ToList());
    }
}
