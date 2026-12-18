using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một bản hồ sơ lao động (dữ liệu tối thiểu để kiểm quy tắc). WeeklyRestDay theo ISO: 1 là thứ Hai, 7 là Chủ nhật.</summary>
/// Dependents, TaxCommitment dùng cho lương tạm tính (SPEC 3.26-02).
public sealed record ContractTerms(string ContractType, bool PartTime, string WageType, long BaseRate, decimal NormalDailyHours, int? WeeklyRestDay,
    DateTime StartDate, DateTime? EndDate, DateTime EffectiveFrom, int Dependents = 0, bool TaxCommitment = false);

/// <summary>Lương tối thiểu của một vùng từ một ngày hiệu lực.</summary>
public sealed record MinimumWageRate(string Region, DateTime EffectiveFrom, long Monthly, long Hourly);

/// <summary>Bản hồ sơ đang lập (dữ liệu gửi từ form).</summary>
public sealed record ContractInput(string? ContractType, bool PartTime, string? WageType, long? BaseRate, decimal? NormalDailyHours, int? WeeklyRestDay,
    DateTime? StartDate, DateTime? EndDate, DateTime? EffectiveFrom, string? Note, int? Dependents = 0, bool TaxCommitment = false);

/// <summary>
/// Hồ sơ lao động và lương tối thiểu (SPEC 3.18-01..06). Logic thuần, có unit test.
/// Hồ sơ là các bản có ngày hiệu lực; bản áp dụng cho một ngày là bản có ngày hiệu lực lớn nhất không sau ngày đó.
/// </summary>
public static class EmploymentRules
{
    public const int MaxProbationDays = 60;
    public const int ShortTermMonths = 3;
    public const int ExpiringSoonDays = 30;
    public const int MaxNoteLength = 300;
    public const int MaxDependents = 10;

    /// <summary>Thứ trong tuần theo ISO: 1 là thứ Hai, 7 là Chủ nhật.</summary>
    public static int IsoDay(DateTime date) => ((int)date.DayOfWeek + 6) % 7 + 1;

    public static string RestDayLabel(int? isoDay) => isoDay switch
    {
        null => "Không cố định",
        7 => "Chủ nhật",
        int d when d is >= 1 and <= 6 => "Thứ " + new[] { "Hai", "Ba", "Tư", "Năm", "Sáu", "Bảy" }[d - 1],
        _ => "Không xác định",
    };

    /// <summary>Bản áp dụng tại ngày; rỗng nếu ngày trước mọi bản.</summary>
    public static ContractTerms? At(IEnumerable<ContractTerms> versions, DateTime date) =>
        versions.Where(v => v.EffectiveFrom.Date <= date.Date).MaxBy(v => v.EffectiveFrom);

    /// <summary>Bản dùng để xét một ngày làm việc: bản áp dụng, hoặc bản sớm nhất nếu ngày trước mọi bản (ngày vào làm vẫn đúng).</summary>
    public static ContractTerms? ForDay(IReadOnlyList<ContractTerms> versions, DateTime date) =>
        versions.Count == 0 ? null : At(versions, date) ?? versions.MinBy(v => v.EffectiveFrom);

    public static bool InTerm(ContractTerms t, DateTime date) => date.Date >= t.StartDate.Date && (t.EndDate == null || date.Date <= t.EndDate.Value.Date);

    public static MinimumWageRate? MinimumAt(IEnumerable<MinimumWageRate> rates, string region, DateTime date) =>
        rates.Where(r => r.Region == region && r.EffectiveFrom.Date <= date.Date).MaxBy(r => r.EffectiveFrom);

    /// <summary>Đơn giá có thấp hơn mức tối thiểu không: lương giờ so với mức giờ, lương tháng so với mức tháng.</summary>
    public static bool BelowMinimum(string wageType, long baseRate, MinimumWageRate rate) =>
        baseRate < (wageType == WageType.Hourly ? rate.Hourly : rate.Monthly);

    public static string MinimumText(string wageType, MinimumWageRate rate) =>
        wageType == WageType.Hourly ? $"{Fmt.Money(rate.Hourly)}/giờ" : $"{Fmt.Money(rate.Monthly)}/tháng";

    /// <summary>
    /// Lỗi theo ô khi lưu một bản hồ sơ (SPEC 3.18-02, 3.18-03). otherDates là ngày hiệu lực của các bản khác;
    /// minimum là mức lương tối thiểu của vùng tại ngày hiệu lực (rỗng nếu chưa nhập mức nào thì không kiểm).
    /// </summary>
    public static Dictionary<string, string> Validate(ContractInput x, IReadOnlyCollection<DateTime> otherDates, DateTime today, MinimumWageRate? minimum)
    {
        var e = new Dictionary<string, string>();
        if (!ContractType.All.Contains(x.ContractType)) e["contractType"] = "Bạn chọn loại hợp đồng.";
        if (!WageType.All.Contains(x.WageType)) e["wageType"] = "Bạn chọn hình thức lương.";
        else if (x.PartTime && x.WageType != WageType.Hourly) e["wageType"] = "Người làm không trọn thời gian hưởng lương theo giờ.";
        if (x.BaseRate is not > 0) e["baseRate"] = "Bạn nhập đơn giá lớn hơn 0.";
        if (x.NormalDailyHours is not decimal h || h < 1 || h > 8 || h * 2 != Math.Floor(h * 2)) e["normalDailyHours"] = "Giờ làm bình thường mỗi ngày từ 1 đến 8, bước 0,5 giờ.";
        if (x.WeeklyRestDay is int d && d is < 1 or > 7) e["weeklyRestDay"] = "Bạn chọn ngày nghỉ hằng tuần.";
        if (x.StartDate == null) e["startDate"] = "Bạn nhập ngày vào làm.";
        if ((x.Note?.Trim().Length ?? 0) > MaxNoteLength) e["note"] = $"Ghi chú tối đa {MaxNoteLength} ký tự.";
        // Lương tạm tính (SPEC 3.26-02)
        if (x.Dependents is not int dep || dep < 0 || dep > MaxDependents) e["dependents"] = $"Số người phụ thuộc từ 0 đến {MaxDependents}.";
        if (x.TaxCommitment && x.ContractType is not (ContractType.ShortTerm or ContractType.Probation))
            e["taxCommitment"] = "Cam kết thu nhập chưa đến mức chịu thuế chỉ dùng cho hợp đồng dưới 3 tháng hoặc thử việc.";

        if (x.EffectiveFrom is not DateTime eff) e["effectiveFrom"] = "Bạn nhập ngày hiệu lực.";
        else if (otherDates.Any(o => o.Date == eff.Date)) e["effectiveFrom"] = "Đã có bản hồ sơ hiệu lực từ ngày này.";
        else if (otherDates.Count > 0 && eff.Date < today.Date) e["effectiveFrom"] = "Ngày hiệu lực không trước hôm nay; bản đã áp dụng không sửa được.";
        else if (x.EndDate is DateTime end0 && eff.Date > end0.Date) e["effectiveFrom"] = "Ngày hiệu lực sau ngày hết hạn hợp đồng.";

        if (x.StartDate is DateTime start && ContractType.All.Contains(x.ContractType))
        {
            if (x.ContractType == ContractType.Indefinite)
            {
                if (x.EndDate != null) e["endDate"] = "Hợp đồng không xác định thời hạn không có ngày hết hạn.";
            }
            else if (x.EndDate is not DateTime end) e["endDate"] = "Bạn nhập ngày hết hạn hợp đồng.";
            else if (end.Date <= start.Date) e["endDate"] = "Ngày hết hạn phải sau ngày vào làm.";
            else if (x.ContractType == ContractType.ShortTerm && end.Date >= start.Date.AddMonths(ShortTermMonths)) e["endDate"] = "Hợp đồng dưới 3 tháng phải kết thúc trước 3 tháng kể từ ngày vào làm.";
            else if (x.ContractType == ContractType.Probation && (end.Date - start.Date).Days + 1 > MaxProbationDays) e["endDate"] = $"Thử việc tối đa {MaxProbationDays} ngày (BLLĐ Điều 25).";
        }

        if (!e.ContainsKey("baseRate") && !e.ContainsKey("wageType") && minimum != null && BelowMinimum(x.WageType!, x.BaseRate!.Value, minimum))
            e["baseRate"] = $"Đơn giá thấp hơn lương tối thiểu vùng {minimum.Region} ({MinimumText(x.WageType!, minimum)} từ {Fmt.Date(minimum.EffectiveFrom)}, BLLĐ Điều 90).";
        return e;
    }

    /// <summary>Lỗi theo ô khi thêm một mức lương tối thiểu (SPEC 3.18-04): ngày hiệu lực không trước hôm nay, không trùng mức khác của vùng.</summary>
    public static Dictionary<string, string> ValidateMinimum(string? region, DateTime? effectiveFrom, long? monthly, long? hourly, string? note,
        IReadOnlyList<MinimumWageRate> existing, DateTime today)
    {
        var e = new Dictionary<string, string>();
        if (!WageRegion.All.Contains(region)) e["region"] = "Bạn chọn vùng.";
        if (effectiveFrom is not DateTime eff) e["effectiveFrom"] = "Bạn nhập ngày hiệu lực.";
        else if (eff.Date < today.Date) e["effectiveFrom"] = "Ngày hiệu lực không trước hôm nay; mức đã áp dụng không sửa được.";
        else if (existing.Any(r => r.Region == region && r.EffectiveFrom.Date == eff.Date)) e["effectiveFrom"] = "Vùng này đã có mức hiệu lực từ ngày này.";
        if (monthly is not > 0) e["monthlyAmount"] = "Bạn nhập mức lương tháng lớn hơn 0.";
        if (hourly is not > 0) e["hourlyAmount"] = "Bạn nhập mức lương giờ lớn hơn 0.";
        else if (monthly is > 0 && hourly > monthly) e["hourlyAmount"] = "Mức giờ không lớn hơn mức tháng.";
        if ((note?.Trim().Length ?? 0) > 200) e["note"] = "Căn cứ tối đa 200 ký tự.";
        return e;
    }

    /// <summary>Cảnh báo của một nhân viên ở danh sách hồ sơ (SPEC 3.18-05).</summary>
    public static List<string> Alerts(IReadOnlyList<ContractTerms> versions, IReadOnlyList<MinimumWageRate> rates, string region, DateTime today)
    {
        var a = new List<string>();
        var current = ForDay(versions, today);
        if (current == null)
        {
            a.Add("Chưa có hồ sơ lao động");
            return a;
        }
        if (current.EndDate is DateTime end)
        {
            int left = (end.Date - today.Date).Days;
            if (left < 0) a.Add($"Hợp đồng đã hết hạn ngày {Fmt.Date(end)}");
            else if (left <= ExpiringSoonDays) a.Add($"Hợp đồng hết hạn ngày {Fmt.Date(end)}, còn {left} ngày");
        }
        foreach (var rate in rates.Where(r => r.Region == region && r.EffectiveFrom.Date > today.Date).OrderBy(r => r.EffectiveFrom))
        {
            var t = At(versions, rate.EffectiveFrom) ?? current;
            if (InTerm(t, rate.EffectiveFrom) && BelowMinimum(t.WageType, t.BaseRate, rate))
                a.Add($"Đơn giá thấp hơn lương tối thiểu từ {Fmt.Date(rate.EffectiveFrom)} ({MinimumText(t.WageType, rate)})");
        }
        return a;
    }
}
