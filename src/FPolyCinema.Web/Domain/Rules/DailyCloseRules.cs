using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities.ReadModels;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Đối soát và chốt sổ ngày (SPEC 3.16-09..13). Logic thuần, có unit test.
/// Tiền mặt phải về két trung tâm tính theo hai cách độc lập:
/// - theo tiền thật: tiền đã rút giữa ca + tiền đếm cuối ca − tiền đầu ca − tiền lẻ bổ sung từ két;
/// - theo bán hàng: tiền mặt thu − hoàn − chi trong ca + chênh lệch các ca.
/// Hai số phải bằng nhau; lệch nghĩa là có khoản tiền ghi vào ca sau khi ca đã đóng.
/// </summary>
public static class DailyCloseRules
{
    public const int MinNoteLength = 5;
    public const long MaxAbsAmount = 100_000_000_000;

    /// <summary>Tiền mặt phải bàn giao về két, tính từ tiền đếm được.</summary>
    public static long HandoverCash(DayFigures f) => f.SafeDrops + f.Counted - f.OpeningFloats - f.PaidIn + f.CashWithoutShift;

    /// <summary>Tiền mặt phải bàn giao về két, tính từ bán hàng.</summary>
    public static long HandoverFromSales(DayFigures f) => f.Of(PaymentMethod.Cash).Net - f.PaidOut + f.Discrepancies;

    /// <summary>Phần lệch giữa hai cách tính tiền mặt; khác 0 là dữ liệu ca cần kiểm tra.</summary>
    public static long CashLedgerGap(DayFigures f) => HandoverCash(f) - HandoverFromSales(f);

    /// <summary>Số phải có của một phương thức: tiền mặt theo HandoverCash, còn lại theo thu trừ hoàn.</summary>
    public static long Expected(DayFigures f, string method) => method == PaymentMethod.Cash ? HandoverCash(f) : f.Of(method).Net;

    /// <summary>Dấu vân tay số liệu: số trên màn hình người dùng đã xem phải còn đúng lúc chốt.</summary>
    public static string Fingerprint(DayFigures f) => string.Join("|", new[] { f.ShiftCount, f.OpeningFloats, f.Counted, f.PaidIn, f.PaidOut, f.SafeDrops, f.CashWithoutShift, f.WalletLedger }
        .Concat(PaymentMethod.All.SelectMany(m => { var x = f.Of(m); return new[] { x.InCount, x.InAmount, x.RefundCount, x.RefundAmount }; })));

    /// <summary>Lỗi theo ô khi chốt ngày: thiếu số thực nhận; có chênh lệch thì bắt buộc ghi chú.</summary>
    public static Dictionary<string, string> ValidateClose(DayFigures f, long? actualCash, long? actualTransfer, string? note)
    {
        var e = new Dictionary<string, string>();
        if (actualCash is not long cash || Math.Abs(cash) > MaxAbsAmount) e["actualCash"] = "Bạn nhập số tiền mặt thực nhận về két (không có thì nhập 0).";
        if (actualTransfer is not long transfer || Math.Abs(transfer) > MaxAbsAmount) e["actualTransfer"] = "Bạn nhập số tiền chuyển khoản thực nhận theo sao kê (không có thì nhập 0).";
        if (e.Count > 0) return e;
        bool off = actualCash != Expected(f, PaymentMethod.Cash) || actualTransfer != Expected(f, PaymentMethod.VietQrSim)
            || f.WalletLedger != Expected(f, PaymentMethod.Wallet) || CashLedgerGap(f) != 0;
        var n = (note ?? string.Empty).Trim();
        if (off && n.Length < MinNoteLength) e["note"] = $"Số liệu có chênh lệch nên cần ghi nguyên nhân (ít nhất {MinNoteLength} ký tự).";
        else if (n.Length > 500) e["note"] = "Ghi chú tối đa 500 ký tự.";
        return e;
    }

    /// <summary>Lỗi theo ô khi lập điều chỉnh sau chốt.</summary>
    public static Dictionary<string, string> ValidateAdjustment(string? method, string? target, long? amount, string? reason)
    {
        var e = new Dictionary<string, string>();
        if (!PaymentMethod.All.Contains(method)) e["method"] = "Bạn chọn phương thức thanh toán.";
        if (!AdjustmentTarget.All.Contains(target)) e["target"] = "Bạn chọn số cần điều chỉnh.";
        if (amount is null or 0 || Math.Abs(amount.Value) > MaxAbsAmount) e["amount"] = "Bạn nhập số tiền khác 0. Số âm là giảm, số dương là tăng.";
        var r = (reason ?? string.Empty).Trim();
        if (r.Length < MinNoteLength) e["reason"] = $"Bạn ghi lý do điều chỉnh (ít nhất {MinNoteLength} ký tự).";
        else if (r.Length > 300) e["reason"] = "Lý do tối đa 300 ký tự.";
        return e;
    }
}
