using System.Net;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.18: hồ sơ lao động, lương tối thiểu vùng, phép năm, đơn nghỉ, làm thêm theo hồ sơ.</summary>
public class EmploymentAndLeaveRulesTests
{
    private static readonly DateTime Today = new(2026, 11, 10); // thứ Ba
    private static readonly DateTime Holiday = new(2026, 11, 24); // Ngày Văn hóa Việt Nam, thứ Ba
    private static readonly HashSet<DateTime> Holidays = new() { Holiday };
    private static readonly MinimumWageRate I2026 = new(WageRegion.I, new DateTime(2026, 1, 1), 5_310_000, 25_500);
    private static readonly MinimumWageRate I2027 = new(WageRegion.I, new DateTime(2027, 1, 1), 5_700_000, 27_400);
    private static readonly CinemaRules Rules = new();

    private static ContractTerms T(DateTime start, DateTime? end = null, int? rest = 7, string type = ContractType.Indefinite, string wage = WageType.Monthly,
        long rate = 10_000_000, bool part = false, DateTime? eff = null, decimal hours = 8) => new(type, part, wage, rate, hours, rest, start, end, eff ?? start);

    private static ContractInput In(string type = ContractType.Indefinite, bool part = false, string wage = WageType.Monthly, long? rate = 6_000_000, decimal? hours = 8,
        int? rest = 7, DateTime? start = null, DateTime? end = null, DateTime? eff = null) =>
        new(type, part, wage, rate, hours, rest, start ?? new DateTime(2025, 1, 1), end, eff ?? start ?? new DateTime(2025, 1, 1), null);

    private static Dictionary<string, string> V(ContractInput x, params DateTime[] others) => EmploymentRules.Validate(x, others, Today, I2026);

    [Fact]
    public void Contract_Validate_TermsTypesAndMinimumWage()
    {
        Assert.Empty(V(In()));
        Assert.Contains("endDate", V(In(end: new DateTime(2027, 1, 1))).Keys);
        Assert.Contains("endDate", V(In(type: ContractType.FixedTerm)).Keys);
        // Thử việc tối đa 60 ngày tính cả hai đầu (BLLĐ Điều 25)
        Assert.Contains("endDate", V(In(type: ContractType.Probation, start: Today, end: Today.AddDays(60))).Keys);
        Assert.Empty(V(In(type: ContractType.Probation, start: Today, end: Today.AddDays(59))));
        Assert.Contains("endDate", V(In(type: ContractType.ShortTerm, start: Today, end: Today.AddMonths(3))).Keys);
        Assert.Empty(V(In(type: ContractType.ShortTerm, start: Today, end: Today.AddMonths(3).AddDays(-1))));
        Assert.Contains("wageType", V(In(part: true)).Keys);
        Assert.Contains("normalDailyHours", V(In(hours: 7.3m)).Keys);
        Assert.Empty(V(In(hours: 7.5m)));
        Assert.Contains("weeklyRestDay", V(In(rest: 8)).Keys);
        Assert.Empty(V(In(rest: null)));
        // Lương giờ so với mức giờ, lương tháng so với mức tháng (Điều 90)
        Assert.Contains("lương tối thiểu vùng I", V(In(part: true, wage: WageType.Hourly, rate: 25_000))["baseRate"]);
        Assert.Empty(V(In(part: true, wage: WageType.Hourly, rate: 25_500)));
        Assert.Contains("baseRate", V(In(rate: 5_000_000)).Keys);
        // Bản đầu tiên được lùi ngày; bản sau không trước hôm nay, không trùng ngày
        var first = new DateTime(2025, 1, 1);
        Assert.Contains("effectiveFrom", V(In(eff: Today.AddDays(-1)), first).Keys);
        Assert.Contains("effectiveFrom", V(In(eff: first), first).Keys);
        Assert.Empty(V(In(eff: Today), first));
    }

    [Fact]
    public void MinimumWage_Validate()
    {
        var existing = new List<MinimumWageRate> { I2026, I2027 };
        Assert.Empty(EmploymentRules.ValidateMinimum(WageRegion.II, new DateTime(2028, 1, 1), 5_500_000, 26_000, null, existing, Today));
        Assert.Contains("effectiveFrom", EmploymentRules.ValidateMinimum(WageRegion.I, new DateTime(2027, 1, 1), 5_700_000, 27_400, null, existing, Today).Keys);
        Assert.Contains("effectiveFrom", EmploymentRules.ValidateMinimum(WageRegion.I, Today.AddDays(-1), 5_700_000, 27_400, null, existing, Today).Keys);
        Assert.Contains("hourlyAmount", EmploymentRules.ValidateMinimum(WageRegion.I, new DateTime(2028, 1, 1), 5_000, 27_400, null, existing, Today).Keys);
        Assert.Contains("region", EmploymentRules.ValidateMinimum("V", new DateTime(2028, 1, 1), 5_700_000, 27_400, null, existing, Today).Keys);
    }

    [Fact]
    public void Alerts_NoProfile_Expiring_BelowUpcomingMinimum()
    {
        var rates = new List<MinimumWageRate> { I2026, I2027 };
        Assert.Equal("Chưa có hồ sơ lao động", Assert.Single(EmploymentRules.Alerts(Array.Empty<ContractTerms>(), rates, WageRegion.I, Today)));
        var hourly = T(new DateTime(2025, 1, 1), new DateTime(2027, 12, 31), type: ContractType.FixedTerm, wage: WageType.Hourly, rate: 26_000, part: true);
        Assert.Contains(EmploymentRules.Alerts(new[] { hourly }, rates, WageRegion.I, Today), a => a.Contains("01/01/2027") && a.Contains("27.400"));
        // Tăng lương từ 01/01/2027 thì hết cảnh báo; hợp đồng hết trước ngày đó cũng không cảnh báo mức mới
        var raise = hourly with { BaseRate = 28_000, EffectiveFrom = new DateTime(2027, 1, 1) };
        Assert.Empty(EmploymentRules.Alerts(new[] { hourly, raise }, rates, WageRegion.I, Today));
        var expiring = hourly with { EndDate = Today.AddDays(20) };
        var alerts = EmploymentRules.Alerts(new[] { expiring }, rates, WageRegion.I, Today);
        Assert.Equal("Hợp đồng hết hạn ngày 30/11/2026, còn 20 ngày", Assert.Single(alerts));
        Assert.Contains("đã hết hạn", Assert.Single(EmploymentRules.Alerts(new[] { hourly with { EndDate = Today.AddDays(-1) } }, rates, WageRegion.I, Today)));
    }

    [Fact]
    public void CountDays_SkipsHolidaysAndWeeklyRestDay()
    {
        var c = new[] { T(new DateTime(2026, 1, 1)) };
        var mon = new DateTime(2026, 11, 23);
        Assert.Equal(5m, LeaveRules.CountDays(mon, mon.AddDays(6), false, Holidays, c)); // trừ thứ Ba lễ và Chủ nhật
        Assert.Equal(0.5m, LeaveRules.CountDays(mon, mon, true, Holidays, c));
        Assert.Equal(0m, LeaveRules.CountDays(mon.AddDays(6), mon.AddDays(6), true, Holidays, c));
        Assert.Equal(6m, LeaveRules.CountDays(mon, mon.AddDays(6), false, Holidays, Array.Empty<ContractTerms>())); // chưa có hồ sơ: chỉ trừ ngày lễ
        Assert.Equal(4m, LeaveRules.DaysWithin(new LeaveSpan(1, LeaveType.Annual, LeaveStatus.Approved, new DateTime(2026, 11, 26), new DateTime(2026, 12, 2), false, 5), new DateTime(2026, 11, 1), new DateTime(2026, 11, 30), Holidays, c)); // 26–30/11 trừ Chủ nhật
    }

    [Fact]
    public void Entitlement_BaseMinorSeniorityMonthsAndRounding()
    {
        var adult = new DateTime(1990, 1, 1);
        Assert.Equal(12m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2023, 1, 1)) }));
        Assert.Equal(13m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2020, 1, 1)) }));
        Assert.Equal(14m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2016, 1, 1)) }));
        Assert.Equal(14m, LeaveRules.Entitlement(2026, 12, new DateTime(2009, 6, 1), new[] { T(new DateTime(2026, 1, 1)) })); // chưa đủ 18 tuổi
        Assert.Equal(6m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2026, 7, 1)) }));
        Assert.Equal(3m, LeaveRules.Entitlement(2026, 9, adult, new[] { T(new DateTime(2026, 7, 1)) }));
        // Tháng làm việc khi hợp đồng phủ ít nhất nửa số ngày: 16/31 ngày tính, 15/31 ngày không tính
        Assert.Equal(6m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2026, 7, 16)) }));
        Assert.Equal(5m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2026, 7, 17)) }));
        // 13 × 6 / 12 = 6,5 làm tròn lên 7
        Assert.Equal(7m, LeaveRules.Entitlement(2026, 12, adult, new[] { T(new DateTime(2020, 1, 1), new DateTime(2026, 6, 30), type: ContractType.FixedTerm) }));
        Assert.Equal(0m, LeaveRules.Entitlement(2026, 12, adult, Array.Empty<ContractTerms>()));
        var b = LeaveRules.Balance(2026, 11, adult, new[] { T(new DateTime(2023, 1, 1)) }, 2, new[]
        {
            new LeaveSpan(1, LeaveType.Annual, LeaveStatus.Approved, new DateTime(2026, 3, 2), new DateTime(2026, 3, 4), false, 3),
            new LeaveSpan(2, LeaveType.Annual, LeaveStatus.Pending, new DateTime(2026, 12, 1), new DateTime(2026, 12, 1), false, 1),
            new LeaveSpan(3, LeaveType.Annual, LeaveStatus.Rejected, new DateTime(2026, 5, 4), new DateTime(2026, 5, 4), false, 1),
            new LeaveSpan(4, LeaveType.Sick, LeaveStatus.Approved, new DateTime(2026, 6, 1), new DateTime(2026, 6, 1), false, 1),
        });
        Assert.Equal((12m, 11m, 2m, 3m, 1m, 9m), (b.FullYear, b.Accrued, b.Adjusted, b.Approved, b.Pending, b.Available));
    }

    private static LeaveContext Ctx(IReadOnlyList<ContractTerms>? contracts = null, IReadOnlyList<LeaveSpan>? others = null, IReadOnlyCollection<DateTime>? worked = null) =>
        new(Today, Holidays, contracts ?? new[] { T(new DateTime(2026, 1, 1)) }, new DateTime(1990, 1, 1), others ?? Array.Empty<LeaveSpan>(), worked ?? Array.Empty<DateTime>(), 0);

    private static List<string> Reasons(string type, DateTime from, DateTime to, LeaveContext? ctx = null) =>
        LeaveRules.Validate(new LeaveInput(type, from, to, false, null), ctx ?? Ctx()).Reasons;

    [Fact]
    public void Validate_Leave_AllBlockingReasons()
    {
        var mon = new DateTime(2026, 11, 23);
        var ok = LeaveRules.Validate(new LeaveInput(LeaveType.Annual, mon, mon.AddDays(4), false, "Về quê"), Ctx());
        Assert.True(ok.Ok);
        Assert.Equal(4m, ok.Days);
        Assert.Contains(Reasons(LeaveType.Marriage, new DateTime(2026, 11, 30), new DateTime(2026, 12, 3)), r => r.Contains("tối đa 3 ngày"));
        Assert.Empty(Reasons(LeaveType.Marriage, new DateTime(2026, 11, 30), new DateTime(2026, 12, 2)));
        Assert.Contains(Reasons(LeaveType.Annual, new DateTime(2026, 12, 30), new DateTime(2027, 1, 2)), r => r.Contains("một năm"));
        Assert.Contains(Reasons(LeaveType.Unpaid, Today.AddDays(-1), Today.AddDays(-1)), r => r.Contains("đã qua"));
        var noRest = Ctx(new[] { T(new DateTime(2026, 1, 1), rest: null) });
        Assert.Empty(Reasons(LeaveType.Sick, Today.AddDays(-30), Today.AddDays(-30), noRest));
        Assert.Contains(Reasons(LeaveType.Sick, Today.AddDays(-31), Today.AddDays(-31), noRest), r => r.Contains("30 ngày"));
        Assert.Contains(Reasons(LeaveType.Unpaid, mon.AddDays(6), mon.AddDays(6)), r => r.Contains("không cần xin nghỉ")); // chỉ Chủ nhật
        var pending = new LeaveSpan(9, LeaveType.Unpaid, LeaveStatus.Pending, mon, mon, false, 1);
        Assert.Contains(Reasons(LeaveType.Annual, mon, mon.AddDays(1), Ctx(others: new[] { pending })), r => r.Contains("Trùng đơn"));
        Assert.Empty(Reasons(LeaveType.Annual, mon, mon.AddDays(1), Ctx(others: new[] { pending with { Status = LeaveStatus.Cancelled } })));
        Assert.Contains(Reasons(LeaveType.Unpaid, mon, mon, Ctx(worked: new[] { mon.AddHours(14) })), r => r.Contains("chấm công"));
        Assert.Contains(Reasons(LeaveType.Unpaid, mon, mon, Ctx(new[] { T(new DateTime(2026, 1, 1), new DateTime(2026, 11, 20), type: ContractType.FixedTerm) })), r => r.Contains("ngoài thời hạn"));
        Assert.Contains(Reasons(LeaveType.Annual, mon, mon, Ctx(Array.Empty<ContractTerms>())), r => r.Contains("Chưa có hồ sơ"));
        Assert.Empty(Reasons(LeaveType.Unpaid, mon, mon, Ctx(Array.Empty<ContractTerms>())));
        // Phép năm chỉ dùng phần tích lũy đến hết tháng của ngày bắt đầu: tháng 11 được 11 ngày, đã duyệt 9
        var used = new LeaveSpan(8, LeaveType.Annual, LeaveStatus.Approved, new DateTime(2026, 6, 1), new DateTime(2026, 6, 11), false, 9);
        Assert.Contains(Reasons(LeaveType.Annual, mon, mon.AddDays(3), Ctx(others: new[] { used })), r => r.Contains("còn 2 ngày"));
        Assert.Empty(Reasons(LeaveType.Annual, mon, mon.AddDays(2), Ctx(others: new[] { used }))); // thứ Hai, thứ Tư: 2 ngày
        Assert.Contains("halfDay", LeaveRules.Validate(new LeaveInput(LeaveType.Annual, mon, mon.AddDays(1), true, null), Ctx()).Fields.Keys);
        Assert.Contains("leaveType", LeaveRules.Validate(new LeaveInput("X", mon, mon, false, null), Ctx()).Fields.Keys);
    }

    [Fact]
    public void Leave_TypesCancelAndAdjust()
    {
        Assert.True(LeaveRules.AutoApproved(LeaveType.Bereavement) && LeaveRules.AutoApproved(LeaveType.FamilyUnpaid));
        Assert.False(LeaveRules.AutoApproved(LeaveType.Annual) || LeaveRules.AutoApproved(LeaveType.Sick));
        Assert.True(LeaveRules.IsPaid(LeaveType.Marriage) && !LeaveRules.IsPaid(LeaveType.Sick) && !LeaveRules.IsPaid(LeaveType.FamilyUnpaid));
        Assert.Contains("được duyệt ngay", LeaveRules.Hint(LeaveType.ChildMarriage));
        Assert.Contains("chờ quản lý rạp duyệt", LeaveRules.Hint(LeaveType.Annual));
        Assert.DoesNotContain("duyệt", LeaveRules.Hint(LeaveType.Annual, byManager: true));
        Assert.True(LeaveRules.CanCancelBySelf(LeaveStatus.Pending, Today.AddDays(-3), Today));
        Assert.True(LeaveRules.CanCancelBySelf(LeaveStatus.Approved, Today.AddDays(1), Today));
        Assert.False(LeaveRules.CanCancelBySelf(LeaveStatus.Approved, Today, Today));
        Assert.False(LeaveRules.CanCancelByManager(LeaveStatus.Pending, Today.AddDays(1), Today));
        Assert.True(LeaveRules.CanCancelByManager(LeaveStatus.Approved, Today.AddDays(1), Today));
        Assert.NotNull(LeaveRules.NoteError("abc"));
        Assert.Null(LeaveRules.NoteError("Thiếu người ca tối"));
        Assert.Empty(LeaveRules.ValidateAdjust(2026, -1.5m, "Trừ ngày nghỉ quá", Today));
        Assert.Contains("days", LeaveRules.ValidateAdjust(2026, 0.3m, "Chuyển phép năm trước", Today).Keys);
        Assert.Contains("days", LeaveRules.ValidateAdjust(2026, 0, "Chuyển phép năm trước", Today).Keys);
        Assert.Contains("year", LeaveRules.ValidateAdjust(2020, 1, "Chuyển phép năm trước", Today).Keys);
        Assert.Contains("reason", LeaveRules.ValidateAdjust(2026, 1, "abc", Today).Keys);
    }

    [Fact]
    public void Schedule_UsesProfile_TermLeaveAndOvertimeWarnings()
    {
        var staff = new StaffInfo(7, "Lê Văn Sáu", Roles.POSCashier, 1, true, new DateTime(1995, 5, 1), new[] { T(new DateTime(2026, 11, 20), rest: 7, hours: 8) });
        var mon = new DateTime(2026, 11, 23);
        WorkShiftInput Shift(DateTime start, double hours) => new(null, 1, 7, WorkPosition.BoxOffice, start, start.AddHours(hours), null);
        var before = WorkShiftRules.Validate(Shift(new DateTime(2026, 11, 19, 8, 0, 0), 8), staff, Array.Empty<ShiftSlot>(), Today, Rules);
        Assert.Contains(before.Conflicts, c => c.Contains("ngoài thời hạn hợp đồng"));
        var leave = new Dictionary<DateTime, string> { [mon] = LeaveType.Annual };
        Assert.Contains(WorkShiftRules.Validate(Shift(mon.AddHours(8), 8), staff, Array.Empty<ShiftSlot>(), Today, Rules, leave).Conflicts, c => c.Contains("Phép năm"));
        Assert.True(WorkShiftRules.Validate(Shift(mon.AddDays(1).AddHours(8), 8), staff, Array.Empty<ShiftSlot>(), Today, Rules, leave).Ok);

        // Giờ lễ theo ngày dương lịch: ca 20:00 thứ Hai tới 04:00 thứ Ba lễ có 4 giờ lễ
        Assert.Equal(4, WorkShiftRules.HolidayHours(mon.AddHours(20), mon.AddDays(1).AddHours(4), Holidays));
        ShiftSlot S(int id, DateTime start, double hours) => new(id, 1, 7, WorkPosition.BoxOffice, start, start.AddHours(hours));
        var week = new List<ShiftSlot> { S(1, mon.AddHours(8), 10), S(2, mon.AddDays(1).AddHours(8), 8), S(3, mon.AddDays(6).AddHours(10), 6) };
        var w = WorkShiftRules.Warnings(staff, week, mon, Rules, Holidays);
        Assert.Contains(w, x => x.Contains("làm thêm theo hồ sơ 16 giờ") && x.Contains("ngày lễ 8 giờ") && x.Contains("ngày nghỉ hằng tuần 6 giờ") && x.Contains("vượt giờ thỏa thuận 2 giờ"));
        Assert.Equal(16, WorkShiftRules.MonthOvertime(staff, week, new DateTime(2026, 11, 1), Rules, Holidays));
        Assert.Contains(WorkShiftRules.Warnings(staff with { Contracts = null }, week, mon, Rules, Holidays), x => x.Contains("chưa có hồ sơ lao động"));
        // Người chưa có hồ sơ giữ cách tính theo tuần: 24 giờ không vượt 48 giờ
        Assert.Equal(0, WorkShiftRules.MonthOvertime(staff with { Contracts = null }, week, new DateTime(2026, 11, 1), Rules, Holidays));
    }
}

/// <summary>Test trên CSDL: hồ sơ lao động, lương tối thiểu, đơn nghỉ, gỡ ca, chấm công "Nghỉ có phép"; dữ liệu mẫu; HTTP.</summary>
[Collection("Database")]
public class EmploymentAndLeaveTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly string PasswordHash = PasswordUtil.Hash("123456");
    private static readonly DateTime Day = new(2026, 11, 10);
    private static int _seq;

    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(7));

    public EmploymentAndLeaveTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private sealed record Branch(int CinemaId, User Cashier, User Gate, User ShiftManager, User Manager);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Nghỉ phép {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User NewUser(string prefix, string role)
        {
            var email = $"{prefix}{n}.leave@fpolycinema.vn";
            UserDAL.Insert(new User
            {
                Email = email, FullName = $"{StatusDisplay.RoleLabel(role)} Nghỉ {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordHash, CreatedAt = _clock.Now,
            });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(cinema, NewUser("tn", Roles.POSCashier), NewUser("sv", Roles.TicketInspector), NewUser("qlc", Roles.ShiftManager), NewUser("qlr", Roles.Manager));
    }

    private EmploymentService Employment() => new(_clock);
    private LeaveService Leave() => new(_clock);
    private WorkShiftService Schedule() => new(_clock, _rules);
    private AttendanceService Attendance() => new(_clock, _rules);

    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    private static ContractInput Hourly(long rate, DateTime eff, DateTime? start = null) =>
        new(ContractType.FixedTerm, true, WageType.Hourly, rate, 8, 7, start ?? new DateTime(2026, 1, 5), new DateTime(2027, 12, 31), eff, null);

    private WorkShiftInput Shift(Branch b, User u, string position, int dayOffset) =>
        new(null, b.CinemaId, u.Id, position, Day.AddDays(dayOffset).AddHours(14), Day.AddDays(dayOffset).AddHours(22), null);

    [Fact]
    public void Employment_VersionsValidateScopeSelfAndMinimumWage()
    {
        var b = NewBranch();
        var svc = Employment();
        var start = new DateTime(2026, 1, 5);
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Save(b.Cashier.Id, Hourly(20_000, start), b.Manager.Id, b.CinemaId)));
        int first = svc.Save(b.Cashier.Id, Hourly(26_000, start), b.Manager.Id, b.CinemaId);
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Save(b.Cashier.Id, Hourly(27_000, Day.AddDays(-1)), b.Manager.Id, b.CinemaId)));
        // Bản từ 01/01/2027 so với mức tối thiểu 2027 (27.400 đ/giờ)
        var below = Assert.Throws<BusinessRuleException>(() => svc.Save(b.Cashier.Id, Hourly(27_000, new DateTime(2027, 1, 1)), b.Manager.Id, b.CinemaId));
        Assert.Equal(ErrorCodes.ValidationFailed, below.Code);
        Assert.Contains("27.400", System.Text.Json.JsonSerializer.Serialize(below.Details, new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        int raise = svc.Save(b.Cashier.Id, Hourly(28_000, new DateTime(2027, 1, 1)), b.Manager.Id, b.CinemaId);
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Save(b.Manager.Id, Hourly(30_000, start), b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Save(b.Cashier.Id, Hourly(30_000, Day), b.Manager.Id, b.CinemaId + 1000)));

        var detail = svc.Get(b.Cashier.Id, b.CinemaId);
        Assert.Equal((first, 2), (detail.Current!.Id, detail.Versions.Count));
        Assert.Equal(25_500, detail.Minimum!.Hourly);
        var list = svc.List(b.CinemaId, b.CinemaId);
        Assert.Empty(list.Rows.Single(r => r.User.Id == b.Cashier.Id).Alerts);
        Assert.Equal("Chưa có hồ sơ lao động", Assert.Single(list.Rows.Single(r => r.User.Id == b.Gate.Id).Alerts));
        Assert.DoesNotContain(list.Rows, r => r.User.CinemaId == null); // quản lý một rạp không thấy người cấp chuỗi

        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.DeleteVersion(first, b.Manager.Id, b.CinemaId)));
        svc.DeleteVersion(raise, b.Manager.Id, b.CinemaId);
        Assert.Contains(svc.List(b.CinemaId, b.CinemaId).Rows.Single(r => r.User.Id == b.Cashier.Id).Alerts, a => a.Contains("01/01/2027"));
        var actions = AuditLogDAL.GetAll().Where(a => a.UserId == b.Manager.Id && a.EntityType == "EmploymentContracts").Select(a => a.Action).ToList();
        Assert.Equal((2, 1), (actions.Count(a => a == AuditAction.EmploymentSaved), actions.Count(a => a == AuditAction.EmploymentDeleted)));

        // Lương tối thiểu và vùng của rạp: chỉ quản lý toàn chuỗi
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.AddMinimum(WageRegion.IV, new DateTime(2031, 1, 1), 5_000_000, 24_000, null, b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.AddMinimum(WageRegion.IV, Day.AddDays(-1), 5_000_000, 24_000, null, b.Manager.Id, null)));
        int m = svc.AddMinimum(WageRegion.IV, new DateTime(2031, 1, 1), 5_000_000, 24_000, "Thử", b.Manager.Id, null);
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.AddMinimum(WageRegion.IV, new DateTime(2031, 1, 1), 5_000_000, 24_000, null, b.Manager.Id, null)));
        svc.DeleteMinimum(m, b.Manager.Id, null);
        Assert.Null(MinimumWageDAL.GetById(m));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.DeleteMinimum(MinimumWageDAL.GetAll().First(r => r.EffectiveDate.Year == 2026).Id, b.Manager.Id, null)));
        svc.SetRegion(b.CinemaId, WageRegion.II, b.Manager.Id, null);
        Assert.Equal(WageRegion.II, CinemaDAL.GetById(b.CinemaId)!.WageRegion);
        Assert.Equal(22_700, svc.Get(b.Cashier.Id, b.CinemaId).Minimum!.Hourly);
        Assert.Equal(3, AuditLogDAL.GetAll().Count(a => a.UserId == b.Manager.Id && a.Action == AuditAction.MinimumWageSaved));
    }

    [Fact]
    public void Leave_CreateApproveRemovesShifts_BlocksSchedule_CancelRejectAndArticle115()
    {
        var b = NewBranch();
        Employment().Save(b.Gate.Id, Hourly(28_000, new DateTime(2026, 1, 5)), b.Manager.Id, b.CinemaId);
        var mon = Day.AddDays(6); // 16/11
        int s1 = Schedule().Save(Shift(b, b.Gate, WorkPosition.Gate, 6), b.Manager.Id, b.CinemaId);
        int s2 = Schedule().Save(Shift(b, b.Gate, WorkPosition.Gate, 7), b.Manager.Id, b.CinemaId);
        var svc = Leave();
        var r = svc.Create(b.Gate.Id, b.CinemaId, new LeaveInput(LeaveType.Annual, mon, mon.AddDays(1), false, "Về quê"), b.Gate.Id, false, b.CinemaId).Request;
        Assert.Equal((LeaveStatus.Pending, 2m), (r.Status, r.Days));
        Assert.Equal(ErrorCodes.LeaveNotAllowed, Code(() => svc.Create(b.Gate.Id, b.CinemaId, new LeaveInput(LeaveType.Unpaid, mon, mon, false, null), b.Gate.Id, false, b.CinemaId)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Create(b.Gate.Id, b.CinemaId, new LeaveInput(LeaveType.Unpaid, mon.AddDays(5), mon.AddDays(5), false, null), b.Cashier.Id, false, b.CinemaId)));
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Approve(r.Id, b.Gate.Id, null)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Approve(r.Id, b.Manager.Id, b.CinemaId + 1000)));
        var review = svc.Review(b.CinemaId, 2026, null, b.CinemaId);
        Assert.Equal(2, review.Pending.Single(p => p.Row.Request.Id == r.Id).Shifts.Count);
        Assert.Equal(9m, review.Balances.Single(x => x.User.Id == b.Gate.Id).Balance!.Available); // tích lũy 11 − 2 đang chờ

        var approved = svc.Approve(r.Id, b.Manager.Id, b.CinemaId);
        Assert.Equal(2, approved.RemovedShifts.Count);
        Assert.Null(WorkShiftDAL.GetById(s1));
        Assert.Null(WorkShiftDAL.GetById(s2));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.WorkShiftDeleted && a.EntityId == s1.ToString() && a.Detail!.Contains($"đơn nghỉ #{r.Id}"));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.LeaveApproved && a.EntityId == r.Id.ToString());
        var blocked = Assert.Throws<BusinessRuleException>(() => Schedule().Save(Shift(b, b.Gate, WorkPosition.Gate, 6), b.Manager.Id, b.CinemaId));
        Assert.Equal(ErrorCodes.ScheduleConflict, blocked.Code);
        Assert.Contains("Phép năm", blocked.Message);
        Assert.Contains("Phép năm", Schedule().Week(b.CinemaId, mon, b.CinemaId).Leave[(b.Gate.Id, mon)].Label);
        Assert.True(Schedule().Week(b.CinemaId, mon, b.CinemaId).Leave[(b.Gate.Id, mon)].Blocks);

        // Hủy: người xin hủy đơn đã duyệt chưa tới ngày; số dư trả lại, ca đã gỡ không tự thêm lại
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Cancel(r.Id, "abc", b.Manager.Id, true, b.CinemaId)));
        svc.Cancel(r.Id, null, b.Gate.Id, false, null);
        Assert.Equal(LeaveStatus.Cancelled, LeaveRequestDAL.GetById(r.Id)!.Status);
        Assert.Equal(0m, svc.BalanceOf(b.Gate, 2026)!.Approved);
        Assert.Null(WorkShiftDAL.GetById(s1));
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Cancel(r.Id, null, b.Gate.Id, false, null)));

        // Từ chối cần lý do
        var p = svc.Create(b.Gate.Id, b.CinemaId, new LeaveInput(LeaveType.Unpaid, mon.AddDays(4), mon.AddDays(4), false, null), b.Gate.Id, false, b.CinemaId).Request;
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Reject(p.Id, "abc", b.Manager.Id, b.CinemaId)));
        svc.Reject(p.Id, "Ngày này thiếu người soát vé", b.Manager.Id, b.CinemaId);
        Assert.Equal(LeaveStatus.Rejected, LeaveRequestDAL.GetById(p.Id)!.Status);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Approve(p.Id, b.Manager.Id, b.CinemaId)));

        // Điều 115 được duyệt ngay
        var t = svc.Create(b.Gate.Id, b.CinemaId, new LeaveInput(LeaveType.Bereavement, mon.AddDays(2), mon.AddDays(2), false, null), b.Gate.Id, false, b.CinemaId).Request;
        Assert.Equal((LeaveStatus.Approved, (int?)null, LeaveService.Article115Note), (t.Status, t.DecidedBy, t.DecisionNote));
        // Quản lý hủy đơn đã duyệt chưa bắt đầu, có lý do
        svc.Cancel(t.Id, "Nhân viên báo nhầm ngày", b.Manager.Id, true, b.CinemaId);
        Assert.Equal(LeaveStatus.Cancelled, LeaveRequestDAL.GetById(t.Id)!.Status);
        Assert.Equal(3, AuditLogDAL.GetAll().Count(a => a.Action == AuditAction.LeaveRequested && a.UserId == b.Gate.Id));
        Assert.Equal(2, AuditLogDAL.GetAll().Count(a => a.Action == AuditAction.LeaveCancelled && (a.UserId == b.Gate.Id || a.UserId == b.Manager.Id)));
    }

    [Fact]
    public void Leave_OnBehalfPastSick_ShowsLeaveInAttendanceAndSummary_Adjust()
    {
        var b = NewBranch();
        var yesterday = Day.AddDays(-1);
        var shift = new WorkShift { CinemaId = b.CinemaId, UserId = b.Cashier.Id, Position = WorkPosition.BoxOffice, StartAt = yesterday.AddHours(8), EndAt = yesterday.AddHours(16), CreatedBy = b.Manager.Id, CreatedAt = Day.AddDays(-7) };
        WorkShiftDAL.Insert(shift);
        var svc = Leave();
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Create(b.Manager.Id, b.CinemaId, new LeaveInput(LeaveType.Sick, yesterday, yesterday, false, null), b.Manager.Id, true, b.CinemaId)));
        var r = svc.Create(b.Cashier.Id, b.CinemaId, new LeaveInput(LeaveType.Sick, yesterday, yesterday, false, "Sốt, báo qua điện thoại"), b.Manager.Id, true, b.CinemaId);
        Assert.Equal((LeaveStatus.Approved, (int?)b.Manager.Id), (r.Request.Status, r.Request.DecidedBy));
        Assert.Empty(r.RemovedShifts); // ca đã qua không gỡ
        Assert.Equal(AttendanceState.Leave, Attendance().Day(b.CinemaId, yesterday, b.CinemaId).Single(l => l.UserId == b.Cashier.Id).Verdict.State);
        var row = Attendance().Summary(b.CinemaId, Day, b.CinemaId).Single(x => x.UserId == b.Cashier.Id);
        Assert.Equal((0, 0m, 1m), (row.Absent, row.PaidLeaveDays, row.UnpaidLeaveDays));

        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Adjust(b.CinemaId, b.Manager.Id, 2026, 2, "Chuyển phép năm trước", b.Manager.Id, b.CinemaId)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Adjust(b.CinemaId, b.Gate.Id, 2026, 0.3m, "Chuyển phép năm trước", b.Manager.Id, b.CinemaId)));
        Employment().Save(b.Gate.Id, Hourly(28_000, new DateTime(2026, 1, 5)), b.Manager.Id, b.CinemaId);
        svc.Adjust(b.CinemaId, b.Gate.Id, 2026, 2, "Chuyển 2 ngày phép năm trước", b.Manager.Id, b.CinemaId);
        Assert.Equal((2m, 13m), (svc.BalanceOf(b.Gate, 2026)!.Adjusted, svc.BalanceOf(b.Gate, 2026)!.Available));
        Assert.Null(svc.BalanceOf(b.Cashier, 2026));
        Assert.Contains(AuditLogDAL.GetAll(), a => a.Action == AuditAction.LeaveAdjusted && a.UserId == b.Manager.Id);
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Review(b.CinemaId, null, null, b.CinemaId + 1000)));
    }

    // ------------------------------------------------------------------ dữ liệu mẫu (S3.18-18)

    [Fact]
    public void SeedData_ProfilesMinimumWagesAndLeaveInEveryStatus()
    {
        var now = Phase8DatabaseFixture.Now;
        var today = PricingCalculator.OperatingDate(now).Date;
        var seeded = SeedCatalog.Accounts.Where(a => a.Role != Roles.Customer).Select(a => a.Email).ToHashSet();
        var staff = UserDAL.GetAll().Where(u => seeded.Contains(u.Email)).ToList();
        Assert.Equal(seeded.Count, staff.Count);
        var contracts = EmploymentContractDAL.GetAll();
        Assert.All(staff, u => Assert.Contains(contracts, c => c.UserId == u.Id));
        Assert.Contains(contracts, c => c.EffectiveDate == new DateTime(2027, 1, 1));
        Assert.Contains(contracts, c => c.PartTimeWork && c.WageType == WageType.Hourly);
        var wages = MinimumWageDAL.GetAll();
        foreach (var region in WageRegion.All)
            Assert.True(wages.Count(w => w.Region == region && w.EffectiveDate.Year is 2026 or 2027) == 2, region);
        Assert.Contains(wages, w => w.Region == WageRegion.I && w.EffectiveDate == new DateTime(2027, 1, 1) && w.HourlyAmount == 27_400);
        Assert.All(CinemaDAL.GetAll().Take(2), c => Assert.Equal(WageRegion.I, c.WageRegion));

        var leave = LeaveRequestDAL.GetAll();
        Assert.All(LeaveStatus.All, s => Assert.Contains(leave, r => r.Status == s));
        Assert.Contains(leave, r => r.DecisionNote == LeaveService.Article115Note);
        Assert.NotEmpty(LeaveAdjustmentDAL.GetAll());

        // Lịch mẫu thỏa quy tắc khi có hồ sơ và đơn nghỉ đã duyệt
        var users = UserDAL.GetAll().ToDictionary(u => u.Id);
        var all = WorkShiftDAL.GetAll().Where(s => staff.Any(u => u.Id == s.UserId)).ToList();
        foreach (var s in all)
        {
            var others = all.Where(o => o.UserId == s.UserId && o.Id != s.Id).Select(o => new ShiftSlot(o.Id, o.CinemaId, o.UserId, o.Position, o.StartAt, o.EndAt)).ToList();
            var day = WorkShiftRules.WorkDate(s.StartAt);
            var leaveDays = LeaveService.ApprovedFullDays(s.UserId, day, day).ToDictionary(k => k.Key.Day, k => k.Value);
            var check = WorkShiftRules.Validate(new WorkShiftInput(s.Id, s.CinemaId, s.UserId, s.Position, s.StartAt, s.EndAt, s.Note),
                WorkShiftService.Info(users[s.UserId], EmploymentService.TermsOf(s.UserId)), others, DateTime.MinValue, _rules, s.StartAt > now ? leaveDays : null);
            Assert.True(check.Ok, string.Join(" ", check.Conflicts));
        }
        // Ca đã qua trong ngày nghỉ ốm hiện "Nghỉ có phép"; mọi ca tương lai không rơi vào ngày nghỉ đã duyệt
        _clock.Now = now;
        var states = Enumerable.Range(1, 7).SelectMany(d => new[] { 1, 2 }.SelectMany(c => Attendance().Day(c, today.AddDays(-d), null))).Select(l => l.Verdict.State).ToList();
        Assert.Contains(AttendanceState.Leave, states);
        foreach (var r in leave.Where(r => r.Status == LeaveStatus.Approved && !r.HalfDay && r.FromDate > today))
            Assert.DoesNotContain(all, s => s.UserId == r.UserId && WorkShiftRules.WorkDate(s.StartAt) >= r.FromDate && WorkShiftRules.WorkDate(s.StartAt) <= r.ToDate);
    }

    // ------------------------------------------------------------------ dữ liệu mẫu (S3.19-12)

    /// <summary>Yêu cầu đổi ca mẫu (SPEC 3.19-12). Đặt ở lớp này vì lớp ShiftSwapTests quét hết hạn theo đồng hồ khác ngày nạp dữ liệu.</summary>
    [Fact]
    public void SeedData_ShiftSwapRequestsInEveryStatusWithChecks()
    {
        var now = Phase8DatabaseFixture.Now;
        var all = ShiftSwapRequestDAL.GetAll().Where(r => r.CreatedAt <= now).ToList();
        var users = UserDAL.GetAll().ToDictionary(u => u.Email);
        int trang = users["shift@fpolycinema.vn"].Id, lan = users["gate@fpolycinema.vn"].Id, hung = users["cashier@fpolycinema.vn"].Id;
        int chau = users["shift2@fpolycinema.vn"].Id, anh = users["gate2@fpolycinema.vn"].Id;
        foreach (var st in new[] { ShiftSwapStatus.Rejected, ShiftSwapStatus.Cancelled, ShiftSwapStatus.Declined, ShiftSwapStatus.Expired })
            Assert.Contains(all, r => r.Status == st);
        Assert.Contains(all, r => r.ShiftUserId == lan && r.TargetUserId == trang && r.Kind == ShiftSwapKind.Give && r.Status == ShiftSwapStatus.PendingPeer);
        Assert.Contains(all, r => r.ShiftUserId == hung && r.Kind == ShiftSwapKind.Open && r.Status == ShiftSwapStatus.PendingPeer);
        Assert.Contains(all, r => r.ShiftUserId == anh && r.TargetUserId == chau && r.TargetConsent && r.Status == ShiftSwapStatus.PendingApproval);
        Assert.Contains(all, r => r.Status == ShiftSwapStatus.Rejected && r.DecisionNote != null);

        // Trang thấy yêu cầu nhường ca vào ngày nghỉ hằng tuần (cần đồng ý làm thêm) và ca thu ngân đăng bị chặn vì nghỉ chưa đủ 12 giờ
        var svc = new ShiftSwapService(new FakeClock(now), _rules);
        var me = svc.Me(trang);
        var give = Assert.Single(me.Incoming);
        Assert.Empty(give.Blocks);
        Assert.Contains(give.Overtime, o => o.Contains("ngày nghỉ hằng tuần"));
        Assert.Contains(Assert.Single(me.Open).Blocks, x => x.Contains("Chỉ nghỉ 9 giờ"));
        Assert.Equal(1, svc.WaitingCount(trang));
        // Rạp 2: yêu cầu chờ duyệt không vi phạm quy tắc
        var pending = Assert.Single(svc.Review(2, null, null).Pending);
        Assert.Empty(pending.Blocks);
        Assert.NotEmpty(pending.Overtime);
        // Lịch tuần rạp 1 có dấu "đang đổi ca"
        Assert.Contains(new WorkShiftService(new FakeClock(now), _rules).Week(1, now.AddDays(2), null).Swaps.Values, v => v == users["shift@fpolycinema.vn"].FullName);
    }

    // ------------------------------------------------------------------ HTTP

    [Fact]
    public async Task Http_RolesAndPages()
    {
        var b = NewBranch();
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var tomorrow = PricingCalculator.OperatingDate(new SystemClock(_rules).Now).Date.AddDays(1).ToString("yyyy-MM-dd");

        var gate = await ScopeAndApprovalTests.Login(f, b.Gate.Email);
        var token = await ScopeAndApprovalTests.Csrf(gate, "/pos/leave");
        var html = WebUtility.HtmlDecode(await (await gate.GetAsync("/pos/leave")).Content.ReadAsStringAsync());
        Assert.Contains("Tạo đơn nghỉ", html);
        Assert.Contains("Chưa có hồ sơ lao động", html);
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(gate, token, "/pos/leave", ("leaveType", LeaveType.Unpaid), ("fromDate", tomorrow), ("toDate", tomorrow), ("reason", "Việc gia đình"))).Status);
        var request = Assert.Single(LeaveRequestDAL.ByUser(b.Gate.Id));
        Assert.Equal(LeaveStatus.Pending, request.Status);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.LeaveNotAllowed),
            await ScopeAndApprovalTests.Post(gate, token, "/pos/leave", ("leaveType", LeaveType.Annual), ("fromDate", tomorrow), ("toDate", tomorrow)));
        Assert.Contains("AccessDenied", (await gate.GetAsync("/ops/leave")).Headers.Location!.ToString());
        Assert.Contains("AccessDenied", (await gate.GetAsync("/admin/employment")).Headers.Location!.ToString());

        var supervisor = await ScopeAndApprovalTests.Login(f, b.ShiftManager.Email);
        token = await ScopeAndApprovalTests.Csrf(supervisor, "/ops/leave");
        html = WebUtility.HtmlDecode(await (await supervisor.GetAsync("/ops/leave")).Content.ReadAsStringAsync());
        Assert.Contains(b.Gate.FullName, html);
        Assert.DoesNotContain($"/ops/leave/{request.Id}/approve", html);
        Assert.Equal(HttpStatusCode.Forbidden, (await ScopeAndApprovalTests.Post(supervisor, token, $"/ops/leave/{request.Id}/approve")).Status);
        Assert.Contains("AccessDenied", (await supervisor.GetAsync("/admin/employment")).Headers.Location!.ToString());

        var manager = await ScopeAndApprovalTests.Login(f, b.Manager.Email);
        token = await ScopeAndApprovalTests.Csrf(manager, "/ops/leave");
        Assert.Contains($"/ops/leave/{request.Id}/approve", await (await manager.GetAsync("/ops/leave")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, token, $"/ops/leave/{request.Id}/approve")).Status);
        Assert.Equal(LeaveStatus.Approved, LeaveRequestDAL.GetById(request.Id)!.Status);
        html = WebUtility.HtmlDecode(await (await manager.GetAsync("/admin/employment")).Content.ReadAsStringAsync());
        Assert.Contains("Lương tối thiểu vùng", html);
        Assert.Contains(b.Cashier.FullName, html);
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync($"/admin/employment/{b.Cashier.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ScopeAndApprovalTests.Post(manager, token, $"/admin/employment/{b.Cashier.Id}",
            ("contractType", ContractType.FixedTerm), ("partTime", "true"), ("wageType", WageType.Hourly), ("baseRate", "28000"), ("normalDailyHours", "7.5"),
            ("weeklyRestDay", "7"), ("startDate", "2026-01-05"), ("endDate", "2027-12-31"), ("effectiveFrom", "2026-01-05"))).Status);
        Assert.Equal(7.5m, Assert.Single(EmploymentContractDAL.ByUser(b.Cashier.Id)).NormalDailyHours);
        Assert.Equal((HttpStatusCode.Forbidden, (string?)ErrorCodes.AccessDenied),
            await ScopeAndApprovalTests.Post(manager, token, "/admin/employment/minimum-wages", ("region", "IV"), ("effectiveFrom", "2031-01-01"), ("monthlyAmount", "5000000"), ("hourlyAmount", "24000")));
        Assert.Equal(HttpStatusCode.OK, (await manager.GetAsync("/pos/leave")).StatusCode);
    }
}
