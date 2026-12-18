using System.Text;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Email xác nhận giao dịch online (SPEC 3.15-09, giao dịch từ xa theo Luật Bảo vệ quyền lợi người tiêu dùng 19/2023/QH15): xác nhận vé khi hóa đơn online
/// chuyển finish và báo hoàn tiền. Gọi sau khi transaction đã commit; lỗi gửi chỉ ghi log, không làm hỏng giao dịch.
/// Không có SMTP thì IEmailSender ghi vào EmailOutbox (xem ở /dev/mailbox).
/// </summary>
public class TicketMailer
{
    private readonly IEmailSender _email;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<TicketMailer> _logger;

    public TicketMailer(IEmailSender email, IHttpContextAccessor http, ILogger<TicketMailer> logger)
    {
        _email = email;
        _http = http;
        _logger = logger;
    }

    /// <summary>Đường dẫn tuyệt đối tới trang vé khi biết địa chỉ trang web (request hiện tại), nếu không thì đường dẫn tương đối.</summary>
    private string Url(string path)
    {
        var req = _http.HttpContext?.Request;
        return req == null ? path : $"{req.Scheme}://{req.Host}{path}";
    }

    /// <summary>Thư xác nhận vé của hóa đơn online vừa thanh toán (bỏ qua hóa đơn không có khách hoặc không phải online).</summary>
    public void TicketConfirmed(int billId)
    {
        try
        {
            var b = BillDAL.GetById(billId);
            if (b == null || b.Channel != BillChannel.Online || b.CustomerId is not int cid || b.Status != BillStatus.Finish) return;
            var customer = UserDAL.GetById(cid);
            if (customer == null) return;
            var cinema = CinemaDAL.GetById(b.CinemaId);
            var tickets = TicketDAL.RowsByBill(b.Id);
            var lines = BillDetailDAL.RowsByBill(b.Id);
            var paid = PaymentDAL.RowsByBill(b.Id).Where(p => p.Direction == PaymentDirection.In && p.Status == PaymentStatus.Succeeded).ToList();

            var sb = new StringBuilder();
            sb.Append($"Xin chào {customer.FullName},\n\nCảm ơn bạn đã đặt vé tại FPoly Cinema. Thông tin đơn {b.Code}:\n\n");
            if (tickets.Count > 0)
            {
                var t = tickets[0];
                sb.Append($"Phim: {t.MovieTitle} ({t.AgeRating})\n");
                sb.Append($"Suất: {Fmt.DateTime(t.StartTime)} – {Fmt.Time(t.EndTime)}\n");
                sb.Append($"Rạp: {cinema?.Name} – {t.AuditoriumName}\n");
                if (!string.IsNullOrEmpty(cinema?.Address)) sb.Append($"Địa chỉ: {cinema!.Address}\n");
                sb.Append($"Ghế: {string.Join(", ", tickets.Select(x => x.SeatLabel))}\n");
            }
            if (lines.Count > 0) sb.Append($"Bắp nước: {string.Join(", ", lines.Select(l => $"{l.Quantity} × {l.DrinkName}"))}\n");
            sb.Append($"Tổng tiền: {Fmt.Money(b.Total)}");
            if (paid.Count > 0) sb.Append($" (thanh toán bằng {string.Join(", ", paid.Select(p => StatusDisplay.Of(StatusDisplay.Payment, p.Method).Label).Distinct())})");
            sb.Append($"\n\nVé điện tử và mã QR vào cửa: {Url(OnlineBookingService.TicketUrl(b.Code))}\n");
            sb.Append("Bạn đưa mã QR cho nhân viên soát vé khi tới rạp. Vé tự hủy được trước giờ chiếu theo chính sách hủy vé trên website.\n\nFPoly Cinema");
            _email.Send(customer.Email, $"Xác nhận đặt vé {b.Code} – FPoly Cinema", sb.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không gửi được email xác nhận vé của hóa đơn {BillId}.", billId);
        }
    }

    /// <summary>Thư báo hoàn tiền của hóa đơn online: số tiền, nơi hoàn và lý do.</summary>
    public void Refunded(int billId, long amount, string where, string reason)
    {
        try
        {
            var b = BillDAL.GetById(billId);
            if (b == null || b.Channel != BillChannel.Online || b.CustomerId is not int cid || amount <= 0) return;
            var customer = UserDAL.GetById(cid);
            if (customer == null) return;
            var body = $"Xin chào {customer.FullName},\n\n{reason}\n\nĐơn: {b.Code}\nSố tiền hoàn: {Fmt.Money(amount)}\nHoàn về: {where}\n\n" +
                       $"Chi tiết đơn: {Url(OnlineBookingService.TicketUrl(b.Code))}\n\nFPoly Cinema";
            _email.Send(customer.Email, $"Hoàn tiền đơn {b.Code} – FPoly Cinema", body);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Không gửi được email hoàn tiền của hóa đơn {BillId}.", billId);
        }
    }
}
