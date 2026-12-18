using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Số liệu xem trước khi chốt và mọi lý do chưa chốt được (rỗng là chốt được).</summary>
public sealed record DayClosePreview(int CinemaId, DateTime Date, BusinessPeriod Period, DayFigures Figures, IReadOnlyList<string> Blockers)
{
    public string Fingerprint => DailyCloseRules.Fingerprint(Figures);
}

/// <summary>Dữ liệu người chốt nhập. Fingerprint là dấu vân tay số liệu trên trang đã xem.</summary>
public sealed record DayCloseInput(int CinemaId, DateTime Date, long? ActualCash, long? ActualTransfer, string? Note, string? Fingerprint);

public sealed record DayAdjustmentInput(string? Method, string? Target, long? Amount, string? Reason);

/// <summary>Một phương thức của ngày đã chốt: số gốc, tổng điều chỉnh, số sau điều chỉnh.</summary>
public sealed record DayCloseLineView(DailyCloseLine Line, long ExpectedAdjustment, long ActualAdjustment)
{
    public long OriginalDifference => Line.ActualAmount - Line.ExpectedAmount;
    public long Expected => Line.ExpectedAmount + ExpectedAdjustment;
    public long Actual => Line.ActualAmount + ActualAdjustment;
    public long Difference => Actual - Expected;
}

/// <summary>Chi tiết ngày đã chốt. Closed là số liệu đã lưu lúc chốt; ChangedMethods là các phương thức có số tính lại khác số đã lưu (SPEC 3.16-15).</summary>
public sealed record DayCloseDetail(DailyCloseRow Row, IReadOnlyList<DayCloseLineView> Lines, IReadOnlyList<DailyCloseAdjustmentRow> Adjustments,
    DayFigures Closed, IReadOnlyList<string> ChangedMethods)
{
    public long CashLedgerGap => DailyCloseRules.CashLedgerGap(Closed);
}

/// <summary>
/// Đối soát và chốt sổ ngày, điều chỉnh sau khi chốt (SPEC 3.16-07..16). Số liệu tính lại trong transaction có khóa theo rạp rồi lưu cố định;
/// không có thao tác sửa, xóa hay mở lại ngày đã chốt. PIN của người duyệt do controller kiểm trước.
/// </summary>
public class DailyCloseService
{
    private readonly IClock _clock;

    public DailyCloseService(IClock clock) => _clock = clock;

    /// <summary>Ngày sổ mà ca mở lúc này sẽ thuộc về (ngày kế tiếp nếu hôm nay đã chốt).</summary>
    public DateTime CurrentDate(int cinemaId) => BusinessDayRules.CurrentDate(_clock.Now, DailyCloseDAL.Last(cinemaId)?.BusinessDate);

    /// <summary>Ngày nên chốt tiếp theo: sau ngày đã chốt gần nhất; chưa chốt lần nào thì hôm qua.</summary>
    public DateTime NextDate(int cinemaId) =>
        DailyCloseDAL.Last(cinemaId)?.BusinessDate.AddDays(1) ?? PricingCalculator.OperatingDate(_clock.Now).Date.AddDays(-1);

    public DayClosePreview Preview(int cinemaId, DateTime date, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        return Compute(cinemaId, date, _clock.Now, null, null);
    }

    private static DayClosePreview Compute(int cinemaId, DateTime date, DateTime now, SqlConnection? conn, SqlTransaction? tx)
    {
        date = date.Date;
        var last = DailyCloseDAL.Last(cinemaId, conn, tx);
        var blockers = new List<string>();
        var order = BusinessDayRules.CannotCloseReason(date, now, last?.BusinessDate);
        if (order != null) blockers.Add(order);

        // Kỳ dừng ở thời điểm hiện tại khi chốt trước 06:00 hôm sau
        var period = BusinessDayRules.Period(date, last?.BusinessDate == date.AddDays(-1) ? last.ClosedAt : null, now);
        if (period.Until < period.From) period = new BusinessPeriod(period.From, period.From);

        foreach (var s in PosShiftDAL.OpenRows(cinemaId, conn, tx).Where(s => s.OpenedAt < period.Until))
            blockers.Add($"Ca {s.TerminalCode} của {s.UserName} (mở lúc {Fmt.DateTime(s.OpenedAt)}) chưa đóng. Người giữ ca không đóng được thì quản lý đóng thay ở trang Vận hành ca.");
        int pending = SupervisorApprovalDAL.CountPending(cinemaId, now, conn, tx);
        if (pending > 0) blockers.Add($"Còn {pending} yêu cầu hủy hóa đơn chờ duyệt. Bạn duyệt hoặc từ chối trước khi chốt.");
        return new DayClosePreview(cinemaId, date, period, DailyCloseDAL.Figures(cinemaId, period, conn, tx), blockers);
    }

    private static void EnsureClosable(DayClosePreview p, DayCloseInput input)
    {
        if (p.Blockers.Count > 0) throw new BusinessRuleException(ErrorCodes.DayCloseBlocked, string.Join(" ", p.Blockers), new { reasons = p.Blockers });
        if (p.Fingerprint != input.Fingerprint)
            throw new BusinessRuleException(ErrorCodes.DayCloseBlocked, "Số liệu vừa thay đổi so với lúc bạn mở trang. Bạn tải lại trang và đối soát lại.", new { reload = true });
        var errors = DailyCloseRules.ValidateClose(p.Figures, input.ActualCash, input.ActualTransfer, input.Note);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
    }

    /// <summary>Kiểm điều kiện và dữ liệu trước khi hỏi PIN (kiểm lại lần nữa trong transaction khi chốt).</summary>
    public void Validate(DayCloseInput input, int? scopeCinemaId) => EnsureClosable(Preview(input.CinemaId, input.Date, scopeCinemaId), input);

    /// <summary>Chốt ngày; trả Id bản ghi đã chốt.</summary>
    public int Close(DayCloseInput input, int closedBy, User approver, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, input.CinemaId);
        ApprovalRules.EnsureApprover(closedBy, approver, input.CinemaId);
        return DBUtil.InTransaction((conn, tx) =>
        {
            if (!CinemaDAL.LockForDayClose(input.CinemaId, conn, tx)) throw CategoryService.NotFound("Không tìm thấy rạp.");
            var now = _clock.Now; // lấy giờ sau khi có khóa để không có ca nào mở trước lúc chốt mà chưa được tính
            var p = Compute(input.CinemaId, input.Date, now, conn, tx);
            EnsureClosable(p, input);
            return Save(p, input.ActualCash!.Value, input.ActualTransfer!.Value, input.Note, closedBy, approver, now, conn, tx);
        });
    }

    /// <summary>Ghi ngày đã chốt và từng phương thức. Dữ liệu mẫu cũng dùng hàm này để số liệu khớp với cách tính thật.</summary>
    internal static int Save(DayClosePreview p, long actualCash, long actualTransfer, string? note, int closedBy, User approver, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        var f = p.Figures;
        var close = new DailyClose
        {
            CinemaId = p.CinemaId, BusinessDate = p.Date, PeriodFrom = p.Period.From, PeriodUntil = p.Period.Until, ShiftCount = f.ShiftCount,
            OpeningFloatTotal = f.OpeningFloats, PaidInTotal = f.PaidIn, PaidOutTotal = f.PaidOut, SafeDropTotal = f.SafeDrops, CountedTotal = f.Counted,
            DiscrepancyTotal = f.Discrepancies, CashWithoutShift = f.CashWithoutShift, Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            ClosedBy = closedBy, ApprovedBy = approver.Id, ClosedAt = now,
        };
        DailyCloseDAL.Insert(close, conn, tx);
        long totalExpected = 0, totalActual = 0;
        foreach (var method in PaymentMethod.All)
        {
            var m = f.Of(method);
            var line = new DailyCloseLine
            {
                DailyCloseId = close.Id, Method = method, InCount = m.InCount, InAmount = m.InAmount, RefundCount = m.RefundCount, RefundAmount = m.RefundAmount,
                ExpectedAmount = DailyCloseRules.Expected(f, method),
                ActualAmount = method switch { PaymentMethod.Cash => actualCash, PaymentMethod.VietQrSim => actualTransfer, _ => f.WalletLedger },
            };
            DailyCloseLineDAL.Insert(line, conn, tx);
            totalExpected += line.ExpectedAmount;
            totalActual += line.ActualAmount;
        }
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = closedBy, Action = AuditAction.DayClosed, EntityType = "DailyCloses", EntityId = close.Id.ToString(),
            Detail = $"{CinemaDAL.GetById(p.CinemaId, conn, tx)!.Name}, ngày {Fmt.Date(p.Date)}: phải có {Fmt.NetMoney(totalExpected)}, thực nhận {Fmt.NetMoney(totalActual)}" +
                     $"{(close.Note != null ? $"; ghi chú: {close.Note}" : null)}; duyệt: {approver.FullName}",
            CreatedAt = now,
        }, conn, tx);
        return close.Id;
    }

    /// <summary>Chi tiết ngày đã chốt; ngày của rạp khác coi như không tìm thấy.</summary>
    public DayCloseDetail Get(int id, int? scopeCinemaId)
    {
        var row = DailyCloseDAL.GetRow(id);
        if (row == null || !CinemaScopeRules.CanAccess(scopeCinemaId, row.Close.CinemaId)) throw CategoryService.NotFound("Không tìm thấy ngày đã chốt.");
        var adjustments = DailyCloseAdjustmentDAL.ByClose(id);
        long Sum(string method, string target) => adjustments.Where(a => a.Adjustment.Method == method && a.Adjustment.Target == target).Sum(a => a.Adjustment.Amount);
        var lines = DailyCloseLineDAL.ByClose(id)
            .Select(l => new DayCloseLineView(l, Sum(l.Method, AdjustmentTarget.Expected), Sum(l.Method, AdjustmentTarget.Actual))).ToList();

        // Tính lại kỳ đã chốt: khác số đã lưu là có khoản ghi vào kỳ này sau khi chốt
        var live = DailyCloseDAL.Figures(row.Close.CinemaId, new BusinessPeriod(row.Close.PeriodFrom, row.Close.PeriodUntil));
        var c = row.Close;
        var closed = new DayFigures(c.ShiftCount, c.OpeningFloatTotal, c.CountedTotal, c.DiscrepancyTotal, c.PaidInTotal, c.PaidOutTotal, c.SafeDropTotal, c.CashWithoutShift,
            lines.First(l => l.Line.Method == PaymentMethod.Wallet).Line.ActualAmount,
            lines.Select(l => new MethodFigure(l.Line.Method, l.Line.InCount, l.Line.InAmount, l.Line.RefundCount, l.Line.RefundAmount)).ToList());
        var changed = PaymentMethod.All.Where(m => live.Of(m) != closed.Of(m) || DailyCloseRules.Expected(live, m) != DailyCloseRules.Expected(closed, m)
            || (m == PaymentMethod.Wallet && live.WalletLedger != closed.WalletLedger)).ToList();
        return new DayCloseDetail(row, lines, adjustments, closed, changed);
    }

    public static void ValidateAdjustment(DayAdjustmentInput input)
    {
        var errors = DailyCloseRules.ValidateAdjustment(input.Method, input.Target, input.Amount, input.Reason);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
    }

    /// <summary>Lập điều chỉnh cho ngày đã chốt. Số gốc không đổi.</summary>
    public int Adjust(int dailyCloseId, DayAdjustmentInput input, int createdBy, User approver, int? scopeCinemaId)
    {
        ValidateAdjustment(input);
        var row = DailyCloseDAL.GetRow(dailyCloseId);
        if (row == null || !CinemaScopeRules.CanAccess(scopeCinemaId, row.Close.CinemaId)) throw CategoryService.NotFound("Không tìm thấy ngày đã chốt.");
        ApprovalRules.EnsureApprover(createdBy, approver, row.Close.CinemaId);
        return DBUtil.InTransaction((conn, tx) => SaveAdjustment(row.Close, row.CinemaName, input, createdBy, approver, _clock.Now, conn, tx));
    }

    /// <summary>Ghi điều chỉnh và nhật ký; dữ liệu mẫu cũng dùng hàm này.</summary>
    internal static int SaveAdjustment(DailyClose close, string cinemaName, DayAdjustmentInput input, int createdBy, User approver, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        var a = new DailyCloseAdjustment
        {
            DailyCloseId = close.Id, Method = input.Method!, Target = input.Target!, Amount = input.Amount!.Value, Reason = input.Reason!.Trim(),
            CreatedBy = createdBy, ApprovedBy = approver.Id, CreatedAt = now,
        };
        DailyCloseAdjustmentDAL.Insert(a, conn, tx);
        AuditLogDAL.Insert(new AuditLog
        {
            UserId = createdBy, Action = AuditAction.DayCloseAdjusted, EntityType = "DailyCloses", EntityId = close.Id.ToString(),
            Detail = $"{cinemaName}, ngày {Fmt.Date(close.BusinessDate)}: {StatusDisplay.Of(StatusDisplay.Payment, a.Method).Label}, " +
                     $"{StatusDisplay.Of(StatusDisplay.AdjustmentTargets, a.Target).Label.ToLowerInvariant()} {Fmt.SignedMoney(a.Amount)}; " +
                     $"lý do: {a.Reason}; duyệt: {approver.FullName}",
            CreatedAt = now,
        }, conn, tx);
        return a.Id;
    }
}
