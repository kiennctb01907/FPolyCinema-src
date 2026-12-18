using System.Globalization;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một khoảng thời gian được tính công (SPEC 3.21-01).</summary>
public sealed record PaySpan(DateTime From, DateTime Until);

/// <summary>Một bậc thuế lũy tiến tháng: phần thu nhập tính thuế tới UpTo (rỗng là bậc cuối) chịu RatePercent.</summary>
public sealed record TaxBracket(long? UpTo, decimal RatePercent);

/// <summary>Tham số lương áp dụng cho một tháng (SPEC 3.26-01). Tỷ lệ ghi theo phần trăm.</summary>
public sealed record PayrollParams(decimal SiRate, decimal HiRate, decimal UiRate, long BaseSalary, long PartTimeInsuranceMin, long PersonalDeduction,
    long DependentDeduction, IReadOnlyList<TaxBracket> Brackets, decimal FlatTaxRate, long FlatTaxThreshold);

/// <summary>Một tham số có ngày hiệu lực.</summary>
public sealed record PayrollParamValue(string Key, string Value, DateTime EffectiveFrom);

/// <summary>Giờ và tiền của một loại giờ theo một bản hồ sơ (SPEC 3.26-03, 3.26-04). Base100 là tiền của số giờ đó theo hệ số 100%.</summary>
public sealed record PayHours(string Category, DateTime ContractFrom, int Minutes, decimal HourlyRate, decimal Multiplier, long Amount, long Base100);

/// <summary>Một ngày được trả không đi làm (SPEC 3.26-05): Kind là loại nghỉ (LeaveType) hoặc HOLIDAY.</summary>
public sealed record PaidDay(DateTime Day, string Kind, decimal Days, decimal HourlyRate, decimal Hours, long Amount);

/// <summary>Một ngày nghỉ có lương đã duyệt (cả ngày 1, nửa ngày 0,5).</summary>
public sealed record PaidLeaveDay(DateTime Day, string LeaveType, decimal Fraction);

/// <summary>Khoản điều chỉnh đưa vào tính: Remaining là phần chưa áp của khoản (bồi thường các tháng trước còn dư).</summary>
public sealed record PayAdjustmentInput(int Id, string Kind, long Amount, long Remaining, string Reason, string? DecisionNo, DateTime Month);

/// <summary>Khoản điều chỉnh đã áp vào một phiếu lương.</summary>
public sealed record PayAdjustmentApplied(int Id, string Kind, long Amount, long Applied, string Reason, string? DecisionNo, DateTime Month);

/// <summary>Đầu vào tính lương một người một tháng.</summary>
public sealed record PayrollInput(DateTime Month, IReadOnlyList<ContractTerms> Contracts, IReadOnlyList<PaySpan> Spans, IReadOnlyList<PaidLeaveDay> PaidLeave,
    IReadOnlySet<DateTime> Holidays, IReadOnlyList<PayAdjustmentInput> Adjustments, PayrollParams Params, long RegionMonthlyMinimum);

/// <summary>Kết quả tính lương một người một tháng (một dòng bảng lương, phiếu lương).</summary>
public sealed record PayrollResult(List<PayHours> Hours, List<PaidDay> PaidDays, long HoursAmount, long PaidDaysAmount, long Arrears, long Gross, long Exempt,
    bool Insured, long InsuranceBase, long Social, long Health, long Unemployment, long Taxable, long Tax, string TaxMethod,
    long Advance, long Damage, long DamageDue, long Recovery, long Net, List<PayAdjustmentApplied> Adjustments,
    string ContractType, string WageType, decimal HourlyRate, int Dependents, int PaidMinutes)
{
    public long Insurance => Social + Health + Unemployment;
}

/// <summary>
/// Lương tạm tính (SPEC 3.26-03..10). Logic thuần, có unit test. Tiền là đồng (long), làm tròn đồng ở mỗi loại giờ của mỗi bản hồ sơ,
/// mỗi ngày được trả, mỗi khoản bảo hiểm và thuế.
/// </summary>
public static class PayrollRules
{
    public const decimal DamageCapPercent = 30m;
    public const int InsuranceCapTimes = 20;
    public const string HolidayKind = "HOLIDAY";
    public const string AdvanceReason = "Tạm ứng kỳ 1 (ngày 1–15)";
    public const int AdvanceFromDay = 16;

    private static readonly TimeSpan NightStart = WorkShiftRules.NightStart, NightEnd = WorkShiftRules.NightEnd;

    public static long Round(decimal v) => (long)Math.Round(v, MidpointRounding.AwayFromZero);

    /// <summary>Hệ số của một loại giờ (BLLĐ 2019 Điều 98; NĐ 145/2020 Điều 55–57): đêm làm thêm = hệ số + 30% + 20% × hệ số.</summary>
    public static decimal Multiplier(string category) => category switch
    {
        PayCategory.NormalDay => 1m,
        PayCategory.NormalNight => 1.3m,
        PayCategory.OtDay => 1.5m,
        PayCategory.OtNight => 1.5m + 0.3m + 0.2m * 1.5m,
        PayCategory.RestDay => 2m,
        PayCategory.RestNight => 2m + 0.3m + 0.2m * 2m,
        PayCategory.HolidayDay => 3m,
        PayCategory.HolidayNight => 3m + 0.3m + 0.2m * 3m,
        _ => throw new ArgumentOutOfRangeException(nameof(category)),
    };

    public static bool IsNight(DateTime t) => t.TimeOfDay >= NightStart || t.TimeOfDay < NightEnd;

    /// <summary>
    /// Phân loại từng phút tính công (SPEC 3.26-03): ngày dương lịch là ngày lễ thì là ngày lễ; ngày làm việc (ranh 06:00) trùng ngày nghỉ hằng tuần
    /// theo hồ sơ thì là ngày nghỉ tuần; còn lại cộng dồn theo thời gian trong ngày làm việc, phút sau NormalDailyHours là làm thêm. Phút không có hồ sơ bị bỏ.
    /// Trả số phút theo (ngày hiệu lực của bản hồ sơ, loại).
    /// </summary>
    public static Dictionary<(DateTime ContractFrom, string Category), int> Classify(IEnumerable<PaySpan> spans, IReadOnlyList<ContractTerms> contracts,
        IReadOnlySet<DateTime> holidays, Func<DateTime, bool>? includeWorkDate = null)
    {
        var result = new Dictionary<(DateTime, string), int>();
        var normalUsed = new Dictionary<DateTime, int>();
        foreach (var s in spans.Where(s => s.Until > s.From).OrderBy(s => s.From))
        {
            int minutes = (int)Math.Round((s.Until - s.From).TotalMinutes);
            for (int i = 0; i < minutes; i++)
            {
                var t = s.From.AddMinutes(i);
                var workDate = WorkShiftRules.WorkDate(t);
                if (includeWorkDate != null && !includeWorkDate(workDate)) continue;
                var c = EmploymentRules.ForDay(contracts, workDate);
                if (c == null) continue;
                bool night = IsNight(t);
                string cat;
                if (holidays.Contains(t.Date)) cat = night ? PayCategory.HolidayNight : PayCategory.HolidayDay;
                else if (c.WeeklyRestDay == EmploymentRules.IsoDay(workDate)) cat = night ? PayCategory.RestNight : PayCategory.RestDay;
                else
                {
                    int used = normalUsed.GetValueOrDefault(workDate);
                    normalUsed[workDate] = used + 1;
                    bool ot = used >= (int)Math.Round(c.NormalDailyHours * 60);
                    cat = ot ? (night ? PayCategory.OtNight : PayCategory.OtDay) : (night ? PayCategory.NormalNight : PayCategory.NormalDay);
                }
                var key = (c.EffectiveFrom, cat);
                result[key] = result.GetValueOrDefault(key) + 1;
            }
        }
        return result;
    }

    /// <summary>
    /// Lương giờ L (SPEC 3.26-04): lương giờ là đơn giá; lương tháng là đơn giá chia số ngày làm việc của tháng (số ngày của tháng trừ số ngày nghỉ hằng tuần
    /// theo hồ sơ, không cố định thì trừ 4) chia NormalDailyHours.
    /// </summary>
    public static decimal HourlyRate(ContractTerms c, DateTime month)
    {
        if (c.WageType == WageType.Hourly) return c.BaseRate;
        var first = new DateTime(month.Year, month.Month, 1);
        int days = DateTime.DaysInMonth(first.Year, first.Month);
        int rest = c.WeeklyRestDay is int r ? Enumerable.Range(0, days).Count(i => EmploymentRules.IsoDay(first.AddDays(i)) == r) : 4;
        return c.BaseRate / (decimal)(days - rest) / c.NormalDailyHours;
    }

    /// <summary>Tiền theo loại giờ (SPEC 3.26-04): làm tròn đồng ở mỗi loại của mỗi bản hồ sơ.</summary>
    public static List<PayHours> Price(Dictionary<(DateTime ContractFrom, string Category), int> minutes, IReadOnlyList<ContractTerms> contracts, DateTime month) =>
        minutes.Where(m => m.Value > 0)
            .Select(m =>
            {
                var c = contracts.First(x => x.EffectiveFrom == m.Key.ContractFrom);
                decimal l = HourlyRate(c, month), k = Multiplier(m.Key.Category), hours = m.Value / 60m;
                return new PayHours(m.Key.Category, m.Key.ContractFrom, m.Value, l, k, Round(hours * l * k), Round(hours * l));
            })
            .OrderBy(h => Array.IndexOf(PayCategory.All, h.Category)).ThenBy(h => h.ContractFrom).ToList();

    /// <summary>
    /// Ngày được trả không đi làm (SPEC 3.26-05): ngày nghỉ có lương đã duyệt, và ngày lễ không có phút tính công nào nằm trong thời hạn hợp đồng,
    /// không trùng ngày nghỉ hằng tuần. Mỗi ngày trả NormalDailyHours·L (nửa ngày một nửa). workedDates là các ngày dương lịch có phút tính công.
    /// </summary>
    public static List<PaidDay> PaidDays(DateTime month, IReadOnlyList<ContractTerms> contracts, IReadOnlySet<DateTime> holidays, IEnumerable<PaidLeaveDay> leave,
        IReadOnlySet<DateTime> workedDates, Func<DateTime, bool>? includeDay = null)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var list = new List<PaidDay>();
        PaidDay? Make(DateTime day, string kind, decimal fraction)
        {
            var c = EmploymentRules.ForDay(contracts, day);
            if (c == null || !EmploymentRules.InTerm(c, day)) return null;
            decimal l = HourlyRate(c, month), hours = c.NormalDailyHours * fraction;
            return new PaidDay(day, kind, fraction, l, hours, Round(hours * l));
        }
        foreach (var d in leave.Where(d => d.Day >= first && d.Day <= last && LeaveRules.IsPaid(d.LeaveType) && LeaveRules.Counts(d.Day, holidays, contracts)))
            if ((includeDay?.Invoke(d.Day) ?? true) && Make(d.Day, d.LeaveType, d.Fraction) is { } p) list.Add(p);
        foreach (var h in holidays.Where(h => h >= first && h <= last && !workedDates.Contains(h)).OrderBy(h => h))
        {
            var c = EmploymentRules.ForDay(contracts, h);
            if (c == null || c.WeeklyRestDay == EmploymentRules.IsoDay(h) || !(includeDay?.Invoke(h) ?? true)) continue;
            if (Make(h, HolidayKind, 1) is { } p) list.Add(p);
        }
        return list.OrderBy(p => p.Day).ToList();
    }

    /// <summary>Ngày dương lịch có ít nhất một phút tính công.</summary>
    public static HashSet<DateTime> WorkedDates(IEnumerable<PaySpan> spans)
    {
        var set = new HashSet<DateTime>();
        foreach (var s in spans.Where(s => s.Until > s.From))
            for (var d = s.From.Date; d < s.Until; d = d.AddDays(1)) set.Add(d);
        return set;
    }

    /// <summary>
    /// Thuộc diện đóng bảo hiểm (SPEC 3.26-06): không phải thử việc và thời hạn hợp đồng từ đủ 1 tháng (không có ngày hết hạn cũng tính).
    /// </summary>
    public static bool InsuranceEligible(ContractTerms c) =>
        c.ContractType != ContractType.Probation && (c.EndDate == null || c.EndDate.Value.Date >= c.StartDate.Date.AddMonths(1).AddDays(-1));

    /// <summary>Bảo hiểm người lao động đóng (SPEC 3.26-06). base100 là tiền phần 100% của tháng (người lương giờ).</summary>
    public static (bool Insured, long Base, long Social, long Health, long Unemployment) Insurance(ContractTerms c, long base100, PayrollParams p, long regionMonthlyMinimum)
    {
        if (!InsuranceEligible(c)) return (false, 0, 0, 0, 0);
        long b = c.WageType == WageType.Monthly ? c.BaseRate : base100;
        if (b <= 0 || (c.PartTime && b < p.PartTimeInsuranceMin)) return (false, b, 0, 0, 0);
        long cap = InsuranceCapTimes * p.BaseSalary, uiCap = InsuranceCapTimes * regionMonthlyMinimum;
        long si = Math.Min(b, cap), ui = regionMonthlyMinimum > 0 ? Math.Min(b, uiCap) : b;
        return (true, b, Round(si * p.SiRate / 100m), Round(si * p.HiRate / 100m), Round(ui * p.UiRate / 100m));
    }

    /// <summary>Thuế theo biểu lũy tiến tháng trên thu nhập tính thuế.</summary>
    public static long Progressive(long taxable, IReadOnlyList<TaxBracket> brackets)
    {
        if (taxable <= 0) return 0;
        decimal tax = 0;
        long lower = 0;
        foreach (var b in brackets)
        {
            long upper = b.UpTo ?? long.MaxValue;
            if (taxable > lower) tax += (Math.Min(taxable, upper) - lower) * b.RatePercent / 100m;
            if (taxable <= upper) break;
            lower = upper;
        }
        return Round(tax);
    }

    /// <summary>
    /// Thuế TNCN tạm khấu trừ (SPEC 3.26-07). Hợp đồng không xác định thời hạn, xác định thời hạn: lũy tiến trên (tổng thu nhập trừ phần miễn thuế,
    /// bảo hiểm, giảm trừ). Dưới 3 tháng, thử việc: tỷ lệ trên tổng thu nhập khi từ ngưỡng trở lên, trừ khi có cam kết.
    /// </summary>
    public static (long Taxable, long Tax, string Method) Tax(ContractTerms c, long gross, long exempt, long insurance, PayrollParams p)
    {
        if (c.ContractType is ContractType.ShortTerm or ContractType.Probation)
        {
            if (c.TaxCommitment) return (0, 0, "Có cam kết thu nhập chưa đến mức chịu thuế: không khấu trừ.");
            if (gross < p.FlatTaxThreshold) return (0, 0, $"Thu nhập dưới {Fmt.Money(p.FlatTaxThreshold)}: không khấu trừ.");
            return (gross, Round(gross * p.FlatTaxRate / 100m), $"Khấu trừ {Fmt.Decimal(p.FlatTaxRate)}% trên tổng thu nhập (hợp đồng dưới 3 tháng, thử việc).");
        }
        long deduction = p.PersonalDeduction + c.Dependents * p.DependentDeduction;
        long taxable = Math.Max(0, gross - exempt - insurance - deduction);
        return (taxable, Progressive(taxable, p.Brackets),
            $"Biểu lũy tiến trên {Fmt.Money(taxable)} = tổng thu nhập − miễn thuế {Fmt.Money(exempt)} − bảo hiểm {Fmt.Money(insurance)} − giảm trừ {Fmt.Money(deduction)}" +
            (c.Dependents > 0 ? $" ({c.Dependents} người phụ thuộc)." : "."));
    }

    /// <summary>Trần trừ bồi thường một tháng (SPEC 3.26-09, Điều 102 khoản 3): 30% của (tổng thu nhập trừ bảo hiểm và thuế), làm tròn xuống.</summary>
    public static long DamageCap(long gross, long insurance, long tax) => Math.Max(0, (long)Math.Floor((gross - insurance - tax) * DamageCapPercent / 100m));

    /// <summary>Áp các khoản bồi thường còn dư theo thứ tự tháng ghi rồi Id, tới khi hết trần.</summary>
    public static List<(PayAdjustmentInput Item, long Applied)> ApplyDamage(IEnumerable<PayAdjustmentInput> damages, long cap)
    {
        var list = new List<(PayAdjustmentInput, long)>();
        long left = cap;
        foreach (var d in damages.Where(d => d.Remaining > 0).OrderBy(d => d.Month).ThenBy(d => d.Id))
        {
            long a = Math.Min(left, d.Remaining);
            list.Add((d, a));
            left -= a;
        }
        return list;
    }

    /// <summary>Tính lương một người một tháng (SPEC 3.26-03..09). Hồ sơ dùng cho bảo hiểm, thuế là bản áp dụng ngày cuối tháng.</summary>
    public static PayrollResult Calculate(PayrollInput x)
    {
        var first = new DateTime(x.Month.Year, x.Month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var terms = EmploymentRules.ForDay(x.Contracts, last) ?? throw new InvalidOperationException("Chưa có hồ sơ lao động.");
        var hours = Price(Classify(x.Spans, x.Contracts, x.Holidays), x.Contracts, first);
        var paidDays = PaidDays(first, x.Contracts, x.Holidays, x.PaidLeave, WorkedDates(x.Spans));
        long hoursAmount = hours.Sum(h => h.Amount), paidDaysAmount = paidDays.Sum(d => d.Amount);
        var own = x.Adjustments.Where(a => a.Month == first).ToList();
        long arrears = own.Where(a => a.Kind == PayAdjustmentKind.Arrears).Sum(a => a.Amount);
        long gross = hoursAmount + paidDaysAmount + arrears;
        long exempt = hours.Sum(h => h.Amount - h.Base100);
        long base100 = hours.Where(h => h.Category is PayCategory.NormalDay or PayCategory.NormalNight).Sum(h => h.Base100) + paidDaysAmount;
        var ins = Insurance(terms, base100, x.Params, x.RegionMonthlyMinimum);
        long insurance = ins.Social + ins.Health + ins.Unemployment;
        var tax = Tax(terms, gross, exempt, insurance, x.Params);
        long advance = own.Where(a => a.Kind == PayAdjustmentKind.Advance).Sum(a => a.Amount);
        long recovery = own.Where(a => a.Kind == PayAdjustmentKind.Recovery).Sum(a => a.Amount);
        var damages = x.Adjustments.Where(a => a.Kind == PayAdjustmentKind.Damage && a.Month <= first).ToList();
        var applied = ApplyDamage(damages, DamageCap(gross, insurance, tax.Tax));
        long damage = applied.Sum(a => a.Applied);
        var adjustments = own.Where(a => a.Kind != PayAdjustmentKind.Damage).Select(a => new PayAdjustmentApplied(a.Id, a.Kind, a.Amount, a.Amount, a.Reason, a.DecisionNo, a.Month))
            .Concat(applied.Select(a => new PayAdjustmentApplied(a.Item.Id, a.Item.Kind, a.Item.Amount, a.Applied, a.Item.Reason, a.Item.DecisionNo, a.Item.Month)))
            .OrderBy(a => Array.IndexOf(PayAdjustmentKind.All, a.Kind)).ThenBy(a => a.Month).ThenBy(a => a.Id).ToList();
        long net = gross - insurance - tax.Tax - advance - damage - recovery;
        return new PayrollResult(hours, paidDays, hoursAmount, paidDaysAmount, arrears, gross, exempt, ins.Insured, ins.Base, ins.Social, ins.Health, ins.Unemployment,
            tax.Taxable, tax.Tax, tax.Method, advance, damage, damages.Sum(d => d.Remaining), recovery, net, adjustments,
            terms.ContractType, terms.WageType, HourlyRate(terms, first), terms.Dependents, hours.Sum(h => h.Minutes));
    }

    /// <summary>
    /// Tạm ứng kỳ 1 (SPEC 3.26-10): tiền của các ngày làm việc 1–15 (giờ theo loại và ngày được trả), chưa trừ bảo hiểm, thuế, làm tròn xuống nghìn đồng.
    /// </summary>
    public static long FirstHalfAdvance(DateTime month, IReadOnlyList<ContractTerms> contracts, IReadOnlyList<PaySpan> spans, IReadOnlyList<PaidLeaveDay> leave,
        IReadOnlySet<DateTime> holidays)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var mid = first.AddDays(AdvanceFromDay - 1);
        bool In(DateTime d) => d >= first && d < mid;
        long amount = Price(Classify(spans, contracts, holidays, In), contracts, first).Sum(h => h.Amount)
                      + PaidDays(first, contracts, holidays, leave, WorkedDates(spans), In).Sum(d => d.Amount);
        return amount / 1000 * 1000;
    }

    // ------------------------------------------------------------------ tham số

    /// <summary>Giá trị áp dụng cho tháng: bản có ngày hiệu lực lớn nhất không sau ngày cuối tháng (SPEC 3.26-01).</summary>
    public static Dictionary<string, PayrollParamValue> ValuesAt(IEnumerable<PayrollParamValue> rows, DateTime month)
    {
        var last = new DateTime(month.Year, month.Month, 1).AddMonths(1).AddDays(-1);
        return rows.Where(r => r.EffectiveFrom.Date <= last).GroupBy(r => r.Key).ToDictionary(g => g.Key, g => g.MaxBy(r => r.EffectiveFrom)!);
    }

    /// <summary>Tham số của tháng; thiếu khóa nào thì trả danh sách thiếu.</summary>
    public static (PayrollParams? Params, List<string> Missing) ParamsAt(IEnumerable<PayrollParamValue> rows, DateTime month)
    {
        var v = ValuesAt(rows, month);
        var missing = PayrollParameterKey.All.Where(k => !v.ContainsKey(k)).ToList();
        if (missing.Count > 0) return (null, missing);
        decimal D(string k) => decimal.Parse(v[k].Value, CultureInfo.InvariantCulture);
        long L(string k) => long.Parse(v[k].Value, CultureInfo.InvariantCulture);
        return (new PayrollParams(D(PayrollParameterKey.SiRate), D(PayrollParameterKey.HiRate), D(PayrollParameterKey.UiRate), L(PayrollParameterKey.BaseSalary),
            L(PayrollParameterKey.PartTimeInsuranceMin), L(PayrollParameterKey.PersonalDeduction), L(PayrollParameterKey.DependentDeduction),
            ParseBrackets(v[PayrollParameterKey.PitBrackets].Value)!, D(PayrollParameterKey.FlatTaxRate), L(PayrollParameterKey.FlatTaxThreshold)), missing);
    }

    public static bool IsRateKey(string key) => key is PayrollParameterKey.SiRate or PayrollParameterKey.HiRate or PayrollParameterKey.UiRate or PayrollParameterKey.FlatTaxRate;

    /// <summary>Biểu thuế dạng "mức trên:tỷ lệ;…;*:tỷ lệ", mức tăng dần, bậc cuối là *. Sai định dạng thì rỗng.</summary>
    public static List<TaxBracket>? ParseBrackets(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var list = new List<TaxBracket>();
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var kv = part.Split(':', StringSplitOptions.TrimEntries);
            if (kv.Length != 2 || !decimal.TryParse(kv[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var rate) || rate < 0 || rate > 100) return null;
            if (kv[0] == "*") { list.Add(new TaxBracket(null, rate)); continue; }
            if (!long.TryParse(kv[0], NumberStyles.None, CultureInfo.InvariantCulture, out var upTo) || upTo <= 0) return null;
            if (list.Count > 0 && (list[^1].UpTo == null || list[^1].UpTo >= upTo)) return null;
            list.Add(new TaxBracket(upTo, rate));
        }
        return list.Count > 0 && list[^1].UpTo == null ? list : null;
    }

    /// <summary>Lỗi của một giá trị tham số theo kiểu của khóa (SPEC 3.26-01); rỗng là hợp lệ.</summary>
    public static string? ValueError(string key, string? value)
    {
        var v = value?.Trim() ?? string.Empty;
        if (key == PayrollParameterKey.PitBrackets)
            return ParseBrackets(v) == null ? "Biểu thuế dạng mức:tỷ lệ cách nhau bằng dấu chấm phẩy, mức tăng dần, bậc cuối là *:tỷ lệ (ví dụ 10000000:5;30000000:10;*:35)." : null;
        if (IsRateKey(key))
            return decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var r) && r >= 0 && r <= 100 ? null : "Tỷ lệ phần trăm từ 0 đến 100, dấu chấm thập phân (ví dụ 1.5).";
        return long.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m > 0 ? null : "Số tiền là số nguyên dương (đồng).";
    }

    /// <summary>Lỗi theo ô khi thêm một mức tham số: khóa đúng, giá trị đúng kiểu, ngày hiệu lực không trước hôm nay, không trùng (khóa, ngày).</summary>
    public static Dictionary<string, string> ValidateParameter(string? key, string? value, DateTime? effectiveFrom, string? note, IEnumerable<PayrollParamValue> existing, DateTime today)
    {
        var e = new Dictionary<string, string>();
        if (!PayrollParameterKey.All.Contains(key)) e["paramKey"] = "Bạn chọn tham số.";
        else if (ValueError(key!, value) is { } err) e["value"] = err;
        if (effectiveFrom is not DateTime eff) e["effectiveFrom"] = "Bạn nhập ngày hiệu lực.";
        else if (eff.Date < today.Date) e["effectiveFrom"] = "Ngày hiệu lực không trước hôm nay; mức đã có hiệu lực không sửa được.";
        else if (existing.Any(r => r.Key == key && r.EffectiveFrom.Date == eff.Date)) e["effectiveFrom"] = "Tham số này đã có mức hiệu lực từ ngày này.";
        if ((note?.Trim().Length ?? 0) > 300) e["note"] = "Căn cứ tối đa 300 ký tự.";
        return e;
    }

    /// <summary>Lỗi theo ô của một khoản điều chỉnh (SPEC 3.26-08).</summary>
    public static Dictionary<string, string> ValidateAdjustment(string? kind, long? amount, string? reason, string? decisionNo)
    {
        var e = new Dictionary<string, string>();
        if (!PayAdjustmentKind.All.Contains(kind)) e["kind"] = "Bạn chọn loại khoản.";
        if (amount is not > 0) e["amount"] = "Số tiền lớn hơn 0.";
        var r = reason?.Trim() ?? string.Empty;
        if (r.Length is < 5 or > 300) e["reason"] = "Lý do từ 5 đến 300 ký tự.";
        var d = decisionNo?.Trim() ?? string.Empty;
        if (kind == PayAdjustmentKind.Damage && d.Length == 0) e["decisionNo"] = "Bồi thường thiệt hại cần số quyết định xử lý bồi thường (BLLĐ Điều 129–130).";
        if (d.Length > 50) e["decisionNo"] = "Số quyết định tối đa 50 ký tự.";
        return e;
    }
}
