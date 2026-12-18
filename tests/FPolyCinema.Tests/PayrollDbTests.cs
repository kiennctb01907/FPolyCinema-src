using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Lương tạm tính trên CSDL (SPEC 3.26-01, 3.26-08..16).</summary>
[Collection("Database")]
public class PayrollDbTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly DateTime Oct = new(2026, 10, 1);
    private static readonly DateTime Nov = new(2026, 11, 1);
    private static int _seq;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(new DateTime(2026, 11, 20, 10, 0, 0));

    public PayrollDbTests(Phase8DatabaseFixture f) => DBUtil.Init(f.ConnectionString);

    private sealed record Branch(int Cinema, User Cashier, User Gate, User Manager);

    private Branch NewBranch()
    {
        int n = Interlocked.Increment(ref _seq);
        int cinema = CinemaDAL.Insert(new Cinema { City = "Hà Nội", Name = $"FPoly Lương {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true });
        User U(string p, string role)
        {
            var email = $"{p}{n}.pay@fpolycinema.vn";
            UserDAL.Insert(new User { Email = email, FullName = $"{p} Lương {n}", Role = role, CinemaId = cinema, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordUtil.Hash("123456"), CreatedAt = _clock.Now });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(cinema, U("tn", Roles.POSCashier), U("sv", Roles.TicketInspector), U("qlr", Roles.Manager));
    }

    private static int ChainManager => UserDAL.GetAll().First(u => u.Role == Roles.Manager && u.CinemaId == null).Id;

    private void Hire(User u, string type = ContractType.FixedTerm)
    {
        // Hợp đồng dưới 3 tháng: 21/09 – 19/12/2026; còn lại: 05/01/2026 – 30/06/2027
        bool shortTerm = type == ContractType.ShortTerm;
        DateTime start = shortTerm ? new(2026, 9, 21) : new(2026, 1, 5), end = shortTerm ? new(2026, 12, 19) : new(2027, 6, 30);
        new EmploymentService(_clock).Save(u.Id, new ContractInput(type, true, WageType.Hourly, 30_000, 8, 7, start, end, start, null), ChainManager, null);
    }

    /// <summary>Ca và lượt 8 giờ 09:00–17:00 các ngày đầu của tháng (trừ Chủ nhật); lượt do quản lý rạp thêm, gắn với ca.</summary>
    private void Work(Branch b, User u, DateTime month, int days)
    {
        var att = new AttendanceService(_clock, _rules);
        foreach (var d in Enumerable.Range(0, 31).Select(i => month.AddDays(i)).Where(d => d.Month == month.Month && d.DayOfWeek != DayOfWeek.Sunday).Take(days))
        {
            WorkShiftDAL.Insert(new WorkShift { CinemaId = b.Cinema, UserId = u.Id, Position = u.Role == Roles.TicketInspector ? WorkPosition.Gate : WorkPosition.BoxOffice,
                StartAt = d.AddHours(9), EndAt = d.AddHours(17), CreatedBy = b.Manager.Id, CreatedAt = d.AddDays(-7) });
            att.AddManual(b.Cinema, u.Id, d.AddHours(9), d.AddHours(17), "Thêm lượt cho bài kiểm thử lương", b.Manager.Id, b.Cinema);
        }
    }

    private static string[] Reasons(BusinessRuleException e) =>
        ((IEnumerable<string>)e.Details!.GetType().GetProperty("reasons")!.GetValue(e.Details)!).ToArray();

    [Fact]
    public void Calculate_Blockers_Lock_ReopenBlocked_Slips_Export()
    {
        var b = NewBranch();
        var svc = new PayrollService(_clock, _rules);
        var att = new AttendanceService(_clock, _rules);
        Hire(b.Cashier);
        Work(b, b.Cashier, Oct, 20);
        Work(b, b.Gate, Oct, 2);
        // Chưa chốt bảng công, soát vé chưa có hồ sơ: liệt kê đủ lý do
        var blocked = Assert.Throws<BusinessRuleException>(() => svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema));
        Assert.Equal(ErrorCodes.PayrollBlocked, blocked.Code);
        var reasons = Reasons(blocked);
        Assert.Contains(reasons, r => r.Contains("Bảng công tháng 10/2026 chưa chốt"));
        Assert.Contains(reasons, r => r.Contains("Chưa có hồ sơ lao động") && r.Contains(b.Gate.FullName));
        Hire(b.Gate, ContractType.ShortTerm);
        att.CloseMonth(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        // Quản lý rạp khác không thao tác được
        Assert.ThrowsAny<Exception>(() => svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema + 1000));

        int adv = svc.AddAdjustment(b.Cinema, b.Cashier.Id, Oct, PayAdjustmentKind.Advance, 1_000_000, "Tạm ứng giữa tháng", null, b.Manager.Id, b.Cinema);
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Assert.Throws<BusinessRuleException>(() =>
            svc.AddAdjustment(b.Cinema, b.Manager.Id, Oct, PayAdjustmentKind.Arrears, 1_000, "Tự ghi cho mình", null, b.Manager.Id, b.Cinema)).Code);
        Assert.Contains("decisionNo", ((Dictionary<string, string>)Assert.Throws<BusinessRuleException>(() =>
            svc.AddAdjustment(b.Cinema, b.Cashier.Id, Oct, PayAdjustmentKind.Damage, 100_000, "Làm vỡ ly", null, b.Manager.Id, b.Cinema)).Details!).Keys);

        int runId = svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        var page = svc.Page(b.Cinema, Oct, b.Cinema);
        Assert.Equal(PayrollRunStatus.Draft, page.Run!.Status);
        var cashier = page.Rows.Single(r => r.User.Id == b.Cashier.Id);
        // 160 giờ × 30.000; bảo hiểm 10,5% trên 4.800.000; thuế lũy tiến 0; trừ tạm ứng
        Assert.Equal((4_800_000L, 504_000L, 0L, 1_000_000L), (cashier.Line.GrossIncome, cashier.Detail.Insurance, cashier.Line.IncomeTax, cashier.Line.Advance));
        Assert.Equal(4_800_000 - 504_000 - 1_000_000, cashier.Line.NetPay);
        // Soát vé hợp đồng dưới 3 tháng: 480.000 dưới ngưỡng khấu trừ 5.000.000 nên không khấu trừ; dưới mức thấp nhất nên không đóng bảo hiểm
        var gate = page.Rows.Single(r => r.User.Id == b.Gate.Id);
        Assert.Equal((480_000L, 0L, false), (gate.Line.GrossIncome, gate.Line.IncomeTax, gate.Detail.Insured));
        // Tính lại được ở bản nháp
        Assert.Equal(runId, svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema));
        // Số liệu đổi sau lần tính thì chưa chốt được
        svc.AddAdjustment(b.Cinema, b.Gate.Id, Oct, PayAdjustmentKind.Recovery, 5_000_000, "Truy thu lương tháng trước tính thừa", null, b.Manager.Id, b.Cinema);
        var changed = Reasons(Assert.Throws<BusinessRuleException>(() => svc.Lock(b.Cinema, Oct, b.Manager.Id, b.Cinema)));
        Assert.Contains(changed, r => r.Contains("Số liệu đã thay đổi"));
        Assert.Contains(changed, r => r.Contains("thực nhận âm") && r.Contains(b.Gate.FullName));
        svc.DeleteAdjustment(PayAdjustmentDAL.GetAll().Last(a => a.UserId == b.Gate.Id).Id, b.Manager.Id, b.Cinema);
        svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema);

        // Phiếu lương: bản nháp chưa xem được
        Assert.Empty(svc.MySlips(b.Cashier.Id));
        svc.Lock(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        var run = PayrollRunDAL.GetById(runId)!;
        Assert.Equal(PayrollRunStatus.Locked, run.Status);
        Assert.Contains("\"SiRate\":8", run.ParametersJson);
        var a = PayAdjustmentDAL.GetById(adv)!;
        Assert.Equal((1_000_000L, (int?)runId), (a.AppliedAmount, a.AppliedRunId));
        // Sau chốt: không tính lại, không xóa khoản đã áp, không thêm khoản cho tháng đó, không mở lại bảng công
        Assert.Equal(ErrorCodes.PayrollLocked, Assert.Throws<BusinessRuleException>(() => svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema)).Code);
        Assert.Equal(ErrorCodes.PayrollLocked, Assert.Throws<BusinessRuleException>(() => svc.DeleteAdjustment(adv, b.Manager.Id, b.Cinema)).Code);
        Assert.Equal(ErrorCodes.PayrollLocked, Assert.Throws<BusinessRuleException>(() =>
            svc.AddAdjustment(b.Cinema, b.Cashier.Id, Oct, PayAdjustmentKind.Arrears, 10_000, "Truy lĩnh sau chốt", null, b.Manager.Id, b.Cinema)).Code);
        Assert.Equal(ErrorCodes.PayrollLocked, Assert.Throws<BusinessRuleException>(() =>
            att.ReopenMonth(b.Cinema, Oct, "Sửa giờ sau khi chốt lương", b.Manager.Id, b.Cinema)).Code);

        // Phiếu của chính mình; không xem phiếu người khác
        var slips = svc.MySlips(b.Cashier.Id);
        Assert.Equal((runId, cashier.Line.NetPay), (slips.Single().Run.Id, slips.Single().Net));
        Assert.Equal(b.Cashier.Id, svc.MySlip(runId, b.Cashier.Id).User.Id);
        Assert.Throws<BusinessRuleException>(() => svc.MySlip(runId, b.Manager.Id));
        var (csv, _) = svc.Export(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        var text = System.Text.Encoding.UTF8.GetString(csv);
        Assert.Contains("Thực nhận", text);
        Assert.Contains(b.Cashier.FullName, text);
        Assert.Contains(AuditLogDAL.GetAll(), l => l.Action == AuditAction.PayrollExported && l.EntityId == runId.ToString());
        Assert.Contains(AuditLogDAL.GetAll(), l => l.Action == AuditAction.PayrollLocked && l.EntityId == runId.ToString());
    }

    [Fact]
    public void DamageCarriesOver_AndFirstHalfAdvance()
    {
        var b = NewBranch();
        var svc = new PayrollService(_clock, _rules);
        var att = new AttendanceService(_clock, _rules);
        Hire(b.Cashier);
        Work(b, b.Cashier, Oct, 10);
        att.CloseMonth(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        int dmg = svc.AddAdjustment(b.Cinema, b.Cashier.Id, Oct, PayAdjustmentKind.Damage, 2_000_000, "Làm hỏng máy in vé", "07/QĐ-BT", b.Manager.Id, b.Cinema);
        svc.Calculate(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        var oct = svc.Page(b.Cinema, Oct, b.Cinema).Rows.Single();
        // 80 giờ × 30.000 = 2.400.000; bảo hiểm 252.000; trần 30% × 2.148.000 = 644.400
        Assert.Equal((644_400L, 2_000_000L), (oct.Line.Damage, oct.Detail.DamageDue));
        svc.Lock(b.Cinema, Oct, b.Manager.Id, b.Cinema);
        Assert.Equal(644_400, PayAdjustmentDAL.GetById(dmg)!.AppliedAmount);

        // Tạm ứng kỳ 1 tháng 11 (hôm nay 20/11): tiền công ngày 1–15; 13 lượt từ 02/11 nhưng lượt 16/11 không tính
        Work(b, b.Cashier, Nov, 13);
        var r = svc.FirstHalfAdvance(b.Cinema, Nov, b.Manager.Id, b.Cinema);
        long expected = 12 * 8 * 30_000L;
        Assert.Equal(new[] { (b.Cashier.FullName, expected) }, r.Created.ToArray());
        // Soát vé chưa có hồ sơ, chưa có giờ công: không nằm trong danh sách
        Assert.DoesNotContain(r.Skipped, s => s.Name == b.Gate.FullName);
        var again = svc.FirstHalfAdvance(b.Cinema, Nov, b.Manager.Id, b.Cinema);
        Assert.Empty(again.Created);
        Assert.Contains(again.Skipped, s => s.Name == b.Cashier.FullName && s.Reason == "Đã có tạm ứng kỳ 1 của tháng này");
        // Trước ngày 16 thì chưa tạo được
        Assert.Throws<BusinessRuleException>(() => new PayrollService(new FakeClock(new DateTime(2026, 11, 15, 12, 0, 0)), _rules).FirstHalfAdvance(b.Cinema, Nov, b.Manager.Id, b.Cinema));

        // Tháng 11 (xem từ 02/12): bồi thường còn dư 1.355.600 trừ tiếp; tạm ứng kỳ 1 trừ hết
        _clock.Now = new DateTime(2026, 12, 2, 9, 0, 0);
        att.CloseMonth(b.Cinema, Nov, b.Manager.Id, b.Cinema);
        svc.Calculate(b.Cinema, Nov, b.Manager.Id, b.Cinema);
        var nov = svc.Page(b.Cinema, Nov, b.Cinema).Rows.Single();
        Assert.Equal((expected, 1_355_600L), (nov.Line.Advance, nov.Detail.DamageDue));
        Assert.True(nov.Line.Damage > 0 && nov.Line.Damage <= 1_355_600);
        Assert.Contains(nov.Detail.Adjustments, x => x.Id == dmg && x.Month == Oct);
    }

    [Fact]
    public void Seed_FirstCinemaPreviousMonth_ClosesAndCalculates()
    {
        // Dữ liệu mẫu (SPEC 3.26-16): rạp 1 chốt được bảng công tháng trước (10/2026 với giờ mẫu 06/11/2026) và tính được lương
        var clock = new FakeClock(Phase8DatabaseFixture.Now);
        var cinema = CinemaDAL.GetAll().OrderBy(c => c.Id).First();
        var manager = UserDAL.GetAll().First(u => u.Role == Roles.Manager && u.CinemaId == null);
        var att = new AttendanceService(clock, _rules);
        Assert.Empty(att.CloseView(cinema.Id, Oct, null).Blockers);
        if (TimesheetCloseDAL.Active(cinema.Id, Oct) == null) att.CloseMonth(cinema.Id, Oct, manager.Id, null);
        var svc = new PayrollService(clock, _rules);
        if (PayrollRunDAL.Find(cinema.Id, Oct) is not { Status: PayrollRunStatus.Locked }) svc.Calculate(cinema.Id, Oct, manager.Id, null);
        var rows = svc.Page(cinema.Id, Oct, null).Rows;
        var cashier = rows.Single(r => r.User.Role == Roles.POSCashier);
        Assert.Equal(1_500_000, cashier.Line.Advance);
        // Bồi thường 2.500.000 vượt trần 30% nên chỉ trừ một phần
        Assert.InRange(cashier.Line.Damage, 1, 2_499_999);
        Assert.True(cashier.Line.NetPay > 0);
        Assert.True(cashier.Detail.PaidMinutes >= 20 * 8 * 60);
        Assert.Equal(1, rows.Single(r => r.User.Role == Roles.ShiftManager).Detail.Dependents);
    }

    [Fact]
    public void Parameters_ChainOnly_FutureOnly()
    {
        var b = NewBranch();
        var svc = new PayrollService(_clock, _rules);
        Assert.Equal(ErrorCodes.AccessDenied, Assert.Throws<BusinessRuleException>(() =>
            svc.AddParameter(PayrollParameterKey.BaseSalary, "2530000", new DateTime(2027, 7, 1), null, b.Manager.Id, b.Cinema)).Code);
        int id = svc.AddParameter(PayrollParameterKey.BaseSalary, "2530000", new DateTime(2027, 7, 1), "Dự kiến tăng lương cơ sở", ChainManager, null);
        var group = svc.Parameters().Single(g => g.Key == PayrollParameterKey.BaseSalary);
        Assert.Equal("2340000", group.Current!.Value);
        Assert.Contains(group.Upcoming, p => p.Id == id);
        // Sai kiểu giá trị
        Assert.Contains("value", ((Dictionary<string, string>)Assert.Throws<BusinessRuleException>(() =>
            svc.AddParameter(PayrollParameterKey.SiRate, "tám", new DateTime(2027, 7, 1), null, ChainManager, null)).Details!).Keys);
        svc.DeleteParameter(id, ChainManager, null);
        // Mức đã có hiệu lực không xóa
        Assert.Throws<BusinessRuleException>(() => svc.DeleteParameter(group.Current.Id, ChainManager, null));
        Assert.Contains(AuditLogDAL.GetAll(), l => l.Action == AuditAction.PayrollParameterSaved && l.EntityId == id.ToString());
    }
}
