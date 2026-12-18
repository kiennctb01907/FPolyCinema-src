using System.Security.Cryptography;
using System.Text.RegularExpressions;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Dữ liệu form voucher (UI A11) trước khi kiểm.</summary>
public sealed record VoucherInputData(string? Code, string? Type, long? Value, long? MinBillAmount, DateTime? ValidFrom, DateTime? ValidUntil, int? UsageLimit);

/// <summary>
/// Quy tắc thuần quản lý voucher khuyến mãi (SPEC 3.15-01..04). Tham khảo thể lệ voucher của các rạp và đối tác: một mã mỗi hóa đơn,
/// không cộng dồn, không quy đổi tiền mặt; voucher đã có người dùng thì không đổi điều kiện ưu đãi để quyền lợi của khách đã dùng không thay đổi.
/// </summary>
public static partial class VoucherAdminRules
{
    public const string StatusUsable = "usable", StatusUpcoming = "upcoming", StatusExpired = "expired", StatusUsedUp = "usedup", StatusInactive = "inactive";
    public static readonly string[] Statuses = { StatusUsable, StatusUpcoming, StatusExpired, StatusUsedUp, StatusInactive };
    public const long MinAmountValue = 1_000;

    /// <summary>Câu thể lệ chung hiện ở form và phần Ưu đãi trang chủ (SPEC 3.15-03).</summary>
    public static readonly string[] CommonTerms =
    {
        "Mỗi hóa đơn dùng một voucher, không cộng dồn với voucher khác.",
        "Voucher không quy đổi thành tiền mặt.",
        "Giá trị voucher lớn hơn hóa đơn thì không trả lại phần chênh.",
    };

    [GeneratedRegex("^[A-Z0-9-]{4,30}$")]
    private static partial Regex CodePattern();

    /// <summary>Tình trạng của voucher tại thời điểm now (thứ tự ưu tiên: đã tắt, hết lượt, hết hạn, chưa tới ngày, dùng được).</summary>
    public static string Status(Voucher v, DateTime now) =>
        !v.Active ? StatusInactive
        : v.UsedCount >= v.UsageLimit ? StatusUsedUp
        : v.ValidUntil <= now ? StatusExpired
        : v.ValidFrom > now ? StatusUpcoming
        : StatusUsable;

    /// <summary>Mã viết hoa, bỏ khoảng trắng hai đầu.</summary>
    public static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToUpperInvariant();

    public static bool IsCodeWellFormed(string code) => CodePattern().IsMatch(code);

    /// <summary>Điều kiện ưu đãi (loại, giá trị, đơn tối thiểu, ngày bắt đầu) bị khóa khi voucher đã có lượt dùng hoặc không phải PROMO.</summary>
    public static bool TermsLocked(Voucher v) => v.UsedCount > 0 || v.Source != VoucherSource.Promo;

    /// <summary>Voucher COMPENSATION và CORPORATE sinh tự động: chỉ xem và bật tắt.</summary>
    public static bool Editable(Voucher v) => v.Source == VoucherSource.Promo;

    /// <summary>Voucher quà sinh nhật chỉ xem và bật tắt, không có nút xóa (SPEC 3.22-12, UI A11-04).</summary>
    public static bool Deletable(Voucher v) => v.Source != VoucherSource.Birthday;

    /// <summary>Kiểm form; existing là voucher đang sửa (null khi tạo mới). Trả lỗi theo tên ô, rỗng là hợp lệ.</summary>
    public static Dictionary<string, string> Validate(VoucherInputData input, Voucher? existing)
    {
        var errors = new Dictionary<string, string>();
        if (existing == null)
        {
            var code = NormalizeCode(input.Code);
            if (code.Length == 0) errors["Code"] = "Bạn chưa nhập mã voucher.";
            else if (!IsCodeWellFormed(code)) errors["Code"] = "Mã gồm 4–30 ký tự: chữ in hoa không dấu, số hoặc dấu gạch ngang.";
        }
        if (input.Type is not (VoucherType.Amount or VoucherType.Percent)) errors["Type"] = "Bạn chọn loại ưu đãi.";
        else if (input.Value is not long value) errors["Value"] = "Bạn chưa nhập giá trị ưu đãi.";
        else if (input.Type == VoucherType.Percent && value is < 1 or > 100) errors["Value"] = "Giảm theo phần trăm từ 1 đến 100.";
        else if (input.Type == VoucherType.Amount && value < MinAmountValue) errors["Value"] = "Giảm theo số tiền ít nhất 1.000 ₫.";
        if (input.MinBillAmount is < 0) errors["MinBillAmount"] = "Giá trị đơn tối thiểu không được âm.";
        if (input.ValidFrom == null) errors["ValidFrom"] = "Bạn chọn ngày bắt đầu.";
        if (input.ValidUntil == null) errors["ValidUntil"] = "Bạn chọn ngày hết hạn.";
        else if (input.ValidFrom != null && input.ValidUntil <= input.ValidFrom) errors["ValidUntil"] = "Ngày hết hạn phải sau ngày bắt đầu.";
        if (input.UsageLimit is not int limit || limit < 1) errors["UsageLimit"] = "Số lượt dùng tối đa ít nhất là 1.";
        else if (existing != null && limit < existing.UsedCount) errors["UsageLimit"] = $"Voucher đã được dùng {existing.UsedCount} lượt nên số lượt tối đa không nhỏ hơn {existing.UsedCount}.";

        if (existing != null && TermsLocked(existing))
        {
            const string locked = "Voucher đã có lượt dùng nên không đổi được điều kiện ưu đãi; bạn chỉ đổi ngày hết hạn, số lượt hoặc tắt voucher.";
            if (input.Type != existing.Type) errors["Type"] = locked;
            if (input.Value != existing.Value) errors.TryAdd("Value", locked);
            if ((input.MinBillAmount ?? 0) != existing.MinBillAmount) errors["MinBillAmount"] = locked;
            if (input.ValidFrom != existing.ValidFrom) errors["ValidFrom"] = locked;
        }
        return errors;
    }

    /// <summary>Mã ngẫu nhiên "KM" + 6 ký tự dễ đọc (bỏ 0, O, 1, I, L).</summary>
    public static string RandomCode()
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        var chars = new char[6];
        for (int i = 0; i < chars.Length; i++) chars[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        return "KM" + new string(chars);
    }
}
