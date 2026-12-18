using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.24-01..04: giờ làm thêm của một ca, trạng thái sau khi lưu, sau khi đổi ca, ai trả lời được.</summary>
public class OvertimeConsentRulesTests
{
    private static readonly DateTime Mon = new(2026, 12, 21); // thứ Hai
    private static readonly CinemaRules Rules = new();
    private static readonly HashSet<DateTime> NoHolidays = new();

    private static StaffInfo Staff(int? restDay = 7, decimal daily = 8) => new(1, "Người 1", Roles.POSCashier, 1, true, new DateTime(1995, 1, 1),
        new[] { new ContractTerms(ContractType.Indefinite, false, WageType.Hourly, 30_000, daily, restDay, new DateTime(2025, 1, 1), null, new DateTime(2025, 1, 1)) });

    private static StaffInfo NoProfile() => new(1, "Người 1", Roles.POSCashier, 1, true, new DateTime(1995, 1, 1));

    private static ShiftSlot S(int id, DateTime start, double hours) => new(id, 1, 1, WorkPosition.BoxOffice, start, start.AddHours(hours));

    [Fact]
    public void OfShift_ProfileOvertime_RestDayHolidayExcess()
    {
        // Ca 8 giờ ngày thường, chưa có ca khác: không làm thêm
        Assert.False(OvertimeConsentRules.OfShift(Staff(), S(0, Mon.AddHours(8), 8), Array.Empty<ShiftSlot>(), Rules, NoHolidays).Any);
        // Ca thứ hai trong ngày làm tổng 10 giờ: 2 giờ vượt giờ thỏa thuận
        var second = OvertimeConsentRules.OfShift(Staff(), S(0, Mon.AddHours(18), 2), new[] { S(1, Mon.AddHours(8), 8) }, Rules, NoHolidays);
        Assert.Equal((120, "vượt giờ thỏa thuận"), (second.Minutes, second.ReasonText));
        // Ngày nghỉ hằng tuần (Chủ nhật): cả ca là làm thêm
        var sunday = OvertimeConsentRules.OfShift(Staff(), S(0, Mon.AddDays(6).AddHours(9), 6), Array.Empty<ShiftSlot>(), Rules, NoHolidays);
        Assert.Equal((360, "ngày nghỉ hằng tuần"), (sunday.Minutes, sunday.ReasonText));
        // Ngày lễ theo ngày dương lịch
        var holiday = OvertimeConsentRules.OfShift(Staff(), S(0, Mon.AddHours(8), 4), Array.Empty<ShiftSlot>(), Rules, new HashSet<DateTime> { Mon });
        Assert.Equal((240, "ngày lễ"), (holiday.Minutes, holiday.ReasonText));
    }

    [Fact]
    public void OfShift_Weekly48_NoProfileAndMaxNotSum()
    {
        // Chưa có hồ sơ: chỉ xét 48 giờ/tuần. Đã có 6 ca 8 giờ (48 giờ), thêm ca 4 giờ là 4 giờ làm thêm
        var week = Enumerable.Range(0, 6).Select(i => S(i + 1, Mon.AddDays(i).AddHours(8), 8)).ToList();
        var ot = OvertimeConsentRules.OfShift(NoProfile(), S(0, Mon.AddDays(6).AddHours(8), 4), week, Rules, NoHolidays);
        Assert.Equal((240, "vượt 48 giờ/tuần"), (ot.Minutes, ot.ReasonText));
        // Có hồ sơ: ca ngày nghỉ hằng tuần vừa là ngày nghỉ vừa vượt 48 giờ; lấy số lớn hơn (4 giờ), không cộng thành 8 giờ
        var both = OvertimeConsentRules.OfShift(Staff(), S(0, Mon.AddDays(6).AddHours(8), 4), week, Rules, NoHolidays);
        Assert.Equal(240, both.Minutes);
        Assert.Equal(new[] { "ngày nghỉ hằng tuần", "vượt 48 giờ/tuần" }, both.Reasons);
        // Khi sửa ca, bản cũ của chính ca đó không tính là ca khác
        Assert.False(OvertimeConsentRules.OfShift(Staff(), S(1, Mon.AddHours(9), 8), week, Rules, NoHolidays).Any);
    }

    [Fact]
    public void AfterSave_SelfPendingKeepAndClear()
    {
        var now = Mon.AddDays(-3);
        var ot = new ShiftOvertime(90, new List<string> { "vượt giờ thỏa thuận" });
        Assert.Null(OvertimeConsentRules.AfterSave(new ShiftOvertime(0, new()), false, false, null, now).Status);
        var self = OvertimeConsentRules.AfterSave(ot, true, false, null, now);
        Assert.Equal((OvertimeConsentStatus.Accepted, (DateTime?)now, OvertimeConsentRules.SelfNote), (self.Status, self.ConsentAt, self.Note));
        var pending = OvertimeConsentRules.AfterSave(ot, false, false, null, now);
        Assert.Equal((OvertimeConsentStatus.Pending, (int?)90, "vượt giờ thỏa thuận", (DateTime?)null), (pending.Status, pending.Minutes, pending.Reasons, pending.ConsentAt));
        // Giữ người và giờ (chỉ đổi vị trí, ghi chú) thì giữ câu trả lời cũ
        var old = new ConsentState(OvertimeConsentStatus.Declined, 60, "ngày lễ", now.AddDays(-1), "Bận");
        Assert.Equal((OvertimeConsentStatus.Declined, (int?)90, "Bận"), (OvertimeConsentRules.AfterSave(ot, false, true, old, now) is var k ? (k.Status, k.Minutes, k.Note) : default));
        // Sửa giờ hoặc đổi người thì phải đồng ý lại
        Assert.Equal(OvertimeConsentStatus.Pending, OvertimeConsentRules.AfterSave(ot, false, false, old, now).Status);
    }

    [Fact]
    public void AfterSwap_AcceptedOnlyWhenOvertime()
    {
        var now = Mon;
        var st = OvertimeConsentRules.AfterSwap(new ShiftOvertime(120, new List<string> { "ngày nghỉ hằng tuần" }), now);
        Assert.Equal((OvertimeConsentStatus.Accepted, OvertimeConsentRules.SwapNote), (st.Status, st.Note));
        Assert.Null(OvertimeConsentRules.AfterSwap(new ShiftOvertime(0, new()), now).Status);
    }

    [Fact]
    public void CanRespond_OwnerBeforeStartWithOvertime()
    {
        var start = Mon.AddHours(14);
        Assert.Empty(OvertimeConsentRules.CanRespond(1, start, OvertimeConsentStatus.Pending, 1, start.AddMinutes(-1), null));
        Assert.Contains(OvertimeConsentRules.CanRespond(1, start, OvertimeConsentStatus.Pending, 2, Mon, null), r => r.Contains("người được xếp ca"));
        Assert.Contains(OvertimeConsentRules.CanRespond(1, start, null, 1, Mon, null), r => r.Contains("không cần đồng ý"));
        Assert.Contains(OvertimeConsentRules.CanRespond(1, start, OvertimeConsentStatus.Accepted, 1, start, null), r => r.Contains("đã bắt đầu"));
        Assert.Contains(OvertimeConsentRules.CanRespond(1, start, OvertimeConsentStatus.Pending, 1, Mon, new string('a', 301)), r => r.Contains("300"));
        Assert.True(OvertimeConsentRules.NeedsAttention(OvertimeConsentStatus.Declined, start, Mon));
        Assert.True(OvertimeConsentRules.NeedsAttention(OvertimeConsentStatus.Pending, start, start));
        Assert.False(OvertimeConsentRules.NeedsAttention(OvertimeConsentStatus.Pending, start, Mon));
    }
}

/// <summary>Đồng ý làm thêm trên CSDL (SPEC 3.24-01..04): lưu ca, trả lời, sửa giờ phải đồng ý lại, quản lý tự xếp, đổi ca, lịch tuần.</summary>
[Collection("Database")]
public class OvertimeConsentDbTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly DateTime Day = new(2026, 11, 9); // thứ Hai
    private static int _seq;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(7));

    public OvertimeConsentDbTests(Phase8DatabaseFixture f) => DBUtil.Init(f.ConnectionString);

    private (int Cinema, User Cashier, User Manager) NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Làm thêm {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User U(string p, string role)
        {
            var email = $"{p}{n}.ot@fpolycinema.vn";
            UserDAL.Insert(new User { Email = email, FullName = $"{p} Làm thêm {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordUtil.Hash("123456"), CreatedAt = _clock.Now });
            return UserDAL.GetByEmail(email)!;
        }
        var cashier = U("tn", Roles.POSCashier);
        var manager = U("qlr", Roles.Manager);
        // Hồ sơ lao động: 8 giờ/ngày, nghỉ hằng tuần Chủ nhật
        foreach (var u in new[] { cashier, manager })
            new EmploymentService(_clock).Save(u.Id, new ContractInput(ContractType.Indefinite, false, WageType.Hourly, 30_000, 8, 7,
                new DateTime(2026, 1, 5), null, new DateTime(2026, 1, 5), null), ChainManager, cinema);
        return (cinema, cashier, manager);
    }

    private static int ChainManager => UserDAL.GetAll().First(u => u.Role == Roles.Manager && u.CinemaId == null).Id;

    private WorkShiftService Svc() => new(_clock, _rules);

    [Fact]
    public void SaveRespondEditAndWeek()
    {
        var (cinema, cashier, manager) = NewBranch();
        var svc = Svc();
        // Ca 8 giờ thứ Ba: không làm thêm; ca thứ hai cùng ngày 3 giờ: chờ đồng ý
        int a = svc.Save(new WorkShiftInput(null, cinema, cashier.Id, WorkPosition.BoxOffice, Day.AddDays(1).AddHours(8), Day.AddDays(1).AddHours(16), null), manager.Id, cinema);
        Assert.Null(WorkShiftDAL.GetById(a)!.OvertimeConsent);
        int b = svc.Save(new WorkShiftInput(null, cinema, cashier.Id, WorkPosition.Concession, Day.AddDays(1).AddHours(17), Day.AddDays(1).AddHours(20), null), manager.Id, cinema);
        var sb = WorkShiftDAL.GetById(b)!;
        Assert.Equal((OvertimeConsentStatus.Pending, (int?)180), (sb.OvertimeConsent, sb.OvertimeMinutes));
        Assert.Contains("chờ đồng ý", AuditLogDAL.GetAll().Last(l => l.EntityId == b.ToString() && l.Action == AuditAction.WorkShiftCreated).Detail);
        Assert.Equal(180, svc.Preview(new WorkShiftInput(b, cinema, cashier.Id, WorkPosition.Concession, Day.AddDays(1).AddHours(17), Day.AddDays(1).AddHours(20), null), cinema).Minutes);

        // Lịch tuần có trạng thái; nhân viên thấy ca chờ
        Assert.Equal(OvertimeConsentStatus.Pending, svc.Week(cinema, Day, cinema).Consent[b].Status);
        Assert.True(Assert.Single(svc.MyOvertime(cashier.Id)).CanRespond);

        // Người khác không trả lời thay; nhân viên từ chối kèm lý do rồi đổi ý
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<BusinessRuleException>(() => svc.RespondOvertime(b, manager.Id, true, null)).Code);
        svc.RespondOvertime(b, cashier.Id, false, "Tối đó tôi có lịch học");
        Assert.Equal((OvertimeConsentStatus.Declined, "Tối đó tôi có lịch học"), (WorkShiftDAL.GetById(b)!.OvertimeConsent, WorkShiftDAL.GetById(b)!.OvertimeConsentNote));
        Assert.Contains(svc.Week(cinema, Day, cinema).Warnings, w => w.Contains("không đồng ý làm thêm"));
        svc.RespondOvertime(b, cashier.Id, true, null);
        Assert.Equal(OvertimeConsentStatus.Accepted, WorkShiftDAL.GetById(b)!.OvertimeConsent);
        var logs = AuditLogDAL.GetAll().Where(l => l.EntityId == b.ToString()).Select(l => l.Action).ToList();
        Assert.Contains(AuditAction.OvertimeConsentDeclined, logs);
        Assert.Contains(AuditAction.OvertimeConsentGiven, logs);

        // Chỉ đổi ghi chú: giữ đồng ý; sửa giờ: phải đồng ý lại
        svc.Save(new WorkShiftInput(b, cinema, cashier.Id, WorkPosition.Concession, Day.AddDays(1).AddHours(17), Day.AddDays(1).AddHours(20), "Quầy bắp"), manager.Id, cinema);
        Assert.Equal(OvertimeConsentStatus.Accepted, WorkShiftDAL.GetById(b)!.OvertimeConsent);
        svc.Save(new WorkShiftInput(b, cinema, cashier.Id, WorkPosition.Concession, Day.AddDays(1).AddHours(17), Day.AddDays(1).AddHours(21), null), manager.Id, cinema);
        Assert.Equal((OvertimeConsentStatus.Pending, (int?)240), (WorkShiftDAL.GetById(b)!.OvertimeConsent, WorkShiftDAL.GetById(b)!.OvertimeMinutes));

        // Ca đã bắt đầu thì không trả lời được nữa
        _clock.Now = Day.AddDays(1).AddHours(17);
        Assert.Equal(ErrorCodes.InvalidTransition, Assert.Throws<BusinessRuleException>(() => Svc().RespondOvertime(b, cashier.Id, true, null)).Code);
        Assert.Contains(Svc().Week(cinema, Day, cinema).Warnings, w => w.Contains("mà ca đã bắt đầu"));
    }

    [Fact]
    public void ManagerSchedulingSelf_IsAccepted()
    {
        var (cinema, _, manager) = NewBranch();
        var svc = Svc();
        svc.Save(new WorkShiftInput(null, cinema, manager.Id, WorkPosition.Supervisor, Day.AddDays(2).AddHours(8), Day.AddDays(2).AddHours(16), null), manager.Id, cinema);
        int b = svc.Save(new WorkShiftInput(null, cinema, manager.Id, WorkPosition.Supervisor, Day.AddDays(2).AddHours(17), Day.AddDays(2).AddHours(19), null), manager.Id, cinema);
        Assert.Equal((OvertimeConsentStatus.Accepted, OvertimeConsentRules.SelfNote), (WorkShiftDAL.GetById(b)!.OvertimeConsent, WorkShiftDAL.GetById(b)!.OvertimeConsentNote));
    }

    [Fact]
    public void SwapApproved_ReceiverConsentRecorded()
    {
        var (cinema, cashier, manager) = NewBranch();
        // Thêm quản lý ca nghỉ hằng tuần thứ Năm
        var email = $"qlc{Interlocked.Increment(ref _seq)}.ot@fpolycinema.vn";
        UserDAL.Insert(new User { Email = email, FullName = "Quản lý ca Làm thêm", Role = Roles.ShiftManager, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
            BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordUtil.Hash("123456"), CreatedAt = _clock.Now });
        var receiver = UserDAL.GetByEmail(email)!;
        new EmploymentService(_clock).Save(receiver.Id, new ContractInput(ContractType.Indefinite, false, WageType.Monthly, 9_000_000, 8, 4,
            new DateTime(2026, 1, 5), null, new DateTime(2026, 1, 5), null), manager.Id, cinema);
        int shift = Svc().Save(new WorkShiftInput(null, cinema, cashier.Id, WorkPosition.BoxOffice, Day.AddDays(3).AddHours(8), Day.AddDays(3).AddHours(16), null), manager.Id, cinema);
        Assert.Null(WorkShiftDAL.GetById(shift)!.OvertimeConsent);
        var swaps = new ShiftSwapService(_clock, _rules);
        var r = swaps.Create(cashier.Id, new ShiftSwapInput(shift, ShiftSwapKind.Open, null, null, null, false));
        swaps.Accept(r.Id, receiver.Id, true);
        Assert.True(swaps.Approve(r.Id, manager.Id, cinema).Applied);
        var moved = WorkShiftDAL.GetById(shift)!;
        Assert.Equal((receiver.Id, OvertimeConsentStatus.Accepted, (int?)480, OvertimeConsentRules.SwapNote), (moved.UserId, moved.OvertimeConsent, moved.OvertimeMinutes, moved.OvertimeConsentNote));
    }
}
