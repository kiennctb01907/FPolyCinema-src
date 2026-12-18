namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// So sánh chỉ số hôm nay với cùng giờ hôm qua (SPEC 3.15-12): so cùng khoảng 00:00 → giờ hiện tại để buổi sáng không bị coi là sụt giảm.
/// Hôm qua bằng 0 thì không tính được phần trăm (null).
/// </summary>
public static class KpiComparison
{
    /// <summary>Khoảng của "cùng giờ hôm qua": [đầu ngày hôm qua, now − 1 ngày).</summary>
    public static (DateTime From, DateTime ToExclusive) SameTimeYesterday(DateTime today, DateTime now) => (today.AddDays(-1), now.AddDays(-1));

    /// <summary>Phần trăm thay đổi làm tròn 1 chữ số thập phân; null khi hôm qua bằng 0.</summary>
    public static decimal? ChangePercent(long current, long previous) =>
        previous <= 0 ? null : Math.Round((current - previous) * 100m / previous, 1, MidpointRounding.AwayFromZero);
}
