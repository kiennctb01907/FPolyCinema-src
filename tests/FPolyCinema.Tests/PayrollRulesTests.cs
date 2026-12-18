using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần lương tạm tính (SPEC 3.26-03..10, 3.26-01).</summary>
public class PayrollRulesTests
{
    private static readonly DateTime Dec = new(2026, 12, 1);
    private static readonly DateTime Mon = new(2026, 12, 21); // thứ Hai
    private static readonly HashSet<DateTime> NoHolidays = new();

    private static readonly PayrollParams P = new(8, 1.5m, 1, 2_340_000, 5_310_000, 15_500_000, 6_200_000,
        PayrollRules.ParseBrackets("10000000:5;30000000:10;60000000:20;100000000:30;*:35")!, 10, 5_000_000);

    private static ContractTerms Hourly(string type = ContractType.Indefinite, bool partTime = false, int dependents = 0, bool commitment = false, DateTime? end = null) =>
        new(type, partTime, WageType.Hourly, 30_000, 8, 7, new DateTime(2026, 1, 5), end, new DateTime(2026, 1, 5), dependents, commitment);

    private static ContractTerms Monthly(long rate = 8_100_000, string type = ContractType.FixedTerm) =>
        new(type, false, WageType.Monthly, rate, 8, 7, new DateTime(2026, 1, 5), new DateTime(2027, 1, 4), new DateTime(2026, 1, 5));

    private static PaySpan S(DateTime from, double hours) => new(from, from.AddHours(hours));

    [Fact]
    public void Classify_EightCategories()
    {
        var c = new[] { Hourly() };
        var holidays = new HashSet<DateTime> { Mon.AddDays(7) };
        var m = PayrollRules.Classify(new[]
        {
            S(Mon.AddHours(8), 10),                // thứ Hai 08–18: 8 giờ bình thường, 2 giờ làm thêm
            S(Mon.AddDays(1).AddHours(16), 10),    // thứ Ba 16–02: 6 giờ ngày, 2 giờ đêm bình thường, 2 giờ đêm làm thêm
            S(Mon.AddDays(6).AddHours(20), 4),     // Chủ nhật (ngày nghỉ tuần) 20–24: 2 ngày, 2 đêm
            S(Mon.AddDays(7).AddHours(5), 4),      // ngày lễ 05–09: 1 đêm, 3 ngày
        }, c, holidays);
        int M(string cat) => m.GetValueOrDefault((c[0].EffectiveFrom, cat));
        Assert.Equal(480 + 360, M(PayCategory.NormalDay));
        Assert.Equal(120, M(PayCategory.NormalNight));
        Assert.Equal(120, M(PayCategory.OtDay));
        Assert.Equal(120, M(PayCategory.OtNight));
        Assert.Equal((120, 120), (M(PayCategory.RestDay), M(PayCategory.RestNight)));
        Assert.Equal((180, 60), (M(PayCategory.HolidayDay), M(PayCategory.HolidayNight)));
    }

    [Fact]
    public void Multipliers_HourlyRate_Price()
    {
        Assert.Equal(new[] { 1m, 1.3m, 1.5m, 2.1m, 2m, 2.7m, 3m, 3.9m }, PayCategory.All.Select(PayrollRules.Multiplier).ToArray());
        // Tháng 12/2026: 31 ngày, 4 Chủ nhật; 8.100.000 / 27 / 8 = 37.500 đ/giờ
        Assert.Equal(37_500m, PayrollRules.HourlyRate(Monthly(), Dec));
        Assert.Equal(30_000m, PayrollRules.HourlyRate(Hourly(), Dec));
        // Ngày nghỉ không cố định: trừ 4 ngày
        Assert.Equal(37_500m, PayrollRules.HourlyRate(Monthly() with { WeeklyRestDay = null }, Dec));
        var c = new[] { Hourly() };
        var h = PayrollRules.Price(new() { [(c[0].EffectiveFrom, PayCategory.OtNight)] = 60, [(c[0].EffectiveFrom, PayCategory.NormalDay)] = 90 }, c, Dec);
        Assert.Equal((PayCategory.NormalDay, 45_000L, 45_000L), (h[0].Category, h[0].Amount, h[0].Base100));
        Assert.Equal((PayCategory.OtNight, 63_000L, 30_000L), (h[1].Category, h[1].Amount, h[1].Base100));
    }

    [Fact]
    public void PaidDays_LeaveAndHolidays()
    {
        var c = new[] { Hourly() };
        var holidays = new HashSet<DateTime> { new(2026, 12, 25), new(2026, 12, 27), new(2026, 12, 28) };
        var leave = new[] { new PaidLeaveDay(new(2026, 12, 23), LeaveType.Annual, 1), new PaidLeaveDay(new(2026, 12, 24), LeaveType.Annual, 0.5m),
            new PaidLeaveDay(new(2026, 12, 22), LeaveType.Unpaid, 1) };
        var days = PayrollRules.PaidDays(Dec, c, holidays, leave, new HashSet<DateTime> { new(2026, 12, 28) });
        // 25/12 lễ không đi làm: trả; 27/12 lễ trùng Chủ nhật nghỉ tuần: không; 28/12 có đi làm: không (đã trả theo giờ lễ)
        Assert.Equal(new[] { (new DateTime(2026, 12, 23), 240_000L), (new DateTime(2026, 12, 24), 120_000L), (new DateTime(2026, 12, 25), 240_000L) },
            days.Select(d => (d.Day, d.Amount)).ToArray());
        Assert.Equal(PayrollRules.HolidayKind, days[2].Kind);
        // Ngày lễ ngoài thời hạn hợp đồng thì không trả
        Assert.Empty(PayrollRules.PaidDays(Dec, new[] { Hourly(end: new DateTime(2026, 12, 20)) }, holidays, Array.Empty<PaidLeaveDay>(), new HashSet<DateTime>()));
    }

    [Fact]
    public void Insurance_EligibilityBaseAndCaps()
    {
        Assert.Equal((true, 648_000L, 121_500L, 81_000L), Pick(PayrollRules.Insurance(Monthly(), 0, P, 4_960_000)));
        // Trần 20 lần lương cơ sở (BHXH, BHYT) và 20 lần lương tối thiểu vùng (BHTN)
        var high = PayrollRules.Insurance(Monthly(150_000_000), 0, P, 4_960_000);
        Assert.Equal((3_744_000L, 702_000L, 992_000L), (high.Social, high.Health, high.Unemployment));
        // Thử việc, hợp đồng dưới 1 tháng: không thuộc diện
        Assert.False(PayrollRules.Insurance(Hourly(ContractType.Probation, end: new DateTime(2026, 3, 1)), 6_000_000, P, 4_960_000).Insured);
        Assert.False(PayrollRules.InsuranceEligible(Hourly(ContractType.ShortTerm) with { StartDate = new(2026, 12, 1), EndDate = new(2026, 12, 20) }));
        Assert.True(PayrollRules.InsuranceEligible(Hourly(ContractType.ShortTerm) with { StartDate = new(2026, 12, 1), EndDate = new(2026, 12, 31) }));
        // Lương giờ: căn cứ là phần 100%; không trọn thời gian dưới mức thấp nhất thì không đóng
        Assert.Equal(400_000L, PayrollRules.Insurance(Hourly(), 5_000_000, P, 4_960_000).Social);
        Assert.False(PayrollRules.Insurance(Hourly(partTime: true), 5_000_000, P, 4_960_000).Insured);
        static (bool, long, long, long) Pick((bool Insured, long Base, long Social, long Health, long Unemployment) x) => (x.Insured, x.Social, x.Health, x.Unemployment);
    }

    [Fact]
    public void Tax_ProgressiveAndFlat()
    {
        Assert.Equal(0, PayrollRules.Progressive(0, P.Brackets));
        Assert.Equal(1_000_000, PayrollRules.Progressive(15_000_000, P.Brackets));
        Assert.Equal(500_000 + 2_000_000 + 6_000_000 + 12_000_000 + 3_500_000, PayrollRules.Progressive(110_000_000, P.Brackets));
        // Lũy tiến: 40tr − miễn thuế 2tr − bảo hiểm 4,2tr − giảm trừ (15,5tr + 1 × 6,2tr) = 12,1tr → 500.000 + 210.000
        var t = PayrollRules.Tax(Hourly(dependents: 1), 40_000_000, 2_000_000, 4_200_000, P);
        Assert.Equal((12_100_000L, 710_000L), (t.Taxable, t.Tax));
        Assert.Contains("1 người phụ thuộc", t.Method);
        // Dưới 3 tháng: 10% khi từ ngưỡng, trừ khi có cam kết
        Assert.Equal(600_000, PayrollRules.Tax(Hourly(ContractType.ShortTerm), 6_000_000, 0, 0, P).Tax);
        Assert.Equal(0, PayrollRules.Tax(Hourly(ContractType.ShortTerm), 4_999_999, 0, 0, P).Tax);
        Assert.Equal(0, PayrollRules.Tax(Hourly(ContractType.Probation, commitment: true), 9_000_000, 0, 0, P).Tax);
    }

    [Fact]
    public void Damage_CapAndCarryOver()
    {
        Assert.Equal(1_500_000, PayrollRules.DamageCap(6_000_000, 630_000, 370_000));
        Assert.Equal(0, PayrollRules.DamageCap(100_000, 200_000, 0));
        var old = new PayAdjustmentInput(1, PayAdjustmentKind.Damage, 1_000_000, 400_000, "Làm vỡ máy in vé", "QĐ-01", Dec.AddMonths(-1));
        var now = new PayAdjustmentInput(2, PayAdjustmentKind.Damage, 2_000_000, 2_000_000, "Mất két nhỏ", "QĐ-02", Dec);
        var applied = PayrollRules.ApplyDamage(new[] { now, old }, 1_500_000);
        Assert.Equal(new[] { (1, 400_000L), (2, 1_100_000L) }, applied.Select(a => (a.Item.Id, a.Applied)).ToArray());
    }

    [Fact]
    public void Calculate_FullSlip()
    {
        var c = new[] { Hourly() };
        // 20 ngày × 8 giờ thứ Hai–thứ Sáu từ 01/12; một ngày ở thêm 2 giờ đã duyệt
        var spans = Enumerable.Range(0, 31).Select(i => Dec.AddDays(i)).Where(d => EmploymentRules.IsoDay(d) <= 5).Take(20)
            .Select(d => S(d.AddHours(9), 8)).Append(S(Dec.AddHours(17), 2)).ToList();
        var adj = new[]
        {
            new PayAdjustmentInput(1, PayAdjustmentKind.Advance, 2_000_000, 2_000_000, "Tạm ứng kỳ 1 (ngày 1–15)", null, Dec),
            new PayAdjustmentInput(2, PayAdjustmentKind.Damage, 5_000_000, 5_000_000, "Làm hỏng máy bắp", "QĐ-07", Dec),
            new PayAdjustmentInput(3, PayAdjustmentKind.Arrears, 100_000, 100_000, "Truy lĩnh giờ tháng trước", null, Dec),
        };
        var r = PayrollRules.Calculate(new PayrollInput(Dec, c, spans, Array.Empty<PaidLeaveDay>(), NoHolidays, adj, P, 4_960_000));
        // 160 giờ × 30.000 + 2 giờ × 45.000 + truy lĩnh 100.000
        Assert.Equal((4_800_000L, 90_000L), (r.Hours.Single(h => h.Category == PayCategory.NormalDay).Amount, r.Hours.Single(h => h.Category == PayCategory.OtDay).Amount));
        Assert.Equal((4_990_000L, 30_000L), (r.Gross, r.Exempt));
        // Bảo hiểm trên phần 100% 4.800.000: 384.000 + 72.000 + 48.000; thu nhập tính thuế âm nên thuế 0
        Assert.Equal((504_000L, 0L), (r.Insurance, r.Tax));
        // Bồi thường trừ tối đa 30% × (4.990.000 − 504.000) = 1.345.800; còn lại để tháng sau
        Assert.Equal((1_345_800L, 5_000_000L), (r.Damage, r.DamageDue));
        Assert.Equal(4_990_000 - 504_000 - 2_000_000 - 1_345_800, r.Net);
        Assert.Equal(3, r.Adjustments.Count);
        Assert.Equal(162 * 60, r.PaidMinutes);
    }

    [Fact]
    public void FirstHalfAdvance_RoundsDownToThousand()
    {
        var c = new[] { Hourly() };
        // 1–15/12: 3 lượt 7 giờ 50 phút (7,8333 giờ × 30.000 = 235.000), lượt ngày 16 không tính
        var spans = new[] { S(Dec.AddHours(9), 7 + 50 / 60.0), S(Dec.AddDays(1).AddHours(9), 7 + 50 / 60.0), S(Dec.AddDays(14).AddHours(9), 7 + 50 / 60.0),
            S(Dec.AddDays(15).AddHours(9), 8) };
        var leave = new[] { new PaidLeaveDay(new(2026, 12, 4), LeaveType.Annual, 0.5m) };
        Assert.Equal(705_000 + 120_000, PayrollRules.FirstHalfAdvance(Dec, c, spans, leave, NoHolidays));
        Assert.Equal(7_000, PayrollRules.FirstHalfAdvance(Dec, c, new[] { S(Dec.AddHours(9), 0.25) }, Array.Empty<PaidLeaveDay>(), NoHolidays));
    }

    [Fact]
    public void Parameters_EffectiveDatesAndValidation()
    {
        var rows = new List<PayrollParamValue>
        {
            new(PayrollParameterKey.PitBrackets, "5000000:5;10000000:10;18000000:15;32000000:20;52000000:25;80000000:30;*:35", new(2026, 1, 1)),
            new(PayrollParameterKey.PitBrackets, "10000000:5;30000000:10;60000000:20;100000000:30;*:35", new(2026, 7, 1)),
        };
        Assert.Equal(7, PayrollRules.ParseBrackets(PayrollRules.ValuesAt(rows, new(2026, 6, 1))[PayrollParameterKey.PitBrackets].Value)!.Count);
        Assert.Equal(5, PayrollRules.ParseBrackets(PayrollRules.ValuesAt(rows, new(2026, 7, 1))[PayrollParameterKey.PitBrackets].Value)!.Count);
        var (p, missing) = PayrollRules.ParamsAt(rows, Dec);
        Assert.Null(p);
        Assert.Contains(PayrollParameterKey.SiRate, missing);
        Assert.Null(PayrollRules.ParseBrackets("10000000:5;5000000:10;*:20"));
        Assert.Null(PayrollRules.ParseBrackets("10000000:5"));
        Assert.Null(PayrollRules.ValueError(PayrollParameterKey.HiRate, "1.5"));
        Assert.NotNull(PayrollRules.ValueError(PayrollParameterKey.HiRate, "150"));
        Assert.NotNull(PayrollRules.ValueError(PayrollParameterKey.BaseSalary, "2,340,000"));
        var today = new DateTime(2026, 12, 15);
        Assert.Empty(PayrollRules.ValidateParameter(PayrollParameterKey.BaseSalary, "2530000", new(2027, 7, 1), "NĐ dự kiến", rows, today));
        Assert.Contains("effectiveFrom", PayrollRules.ValidateParameter(PayrollParameterKey.BaseSalary, "2530000", new(2026, 12, 1), null, rows, today).Keys);
        Assert.Contains("effectiveFrom", PayrollRules.ValidateParameter(PayrollParameterKey.PitBrackets, "10000000:5;*:10", new(2026, 7, 1), null, rows, new(2026, 6, 1)).Keys);
        Assert.Contains("decisionNo", PayrollRules.ValidateAdjustment(PayAdjustmentKind.Damage, 100_000, "Làm vỡ ly bắp", null).Keys);
        Assert.Empty(PayrollRules.ValidateAdjustment(PayAdjustmentKind.Arrears, 100_000, "Truy lĩnh giờ", null));
    }

    [Fact]
    public void PaidSpans_MatchPay()
    {
        var rules = new FPolyCinema.Web.Infrastructure.CinemaRules();
        var shift = new ShiftSlot(1, 1, 1, WorkPosition.BoxOffice, Mon.AddHours(9), Mon.AddHours(17));
        var times = new AttendanceTimes(Mon.AddHours(8.9), Mon.AddHours(19));
        var spans = AttendanceRules.PaidSpans(shift, times, 90, rules);
        Assert.Equal(AttendanceRules.Pay(shift, times, 90, rules).PaidMinutes, spans.Sum(s => (int)(s.Until - s.From).TotalMinutes));
        Assert.Equal(new[] { new PaySpan(Mon.AddHours(9), Mon.AddHours(17)), new PaySpan(Mon.AddHours(17), Mon.AddHours(18.5)) }, spans);
    }
}
