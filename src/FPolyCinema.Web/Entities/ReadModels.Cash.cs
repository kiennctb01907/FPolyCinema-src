namespace FPolyCinema.Web.Entities.ReadModels;

// Bản ghi đọc cho thu chi tiền mặt và chốt sổ ngày (SPEC 3.16); không ứng với bảng.

/// <summary>Tổng phiếu thu chi còn hiệu lực của một hay nhiều ca.</summary>
public sealed record ShiftMovements(long PaidIn, long PaidOut, long SafeDrops);

/// <summary>Kỳ của một ngày sổ: gồm thời điểm From, không gồm thời điểm Until.</summary>
public sealed record BusinessPeriod(DateTime From, DateTime Until)
{
    public bool Contains(DateTime at) => at >= From && at < Until;
}

/// <summary>Tiền thu và hoàn của một phương thức trong kỳ (chỉ giao dịch thành công).</summary>
public sealed record MethodFigure(string Method, int InCount, long InAmount, int RefundCount, long RefundAmount)
{
    public long Net => InAmount - RefundAmount;
}

/// <summary>
/// Số liệu một kỳ. Các số về ca chỉ gồm ca đã đóng mở trong kỳ. CashWithoutShift là tiền mặt thu trừ hoàn không gắn ca (dữ liệu cũ).
/// WalletLedger là số tiền ví đã trừ của khách (trừ đi phần hoàn) theo sổ ví WalletTransactions, dùng đối chiếu với Payments.
/// </summary>
public sealed record DayFigures(int ShiftCount, long OpeningFloats, long Counted, long Discrepancies, long PaidIn, long PaidOut, long SafeDrops,
    long CashWithoutShift, long WalletLedger, IReadOnlyList<MethodFigure> Methods)
{
    public MethodFigure Of(string method) => Methods.FirstOrDefault(m => m.Method == method) ?? new MethodFigure(method, 0, 0, 0, 0);
}

/// <summary>Ca đang mở. CashInDrawer chỉ để so hạn mức ở máy chủ, không gửi ra giao diện (giữ đóng ca mù).</summary>
public sealed record OpenShiftRow(int Id, int UserId, string UserName, string CinemaName, string TerminalCode, DateTime OpenedAt, long CashInDrawer);

/// <summary>Một phiếu thu chi kèm tên những người liên quan.</summary>
public sealed record CashMovementRow(CashMovement Movement, string CreatorName, string ConfirmerName, string? VoiderName, string? VoidConfirmerName);

/// <summary>Một ngày đã chốt. OffMethods là số phương thức còn chênh lệch sau điều chỉnh.</summary>
public sealed record DailyCloseRow(DailyClose Close, string CinemaName, string CloserName, string ApproverName, long ActualTotal, int OffMethods, int AdjustmentCount);

/// <summary>Một điều chỉnh sau chốt kèm người lập và người duyệt.</summary>
public sealed record DailyCloseAdjustmentRow(DailyCloseAdjustment Adjustment, string CreatorName, string ApproverName);
