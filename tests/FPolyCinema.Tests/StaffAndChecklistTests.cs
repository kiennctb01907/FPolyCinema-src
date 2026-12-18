using System.Net;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.Extensions.Logging.Abstractions;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.17: xếp ca theo BLLĐ 2019, chấm công, kiểm tra mở và đóng rạp.</summary>
public class StaffAndChecklistRulesTests
{
    private static readonly CinemaRules Rules = new();
    private static readonly DateTime Mon = new(2026, 11, 30); // thứ Hai
    private static readonly StaffInfo Adult = new(7, "Lê Văn Sáu", Roles.POSCashier, 1, true, new DateTime(1995, 5, 1));

    private static ShiftSlot S(int id, DateTime start, double hours, int userId = 7, string pos = WorkPosition.BoxOffice) => new(id, 1, userId, pos, start, start.AddHours(hours));

    private static WorkShiftInput In(DateTime start, double hours, string pos = WorkPosition.BoxOffice, int? id = null) => new(id, 1, 7, pos, start, start.AddHours(hours), null);

    private static List<string> Conflicts(WorkShiftInput x, StaffInfo staff, params ShiftSlot[] others) =>
        WorkShiftRules.Validate(x, staff, others, Mon.AddDays(-30), Rules).Conflicts;

    [Fact]
    public void Position_MustFitRole()
    {
        Assert.True(WorkShiftRules.PositionFits(WorkPosition.Concession, Roles.POSCashier));
        Assert.False(WorkShiftRules.PositionFits(WorkPosition.Gate, Roles.POSCashier));
        Assert.True(WorkShiftRules.PositionFits(WorkPosition.Gate, Roles.ShiftManager));
        Assert.False(WorkShiftRules.PositionFits(WorkPosition.Supervisor, Roles.TicketInspector));
        Assert.NotEmpty(Conflicts(In(Mon.AddHours(8), 8, WorkPosition.Gate), Adult));
    }

    [Fact]
    public void Validate_OverlapDailyLimitAndRestBetweenDays()
    {
        Assert.Empty(Conflicts(In(Mon.AddHours(8), 8), Adult));
        Assert.Contains(Conflicts(In(Mon.AddHours(12), 4), Adult, S(1, Mon.AddHours(8), 8)), c => c.Contains("Trùng giờ"));
        // Ca gãy cùng ngày được, tổng trên 12 giờ thì không
        Assert.Empty(Conflicts(In(Mon.AddHours(17), 5), Adult, S(1, Mon.AddHours(9), 4)));
        Assert.Contains(Conflicts(In(Mon.AddHours(17), 6), Adult, S(1, Mon.AddHours(8), 7)), c => c.Contains("vượt 12 giờ"));
        Assert.Contains(Conflicts(In(Mon.AddHours(8), 13), Adult), c => c.Contains("vượt 12 giờ"));
        // Ca kết thúc 23:00 hôm trước: 10:00 hôm sau chỉ nghỉ 11 giờ; 11:00 thì đủ 12 giờ (BLLĐ Điều 110)
        var prev = S(1, Mon.AddDays(-1).AddHours(15), 8);
        Assert.Contains(Conflicts(In(Mon.AddHours(10), 8), Adult, prev), c => c.Contains("Điều 110"));
        Assert.Empty(Conflicts(In(Mon.AddHours(11), 8), Adult, prev));
        // Ca sau nửa đêm thuộc ngày vận hành hôm trước nên không tính là ngày mới
        Assert.Equal(Mon, WorkShiftRules.WorkDate(Mon.AddDays(1).AddHours(1)));
        Assert.Contains(Conflicts(In(Mon.AddDays(1).AddHours(10), 8), Adult, S(1, Mon.AddHours(18), 8)), c => c.Contains("Điều 110"));
    }

    [Fact]
    public void Validate_StaffStatusCinemaAndPast()
    {
        Assert.Contains(Conflicts(In(Mon.AddHours(8), 8), Adult with { Active = false }), c => c.Contains("khóa"));
        Assert.Contains(Conflicts(In(Mon.AddHours(8), 8), Adult with { CinemaId = 2 }), c => c.Contains("rạp khác"));
        Assert.Empty(Conflicts(In(Mon.AddHours(8), 8, WorkPosition.Supervisor), Adult with { Role = Roles.Manager, CinemaId = null }));
        Assert.Contains(WorkShiftRules.Validate(In(Mon.AddHours(8), 8), Adult, Array.Empty<ShiftSlot>(), Mon.AddHours(9), Rules).Conflicts, c => c.Contains("đã bắt đầu"));
        Assert.Contains(Conflicts(In(Mon.AddHours(8), 0.5), Adult), c => c.Contains("ít nhất 1 giờ"));
        var missing = WorkShiftRules.Validate(new WorkShiftInput(null, 1, null, "X", null, null, null), null, Array.Empty<ShiftSlot>(), Mon, Rules);
        Assert.Equal(new[] { "endAt", "position", "startAt", "userId" }, missing.Fields.Keys.OrderBy(k => k));
    }

    [Fact]
    public void Validate_MinorsUnder18()
    {
        var minor = Adult with { BirthDate = Mon.AddYears(-17) };
        Assert.Empty(Conflicts(In(Mon.AddHours(8), 8), minor));
        Assert.Contains(Conflicts(In(Mon.AddHours(8), 9), minor), c => c.Contains("8 giờ/ngày"));
        Assert.Contains(Conflicts(In(Mon.AddHours(15), 7.5), minor), c => c.Contains("22:00–06:00"));
        var week = Enumerable.Range(0, 5).Select(i => S(i + 1, Mon.AddDays(i).AddHours(8), 8)).ToArray();
        Assert.Contains(Conflicts(In(Mon.AddDays(5).AddHours(8), 4), minor, week), c => c.Contains("40 giờ/tuần"));
        Assert.Contains(Conflicts(In(Mon.AddHours(8), 4), Adult with { BirthDate = Mon.AddYears(-14) }), c => c.Contains("chưa đủ 15"));
        Assert.Empty(Conflicts(In(Mon.AddHours(8), 8), Adult with { BirthDate = Mon.AddYears(-18) })); // vừa đủ 18 tuổi
    }

    [Fact]
    public void Warnings_WeeklyOvertimeSevenDaysAndMissingBirthDate()
    {
        var sixTens = Enumerable.Range(0, 6).Select(i => S(i + 1, Mon.AddDays(i).AddHours(8), 10)).ToList();
        Assert.Contains(WorkShiftRules.Warnings(Adult, sixTens, Mon, Rules), w => w.Contains("60 giờ trong tuần"));
        var seven = Enumerable.Range(-3, 7).Select(i => S(i + 10, Mon.AddDays(i).AddHours(8), 6)).ToList();
        Assert.Contains(WorkShiftRules.Warnings(Adult, seven, Mon, Rules), w => w.Contains("7 ngày liền"));
        var month = new DateTime(2026, 12, 1);
        var heavy = Enumerable.Range(0, 28).Where(i => month.AddDays(i).DayOfWeek != DayOfWeek.Sunday).Select(i => S(i + 20, month.AddDays(i).AddHours(8), 11)).ToList();
        Assert.Contains(WorkShiftRules.Warnings(Adult, heavy, WorkShiftRules.WeekStart(month.AddDays(7)), Rules), w => w.Contains("làm thêm"));
        Assert.Contains(WorkShiftRules.Warnings(Adult with { BirthDate = null }, sixTens, Mon, Rules), w => w.Contains("ngày sinh"));
        Assert.Empty(WorkShiftRules.Warnings(Adult, sixTens, Mon.AddDays(7), Rules));
    }

    [Fact]
    public void NightMinutesAndCoverageGaps()
    {
        Assert.Equal(240, WorkShiftRules.NightMinutes(Mon.AddHours(20), Mon.AddHours(26)));
        Assert.Equal(60, WorkShiftRules.NightMinutes(Mon.AddHours(5), Mon.AddHours(7)));
        Assert.Equal(0, WorkShiftRules.NightMinutes(Mon.AddHours(8), Mon.AddHours(16)));
        var gaps = WorkShiftRules.CoverageGaps(Mon.AddHours(8), Mon.AddHours(26), new[] { (Mon.AddHours(8), Mon.AddHours(16)), (Mon.AddHours(15), Mon.AddHours(23)) });
        Assert.Equal(new[] { (Mon.AddHours(23), Mon.AddHours(26)) }, gaps);
        Assert.Single(WorkShiftRules.CoverageGaps(Mon.AddHours(8), Mon.AddHours(10), Array.Empty<(DateTime, DateTime)>()));
    }

    [Fact]
    public void Attendance_JudgeEveryState()
    {
        var shift = S(1, Mon.AddHours(8), 8);
        AttendanceVerdict J(DateTime? i, DateTime? o, DateTime now, ShiftSlot? s = null) =>
            AttendanceRules.Judge(s ?? shift, i == null ? null : new AttendanceTimes(i.Value, o), now, Rules);
        Assert.Equal(AttendanceState.Scheduled, J(null, null, Mon.AddHours(8).AddMinutes(5)).State);
        Assert.Equal((AttendanceState.NotIn, 6), (J(null, null, Mon.AddHours(8).AddMinutes(6)).State, J(null, null, Mon.AddHours(8).AddMinutes(6)).LateMinutes));
        Assert.Equal(AttendanceState.Absent, J(null, null, Mon.AddHours(16)).State);
        Assert.Equal(AttendanceState.OnTime, J(Mon.AddHours(8).AddMinutes(5), Mon.AddHours(15).AddMinutes(56), Mon.AddHours(17)).State);
        var late = J(Mon.AddHours(8).AddMinutes(12), Mon.AddHours(16), Mon.AddHours(17));
        Assert.Equal((AttendanceState.Late, 12, 468), (late.State, late.LateMinutes, late.WorkedMinutes));
        Assert.Equal((AttendanceState.LeftEarly, 30), (J(Mon.AddHours(8), Mon.AddHours(15).AddMinutes(30), Mon.AddHours(17)).State, J(Mon.AddHours(8), Mon.AddHours(15).AddMinutes(30), Mon.AddHours(17)).EarlyMinutes));
        Assert.Equal(AttendanceState.Working, J(Mon.AddHours(8), null, Mon.AddHours(17)).State);
        Assert.Equal(AttendanceState.ForgotOut, J(Mon.AddHours(8), null, Mon.AddHours(18).AddMinutes(1)).State);
        Assert.Equal(AttendanceState.Unscheduled, AttendanceRules.Judge(null, new AttendanceTimes(Mon.AddHours(18), Mon.AddHours(22)), Mon.AddHours(23), Rules).State);
        Assert.Equal(AttendanceState.ForgotOut, AttendanceRules.Judge(null, new AttendanceTimes(Mon.AddHours(8), null), Mon.AddHours(24).AddMinutes(1), Rules).State);
        Assert.Equal(120, J(Mon.AddHours(20), Mon.AddHours(24), Mon.AddDays(1), S(2, Mon.AddHours(20), 4)).NightMinutes);
    }

    [Fact]
    public void Attendance_MatchShiftAndValidateAdjust()
    {
        var shifts = new[] { S(1, Mon.AddHours(8), 8), S(2, Mon.AddHours(17), 4) };
        Assert.Equal(1, AttendanceRules.MatchShift(Mon.AddHours(7), shifts, Rules)!.Id);
        Assert.Null(AttendanceRules.MatchShift(Mon.AddHours(6).AddMinutes(59), shifts, Rules));
        Assert.Equal(2, AttendanceRules.MatchShift(Mon.AddHours(16).AddMinutes(30), shifts, Rules)!.Id);
        Assert.True(AttendanceRules.IsStale(Mon, Mon.AddHours(16).AddMinutes(1), Rules));
        var now = Mon.AddDays(1);
        Assert.Empty(AttendanceRules.ValidateAdjust(Mon.AddHours(8), Mon.AddHours(16), "Quên bấm ra ca", now));
        Assert.Equal(new[] { "clockInAt", "reason" }, AttendanceRules.ValidateAdjust(null, null, "abc", now).Keys.OrderBy(k => k));
        Assert.Contains("clockOutAt", AttendanceRules.ValidateAdjust(Mon.AddHours(8), Mon.AddHours(7), "Quên bấm ra ca", now).Keys);
        Assert.Contains("clockOutAt", AttendanceRules.ValidateAdjust(Mon.AddHours(1), Mon.AddHours(26), "Quên bấm ra ca", Mon.AddDays(2)).Keys);
        Assert.Contains("clockInAt", AttendanceRules.ValidateAdjust(now.AddHours(1), null, "Quên bấm ra ca", now).Keys);
    }

    [Fact]
    public void Checklist_AutoPassRoomBlockersMissingAndItemValidation()
    {
        Assert.True(ChecklistRules.AutoPass(4.5m, 0, 5));
        Assert.False(ChecklistRules.AutoPass(6, 0, 5));
        Assert.False(ChecklistRules.AutoPass(59, 60, null));
        Assert.Null(ChecklistRules.AutoPass(null, null, null));
        Assert.Null(ChecklistRules.ValidateResult("Tủ mát", 0, 5, null, 3, null));
        Assert.Contains("số đo", ChecklistRules.ValidateResult("Tủ mát", 0, 5, true, null, null));
        Assert.Contains("ghi chú", ChecklistRules.ValidateResult("Tủ mát", 0, 5, true, 9, ""));
        Assert.Contains("Đạt hoặc Không đạt", ChecklistRules.ValidateResult("Lối thoát", null, null, null, null, null));

        var points = new[]
        {
            new CheckPoint(1, null, "Lối thoát nạn", ChecklistArea.Safety, ChecklistScope.Cinema, true),
            new CheckPoint(2, 10, "Phòng 1: Máy chiếu", ChecklistArea.Auditorium, ChecklistScope.Auditorium, true),
            new CheckPoint(2, 11, "Phòng 2: Máy chiếu", ChecklistArea.Auditorium, ChecklistScope.Auditorium, true),
            new CheckPoint(3, 10, "Phòng 1: Nhiệt độ", ChecklistArea.Auditorium, ChecklistScope.Auditorium, false),
            new CheckPoint(4, null, "Tủ mát", ChecklistArea.Concession, ChecklistScope.Cinema, true),
        };
        var latest = new Dictionary<(int, int?), bool> { [(1, null)] = true, [(2, 10)] = true, [(2, 11)] = false, [(4, null)] = false };
        Assert.Empty(ChecklistRules.RoomBlockers(points, 10, latest));
        Assert.Equal(new[] { "Phòng 2: Máy chiếu (không đạt)" }, ChecklistRules.RoomBlockers(points, 11, latest));
        latest[(1, null)] = false; // an toàn cả rạp không đạt thì mọi phòng bị chặn
        Assert.Single(ChecklistRules.RoomBlockers(points, 10, latest));
        Assert.Contains("Phòng 1: Máy chiếu (chưa kiểm)", ChecklistRules.RoomBlockers(points, 10, new Dictionary<(int, int?), bool>()));
        Assert.Equal(new[] { "Tủ mát" }, ChecklistRules.AreaWarnings(points, latest));
        Assert.Equal(new[] { "Phòng 2: Máy chiếu" }, ChecklistRules.Missing(points, new Dictionary<(int, int?), bool> { [(1, null)] = true, [(2, 10)] = true, [(4, null)] = true }));

        Assert.Empty(ChecklistRules.ValidateItem(new ChecklistItemInput(ChecklistKind.Opening, ChecklistArea.Concession, "Nhiệt độ tủ mát", ChecklistScope.Cinema, true, 0, 5, "°C", 1)));
        Assert.Equal(new[] { "Area", "Kind", "MaxValue", "Name", "Scope", "Unit" },
            ChecklistRules.ValidateItem(new ChecklistItemInput("X", "Y", "abc", "Z", true, 5, 1, null, 1)).Keys.OrderBy(k => k));
        Assert.Contains(ChecklistService.DefaultItems, i => i.Kind == ChecklistKind.Closing);
        Assert.All(ChecklistService.DefaultItems, i => Assert.Empty(ChecklistRules.ValidateItem(i)));
    }
}

/// <summary>Test trên CSDL: mỗi test dùng rạp mới; thêm test trên dữ liệu mẫu và HTTP.</summary>
[Collection("Database")]
public class StaffAndChecklistTests : IClassFixture<Phase8DatabaseFixture>
{
    private const string Pin = "246810";
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static readonly string PinHash = PasswordUtil.Hash(Pin);
    private static readonly DateTime Day = new(2026, 11, 10);
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(7));
    private readonly RecordingHub _hub = new();

    public StaffAndChecklistTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private sealed record Branch(int CinemaId, User Cashier, User Gate, User ShiftManager, User Manager, int RoomA, int RoomB);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Nhân sự {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User NewUser(string prefix, string role)
        {
            var email = $"{prefix}{n}.staff@fpolycinema.vn";
            UserDAL.Insert(new User
            {
                Email = email, FullName = $"{StatusDisplay.RoleLabel(role)} Số {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member, BirthDate = new DateTime(1996, 1, 1),
                PasswordHash = PasswordHash, ManagerPinHash = role is Roles.ShiftManager or Roles.Manager ? PinHash : null, CreatedAt = _clock.Now,
            });
            return UserDAL.GetByEmail(email)!;
        }
        int Room(string name) => AuditoriumDAL.Insert(new Auditorium { CinemaId = cinema, Name = name, Format = AuditoriumFormat.F2D, TotalRows = 5, TotalCols = 5, IdealRowRatio = 0.65m, Active = true });
        return new Branch(cinema, NewUser("tn", Roles.POSCashier), NewUser("sv", Roles.TicketInspector), NewUser("qlc", Roles.ShiftManager), NewUser("qlr", Roles.Manager), Room("Phòng A"), Room("Phòng B"));
    }

    private AttendanceService Attendance() => new(_clock, _rules);
    private WorkShiftService Schedule() => new(_clock, _rules);
    private ChecklistService Checklists() => new(_clock);
    private BillService Bills() => new(_clock, _rules, new BillStatusService(_clock), new RealtimeNotifier(_hub, NullLogger<RealtimeNotifier>.Instance), new InventoryService(), new LoyaltyService(_rules));
    private ShiftService Shifts() => new(_clock, Bills(), _rules);

    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    private WorkShiftInput Shift(Branch b, User u, string position, double startHour, double hours, int dayOffset = 0, int? id = null) =>
        new(id, b.CinemaId, u.Id, position, Day.AddDays(dayOffset).AddHours(startHour), Day.AddDays(dayOffset).AddHours(startHour + hours), null);

    // ------------------------------------------------------------------ chấm công và ca két (S3.17-06..08)

    [Fact]
    public void ClockIn_LinksToShift_DrawerNeedsClockIn_ClockOutNeedsDrawerClosed()
    {
        var b = NewBranch();
        int shiftId = Schedule().Save(Shift(b, b.Cashier, WorkPosition.BoxOffice, 8, 8), b.Manager.Id, b.CinemaId);

        Assert.Equal(ErrorCodes.ClockInRequired, Code(() => Shifts().Open(b.Cashier.Id, b.CinemaId, "POS-01", 500_000)));
        var a = Attendance().ClockIn(b.Cashier.Id, b.CinemaId);
        Assert.Equal((shiftId, AttendanceSource.Self), (a.WorkShiftId, a.Source));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => Attendance().ClockIn(b.Cashier.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ClockInRequired, Code(() => AttendanceService.RequireClockedIn(b.Cashier.Id, b.CinemaId + 1000, _clock.Now, _rules, "thử")));

        var drawer = Shifts().Open(b.Cashier.Id, b.CinemaId, "POS-01", 500_000);
        Assert.Equal(ErrorCodes.CashShiftStillOpen, Code(() => Attendance().ClockOut(b.Cashier.Id)));
        Shifts().Close(new PosContext(b.Cashier.Id, b.Cashier.Role, b.CinemaId, drawer), new Dictionary<long, int> { [500_000] = 1 });
        _clock.Advance(TimeSpan.FromHours(8));
        Assert.NotNull(Attendance().ClockOut(b.Cashier.Id).ClockOutAt);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => Attendance().ClockOut(b.Cashier.Id)));

        // Không có ca thì vẫn vào ca được, ghi là ngoài lịch; lượt quá 16 giờ không còn dùng để thao tác
        var g = Attendance().ClockIn(b.Gate.Id, b.CinemaId);
        Assert.Null(g.WorkShiftId);
        _clock.Advance(TimeSpan.FromHours(16).Add(TimeSpan.FromMinutes(1)));
        Assert.Contains("Vào ca lại", Assert.Throws<BusinessRuleException>(() => AttendanceService.RequireClockedIn(b.Gate.Id, b.CinemaId, _clock.Now, _rules, "thử")).Message);
    }

    [Fact]
    public void ForgotClockOut_IsMarkedMissed_NotCountedUntilFilled_NextPunchIsClockIn()
    {
        var b = NewBranch();
        // Quên ra ca hôm trước: sáng hôm sau bấm Vào ca thì lượt cũ được đánh dấu quên ra ca, mở lượt mới (SPEC 3.17-20)
        var g = Attendance().ClockIn(b.Gate.Id, b.CinemaId);
        _clock.Advance(TimeSpan.FromHours(16).Add(TimeSpan.FromMinutes(1)));
        Assert.Equal(g.ClockInAt, Attendance().StaleOpenFrom(b.Gate.Id));
        Assert.True(Attendance().Me(b.Gate.Id, b.CinemaId).OpenIsStale);
        var again = Attendance().ClockIn(b.Gate.Id, b.CinemaId);
        Assert.NotEqual(g.Id, again.Id);
        var old = AttendanceDAL.GetById(g.Id)!;
        Assert.Equal(((DateTime?)null, (DateTime?)_clock.Now), (old.ClockOutAt, old.MissedOutAt));
        Assert.Equal(again.Id, AttendanceDAL.GetOpenByUser(b.Gate.Id)!.Id);
        Assert.Null(Attendance().StaleOpenFrom(b.Gate.Id));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => Attendance().ClockIn(b.Gate.Id, b.CinemaId)));

        // Lượt quên ra ca không tính công tới giờ bấm (không thành ca 16 giờ), báo quên ra ca cho quản lý
        AttendanceLine Line() => Attendance().Day(b.CinemaId, g.ClockInAt.Date, null).Single(l => l.Attendance?.Id == g.Id);
        Assert.Equal((AttendanceState.ForgotOut, 0, 0), (Line().Verdict.State, Line().Verdict.WorkedMinutes, Line().Verdict.NightMinutes));
        // Quản lý ca điền giờ ra đúng thì mới tính công; điền cho lượt cũ không cần người đó đóng két
        Attendance().Adjust(g.Id, g.ClockInAt, g.ClockInAt.AddHours(8), "Quên bấm ra ca, giám sát xác nhận ra lúc hết ca", b.ShiftManager.Id, null);
        Assert.Equal((AttendanceState.Unscheduled, 480), (Line().Verdict.State, Line().Verdict.WorkedMinutes));

        // Bấm Ra ca trên lượt đã quá 16 giờ: không ghi giờ ra bằng giờ hiện tại mà đánh dấu quên ra ca
        var c = Attendance().ClockIn(b.Cashier.Id, b.CinemaId);
        _clock.Advance(TimeSpan.FromHours(20));
        var outcome = Attendance().ClockOut(b.Cashier.Id);
        Assert.Equal(((DateTime?)null, (DateTime?)_clock.Now), (outcome.ClockOutAt, outcome.MissedOutAt));
        Assert.Null(AttendanceDAL.GetOpenByUser(b.Cashier.Id));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => Attendance().ClockOut(b.Cashier.Id)));
        Assert.NotEqual(c.Id, Attendance().ClockIn(b.Cashier.Id, b.CinemaId).Id);
    }

    [Fact]
    public void RepeatPunch_WithinWindow_IsRefusedWithWhenToPunchAgain()
    {
        var rules = new CinemaRules();
        var at = Day.AddHours(8);
        Assert.Null(AttendanceRules.RepeatPunch(null, at, rules));
        Assert.Equal(new AttendanceRules.LastPunch(at, true), AttendanceRules.LastOf(at, null));
        Assert.Equal(new AttendanceRules.LastPunch(at.AddHours(8), false), AttendanceRules.LastOf(at, at.AddHours(8)));
        Assert.Equal("Bạn vừa vào ca lúc 08:00. Muốn ra ca thì chấm lại từ 08:10.", AttendanceRules.RepeatPunch(AttendanceRules.LastOf(at, null), at.AddMinutes(1), rules));
        Assert.Equal("Bạn vừa ra ca lúc 16:00. Muốn vào ca lại thì chấm từ 16:10.", AttendanceRules.RepeatPunch(AttendanceRules.LastOf(at, at.AddHours(8)), at.AddHours(8).AddMinutes(9), rules));
        Assert.Null(AttendanceRules.RepeatPunch(AttendanceRules.LastOf(at, null), at.AddMinutes(10), rules));
        Assert.Null(AttendanceRules.RepeatPunch(AttendanceRules.LastOf(at, null), at.AddMinutes(1), new CinemaRules { AttendanceRepeatPunchMinutes = 0 }));
    }

    [Fact]
    public async Task GateAndKitchen_NeedClockIn()
    {
        var b = NewBranch();
        var gate = new GateService(_clock, _rules, new RealtimeNotifier(_hub, NullLogger<RealtimeNotifier>.Instance));
        Assert.Equal(ErrorCodes.ClockInRequired, (await Assert.ThrowsAsync<BusinessRuleException>(() => gate.Admit(1, null, true, b.Gate.Id, b.CinemaId))).Code);
        var kds = new KdsService(_clock, _rules, new RealtimeNotifier(_hub, NullLogger<RealtimeNotifier>.Instance), new InventoryService());
        Assert.Equal(ErrorCodes.ClockInRequired, (await Assert.ThrowsAsync<BusinessRuleException>(() => kds.Advance(1, FnbStatus.ReadyForPickup, b.CinemaId, b.Cashier.Id))).Code);
        Assert.Equal(ErrorCodes.ClockInRequired, (await Assert.ThrowsAsync<BusinessRuleException>(() => kds.StartOnline(1, null, b.CinemaId, b.Cashier.Id))).Code);
    }

    // ------------------------------------------------------------------ lịch làm việc (S3.17-01..05)

    [Fact]
    public void Schedule_SaveBlocksConflicts_EditOnlyFutureWithoutAttendance_AndAudits()
    {
        var b = NewBranch();
        var svc = Schedule();
        int first = svc.Save(Shift(b, b.Gate, WorkPosition.Gate, 14, 8, 1), b.Manager.Id, b.CinemaId);
        var ex = Assert.Throws<BusinessRuleException>(() => svc.Save(Shift(b, b.Gate, WorkPosition.Gate, 9, 8, 2), b.Manager.Id, b.CinemaId));
        Assert.Equal(ErrorCodes.ScheduleConflict, ex.Code);
        Assert.Contains("Điều 110", ex.Message);
        Assert.Equal(ErrorCodes.ScheduleConflict, Code(() => svc.Save(Shift(b, b.Gate, WorkPosition.BoxOffice, 8, 4, 3), b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Save(Shift(b, b.Gate, "X", 8, 4, 3), b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Save(Shift(b, b.Gate, WorkPosition.Gate, 8, 4, 3), b.Manager.Id, b.CinemaId + 1000)));
        // Hai ca cùng ngày (ca gãy) được
        svc.Save(Shift(b, b.ShiftManager, WorkPosition.Supervisor, 9, 4, 1), b.Manager.Id, b.CinemaId);
        int split = svc.Save(Shift(b, b.ShiftManager, WorkPosition.Supervisor, 17, 5, 1), b.Manager.Id, b.CinemaId);
        Assert.Equal(ErrorCodes.ScheduleConflict, Code(() => svc.Save(Shift(b, b.ShiftManager, WorkPosition.Supervisor, 17, 9, 1, split), b.Manager.Id, b.CinemaId)));

        // Sửa thành giờ hợp lệ, rồi khi đã chấm công thì không sửa, không xóa được
        svc.Save(Shift(b, b.Gate, WorkPosition.Gate, 13, 8, 1, first), b.Manager.Id, b.CinemaId);
        Assert.Equal(Day.AddDays(1).AddHours(13), WorkShiftDAL.GetById(first)!.StartAt);
        _clock.Now = Day.AddDays(1).AddHours(12).AddMinutes(30);
        Attendance().ClockIn(b.Gate.Id, b.CinemaId);
        _clock.Now = Day.AddDays(1).AddHours(12).AddMinutes(40);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Delete(first, b.Manager.Id, b.CinemaId)));
        svc.Delete(split, b.Manager.Id, b.CinemaId);
        Assert.Null(WorkShiftDAL.GetById(split));
        var actions = AuditLogDAL.GetAll().Where(a => a.UserId == b.Manager.Id && a.EntityType == "WorkShifts").Select(a => a.Action).ToList();
        Assert.Equal((3, 1, 1), (actions.Count(a => a == AuditAction.WorkShiftCreated), actions.Count(a => a == AuditAction.WorkShiftUpdated), actions.Count(a => a == AuditAction.WorkShiftDeleted)));

        var week = svc.Week(b.CinemaId, Day.AddDays(1), b.CinemaId);
        Assert.Contains(week.Staff, r => r.Staff.Id == b.Gate.Id && Math.Abs(r.WeekHours - 8) < 0.01);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Week(b.CinemaId, Day, b.CinemaId + 1000)));
    }

    // ------------------------------------------------------------------ sửa chấm công, bảng công (S3.17-09..11)

    [Fact]
    public void Adjust_KeepsRawTimes_NotOwn_ClosesForgottenLot_AndSummaryCounts()
    {
        var b = NewBranch();
        Schedule().Save(Shift(b, b.Gate, WorkPosition.Gate, 8, 8), b.Manager.Id, b.CinemaId);
        _clock.Now = Day.AddHours(8).AddMinutes(20);
        var a = Attendance().ClockIn(b.Gate.Id, b.CinemaId);
        _clock.Now = Day.AddHours(19);
        var line = Attendance().Day(b.CinemaId, Day, b.CinemaId).Single(l => l.UserId == b.Gate.Id);
        Assert.Equal(AttendanceState.ForgotOut, line.Verdict.State);

        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => Attendance().Adjust(a.Id, Day.AddHours(8), Day.AddHours(16), "Tự sửa cho mình", b.Gate.Id, null)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Attendance().Adjust(a.Id, Day.AddHours(8), Day.AddHours(16), "abc", b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => Attendance().Adjust(a.Id, Day.AddHours(8), Day.AddHours(16), "Quên bấm ra ca", b.ShiftManager.Id, b.CinemaId + 1000)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Attendance().Adjust(a.Id, Day.AddHours(8).AddMinutes(20), null, "Không đổi gì cả", b.ShiftManager.Id, b.CinemaId)));
        Attendance().Adjust(a.Id, Day.AddHours(8).AddMinutes(20), Day.AddHours(16).AddMinutes(5), "Quên bấm ra ca, camera xác nhận", b.ShiftManager.Id, b.CinemaId);
        var after = AttendanceDAL.GetById(a.Id)!;
        Assert.Equal((Day.AddHours(8).AddMinutes(20), (DateTime?)null, (DateTime?)Day.AddHours(16).AddMinutes(5), (int?)b.ShiftManager.Id),
            (after.ClockInAt, after.ClockOutAt, after.AdjustedOutAt, after.AdjustedBy));
        Assert.Null(AttendanceDAL.GetOpenByUser(b.Gate.Id));
        Assert.Contains(AuditLogDAL.GetAll(), x => x.Action == AuditAction.AttendanceAdjusted && x.EntityId == a.Id.ToString());

        // Thêm lượt cho người quên chấm công; trùng giờ thì không thêm được
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => Attendance().AddManual(b.CinemaId, b.Gate.Id, Day.AddHours(10), Day.AddHours(12), "Quên chấm công", b.ShiftManager.Id, b.CinemaId)));
        Attendance().AddManual(b.CinemaId, b.Cashier.Id, Day.AddHours(9), Day.AddHours(13), "Quên chấm công, có tên trên sổ giao ca", b.ShiftManager.Id, b.CinemaId);
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => Attendance().AddManual(b.CinemaId, b.ShiftManager.Id, Day.AddHours(9), Day.AddHours(13), "Tự thêm cho mình", b.ShiftManager.Id, b.CinemaId)));

        var rows = Attendance().Summary(b.CinemaId, Day, b.CinemaId);
        var gate = rows.Single(r => r.UserId == b.Gate.Id);
        Assert.Equal((1, 480, 465, 1, 0), (gate.Shifts, gate.ScheduledMinutes, gate.WorkedMinutes, gate.Late, gate.Unscheduled));
        Assert.Equal((0, 1, 240), (rows.Single(r => r.UserId == b.Cashier.Id).Shifts, rows.Single(r => r.UserId == b.Cashier.Id).Unscheduled, rows.Single(r => r.UserId == b.Cashier.Id).WorkedMinutes));
    }

    // ------------------------------------------------------------------ kiểm tra mở, đóng rạp (S3.17-12..16)

    [Fact]
    public void Checklist_NoItemsNoBlock_FailedRoomBlocked_RecheckAndComplete()
    {
        var b = NewBranch();
        ChecklistService.EnsureRoomReady(b.CinemaId, b.RoomA, "Phòng A", _clock.Now); // chưa có danh mục thì không chặn
        Assert.Equal(ChecklistService.DefaultItems.Length, ChecklistService.SeedDefaults(b.CinemaId));
        Assert.Equal(0, ChecklistService.SeedDefaults(b.CinemaId));
        Assert.Equal(ErrorCodes.ChecklistNotPassed, Code(() => ChecklistService.EnsureRoomReady(b.CinemaId, b.RoomA, "Phòng A", _clock.Now)));

        var svc = Checklists();
        var points = ChecklistService.Points(b.CinemaId, ChecklistKind.Opening);
        Assert.Equal(ChecklistService.DefaultItems.Count(i => i.Kind == ChecklistKind.Opening && i.Scope == ChecklistScope.Cinema) + 2 * ChecklistService.DefaultItems.Count(i => i.Kind == ChecklistKind.Opening && i.Scope == ChecklistScope.Auditorium), points.Count);
        List<ChecklistResultInput> All(Func<CheckPoint, bool>? fail = null) => points.Select(p => ChecklistRules.HasRange(p.Item.MinValue, p.Item.MaxValue)
            ? new ChecklistResultInput(p.Item.Id, p.Point.AuditoriumId, null, p.Item.MinValue ?? p.Item.MaxValue, null)
            : new ChecklistResultInput(p.Item.Id, p.Point.AuditoriumId, fail?.Invoke(p.Point) != true, null, fail?.Invoke(p.Point) == true ? "Máy chiếu báo lỗi đèn" : null)).ToList();

        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.SaveResults(b.CinemaId, ChecklistKind.Opening, Array.Empty<ChecklistResultInput>(), b.ShiftManager.Id, b.CinemaId)));
        var projector = points.First(p => p.Point.AuditoriumId == b.RoomB && p.Item.Name.Contains("Máy chiếu"));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.SaveResults(b.CinemaId, ChecklistKind.Opening,
            new[] { new ChecklistResultInput(projector.Item.Id, b.RoomB, false, null, null) }, b.ShiftManager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ChecklistIncomplete, Code(() => svc.Complete(b.CinemaId, ChecklistKind.Opening, b.ShiftManager.Id, b.CinemaId)));
        svc.SaveResults(b.CinemaId, ChecklistKind.Opening, All(p => p.AuditoriumId == b.RoomB && p.Label.Contains("Máy chiếu")), b.ShiftManager.Id, b.CinemaId);
        ChecklistService.EnsureRoomReady(b.CinemaId, b.RoomA, "Phòng A", _clock.Now);
        var ex = Assert.Throws<BusinessRuleException>(() => ChecklistService.EnsureRoomReady(b.CinemaId, b.RoomB, "Phòng B", _clock.Now));
        Assert.Equal(ErrorCodes.ChecklistNotPassed, ex.Code);
        Assert.Contains("Máy chiếu", ex.Message);

        // Số đo ngoài khoảng tự thành không đạt; kiểm lại thì kết quả mới nhất có hiệu lực, kết quả cũ vẫn còn
        var fridge = points.First(p => p.Item.Name == "Nhiệt độ tủ mát");
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.SaveResults(b.CinemaId, ChecklistKind.Opening, new[] { new ChecklistResultInput(fridge.Item.Id, null, true, 9, null) }, b.ShiftManager.Id, b.CinemaId)));
        svc.SaveResults(b.CinemaId, ChecklistKind.Opening, new[] { new ChecklistResultInput(fridge.Item.Id, null, true, 9, "Tủ mát 9 độ, đã gọi kỹ thuật") }, b.ShiftManager.Id, b.CinemaId);
        Assert.Contains("Nhiệt độ tủ mát", svc.TodayStatus(b.CinemaId).AreaWarnings);
        _clock.Advance(TimeSpan.FromMinutes(40));
        svc.SaveResults(b.CinemaId, ChecklistKind.Opening, new[] { new ChecklistResultInput(projector.Item.Id, b.RoomB, true, null, "Đã thay đèn") }, b.Manager.Id, b.CinemaId);
        ChecklistService.EnsureRoomReady(b.CinemaId, b.RoomB, "Phòng B", _clock.Now);
        var view = svc.View(b.CinemaId, ChecklistKind.Opening, null, b.CinemaId);
        Assert.Empty(view.RoomBlockers);
        Assert.Empty(view.Missing);
        Assert.True(ChecklistResultDAL.ByRun(view.Run!.Id).Count(r => r.ItemId == projector.Item.Id && r.AuditoriumId == b.RoomB) == 2);
        svc.Complete(b.CinemaId, ChecklistKind.Opening, b.ShiftManager.Id, b.CinemaId);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Complete(b.CinemaId, ChecklistKind.Opening, b.ShiftManager.Id, b.CinemaId)));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.ChecklistCompleted && a.UserId == b.ShiftManager.Id);

        // Ngày hôm sau chưa kiểm thì phòng lại bị chặn
        Assert.Equal(ErrorCodes.ChecklistNotPassed, Code(() => ChecklistService.EnsureRoomReady(b.CinemaId, b.RoomA, "Phòng A", Day.AddDays(1).AddHours(8))));
        Assert.False(svc.View(b.CinemaId, ChecklistKind.Opening, Day.AddDays(-1), b.CinemaId).Editable);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.View(b.CinemaId, ChecklistKind.Opening, null, b.CinemaId + 1000)));
    }

    [Fact]
    public void Closing_CannotCompleteWithOpenDrawer_SystemChecksShowIt()
    {
        var b = NewBranch();
        ChecklistService.SeedDefaults(b.CinemaId);
        var svc = Checklists();
        var points = ChecklistService.Points(b.CinemaId, ChecklistKind.Closing);
        Attendance().ClockIn(b.Cashier.Id, b.CinemaId);
        var drawer = Shifts().Open(b.Cashier.Id, b.CinemaId, "POS-01", 0);
        svc.SaveResults(b.CinemaId, ChecklistKind.Closing, points.Select(p => new ChecklistResultInput(p.Item.Id, p.Point.AuditoriumId, true, null, null)).ToList(), b.ShiftManager.Id, b.CinemaId);
        var view = svc.View(b.CinemaId, ChecklistKind.Closing, null, b.CinemaId, b.ShiftManager.Id);
        Assert.False(view.SystemChecks.Single(s => s.Label == "Ca két đã đóng").Ok);
        Assert.False(view.SystemChecks.Single(s => s.Label == "Nhân viên đã ra ca").Ok);
        Assert.Contains("ca két", Assert.Throws<BusinessRuleException>(() => svc.Complete(b.CinemaId, ChecklistKind.Closing, b.ShiftManager.Id, b.CinemaId)).Message);
        Shifts().Close(new PosContext(b.Cashier.Id, b.Cashier.Role, b.CinemaId, drawer), new Dictionary<long, int>());
        svc.Complete(b.CinemaId, ChecklistKind.Closing, b.ShiftManager.Id, b.CinemaId);
    }

    // ------------------------------------------------------------------ dữ liệu mẫu (S3.17-19)

    [Fact]
    public void SeedData_LawfulSchedules_TodayReady_VariedAttendance()
    {
        var now = Phase8DatabaseFixture.Now;
        var today = PricingCalculator.OperatingDate(now).Date;
        var all = WorkShiftDAL.GetAll();
        Assert.NotEmpty(all);
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        foreach (var s in all)
        {
            var others = all.Where(o => o.UserId == s.UserId && o.Id != s.Id).Select(o => new ShiftSlot(o.Id, o.CinemaId, o.UserId, o.Position, o.StartAt, o.EndAt)).ToList();
            var check = WorkShiftRules.Validate(new WorkShiftInput(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt, s.Note), WorkShiftService.Info(users[s.UserId]), others, DateTime.MinValue, _rules);
            Assert.True(check.Ok, string.Join(" ", check.Conflicts));
        }
        _clock.Now = now;
        foreach (int cinema in new[] { 1, 2 })
        {
            Assert.Empty(Checklists().TodayStatus(cinema).RoomBlockers);
            foreach (var room in AuditoriumDAL.GetActiveByCinema(cinema)) ChecklistService.EnsureRoomReady(cinema, room.Id, room.Name, now);
            foreach (var email in new[] { cinema == 1 ? "cashier@fpolycinema.vn" : "cashier2@fpolycinema.vn", cinema == 1 ? "gate@fpolycinema.vn" : "gate2@fpolycinema.vn" })
                AttendanceService.RequireClockedIn(UserDAL.GetByEmail(email)!.Id, cinema, now, _rules, "thử");
        }
        var states = Enumerable.Range(1, 7).SelectMany(d => new[] { 1, 2 }.SelectMany(c => Attendance().Day(c, today.AddDays(-d), null))).Select(l => l.Verdict.State).ToList();
        foreach (var st in new[] { AttendanceState.OnTime, AttendanceState.Late, AttendanceState.LeftEarly, AttendanceState.Absent, AttendanceState.Unscheduled })
            Assert.Contains(st, states);
        Assert.Contains(AttendanceDAL.GetAll(), a => a.AdjustedOutAt != null && a.ClockOutAt == null);
        Assert.Contains(ChecklistResultDAL.GetAll(), r => !r.Passed);
    }

    // ------------------------------------------------------------------ HTTP

    [Fact]
    public async Task Http_RolesAndPages()
    {
        var b = NewBranch();
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        // Trình duyệt chưa đăng ký: không tự bấm Vào ca được (SPEC 3.17-21)
        var home = await ScopeAndApprovalTests.Login(f, b.Cashier.Email);
        var token = await ScopeAndApprovalTests.Csrf(home, "/pos/attendance");
        Assert.Contains(KioskService.SelfClockMessage, WebUtility.HtmlDecode(await (await home.GetAsync("/pos/attendance")).Content.ReadAsStringAsync()));
        Assert.Equal((HttpStatusCode.Forbidden, (string?)ErrorCodes.KioskRequired), await ScopeAndApprovalTests.Post(home, token, "/pos/attendance/clock-in"));
        // Máy của rạp khác cũng không được
        var otherBranch = NewBranch();
        var otherDevice = new KioskService(_clock).Register(otherBranch.CinemaId, "Máy rạp khác", otherBranch.Manager.Id, otherBranch.CinemaId).Token;
        var away = await ScopeAndApprovalTests.Login(f, b.Cashier.Email, otherDevice);
        Assert.Equal((HttpStatusCode.Forbidden, (string?)ErrorCodes.KioskRequired), await ScopeAndApprovalTests.Post(away, await ScopeAndApprovalTests.Csrf(away, "/pos/attendance"), "/pos/attendance/clock-in"));
        Assert.Null(AttendanceDAL.GetOpenByUser(b.Cashier.Id));

        var device = new KioskService(_clock).Register(b.CinemaId, "Máy quầy 1", b.Manager.Id, b.CinemaId);
        var cashier = await ScopeAndApprovalTests.Login(f, b.Cashier.Email, device.Token);
        token = await ScopeAndApprovalTests.Csrf(cashier, "/pos/attendance");
        Assert.Contains("Đang chấm trên máy <strong>Máy quầy 1</strong>", WebUtility.HtmlDecode(await (await cashier.GetAsync("/pos/attendance")).Content.ReadAsStringAsync()));
        Assert.Contains("Vào ca", WebUtility.HtmlDecode(await (await cashier.GetAsync("/pos/attendance")).Content.ReadAsStringAsync()));
        // Chưa chấm công thì trang mở ca báo lỗi, không mở ca két
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(cashier, token, "/pos/open-shift", ("terminal", "POS-01"), ("openingCashFloat", "0"))).Status);
        Assert.Null(PosShiftDAL.GetOpenByUser(b.Cashier.Id));
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(cashier, token, "/pos/attendance/clock-in")).Status);
        Assert.Equal(HttpStatusCode.Redirect, (await ScopeAndApprovalTests.Post(cashier, token, "/pos/open-shift", ("terminal", "POS-01"), ("openingCashFloat", "0"))).Status);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.CashShiftStillOpen), await ScopeAndApprovalTests.Post(cashier, token, "/pos/attendance/clock-out"));
        Assert.Contains("AccessDenied", (await cashier.GetAsync("/admin/work-shifts")).Headers.Location!.ToString());

        var supervisor = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        token = await ScopeAndApprovalTests.Csrf(supervisor, "/admin/work-shifts");
        var html = WebUtility.HtmlDecode(await (await supervisor.GetAsync("/admin/work-shifts")).Content.ReadAsStringAsync());
        Assert.Contains("chỉ xem", html);
        Assert.DoesNotContain("data-shift-new", html);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(supervisor, token, "/admin/work-shifts", ("cinemaId", b.CinemaId.ToString()))).Status);
        Assert.Contains("AccessDenied", (await supervisor.GetAsync("/admin/checklist-items")).Headers.Location!.ToString());
        Assert.Contains("chưa có danh mục", WebUtility.HtmlDecode(await (await supervisor.GetAsync("/ops/checklist")).Content.ReadAsStringAsync()));
        Assert.Contains(b.Cashier.FullName, WebUtility.HtmlDecode(await (await supervisor.GetAsync("/ops/attendance")).Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.NotFound, (await supervisor.GetAsync("/ops/attendance?cinemaId=1")).StatusCode);
        var csv = await supervisor.GetAsync("/ops/attendance/summary/export");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);

        var manager = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        token = await ScopeAndApprovalTests.Csrf(manager, "/admin/work-shifts");
        var tomorrow = PricingCalculator.OperatingDate(new SystemClock(_rules).Now).Date.AddDays(1).ToString("yyyy-MM-dd");
        (string, string)[] Form(string start, string end) => new[] { ("cinemaId", b.CinemaId.ToString()), ("userId", b.Gate.Id.ToString()), ("position", WorkPosition.Gate), ("date", tomorrow), ("startTime", start), ("endTime", end) };
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, token, "/admin/work-shifts", Form("14:00", "22:00"))).Status);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.ScheduleConflict), await ScopeAndApprovalTests.Post(manager, token, "/admin/work-shifts", Form("20:00", "02:00")));
        Assert.Equal(HttpStatusCode.Redirect, (await ScopeAndApprovalTests.Post(manager, token, "/admin/checklist-items/seed", ("cinemaId", b.CinemaId.ToString()))).Status);
        Assert.Contains("Nhiệt độ tủ mát", WebUtility.HtmlDecode(await (await manager.GetAsync($"/admin/checklist-items?cinemaId={b.CinemaId}")).Content.ReadAsStringAsync()));
    }
}
