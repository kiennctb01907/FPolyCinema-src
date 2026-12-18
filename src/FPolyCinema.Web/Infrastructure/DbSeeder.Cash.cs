using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu cho thu chi tiền mặt và chốt sổ ngày (SPEC 3.16-17): phiếu trong các ca 7 ngày qua, các ngày từ today−6 tới today−2 đã chốt
/// (rạp đầu có một ngày lệch chuyển khoản kèm điều chỉnh), hôm qua để chưa chốt. Không dùng số ngẫu nhiên để dữ liệu mẫu khác không đổi.
/// </summary>
public sealed partial class DbSeeder
{
    private const long TransferGap = 95_000;

    private void SeedCashMovements(SqlConnection conn, SqlTransaction tx)
    {
        for (int c = 0; c < _cinemaIds.Count; c++)
        {
            for (int d = -7; d <= -1; d++)
            {
                var date = _today.AddDays(d);
                var shift = _shifts[(c, date)];
                CashMovement New(string type, long amount, string reason, double hour, string? seal = null) => new()
                {
                    PosShiftId = shift.Id, Type = type, Amount = amount, Reason = reason, SealCode = seal,
                    CreatedBy = _cashierOf[c], ConfirmedBy = _shiftManagerOf[c], CreatedAt = date.AddHours(hour),
                };

                if (d % 2 == 0) CashMovementDAL.Insert(New(CashMovementType.PaidIn, 500_000, "Bổ sung tiền lẻ đầu giờ chiều", 13), conn, tx);
                if (d % 3 == 0) CashMovementDAL.Insert(New(CashMovementType.PaidOut, 60_000, "Mua thêm đá viên cho quầy bắp nước", 15.5), conn, tx);
                if (c == 0 && d == -3)
                {
                    var wrong = New(CashMovementType.PaidOut, 600_000, "Mua thêm đá viên cho quầy bắp nước", 15.25);
                    wrong.VoidedAt = wrong.CreatedAt.AddMinutes(5);
                    wrong.VoidedBy = wrong.CreatedBy;
                    wrong.VoidConfirmedBy = wrong.ConfirmedBy;
                    wrong.VoidReason = "Nhập nhầm 600.000 thay vì 60.000";
                    CashMovementDAL.Insert(wrong, conn, tx);
                }

                // Rút khoảng nửa số tiền mặt đã thu trong ngày, làm tròn xuống 100.000
                long drop = Math.Max(0, shift.CashIn - shift.CashRefund) / 2 / 100_000 * 100_000;
                if (drop > 0) CashMovementDAL.Insert(New(CashMovementType.SafeDrop, drop, "Rút bớt tiền sau giờ cao điểm tối", 22.5, $"NP-{date:MMdd}-{c + 1}"), conn, tx);
            }
        }
    }

    private void SeedDailyCloses(SqlConnection conn, SqlTransaction tx)
    {
        var manager = UserDAL.GetById(_managerId, conn, tx)!;
        for (int c = 0; c < _cinemaIds.Count; c++)
        {
            var shiftManager = UserDAL.GetById(_shiftManagerOf[c], conn, tx)!;
            for (int d = -6; d <= -2; d++)
            {
                var date = _today.AddDays(d);
                var closedAt = date.AddDays(1).AddHours(8).AddMinutes(15);
                var period = BusinessDayRules.Period(date, null, closedAt);
                var figures = DailyCloseDAL.Figures(_cinemaIds[c], period, conn, tx);
                bool off = c == 0 && d == -4;
                int id = DailyCloseService.Save(new DayClosePreview(_cinemaIds[c], date, period, figures, Array.Empty<string>()),
                    DailyCloseRules.Expected(figures, PaymentMethod.Cash), DailyCloseRules.Expected(figures, PaymentMethod.VietQrSim) - (off ? TransferGap : 0),
                    off ? "Sao kê thiếu một giao dịch 95.000 ₫, đang chờ ngân hàng kiểm tra." : null, shiftManager.Id, manager, closedAt, conn, tx);
                if (off)
                    DailyCloseService.SaveAdjustment(DailyCloseDAL.GetById(id, conn, tx)!, SeedCatalog.Cinemas[c].Name,
                        new DayAdjustmentInput(PaymentMethod.VietQrSim, AdjustmentTarget.Actual, TransferGap, "Ngân hàng ghi có trễ giao dịch 95.000 ₫"),
                        manager.Id, shiftManager, closedAt.AddDays(1).AddHours(2), conn, tx);
            }
        }
    }
}
