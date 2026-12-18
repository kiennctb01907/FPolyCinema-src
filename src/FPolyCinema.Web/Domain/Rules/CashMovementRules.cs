using System.Text.RegularExpressions;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một phiếu thu chi tiền mặt do thu ngân nhập.</summary>
public sealed record CashMovementInput(string? Type, long? Amount, string? Reason, string? SealCode);

/// <summary>
/// Rút tiền về két (SAFE_DROP), bổ sung tiền lẻ từ két (PAID_IN), chi tiền từ ngăn kéo (PAID_OUT) trong ca (SPEC 3.16-01..05).
/// Logic thuần, có unit test. Không so số tiền với số hệ thống tính, vì báo "vượt quá số đang có" sẽ làm lộ số cần có và đóng ca không còn mù.
/// </summary>
public static partial class CashMovementRules
{
    public const long MaxAmount = 200_000_000;

    [GeneratedRegex("^[A-Z0-9-]{3,30}$")]
    private static partial Regex SealPattern();

    public static string? NormalizeSeal(string? seal) => string.IsNullOrWhiteSpace(seal) ? null : seal.Trim().ToUpperInvariant();

    /// <summary>Lỗi theo ô (rỗng khi hợp lệ). Rút tiền về két cần mã niêm phong của túi tiền.</summary>
    public static Dictionary<string, string> Validate(CashMovementInput x)
    {
        var e = new Dictionary<string, string>();
        if (!CashMovementType.All.Contains(x.Type)) e["type"] = "Bạn chọn loại phiếu.";
        if (x.Amount is not > 0 || x.Amount > MaxAmount) e["amount"] = $"Số tiền phải lớn hơn 0 và không quá {Fmt.Money(MaxAmount)}.";
        var reason = (x.Reason ?? string.Empty).Trim();
        if (reason.Length < 5) e["reason"] = "Bạn ghi lý do (ít nhất 5 ký tự).";
        else if (reason.Length > 300) e["reason"] = "Lý do tối đa 300 ký tự.";
        if (x.Type == CashMovementType.SafeDrop && !SealPattern().IsMatch(NormalizeSeal(x.SealCode) ?? string.Empty))
            e["sealCode"] = "Bạn nhập mã niêm phong của túi tiền: 3–30 ký tự gồm chữ, số và gạch ngang.";
        return e;
    }

    /// <summary>Két đang giữ quá hạn mức nên cần rút bớt. Chỉ báo cho quản lý, không kèm số tiền.</summary>
    public static bool NeedsDrop(long cashInDrawer, CinemaRules rules) => cashInDrawer > rules.CashDrawerLimit;
}
