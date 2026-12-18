using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Tình trạng quà sinh nhật năm nay của một khách (UI C10-02): trạng thái, voucher đã nhận, giá trị theo hạng hiện tại.</summary>
public sealed record BirthdayStatus(BirthdayGiftState State, Voucher? Voucher, long Amount, int? BirthMonth);

/// <summary>
/// Quà sinh nhật (SPEC 3.22-09..11, UC62): dịch vụ nền gọi IssueDue để tặng mỗi khách một voucher BIRTHDAY mỗi năm trong tháng sinh nhật,
/// giá trị theo hạng; ghi BirthdayGifts cùng transaction với voucher và thông báo; email gửi sau khi commit.
/// </summary>
public class BirthdayGiftService
{
    private readonly IClock _clock;
    private readonly CinemaRules _rules;
    private readonly IEmailSender _email;
    private readonly ILogger<BirthdayGiftService> _logger;

    public BirthdayGiftService(IClock clock, CinemaRules rules, IEmailSender email, ILogger<BirthdayGiftService> logger)
    {
        _clock = clock;
        _rules = rules;
        _email = email;
        _logger = logger;
    }

    /// <summary>Tặng quà cho mọi khách đến lượt; trả số quà đã tặng ở lượt này.</summary>
    public int IssueDue()
    {
        var now = _clock.Now;
        int issued = 0;
        foreach (var c in BirthdayGiftDAL.DueCustomers(now.Month, now.Year))
            if (Issue(c.UserId, now) is { } gift) { issued++; Mail(c, gift.Voucher); }
        return issued;
    }

    /// <summary>
    /// Tặng quà cho một khách nếu đủ điều kiện tại now (đọc lại người dùng và khóa dòng quà của năm trong transaction để hai lượt quét không cùng tặng).
    /// Trả voucher đã tạo, hoặc null nếu không đủ điều kiện hoặc đã nhận.
    /// </summary>
    public (BirthdayGift Gift, Voucher Voucher)? Issue(int userId, DateTime now) => DBUtil.InTransaction((conn, tx) =>
    {
        var u = UserDAL.GetById(userId, conn, tx);
        if (u == null || u.Role != Roles.Customer) return ((BirthdayGift, Voucher)?)null;
        var received = BirthdayGiftDAL.Find(userId, now.Year, conn, tx) != null;
        if (!BirthdayRules.IsDue(u.BirthDate, u.Active, received, now)) return null;
        var amount = BirthdayRules.Amount(_rules.BirthdayVoucherAmount, u.Tier);
        if (amount <= 0) return null;
        var voucher = new Voucher
        {
            Code = CodeGenerator.BirthdayVoucherCode(), Type = VoucherType.Amount, Value = amount, MinBillAmount = 0,
            ValidFrom = now, ValidUntil = BirthdayRules.ValidUntil(now, _rules.BirthdayVoucherMinValidDays),
            UsageLimit = 1, UsedCount = 0, OwnerUserId = u.Id, Source = VoucherSource.Birthday, Active = true,
        };
        VoucherDAL.Insert(voucher, conn, tx);
        var gift = new BirthdayGift { UserId = u.Id, Year = now.Year, VoucherId = voucher.Id, Tier = u.Tier, IssuedAt = now };
        BirthdayGiftDAL.Insert(gift, conn, tx);
        NotificationDAL.Insert(new Notification
        {
            UserId = u.Id, Title = "Chúc mừng sinh nhật! Bạn có quà từ FPoly Cinema",
            Body = $"Tặng bạn voucher {voucher.Code} giảm {Fmt.Money(amount)} cho đơn đặt vé hoặc bắp nước, dùng đến {Fmt.DateTime(voucher.ValidUntil)}.",
            Link = "/account?tab=voucher", CreatedAt = now,
        }, conn, tx);
        return (gift, voucher);
    });

    /// <summary>Email chúc mừng gửi sau khi commit; lỗi gửi chỉ ghi log (SPEC 3.22-10).</summary>
    private void Mail(BirthdayCandidate c, Voucher v)
    {
        try
        {
            _email.Send(c.Email, "Chúc mừng sinh nhật – quà tặng từ FPoly Cinema",
                $"Xin chào {c.FullName},\n\nFPoly Cinema chúc bạn sinh nhật vui vẻ! Tặng bạn voucher {v.Code} giảm {Fmt.Money(v.Value)}, " +
                $"dùng một lần cho đơn đặt vé hoặc bắp nước, không yêu cầu giá trị tối thiểu, hạn dùng đến {Fmt.DateTime(v.ValidUntil)}.\n" +
                "Voucher đã có trong mục Voucher của tài khoản: /account?tab=voucher\n\n" +
                "Mỗi hóa đơn dùng một voucher, không cộng dồn, không quy đổi thành tiền mặt. FPoly Cinema");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không gửi được email quà sinh nhật cho người dùng {UserId}.", c.UserId);
        }
    }

    /// <summary>Tình trạng quà năm nay của khách (UI C10-02): đã nhận kèm voucher, sắp tới, đang chờ, đã qua, chưa có ngày sinh.</summary>
    public BirthdayStatus StatusOf(User u)
    {
        var now = _clock.Now;
        var gift = BirthdayGiftDAL.Find(u.Id, now.Year);
        var voucher = gift == null ? null : VoucherDAL.GetById(gift.VoucherId);
        return new BirthdayStatus(BirthdayRules.State(u.BirthDate, gift != null, now), voucher, BirthdayRules.Amount(_rules.BirthdayVoucherAmount, u.Tier), u.BirthDate?.Month);
    }
}
