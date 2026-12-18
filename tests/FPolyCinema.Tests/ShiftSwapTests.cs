using System.Net;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.19: dữ liệu tạo yêu cầu, ca đem đổi, người nhận, lịch sau khi đổi, đồng ý làm thêm, hạn, lý do từ chối.</summary>
public class ShiftSwapRulesTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 7, 0, 0); // thứ Ba
    private static readonly DateTime Thu = new(2026, 11, 12);
    private static readonly CinemaRules Rules = new();
    private static readonly HashSet<DateTime> NoHolidays = new();

    private static StaffInfo Staff(int id, string role, int? cinema = 1, bool active = true, int? restDay = null) =>
        new(id, $"Người {id}", role, cinema, active, new DateTime(1995, 1, 1),
            restDay == null ? null : new[] { new ContractTerms(ContractType.Indefinite, false, WageType.Monthly, 10_000_000, 8, restDay, new DateTime(2025, 1, 1), null, new DateTime(2025, 1, 1)) });

    private static ShiftSlot S(int id, int user, string position, DateTime start, double hours = 8) => new(id, 1, user, position, start, start.AddHours(hours));

    [Fact]
    public void Fields_MissingDataPerKind()
    {
        Assert.Empty(ShiftSwapRules.Fields(new ShiftSwapInput(1, ShiftSwapKind.Open, null, null, null, false)));
        var f = ShiftSwapRules.Fields(new ShiftSwapInput(null, "X", null, null, new string('a', 301), false));
        Assert.Equal(new[] { "kind", "reason", "shiftId" }, f.Keys.OrderBy(k => k));
        Assert.Contains("targetUserId", ShiftSwapRules.Fields(new ShiftSwapInput(1, ShiftSwapKind.Give, null, null, null, false)).Keys);
        Assert.Equal(new[] { "targetShiftId" }, ShiftSwapRules.Fields(new ShiftSwapInput(1, ShiftSwapKind.Swap, 2, null, null, false)).Keys);
    }

    [Fact]
    public void ShiftProblems_OwnerCinemaStartedCutoffAttendancePending()
    {
        var ok = new SwapShift(S(5, 1, WorkPosition.Gate, Thu.AddHours(14)), false);
        Assert.Empty(ShiftSwapRules.ShiftProblems(ok, 1, 1, false, Now, Rules, "Ca"));
        Assert.Contains(ShiftSwapRules.ShiftProblems(ok, 2, 1, false, Now, Rules, "Ca"), p => p.Contains("không phải của người đó"));
        Assert.Contains(ShiftSwapRules.ShiftProblems(ok, 1, 2, false, Now, Rules, "Ca"), p => p.Contains("rạp khác"));
        Assert.Contains(ShiftSwapRules.ShiftProblems(ok, 1, 1, true, Now, Rules, "Ca"), p => p.Contains("yêu cầu đổi khác"));
        Assert.Contains(ShiftSwapRules.ShiftProblems(ok with { HasAttendance = true }, 1, 1, false, Now, Rules, "Ca"), p => p.Contains("chấm công"));
        Assert.Contains(ShiftSwapRules.ShiftProblems(ok, 1, 1, false, Thu.AddHours(14), Rules, "Ca"), p => p.Contains("đã bắt đầu"));
        // Còn dưới 12 giờ trước giờ vào ca; đúng 12 giờ cũng chặn, 12 giờ 1 phút thì được
        Assert.Contains(ShiftSwapRules.ShiftProblems(ok, 1, 1, false, Thu.AddHours(2), Rules, "Ca"), p => p.Contains("dưới 12 giờ"));
        Assert.Empty(ShiftSwapRules.ShiftProblems(ok, 1, 1, false, Thu.AddHours(2).AddMinutes(-1), Rules, "Ca"));
        Assert.Contains("không còn trong lịch", Assert.Single(ShiftSwapRules.ShiftProblems(null, 1, 1, false, Now, Rules, "Ca")));
    }

    [Fact]
    public void TargetProblems_SelfChainManagerOtherCinemaLocked()
    {
        Assert.Empty(ShiftSwapRules.TargetProblems(Staff(2, Roles.ShiftManager), 1, 1));
        Assert.Contains(ShiftSwapRules.TargetProblems(Staff(1, Roles.ShiftManager), 1, 1), p => p.Contains("chính mình"));
        Assert.Contains(ShiftSwapRules.TargetProblems(Staff(2, Roles.Manager, null), 1, 1), p => p.Contains("không nhận ca"));
        Assert.Contains(ShiftSwapRules.TargetProblems(Staff(2, Roles.POSCashier, 2), 1, 1), p => p.Contains("rạp khác"));
        Assert.Contains(ShiftSwapRules.TargetProblems(Staff(2, Roles.POSCashier, active: false), 1, 1), p => p.Contains("khóa"));
        Assert.Single(ShiftSwapRules.TargetProblems(null, 1, 1));
    }

    [Fact]
    public void Receive_ChecksScheduleAfterSwap()
    {
        var incoming = S(20, 1, WorkPosition.BoxOffice, Thu.AddHours(8));
        // Người nhận đóng rạp 23:00 hôm trước: chỉ nghỉ 9 giờ
        var closing = S(10, 2, WorkPosition.Supervisor, Thu.AddDays(-1).AddHours(15));
        var r = new SwapReceiver(Staff(2, Roles.ShiftManager), new[] { closing }, null);
        var check = ShiftSwapRules.Receive(r, incoming, null, Now, Rules, NoHolidays);
        Assert.Contains(check.Conflicts, c => c.StartsWith("Người 2:") && c.Contains("Chỉ nghỉ 9 giờ"));
        // Đổi chéo đem chính ca đó đi thì hết vi phạm
        Assert.Empty(ShiftSwapRules.Receive(r, incoming, closing.Id, Now, Rules, NoHolidays).Conflicts);
        // Trùng giờ, vai trò không hợp vị trí, ngày nghỉ đã duyệt
        var overlap = new SwapReceiver(Staff(2, Roles.ShiftManager), new[] { S(11, 2, WorkPosition.Supervisor, Thu.AddHours(12)) }, null);
        Assert.Contains(ShiftSwapRules.Receive(overlap, incoming, null, Now, Rules, NoHolidays).Conflicts, c => c.Contains("Trùng giờ"));
        var gate = new SwapReceiver(Staff(3, Roles.TicketInspector), Array.Empty<ShiftSlot>(), null);
        Assert.Contains(ShiftSwapRules.Receive(gate, incoming, null, Now, Rules, NoHolidays).Conflicts, c => c.Contains("không làm được ở vị trí"));
        var onLeave = new SwapReceiver(Staff(2, Roles.ShiftManager), Array.Empty<ShiftSlot>(), new Dictionary<DateTime, string> { [Thu] = LeaveType.Annual });
        Assert.Contains(ShiftSwapRules.Receive(onLeave, incoming, null, Now, Rules, NoHolidays).Conflicts, c => c.Contains("đơn đã duyệt"));
    }

    [Fact]
    public void Overtime_RestDayAndWeeklyHours()
    {
        var incoming = S(20, 1, WorkPosition.Supervisor, Thu.AddHours(14));
        // Ngày nhận ca là ngày nghỉ hằng tuần theo hồ sơ (thứ Năm = 4)
        var rest = new SwapReceiver(Staff(2, Roles.ShiftManager, restDay: 4), Array.Empty<ShiftSlot>(), null);
        Assert.Contains(ShiftSwapRules.OvertimeReasons(rest, incoming, null, Rules, NoHolidays), o => o.Contains("ngày nghỉ hằng tuần 8 giờ"));
        Assert.Empty(ShiftSwapRules.OvertimeReasons(rest with { Staff = Staff(2, Roles.ShiftManager, restDay: 7) }, incoming, null, Rules, NoHolidays));
        // Người chưa có hồ sơ: 6 ca 8 giờ trong tuần, nhận thêm ca thứ 7 thì vượt 48 giờ
        var mon = new DateTime(2026, 11, 9);
        var week = Enumerable.Range(0, 7).Where(i => i != 3).Select(i => S(30 + i, 2, WorkPosition.Supervisor, mon.AddDays(i).AddHours(8))).ToList();
        var busy = new SwapReceiver(Staff(2, Roles.ShiftManager), week, null);
        Assert.Contains(ShiftSwapRules.OvertimeReasons(busy, incoming, null, Rules, NoHolidays), o => o.Contains("56 giờ") && o.Contains("vượt 48 giờ"));
        // Đổi chéo trả lại một ca thì tổng tuần giữ 48 giờ
        Assert.Empty(ShiftSwapRules.OvertimeReasons(busy, incoming, week[0].Id, Rules, NoHolidays));
    }

    [Fact]
    public void ExpiryNoteSnapshotSelfApproval()
    {
        Assert.Equal(Thu.AddHours(-4), ShiftSwapRules.ExpiresAt(Thu.AddHours(14), Thu.AddHours(8), Rules));
        Assert.Equal(Thu.AddHours(2), ShiftSwapRules.ExpiresAt(Thu.AddHours(14), null, Rules));
        Assert.NotNull(ShiftSwapRules.NoteError("Ngắn"));
        Assert.NotNull(ShiftSwapRules.NoteError(new string('a', 301)));
        Assert.Null(ShiftSwapRules.NoteError("Thiếu người quầy vé"));
        var s = S(1, 2, WorkPosition.Gate, Thu.AddHours(14));
        Assert.True(ShiftSwapRules.MatchesSnapshot(s, 2, s.StartAt, s.EndAt));
        Assert.False(ShiftSwapRules.MatchesSnapshot(s, 3, s.StartAt, s.EndAt));
        Assert.False(ShiftSwapRules.MatchesSnapshot(s, 2, s.StartAt.AddHours(1), s.EndAt));
        Assert.False(ShiftSwapRules.MatchesSnapshot(null, 2, s.StartAt, s.EndAt));
        Assert.True(ShiftSwapRules.IsSelfApproval(5, 5, 6));
        Assert.True(ShiftSwapRules.IsSelfApproval(6, 5, 6));
        Assert.False(ShiftSwapRules.IsSelfApproval(7, 5, 6));
        Assert.True(ShiftSwapRules.IsExpired(ShiftSwapStatus.PendingPeer, Now, Now));
        Assert.False(ShiftSwapRules.IsExpired(ShiftSwapStatus.Approved, Now, Now));
    }
}

/// <summary>Test trên CSDL: tạo, đồng ý, nhận ca đăng, duyệt và áp dụng, từ chối, hủy, mất hiệu lực, hết hạn, đồng ý làm thêm; dữ liệu mẫu; HTTP.</summary>
[Collection("Database")]
public class ShiftSwapTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static readonly DateTime Day = new(2026, 11, 10); // thứ Ba
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(7));

    public ShiftSwapTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private sealed record Branch(int CinemaId, User Cashier, User Gate, User ShiftManager, User Manager);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Đổi ca {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User NewUser(string prefix, string role)
        {
            var email = $"{prefix}{n}.swap@fpolycinema.vn";
            UserDAL.Insert(new User
            {
                Email = email, FullName = $"{StatusDisplay.RoleLabel(role)} Đổi {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordHash, CreatedAt = _clock.Now,
            });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(cinema, NewUser("tn", Roles.POSCashier), NewUser("sv", Roles.TicketInspector), NewUser("qlc", Roles.ShiftManager), NewUser("qlr", Roles.Manager));
    }

    private ShiftSwapService Swaps() => new(_clock, _rules);
    private WorkShiftService Schedule() => new(_clock, _rules);
    private static int ChainManager => UserDAL.GetAll().First(u => u.Role == Roles.Manager && u.CinemaId == null).Id;

    private int AddShift(Branch b, User u, string position, int dayOffset, int startHour = 14, int hours = 8) =>
        Schedule().Save(new WorkShiftInput(null, b.CinemaId, u.Id, position, Day.AddDays(dayOffset).AddHours(startHour), Day.AddDays(dayOffset).AddHours(startHour + hours), null), b.Manager.Id, b.CinemaId);

    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    private static ShiftSwapInput Give(int shiftId, int to, bool consent = false) => new(shiftId, ShiftSwapKind.Give, to, null, "Có việc riêng", consent);

    [Fact]
    public void Give_AcceptApproveMovesShiftKeepsIdAndAudits()
    {
        var b = NewBranch();
        int shift = AddShift(b, b.Gate, WorkPosition.Gate, 2);
        var svc = Swaps();
        var r = svc.Create(b.Gate.Id, Give(shift, b.ShiftManager.Id));
        Assert.Equal((ShiftSwapStatus.PendingPeer, Day.AddDays(2).AddHours(2)), (r.Status, r.ExpiresAt));
        Assert.Equal((b.Gate.Id, Day.AddDays(2).AddHours(14)), (r.ShiftUserId, r.ShiftStartAt));
        // Ca đã có yêu cầu đang chờ thì không tạo thêm
        Assert.Equal(ErrorCodes.ShiftSwapNotAllowed, Code(() => svc.Create(b.Gate.Id, Give(shift, b.Cashier.Id))));
        // Người khác không trả lời thay; quản lý chưa duyệt được khi người nhận chưa đồng ý
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Accept(r.Id, b.Cashier.Id, false)));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Approve(r.Id, b.Manager.Id, b.CinemaId)));
        Assert.Equal(1, svc.WaitingCount(b.ShiftManager.Id));
        Assert.Equal(b.ShiftManager.FullName, Schedule().Week(b.CinemaId, Day.AddDays(2), b.CinemaId).Swaps[shift]);

        svc.Accept(r.Id, b.ShiftManager.Id, false);
        Assert.Equal(ShiftSwapStatus.PendingApproval, ShiftSwapRequestDAL.GetById(r.Id)!.Status);
        Assert.Equal(0, svc.WaitingCount(b.ShiftManager.Id));
        // Người là một bên không tự duyệt; lý do từ chối 5–300 ký tự
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Approve(r.Id, b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Reject(r.Id, "Ngắn", b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Approve(r.Id, b.Manager.Id, b.CinemaId + 1000)));
        var review = svc.Review(b.CinemaId, null, b.CinemaId);
        Assert.Empty(Assert.Single(review.Pending).Blocks);

        var result = svc.Approve(r.Id, b.Manager.Id, b.CinemaId);
        Assert.True(result.Applied);
        var moved = WorkShiftDAL.GetById(shift)!;
        Assert.Equal(b.ShiftManager.Id, moved.UserId);
        Assert.Equal((ShiftSwapStatus.Approved, (int?)b.Manager.Id), (ShiftSwapRequestDAL.GetById(r.Id)!.Status, ShiftSwapRequestDAL.GetById(r.Id)!.DecidedBy));
        var logs = AuditLogDAL.GetAll().Where(a => a.CreatedAt == _clock.Now && (a.EntityId == r.Id.ToString() || a.EntityId == shift.ToString())).ToList();
        Assert.Contains(logs, a => a.Action == AuditAction.ShiftSwapRequested && a.EntityType == "ShiftSwapRequests");
        Assert.Contains(logs, a => a.Action == AuditAction.ShiftSwapAccepted);
        Assert.Contains(logs, a => a.Action == AuditAction.ShiftSwapApproved);
        Assert.Contains(logs, a => a.Action == AuditAction.WorkShiftUpdated && a.EntityType == "WorkShifts" && a.Detail!.Contains($"chuyển từ {b.Gate.FullName} sang {b.ShiftManager.FullName}"));
        Assert.Empty(Schedule().Week(b.CinemaId, Day.AddDays(2), b.CinemaId).Swaps);
    }

    [Fact]
    public void Swap_BothShiftsMoveAndRestRuleBlocks()
    {
        var b = NewBranch();
        int mine = AddShift(b, b.Cashier, WorkPosition.BoxOffice, 3, 8);
        int theirs = AddShift(b, b.ShiftManager, WorkPosition.Supervisor, 4, 15);
        var svc = Swaps();
        // Quản lý ca nhận ca quầy vé 08:00 ngày +3 sau ca đóng rạp ngày +2 tới 23:00: chặn vì chỉ nghỉ 9 giờ
        int closing = AddShift(b, b.ShiftManager, WorkPosition.Supervisor, 2, 15);
        var ex = Assert.Throws<BusinessRuleException>(() => svc.Create(b.Cashier.Id, new ShiftSwapInput(mine, ShiftSwapKind.Swap, b.ShiftManager.Id, theirs, null, false)));
        Assert.Equal(ErrorCodes.ShiftSwapNotAllowed, ex.Code);
        Assert.Contains("Chỉ nghỉ 9 giờ", ex.Message);
        Schedule().Delete(closing, b.Manager.Id, b.CinemaId);

        // Thu ngân không làm được vị trí Giám sát: đổi chéo lấy ca giám sát bị chặn; lấy ca quầy vé của quản lý ca thì được
        Assert.Contains("không làm được ở vị trí", Assert.Throws<BusinessRuleException>(() =>
            svc.Create(b.Cashier.Id, new ShiftSwapInput(mine, ShiftSwapKind.Swap, b.ShiftManager.Id, theirs, null, false))).Message);
        int box = AddShift(b, b.ShiftManager, WorkPosition.BoxOffice, 6, 8);
        var r = svc.Create(b.Cashier.Id, new ShiftSwapInput(mine, ShiftSwapKind.Swap, b.ShiftManager.Id, box, "Đổi ngày học", false));
        Assert.Equal(Day.AddDays(3).AddHours(-4), r.ExpiresAt);
        svc.Accept(r.Id, b.ShiftManager.Id, false);
        Assert.True(svc.Approve(r.Id, ChainManager, null).Applied);
        Assert.Equal((b.ShiftManager.Id, b.Cashier.Id), (WorkShiftDAL.GetById(mine)!.UserId, WorkShiftDAL.GetById(box)!.UserId));
        Assert.Equal(b.ShiftManager.Id, WorkShiftDAL.GetById(theirs)!.UserId);
    }

    [Fact]
    public void Open_ColleagueTakesFitAndOvertimeConsentRequired()
    {
        var b = NewBranch();
        int shift = AddShift(b, b.Cashier, WorkPosition.BoxOffice, 2, 8);
        // Quản lý ca nghỉ hằng tuần đúng ngày đó (thứ Năm) theo hồ sơ
        new EmploymentService(_clock).Save(b.ShiftManager.Id, new ContractInput(ContractType.Indefinite, false, WageType.Monthly, 9_000_000, 8, 4,
            new DateTime(2026, 1, 5), null, new DateTime(2026, 1, 5), null), b.Manager.Id, b.CinemaId);
        var svc = Swaps();
        var r = svc.Create(b.Cashier.Id, new ShiftSwapInput(shift, ShiftSwapKind.Open, null, null, null, false));
        Assert.Null(r.TargetUserId);
        Assert.Equal(0, svc.WaitingCount(b.ShiftManager.Id));

        // Soát vé thấy ca đăng nhưng bị chặn vì vai trò; quản lý ca thấy lý do cần đồng ý làm thêm
        var gateView = Assert.Single(svc.Me(b.Gate.Id).Open);
        Assert.Contains(gateView.Blocks, x => x.Contains("không làm được ở vị trí"));
        Assert.Equal(ErrorCodes.ShiftSwapNotAllowed, Code(() => svc.Accept(r.Id, b.Gate.Id, false)));
        var smView = Assert.Single(svc.Me(b.ShiftManager.Id).Open);
        Assert.Empty(smView.Blocks);
        Assert.Contains(smView.Overtime, x => x.Contains("ngày nghỉ hằng tuần"));
        var consent = Assert.Throws<BusinessRuleException>(() => svc.Accept(r.Id, b.ShiftManager.Id, false));
        Assert.Equal(ErrorCodes.ValidationFailed, consent.Code);
        Assert.Contains("overtimeConsent", ((IDictionary<string, string>)consent.Details!).Keys);
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Accept(r.Id, b.Cashier.Id, true)));

        svc.Accept(r.Id, b.ShiftManager.Id, true);
        var saved = ShiftSwapRequestDAL.GetById(r.Id)!;
        Assert.Equal((b.ShiftManager.Id, true, ShiftSwapStatus.PendingApproval), (saved.TargetUserId!.Value, saved.TargetConsent, saved.Status));
        Assert.Contains(Assert.Single(svc.Review(b.CinemaId, null, b.CinemaId).Pending).Overtime, x => x.Contains("ngày nghỉ hằng tuần"));

        // Lịch đổi giữa lúc đồng ý và lúc duyệt: kiểm lại thì chặn, yêu cầu vẫn chờ duyệt
        AddShift(b, b.ShiftManager, WorkPosition.Supervisor, 2, 12, 6);
        var blocked = Assert.Throws<BusinessRuleException>(() => svc.Approve(r.Id, b.Manager.Id, b.CinemaId));
        Assert.Equal(ErrorCodes.ShiftSwapNotAllowed, blocked.Code);
        Assert.Contains("Trùng giờ", blocked.Message);
        Assert.Equal(ShiftSwapStatus.PendingApproval, ShiftSwapRequestDAL.GetById(r.Id)!.Status);
        svc.Reject(r.Id, "Ngày đó đã xếp quản lý ca trực giám sát", b.Manager.Id, b.CinemaId);
        Assert.Equal(ShiftSwapStatus.Rejected, ShiftSwapRequestDAL.GetById(r.Id)!.Status);
        Assert.Equal(b.Cashier.Id, WorkShiftDAL.GetById(shift)!.UserId);
    }

    [Fact]
    public void DeclineCancelVoidAndExpire()
    {
        var b = NewBranch();
        var svc = Swaps();
        int s1 = AddShift(b, b.Gate, WorkPosition.Gate, 2);
        int s2 = AddShift(b, b.Gate, WorkPosition.Gate, 3);
        int s3 = AddShift(b, b.Gate, WorkPosition.Gate, 4);
        int s4 = AddShift(b, b.Gate, WorkPosition.Gate, 5);
        int s5 = AddShift(b, b.Gate, WorkPosition.Gate, 6);

        var declined = svc.Create(b.Gate.Id, Give(s1, b.ShiftManager.Id));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Decline(declined.Id, b.Cashier.Id)));
        svc.Decline(declined.Id, b.ShiftManager.Id);
        Assert.Equal(ShiftSwapStatus.Declined, ShiftSwapRequestDAL.GetById(declined.Id)!.Status);
        // Bị từ chối thì ca tạo được yêu cầu mới
        var cancelled = svc.Create(b.Gate.Id, Give(s1, b.ShiftManager.Id));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Cancel(cancelled.Id, b.ShiftManager.Id)));
        svc.Cancel(cancelled.Id, b.Gate.Id);
        Assert.Equal(ShiftSwapStatus.Cancelled, ShiftSwapRequestDAL.GetById(cancelled.Id)!.Status);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Accept(cancelled.Id, b.ShiftManager.Id, false)));

        // Quản lý sửa ca, xóa ca, duyệt nghỉ phép gỡ ca: yêu cầu đang chờ mất hiệu lực
        var edited = svc.Create(b.Gate.Id, Give(s2, b.ShiftManager.Id));
        var deleted = svc.Create(b.Gate.Id, Give(s3, b.ShiftManager.Id));
        var leave = svc.Create(b.Gate.Id, Give(s4, b.ShiftManager.Id));
        svc.Accept(leave.Id, b.ShiftManager.Id, false);
        Schedule().Save(new WorkShiftInput(s2, b.CinemaId, b.Gate.Id, WorkPosition.Gate, Day.AddDays(3).AddHours(15), Day.AddDays(3).AddHours(22), null), b.Manager.Id, b.CinemaId);
        Schedule().Delete(s3, b.Manager.Id, b.CinemaId);
        new LeaveService(_clock).Create(b.Gate.Id, b.CinemaId, new LeaveInput(LeaveType.Unpaid, Day.AddDays(5), Day.AddDays(5), false, "Việc gia đình"), b.Manager.Id, true, b.CinemaId);
        Assert.Equal(ShiftSwapStatus.Voided, ShiftSwapRequestDAL.GetById(edited.Id)!.Status);
        Assert.Equal(ShiftSwapStatus.Voided, ShiftSwapRequestDAL.GetById(deleted.Id)!.Status);
        Assert.Contains("đơn nghỉ", ShiftSwapRequestDAL.GetById(leave.Id)!.DecisionNote);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Approve(leave.Id, b.Manager.Id, b.CinemaId)));

        // Hết hạn khi còn dưới 12 giờ trước ca: mở trang thì quét, không nhận được nữa; trong hạn thì không tạo được
        var expiring = svc.Create(b.Gate.Id, Give(s5, b.ShiftManager.Id));
        _clock.Now = Day.AddDays(6).AddHours(2);
        Assert.Equal(ErrorCodes.ShiftSwapNotAllowed, Code(() => svc.Create(b.Cashier.Id, Give(AddShiftAt(b, 6), b.ShiftManager.Id))));
        Assert.Contains(svc.Me(b.Gate.Id).Mine, x => x.Request.Id == expiring.Id && x.Request.Status == ShiftSwapStatus.Expired);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Accept(expiring.Id, b.ShiftManager.Id, false)));
        Assert.Contains(svc.Me(b.Gate.Id).Shifts, s => s.Slot.Id == s5 && s.Problems.Any(p => p.Contains("dưới 12 giờ")));
    }

    /// <summary>Ca quầy vé của thu ngân bắt đầu 10:00 ngày dayOffset, xếp khi đồng hồ đang ở giờ hiện tại của test.</summary>
    private int AddShiftAt(Branch b, int dayOffset)
    {
        var saved = _clock.Now;
        _clock.Now = Day.AddHours(7);
        int id = AddShift(b, b.Cashier, WorkPosition.BoxOffice, dayOffset, 10);
        _clock.Now = saved;
        return id;
    }

    // ------------------------------------------------------------------ HTTP

    [Fact]
    public async Task Http_RolesAndPages()
    {
        var b = NewBranch();
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var realNow = new SystemClock(_rules).Now;
        var start = PricingCalculator.OperatingDate(realNow).Date.AddDays(3).AddHours(14);
        int shift = new WorkShiftService(new SystemClock(_rules), _rules).Save(new WorkShiftInput(null, b.CinemaId, b.Gate.Id, WorkPosition.Gate, start, start.AddHours(8), null), b.Manager.Id, b.CinemaId);

        var gate = await ScopeAndApprovalTests.Login(f, b.Gate.Email);
        var token = await ScopeAndApprovalTests.Csrf(gate, "/pos/shift-swaps");
        var html = WebUtility.HtmlDecode(await (await gate.GetAsync("/pos/shift-swaps")).Content.ReadAsStringAsync());
        Assert.Contains("Ca của tôi sắp tới", html);
        Assert.Contains($"data-swap-new=\"{shift}\"", html);
        Assert.Equal((HttpStatusCode.BadRequest, (string?)ErrorCodes.ValidationFailed), await ScopeAndApprovalTests.Post(gate, token, "/pos/shift-swaps", ("shiftId", shift.ToString()), ("kind", ShiftSwapKind.Give)));
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.ShiftSwapNotAllowed),
            await ScopeAndApprovalTests.Post(gate, token, "/pos/shift-swaps", ("shiftId", shift.ToString()), ("kind", ShiftSwapKind.Give), ("targetUserId", b.Cashier.Id.ToString())));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(gate, token, "/pos/shift-swaps", ("shiftId", shift.ToString()), ("kind", ShiftSwapKind.Give),
            ("targetUserId", b.ShiftManager.Id.ToString()), ("reason", "Đi khám bệnh"))).Status);
        var r = ShiftSwapRequestDAL.GetAll().Single(x => x.ShiftId == shift);
        Assert.Contains("AccessDenied", (await gate.GetAsync("/ops/shift-swaps")).Headers.Location!.ToString());

        var supervisor = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        token = await ScopeAndApprovalTests.Csrf(supervisor, "/pos/shift-swaps");
        html = WebUtility.HtmlDecode(await (await supervisor.GetAsync("/pos/shift-swaps")).Content.ReadAsStringAsync());
        Assert.Contains("Chờ tôi trả lời", html);
        Assert.Contains($"/pos/shift-swaps/{r.Id}/accept", html);
        Assert.Contains("aria-label=\"1 yêu cầu chờ bạn trả lời\"", html);
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(supervisor, token, $"/pos/shift-swaps/{r.Id}/accept")).Status);
        html = WebUtility.HtmlDecode(await (await supervisor.GetAsync($"/ops/shift-swaps?cinemaId={b.CinemaId}")).Content.ReadAsStringAsync());
        Assert.Contains(b.Gate.FullName, html);
        Assert.DoesNotContain($"/ops/shift-swaps/{r.Id}/approve", html);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(supervisor, token, $"/ops/shift-swaps/{r.Id}/approve")).Status);

        var manager = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        token = await ScopeAndApprovalTests.Csrf(manager, "/ops/shift-swaps");
        html = await (await manager.GetAsync("/ops/shift-swaps")).Content.ReadAsStringAsync();
        Assert.Contains($"/ops/shift-swaps/{r.Id}/approve", html);
        Assert.Equal((HttpStatusCode.BadRequest, (string?)ErrorCodes.ValidationFailed), await ScopeAndApprovalTests.Post(manager, token, $"/ops/shift-swaps/{r.Id}/reject", ("note", "Ngắn")));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, token, $"/ops/shift-swaps/{r.Id}/approve")).Status);
        Assert.Equal(b.ShiftManager.Id, WorkShiftDAL.GetById(shift)!.UserId);
        html = WebUtility.HtmlDecode(await (await manager.GetAsync($"/admin/work-shifts?cinemaId={b.CinemaId}")).Content.ReadAsStringAsync());
        Assert.Contains("Đổi ca", html);
    }
}
