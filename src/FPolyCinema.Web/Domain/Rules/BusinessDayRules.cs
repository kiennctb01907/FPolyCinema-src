using FPolyCinema.Web.Entities.ReadModels;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Kỳ chốt sổ (SPEC 3.16-07, 3.16-08). Logic thuần, có unit test.
/// Ngày sổ bình thường chạy từ 06:00 tới 06:00 hôm sau (như ngày vận hành). Chốt trước 06:00 hôm sau thì kỳ dừng ở lúc chốt và phần còn lại
/// tự thuộc kỳ kế tiếp. Các kỳ luôn nối liền nhau nên không giao dịch nào bị sót hay bị tính hai lần.
/// </summary>
public static class BusinessDayRules
{
    public static DateTime DayStart(DateTime date) => date.Date + PricingCalculator.NightCutoff;

    /// <param name="previousClosedAt">Lúc chốt ngày liền trước, null nếu ngày đó chưa chốt.</param>
    /// <param name="closedAt">Lúc chốt chính ngày này, null nếu chưa chốt.</param>
    public static BusinessPeriod Period(DateTime date, DateTime? previousClosedAt, DateTime? closedAt)
    {
        DateTime start = DayStart(date), next = DayStart(date.Date.AddDays(1));
        return new BusinessPeriod(
            previousClosedAt is DateTime p && p < start ? p : start,
            closedAt is DateTime c && c < next ? c : next);
    }

    /// <summary>Ngày sổ mà một giao dịch hoặc ca bắt đầu lúc now sẽ thuộc về: ngày vận hành hiện tại, hoặc ngày kế tiếp nếu ngày đó đã chốt.</summary>
    public static DateTime CurrentDate(DateTime now, DateTime? lastClosedDate)
    {
        var today = PricingCalculator.OperatingDate(now).Date;
        return lastClosedDate is DateTime last && last.Date >= today ? today.AddDays(1) : today;
    }

    /// <summary>Lý do không chốt được ngày này theo thứ tự ngày (null khi được): chưa tới ngày, đã chốt, hoặc bỏ cách ngày.</summary>
    public static string? CannotCloseReason(DateTime date, DateTime now, DateTime? lastClosedDate)
    {
        if (date.Date > PricingCalculator.OperatingDate(now).Date) return "Chưa tới ngày này nên chưa chốt được.";
        if (lastClosedDate is not DateTime last) return null;
        if (date.Date <= last.Date) return "Ngày này đã chốt hoặc nằm trước ngày đã chốt gần nhất. Nếu có sai lệch, bạn lập điều chỉnh ở ngày đã chốt.";
        var next = last.Date.AddDays(1);
        return date.Date == next ? null : $"Cần chốt lần lượt từng ngày. Bạn chốt ngày {next:dd/MM/yyyy} trước.";
    }
}
