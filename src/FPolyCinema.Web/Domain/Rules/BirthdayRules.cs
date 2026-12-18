using FPolyCinema.Web.Domain.Constants;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Tình trạng quà sinh nhật năm nay của một khách (UI C10-02).</summary>
public enum BirthdayGiftState { NoBirthDate, Received, Upcoming, Pending, Missed }

/// <summary>
/// Quy tắc quà sinh nhật (SPEC 3.22-09, 3.22-11, 3.22-15): đến tháng sinh nhật chưa, giá trị theo hạng, hạn dùng, tình trạng năm nay.
/// Mọi mốc theo giờ Việt Nam (IClock). Logic thuần, có unit test.
/// </summary>
public static class BirthdayRules
{
    /// <summary>Tháng hiện tại là tháng sinh nhật (so tháng, không so ngày; 29/02 vẫn là tháng 2).</summary>
    public static bool IsBirthMonth(DateTime birthDate, DateTime now) => birthDate.Month == now.Month;

    /// <summary>Có được tặng lúc này không: khách đang hoạt động, có ngày sinh, đang ở tháng sinh nhật, chưa nhận quà của năm nay.</summary>
    public static bool IsDue(DateTime? birthDate, bool active, bool receivedThisYear, DateTime now) =>
        active && birthDate is DateTime bd && IsBirthMonth(bd, now) && !receivedThisYear;

    /// <summary>Giá trị voucher theo hạng; hạng không có trong cấu hình thì dùng mức của MEMBER (0 nếu cũng không có).</summary>
    public static long Amount(IReadOnlyDictionary<string, long> byTier, string? tier) =>
        tier != null && byTier.TryGetValue(tier, out var v) ? v
        : byTier.TryGetValue(LoyaltyTier.Member, out var m) ? m : 0;

    /// <summary>Hết hạn: cuối ngày cuối của tháng tặng (23:59:59), nhưng không sớm hơn lúc tặng cộng minValidDays ngày.</summary>
    public static DateTime ValidUntil(DateTime issuedAt, int minValidDays)
    {
        var monthEnd = new DateTime(issuedAt.Year, issuedAt.Month, 1).AddMonths(1).AddSeconds(-1);
        var minEnd = issuedAt.AddDays(Math.Max(0, minValidDays));
        return monthEnd >= minEnd ? monthEnd : minEnd;
    }

    /// <summary>
    /// Tình trạng năm nay: chưa có ngày sinh; đã nhận; tháng sinh nhật còn ở phía trước (Upcoming); đang ở tháng sinh nhật mà chưa nhận
    /// (Pending: dịch vụ nền sẽ tặng ở lượt kế tiếp); tháng sinh nhật đã qua mà chưa nhận (Missed: đợi năm sau).
    /// </summary>
    public static BirthdayGiftState State(DateTime? birthDate, bool receivedThisYear, DateTime now)
    {
        if (receivedThisYear) return BirthdayGiftState.Received;
        if (birthDate is not DateTime bd) return BirthdayGiftState.NoBirthDate;
        if (bd.Month == now.Month) return BirthdayGiftState.Pending;
        return bd.Month > now.Month ? BirthdayGiftState.Upcoming : BirthdayGiftState.Missed;
    }
}
