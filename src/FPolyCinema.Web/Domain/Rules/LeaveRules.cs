using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một đơn nghỉ đã có (dữ liệu tối thiểu để kiểm quy tắc).</summary>
public sealed record LeaveSpan(int Id, string LeaveType, string Status, DateTime From, DateTime To, bool HalfDay, decimal Days);

/// <summary>Đơn nghỉ đang tạo hoặc đang duyệt.</summary>
public sealed record LeaveInput(string? LeaveType, DateTime? From, DateTime? To, bool HalfDay, string? Reason);

/// <summary>
/// Dữ liệu để xét một đơn: hôm nay, ngày lễ, các bản hồ sơ, ngày sinh, các đơn khác đang chờ hoặc đã duyệt của người đó,
/// các ngày đã có lượt chấm công trong khoảng, tổng điều chỉnh phép của năm.
/// </summary>
public sealed record LeaveContext(DateTime Today, IReadOnlySet<DateTime> Holidays, IReadOnlyList<ContractTerms> Contracts, DateTime? BirthDate,
    IReadOnlyList<LeaveSpan> Others, IReadOnlyCollection<DateTime> AttendanceDays, decimal Adjustments);

/// <summary>Kết quả xét: lỗi theo ô, lý do chặn, số ngày của đơn.</summary>
public sealed record LeaveCheck(Dictionary<string, string> Fields, List<string> Reasons, decimal Days)
{
    public bool Ok => Fields.Count == 0 && Reasons.Count == 0;
}

/// <summary>Số dư phép năm (SPEC 3.18-09). Available = Accrued + Adjusted − Approved − Pending.</summary>
public sealed record LeaveBalance(int Year, decimal FullYear, decimal Accrued, decimal Adjusted, decimal Approved, decimal Pending)
{
    public decimal Available => Accrued + Adjusted - Approved - Pending;
}

/// <summary>
/// Nghỉ phép theo BLLĐ 2019 Điều 113–115 và NĐ 145/2020 Điều 66 (SPEC 3.18-07..09). Logic thuần, có unit test.
/// Ngày tính theo ngày dương lịch; ngày lễ và ngày nghỉ hằng tuần không tính vào số ngày nghỉ.
/// </summary>
public static class LeaveRules
{
    public const int BaseAnnualDays = 12;
    public const int MinorAnnualDays = 14;
    public const int SeniorityYearsPerDay = 5;
    public const int SickBackDays = 30;
    public const int MaxReasonLength = 300;

    /// <summary>Loại nghỉ có lương do doanh nghiệp trả.</summary>
    public static bool IsPaid(string type) => type is LeaveType.Annual or LeaveType.Marriage or LeaveType.ChildMarriage or LeaveType.Bereavement;

    /// <summary>Số ngày tối đa theo luật; rỗng là không giới hạn ở mức loại.</summary>
    public static int? MaxDays(string type) => type switch
    {
        LeaveType.Marriage => 3,
        LeaveType.ChildMarriage => 1,
        LeaveType.Bereavement => 3,
        LeaveType.FamilyUnpaid => 1,
        _ => null,
    };

    /// <summary>Nghỉ theo Điều 115 khoản 1, 2 là quyền của người lao động: duyệt ngay khi tạo.</summary>
    public static bool AutoApproved(string type) => type is LeaveType.Marriage or LeaveType.ChildMarriage or LeaveType.Bereavement or LeaveType.FamilyUnpaid;

    /// <summary>Ghi chú của loại nghỉ ở form (UI P10-02): có lương hay không, số ngày tối đa, duyệt ngay hay chờ duyệt.</summary>
    /// <summary>Mô tả ngắn của loại nghỉ; byManager là quản lý ghi đơn thay (đơn duyệt ngay nên không nói tới bước duyệt).</summary>
    public static string Hint(string type, bool byManager = false)
    {
        var parts = new List<string> { type == LeaveType.Sick ? "không lương, BHXH chi trả nếu đủ điều kiện" : IsPaid(type) ? "có lương" : "không lương" };
        if (MaxDays(type) is int max) parts.Add($"tối đa {max} ngày");
        if (type == LeaveType.Annual) parts.Add("trừ số dư phép năm");
        if (!byManager) parts.Add(AutoApproved(type) ? "được duyệt ngay" : "chờ quản lý rạp duyệt");
        return string.Join(", ", parts);
    }

    public static IEnumerable<DateTime> Dates(DateTime from, DateTime to)
    {
        for (var d = from.Date; d <= to.Date; d = d.AddDays(1)) yield return d;
    }

    /// <summary>Ngày có tính vào đơn nghỉ không: không phải ngày lễ, không phải ngày nghỉ hằng tuần theo bản hồ sơ của ngày đó.</summary>
    public static bool Counts(DateTime day, IReadOnlySet<DateTime> holidays, IReadOnlyList<ContractTerms> contracts) =>
        !holidays.Contains(day.Date) && EmploymentRules.ForDay(contracts, day)?.WeeklyRestDay != EmploymentRules.IsoDay(day);

    /// <summary>Số ngày của một đơn (SPEC 3.18-08). Nửa ngày tính 0,5.</summary>
    public static decimal CountDays(DateTime from, DateTime to, bool halfDay, IReadOnlySet<DateTime> holidays, IReadOnlyList<ContractTerms> contracts)
    {
        int n = Dates(from, to).Count(d => Counts(d, holidays, contracts));
        return halfDay ? Math.Min(n, 1) * 0.5m : n;
    }

    /// <summary>Tháng có tính là tháng làm việc không: thời hạn hợp đồng phủ ít nhất một nửa số ngày của tháng (NĐ 145/2020 Điều 66).</summary>
    public static bool MonthCounts(int year, int month, IReadOnlyList<ContractTerms> contracts)
    {
        var first = new DateTime(year, month, 1);
        int days = DateTime.DaysInMonth(year, month);
        int covered = Enumerable.Range(0, days).Count(i => contracts.Any(c => EmploymentRules.InTerm(c, first.AddDays(i))));
        return covered * 2 >= days;
    }

    /// <summary>Ngày vào làm để tính thâm niên: ngày vào làm sớm nhất trong các bản.</summary>
    public static DateTime? JoinDate(IReadOnlyList<ContractTerms> contracts) => contracts.Count == 0 ? null : contracts.Min(c => c.StartDate.Date);

    /// <summary>
    /// Phép năm tích lũy từ tháng 1 tới hết tháng untilMonth của năm (SPEC 3.18-09): (mức gốc + thâm niên) × số tháng làm việc / 12,
    /// làm tròn đến hàng đơn vị, phần lẻ từ 0,5 làm tròn lên. untilMonth = 12 là cả năm.
    /// </summary>
    public static decimal Entitlement(int year, int untilMonth, DateTime? birthDate, IReadOnlyList<ContractTerms> contracts)
    {
        if (contracts.Count == 0 || untilMonth < 1) return 0;
        var join = JoinDate(contracts)!.Value;
        var jan1 = new DateTime(year, 1, 1);
        var refDate = join > jan1 ? join : jan1;
        int baseDays = birthDate is DateTime b && WorkShiftRules.AgeAt(b, refDate) < WorkShiftRules.MinorAge ? MinorAnnualDays : BaseAnnualDays;
        int years = jan1 > join ? WorkShiftRules.AgeAt(join, jan1) : 0;
        int total = baseDays + years / SeniorityYearsPerDay;
        int months = Enumerable.Range(1, Math.Min(untilMonth, 12)).Count(m => MonthCounts(year, m, contracts));
        return Math.Floor(total * months / 12m + 0.5m);
    }

    /// <summary>Số dư phép năm tính đến hết tháng asOfMonth (0 là chưa tích lũy tháng nào). spans là các đơn phép năm của năm đó.</summary>
    public static LeaveBalance Balance(int year, int asOfMonth, DateTime? birthDate, IReadOnlyList<ContractTerms> contracts, decimal adjustments, IEnumerable<LeaveSpan> spans)
    {
        var annual = spans.Where(s => s.LeaveType == LeaveType.Annual && s.From.Year == year).ToList();
        return new LeaveBalance(year, Entitlement(year, 12, birthDate, contracts), Entitlement(year, asOfMonth, birthDate, contracts), adjustments,
            annual.Where(s => s.Status == LeaveStatus.Approved).Sum(s => s.Days), annual.Where(s => s.Status == LeaveStatus.Pending).Sum(s => s.Days));
    }

    /// <summary>Tháng tích lũy dùng để hiển thị số dư của một năm tại hôm nay.</summary>
    public static int AsOfMonth(int year, DateTime today) => year < today.Year ? 12 : year > today.Year ? 0 : today.Month;

    /// <summary>Hai khoảng ngày có giao nhau.</summary>
    public static bool Overlaps(DateTime aFrom, DateTime aTo, DateTime bFrom, DateTime bTo) => aFrom.Date <= bTo.Date && bFrom.Date <= aTo.Date;

    /// <summary>Xét một đơn khi tạo hoặc khi duyệt (SPEC 3.18-08, 3.18-09, 3.18-11). ctx.Others không gồm chính đơn này.</summary>
    public static LeaveCheck Validate(LeaveInput x, LeaveContext ctx)
    {
        var f = new Dictionary<string, string>();
        var r = new List<string>();
        if (!LeaveType.All.Contains(x.LeaveType)) f["leaveType"] = "Bạn chọn loại nghỉ.";
        if (x.From == null) f["fromDate"] = "Bạn nhập ngày bắt đầu nghỉ.";
        if (x.To == null) f["toDate"] = "Bạn nhập ngày kết thúc nghỉ.";
        else if (x.From != null && x.To.Value.Date < x.From.Value.Date) f["toDate"] = "Ngày kết thúc không trước ngày bắt đầu.";
        if (x.HalfDay && x.From != null && x.To != null && x.From.Value.Date != x.To.Value.Date) f["halfDay"] = "Nghỉ nửa ngày chỉ chọn một ngày.";
        if ((x.Reason?.Trim().Length ?? 0) > MaxReasonLength) f["reason"] = $"Lý do tối đa {MaxReasonLength} ký tự.";
        if (f.Count > 0) return new LeaveCheck(f, r, 0);

        string type = x.LeaveType!;
        DateTime from = x.From!.Value.Date, to = x.To!.Value.Date;
        decimal days = CountDays(from, to, x.HalfDay, ctx.Holidays, ctx.Contracts);
        string label = StatusDisplay.Of(StatusDisplay.LeaveTypes, type).Label;

        if (days == 0) r.Add("Khoảng đã chọn chỉ gồm ngày lễ hoặc ngày nghỉ hằng tuần nên không cần xin nghỉ.");
        if (MaxDays(type) is int max && days > max) r.Add($"Nghỉ \"{label}\" tối đa {max} ngày (BLLĐ Điều 115).");
        if (type == LeaveType.Annual && from.Year != to.Year) r.Add("Đơn phép năm phải nằm trong một năm; bạn tách thành hai đơn.");
        var today = ctx.Today.Date;
        if (type == LeaveType.Sick)
        {
            if (from < today.AddDays(-SickBackDays)) r.Add($"Nghỉ ốm chỉ ghi lại được tối đa {SickBackDays} ngày trước hôm nay.");
        }
        else if (from < today) r.Add("Không xin nghỉ cho ngày đã qua; ngày đã qua chỉ ghi được nghỉ ốm.");

        foreach (var o in ctx.Others.Where(o => o.Status is LeaveStatus.Pending or LeaveStatus.Approved && Overlaps(from, to, o.From, o.To)))
            r.Add($"Trùng đơn \"{StatusDisplay.Of(StatusDisplay.LeaveTypes, o.LeaveType).Label}\" {Fmt.Date(o.From)} – {Fmt.Date(o.To)} đang {StatusDisplay.Of(StatusDisplay.LeaveStatuses, o.Status).Label.ToLowerInvariant()}.");
        var worked = ctx.AttendanceDays.Where(d => d.Date >= from && d.Date <= to).Select(d => d.Date).Distinct().OrderBy(d => d).ToList();
        if (worked.Count > 0) r.Add("Đã có lượt chấm công ngày " + string.Join(", ", worked.Select(Fmt.Date)) + ".");

        if (ctx.Contracts.Count > 0)
        {
            var outside = Dates(from, to).Where(d => !EmploymentRules.InTerm(EmploymentRules.ForDay(ctx.Contracts, d)!, d)).ToList();
            if (outside.Count > 0) r.Add($"Ngày {Fmt.Date(outside[0])} nằm ngoài thời hạn hợp đồng.");
        }
        if (type == LeaveType.Annual)
        {
            if (ctx.Contracts.Count == 0) r.Add("Chưa có hồ sơ lao động nên chưa có phép năm.");
            else if (from.Year == to.Year)
            {
                var b = Balance(from.Year, from.Month, ctx.BirthDate, ctx.Contracts, ctx.Adjustments, ctx.Others);
                if (days > b.Available) r.Add($"Phép năm dùng được tới tháng {from.Month:00}/{from.Year} còn {Fmt.Decimal(b.Available)} ngày, đơn cần {Fmt.Decimal(days)} ngày.");
            }
        }
        return new LeaveCheck(f, r, days);
    }

    /// <summary>Người xin hủy được đơn đang chờ, hoặc đơn đã duyệt chưa tới ngày bắt đầu (SPEC 3.18-16).</summary>
    public static bool CanCancelBySelf(string status, DateTime from, DateTime today) =>
        status == LeaveStatus.Pending || (status == LeaveStatus.Approved && from.Date > today.Date);

    /// <summary>Quản lý rạp hủy được đơn đã duyệt chưa tới ngày bắt đầu (SPEC 3.18-16).</summary>
    public static bool CanCancelByManager(string status, DateTime from, DateTime today) => status == LeaveStatus.Approved && from.Date > today.Date;

    /// <summary>Lỗi của lý do từ chối hoặc hủy: 5–300 ký tự; rỗng là hợp lệ.</summary>
    public static string? NoteError(string? note)
    {
        int n = (note ?? string.Empty).Trim().Length;
        return n is < 5 or > MaxReasonLength ? "Bạn ghi lý do (5–300 ký tự)." : null;
    }

    /// <summary>Số ngày của một đơn rơi vào khoảng [from, to] (để cộng theo tháng ở bảng công).</summary>
    public static decimal DaysWithin(LeaveSpan s, DateTime from, DateTime to, IReadOnlySet<DateTime> holidays, IReadOnlyList<ContractTerms> contracts)
    {
        var a = s.From.Date > from.Date ? s.From.Date : from.Date;
        var b = s.To.Date < to.Date ? s.To.Date : to.Date;
        return b < a ? 0 : CountDays(a, b, s.HalfDay, holidays, contracts);
    }

    /// <summary>Lỗi theo ô của một lần điều chỉnh phép (SPEC 3.18-10).</summary>
    public static Dictionary<string, string> ValidateAdjust(int? year, decimal? days, string? reason, DateTime today)
    {
        var e = new Dictionary<string, string>();
        if (year is not int y || y < today.Year - 1 || y > today.Year + 1) e["year"] = "Bạn chọn năm trước, năm nay hoặc năm sau.";
        if (days is not decimal d || d == 0 || d * 2 != Math.Floor(d * 2) || Math.Abs(d) > 30) e["days"] = "Số ngày khác 0, bội số của 0,5, tối đa 30 ngày.";
        var r = (reason ?? string.Empty).Trim();
        if (r.Length is < 5 or > MaxReasonLength) e["reason"] = "Bạn ghi lý do (5–300 ký tự).";
        return e;
    }
}
