using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần nghỉ giữa giờ (SPEC 3.24-07, 3.24-08).</summary>
public class BreakRulesTests
{
    private static readonly DateTime D = new(2026, 12, 21);
    private static readonly CinemaRules Rules = new();

    private static BreakSpan B(double fromH, double toH) => new(D.AddHours(fromH), D.AddHours(toH));

    [Fact]
    public void Evaluate_RequiredMissingTooLongNight()
    {
        // Lượt 8 giờ ban ngày, nghỉ 30 phút liên tục: đủ
        var ok = BreakRules.Evaluate(D.AddHours(8), D.AddHours(16), new[] { B(12, 12.5) }, Rules);
        Assert.Equal((true, 30, false, false, 30), (ok.Required, ok.TotalMinutes, ok.Missing, ok.TooLong, ok.RequiredMinutes));
        // Hai lần 15 phút cộng 30 nhưng không lần nào liên tục 30 phút: thiếu nghỉ
        var split = BreakRules.Evaluate(D.AddHours(8), D.AddHours(16), new[] { B(10, 10.25), B(13, 13.25) }, Rules);
        Assert.Equal((30, 15, true), (split.TotalMinutes, split.LongestMinutes, split.Missing));
        // Lượt dưới 6 giờ không bắt buộc nghỉ
        Assert.False(BreakRules.Evaluate(D.AddHours(8), D.AddHours(13.9), Array.Empty<BreakSpan>(), Rules).Missing);
        // Đúng 6 giờ thì bắt buộc
        Assert.True(BreakRules.Evaluate(D.AddHours(8), D.AddHours(14), Array.Empty<BreakSpan>(), Rules).Missing);
        // Tổng trên 60 phút: nghỉ dài
        Assert.True(BreakRules.Evaluate(D.AddHours(8), D.AddHours(16), new[] { B(10, 10.5), B(13, 13.6) }, Rules).TooLong);
        // Ca đêm 20:00–04:00 (6/8 giờ trong khung đêm) cần 45 phút: 30 phút là thiếu
        var night = BreakRules.Evaluate(D.AddHours(20), D.AddHours(28), new[] { B(23, 23.5) }, Rules);
        Assert.Equal((true, 45, true), (night.Night, night.RequiredMinutes, night.Missing));
        Assert.False(BreakRules.Evaluate(D.AddHours(20), D.AddHours(28), new[] { B(23, 23.75) }, Rules).Missing);
    }

    [Fact]
    public void Evaluate_ClipsToAttendance_AndOpenBreak()
    {
        // Lần nghỉ chìa ra ngoài lượt chỉ tính phần trong lượt
        Assert.Equal(30, BreakRules.Evaluate(D.AddHours(8), D.AddHours(14), new[] { B(13.5, 15) }, Rules).TotalMinutes);
        // Lượt đang mở: chỉ có cờ đang nghỉ
        var open = BreakRules.Evaluate(D.AddHours(8), null, new[] { new BreakSpan(D.AddHours(12), null) }, Rules);
        Assert.Equal((true, 1, false), (open.OnBreak, open.Count, open.Missing));
        // Lần nghỉ chưa đóng của lượt đã có giờ ra tính tới giờ ra
        Assert.Equal(60, BreakRules.MinutesWithin(new BreakSpan(D.AddHours(15), null), D.AddHours(8), D.AddHours(16)));
    }

    [Fact]
    public void ValidateManual_Fields()
    {
        var none = Array.Empty<BreakSpan>();
        Assert.Empty(BreakRules.ValidateManual(D.AddHours(8), D.AddHours(16), D.AddHours(12), D.AddHours(12.5), none, "Quên bấm nghỉ"));
        Assert.Contains("endAt", BreakRules.ValidateManual(D.AddHours(8), D.AddHours(16), D.AddHours(12), D.AddHours(12), none, "Quên bấm nghỉ").Keys);
        Assert.Contains("reason", BreakRules.ValidateManual(D.AddHours(8), D.AddHours(16), D.AddHours(12), D.AddHours(12.5), none, "abc").Keys);
        Assert.Contains("startAt", BreakRules.ValidateManual(D.AddHours(8), D.AddHours(16), D.AddHours(7), D.AddHours(8.5), none, "Quên bấm nghỉ").Keys);
        Assert.Contains("startAt", BreakRules.ValidateManual(D.AddHours(8), null, D.AddHours(9), D.AddHours(9.5), none, "Quên bấm nghỉ").Keys);
        // Chồng lần nghỉ khác
        Assert.Equal("Trùng với một lần nghỉ khác của lượt này.",
            BreakRules.ValidateManual(D.AddHours(8), D.AddHours(16), D.AddHours(12.25), D.AddHours(13), new[] { B(12, 12.5) }, "Quên bấm nghỉ")["startAt"]);
    }
}

/// <summary>Nghỉ giữa giờ trên CSDL (SPEC 3.24-05, 3.24-06, 3.24-08, 3.24-09).</summary>
[Collection("Database")]
public class BreakDbTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly DateTime Day = new(2026, 11, 3);
    private static int _seq;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(8));

    public BreakDbTests(Phase8DatabaseFixture f) => DBUtil.Init(f.ConnectionString);

    private (int Cinema, User Cashier, User Supervisor) NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Nghỉ giữa giờ {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User U(string p, string role)
        {
            var email = $"{p}{n}.br@fpolycinema.vn";
            UserDAL.Insert(new User { Email = email, FullName = $"{p} Nghỉ {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordUtil.Hash("123456"), CreatedAt = _clock.Now });
            return UserDAL.GetByEmail(email)!;
        }
        return (cinema, U("tn", Roles.POSCashier), U("qlc", Roles.ShiftManager));
    }

    [Fact]
    public void StartEnd_BlocksWork_ClockOutClosesBreak_Summary()
    {
        var (cinema, cashier, _) = NewBranch();
        var svc = new AttendanceService(_clock, _rules);
        // Chưa vào ca thì không bắt đầu nghỉ được
        Assert.Equal(ErrorCodes.InvalidTransition, Assert.Throws<BusinessRuleException>(() => svc.StartBreak(cashier.Id, cinema)).Code);
        var a = svc.ClockIn(cashier.Id, cinema);
        _clock.Now = Day.AddHours(12);
        var b = svc.StartBreak(cashier.Id, cinema);
        Assert.Equal(BreakSource.Self, b.Source);
        Assert.Equal(b.Id, AttendanceService.OpenBreakOf(cashier.Id)!.Id);
        // Đang nghỉ: không bắt đầu nghỉ lần nữa, không thao tác bán
        Assert.Throws<BusinessRuleException>(() => svc.StartBreak(cashier.Id, cinema));
        var blocked = Assert.Throws<BusinessRuleException>(() => AttendanceService.RequireClockedIn(cashier.Id, cinema, _clock.Now, _rules, "mở ca két"));
        Assert.Equal((ErrorCodes.ClockInRequired, "Bạn đang nghỉ giữa giờ, bấm Quay lại làm trước khi mở ca két."), (blocked.Code, blocked.Message));
        _clock.Now = Day.AddHours(12.5);
        svc.EndBreak(cashier.Id);
        AttendanceService.RequireClockedIn(cashier.Id, cinema, _clock.Now, _rules, "mở ca két");
        Assert.Throws<BusinessRuleException>(() => svc.EndBreak(cashier.Id));
        // Nghỉ lần hai rồi ra ca khi đang nghỉ: lần nghỉ kết thúc lúc ra ca
        _clock.Now = Day.AddHours(15);
        svc.StartBreak(cashier.Id, cinema);
        _clock.Now = Day.AddHours(15.25);
        svc.ClockOut(cashier.Id);
        var list = AttendanceBreakDAL.ByAttendance(a.Id);
        Assert.Equal(new DateTime?[] { Day.AddHours(12.5), Day.AddHours(15.25) }, list.Select(x => x.EndAt).ToArray());
        // Bảng công: 45 phút nghỉ, lượt 7 giờ 15 có lần nghỉ liên tục 30 phút nên không thiếu
        var row = svc.Summary(cinema, Day, cinema).Single(r => r.UserId == cashier.Id);
        Assert.Equal((45, 0), (row.BreakMinutes, row.MissingBreaks));
        // Giờ nghỉ được trả lương: giờ có mặt không bị trừ
        Assert.Equal(435, row.WorkedMinutes);
    }

    [Fact]
    public void ManagerAddDelete_Validations_Audit()
    {
        var (cinema, cashier, supervisor) = NewBranch();
        var svc = new AttendanceService(_clock, _rules);
        int id = svc.AddManual(cinema, cashier.Id, Day.AddHours(-16), Day.AddHours(-8), "Quên chấm công hôm qua", supervisor.Id, cinema);
        // Lượt 8 giờ không nghỉ: thiếu nghỉ
        Assert.Equal(1, svc.Summary(cinema, Day, cinema).Single(r => r.UserId == cashier.Id).MissingBreaks);
        // Không làm cho chính mình
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Assert.Throws<BusinessRuleException>(() =>
            svc.AddBreak(id, Day.AddHours(-12), Day.AddHours(-11.5), "Quên bấm nghỉ", cashier.Id, cinema)).Code);
        // Ngoài lượt: lỗi theo ô
        Assert.Throws<BusinessRuleException>(() => svc.AddBreak(id, Day.AddHours(-17), Day.AddHours(-16.5), "Quên bấm nghỉ", supervisor.Id, cinema));
        var b = svc.AddBreak(id, Day.AddHours(-12), Day.AddHours(-11.5), "Quên bấm nghỉ trưa", supervisor.Id, cinema);
        Assert.Equal(BreakSource.Manual, b.Source);
        Assert.Throws<BusinessRuleException>(() => svc.AddBreak(id, Day.AddHours(-11.75), Day.AddHours(-11), "Quên bấm nghỉ", supervisor.Id, cinema));
        Assert.Equal(0, svc.Summary(cinema, Day, cinema).Single(r => r.UserId == cashier.Id).MissingBreaks);
        // Rạp khác không thấy
        Assert.Throws<BusinessRuleException>(() => svc.AddBreak(id, Day.AddHours(-10), Day.AddHours(-9.5), "Quên bấm nghỉ", supervisor.Id, cinema + 1000));
        // Xóa cần lý do
        Assert.Throws<BusinessRuleException>(() => svc.DeleteBreak(b.Id, "x", supervisor.Id, cinema));
        svc.DeleteBreak(b.Id, "Nhập nhầm giờ nghỉ", supervisor.Id, cinema);
        Assert.Empty(AttendanceBreakDAL.ByAttendance(id));
        var logs = AuditLogDAL.GetAll().Where(l => l.Action == AuditAction.AttendanceBreakAdjusted && l.EntityId == id.ToString()).ToList();
        Assert.Equal(2, logs.Count);
        Assert.Contains("Nhập nhầm giờ nghỉ", logs.Last().Detail);
    }
}
