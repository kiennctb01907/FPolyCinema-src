using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Services;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Số liệu bổ sung để các màn hình demo không trống: phiếu hủy hàng (đã duyệt, từ chối, một phiếu chờ duyệt ở mỗi rạp), hợp đồng doanh nghiệp
/// phát hành voucher, lịch sử trò chuyện với trợ lý AI kèm đánh giá hữu ích, khách đăng ký nhắc phim sắp chiếu.
/// Chạy trước bước sổ kho: phiếu hủy đã duyệt trừ ActualStock và ghi WASTAGE, nên tồn đầu kỳ tính lại khớp.
/// </summary>
public sealed partial class DbSeeder
{
    private void SeedExtras(SqlConnection conn, SqlTransaction tx)
    {
        var rnd = new Random(20261218);
        SeedWastage(conn, tx, rnd);
        SeedCorporate(conn, tx);
        SeedAgentHistory(conn, tx, rnd);
        SeedMovieReminders(conn, tx, rnd);
    }

    private static readonly (string Material, decimal Qty, string Reason)[] WastageSamples =
    {
        ("Bắp hạt", 1.5m, "Bắp rang để quá 4 giờ, bị ỉu"),
        ("Xúc xích", 6m, "Hết hạn sử dụng theo lô nhập"),
        ("Bánh mì hotdog", 8m, "Bánh bị mốc do kho ẩm"),
        ("Ly giấy kèm nắp và ống hút", 25m, "Thùng ly bị ướt khi dọn kho"),
        ("Siro nước có ga", 2m, "Bình siro bị rò rỉ"),
        ("Trà đào cô đặc", 1m, "Mở nắp quá 7 ngày"),
        ("Xô bắp giấy", 15m, "Xô bị móp khi vận chuyển"),
        ("Snack khoai tây gói", 6m, "Gói bị rách"),
        ("Nước suối chai 500ml", 12m, "Chai móp, nắp hở"),
        ("Dầu bắp", 1.5m, "Dầu đã dùng quá số mẻ cho phép"),
    };

    /// <summary>Mỗi rạp có nhân viên: 7 phiếu đã duyệt trong 30 ngày, 1 phiếu bị từ chối, 1 phiếu chờ duyệt lập sáng nay.</summary>
    private void SeedWastage(SqlConnection conn, SqlTransaction tx, Random rnd)
    {
        foreach (var c in _cashierOf.Keys.OrderBy(k => k))
        {
            var materials = RawMaterialDAL.ByCinema(_cinemaIds[c], conn, tx).ToDictionary(m => m.Name);
            int creator = _cashierOf[c], decider = _shiftManagerOf[c];
            for (int i = 0; i < 9; i++)
            {
                string status = i == 8 ? WastageStatus.Pending : i == 5 ? WastageStatus.Rejected : WastageStatus.Approved;
                var created = status == WastageStatus.Pending
                    ? Trim(_now.AddHours(-2).AddMinutes(-rnd.Next(60)))
                    : Trim(_today.AddDays(-28 + i * 3 + rnd.Next(2)).AddHours(22).AddMinutes(rnd.Next(50)));
                if (created >= _now) created = Trim(_now.AddHours(-3));
                var lines = Enumerable.Range(0, 1 + rnd.Next(2)).Select(k => WastageSamples[(i * 3 + c + k * 5) % WastageSamples.Length])
                    .DistinctBy(s => s.Material).Where(s => materials.ContainsKey(s.Material)).ToList();
                if (lines.Count == 0) continue;
                var decidedAt = status == WastageStatus.Pending ? (DateTime?)null : Min(Trim(created.AddMinutes(20 + rnd.Next(70))), _now.AddMinutes(-5));
                var log = new WastageLog
                {
                    CinemaId = _cinemaIds[c], Status = status, CreatedBy = creator, CreatedAt = created,
                    Note = status == WastageStatus.Rejected ? "Kiểm lại thấy hàng còn dùng được" : "Kiểm kho cuối ca",
                    DecidedBy = status == WastageStatus.Pending ? null : decider, DecidedAt = decidedAt,
                };
                int id = WastageLogDAL.Insert(log, conn, tx);
                foreach (var (name, qty, reason) in lines)
                {
                    var m = materials[name];
                    WastageLogItemDAL.Insert(new WastageLogItem { WastageLogId = id, RawMaterialId = m.Id, Quantity = qty, Reason = reason }, conn, tx);
                    if (status != WastageStatus.Approved || m.ActualStock - m.ReservedStock < qty * 4) continue;
                    RawMaterialDAL.ChangeActual(m.Id, -qty, conn, tx);
                    m.ActualStock -= qty;
                    InventoryTransactionDAL.Insert(new InventoryTransaction
                    {
                        RawMaterialId = m.Id, Type = InventoryTxnType.Wastage, Quantity = qty, WastageLogId = id, Note = reason, CreatedBy = decider, CreatedAt = decidedAt!.Value,
                    }, conn, tx);
                }
            }
        }
    }

    /// <summary>Ba hợp đồng doanh nghiệp phát hành voucher vé miễn phí ở rạp 1 (một hợp đồng đã có vài mã được dùng hết hạn mức).</summary>
    private void SeedCorporate(SqlConnection conn, SqlTransaction tx)
    {
        var contracts = new[]
        {
            ("Công ty CP Công nghệ Sao Việt", "Nguyễn Thu Hà", "0912345678", "hr@saoviet.vn", 40, 3_200_000L, -24, 60),
            ("Ngân hàng TMCP Đông Đô – CN Cầu Giấy", "Trần Minh Quân", "0987654321", "congdoan@dongdo.vn", 120, 9_000_000L, -11, 75),
            ("Trường THPT Lê Quý Đôn", "Phạm Thị Lan", "0903111222", null, 25, 1_875_000L, -3, 45),
        };
        foreach (var (company, contact, phone, email, count, amount, daysAgo, validDays) in contracts)
        {
            var created = _today.AddDays(daysAgo).AddHours(10).AddMinutes(15);
            int cbId = CorporateBookingDAL.Insert(new CorporateBooking
            {
                CompanyName = company, ContactName = contact, Phone = phone, Email = email, Type = CorporateType.VoucherBatch, VoucherCount = count,
                ContractAmount = amount, CreatedBy = _managerId, CreatedAt = created,
            }, conn, tx);
            for (int i = 0; i < count; i++)
            {
                string code;
                do code = CodeGenerator.CorporateVoucherCode(); while (VoucherDAL.CodeExists(code, conn, tx));
                VoucherDAL.Insert(new Voucher
                {
                    Code = code, Type = VoucherType.FreeTicket, Value = 0, MinBillAmount = 0, ValidFrom = created, ValidUntil = _today.AddDays(daysAgo + validDays).AddHours(23).AddMinutes(59),
                    UsageLimit = 1, UsedCount = 0, Source = VoucherSource.Corporate, CorporateBookingId = cbId, Active = true,
                }, conn, tx);
            }
        }
    }

    private static readonly (string Question, string Answer, bool Helpful)[] AgentSamples =
    {
        ("Phim nào hợp cho gia đình có trẻ nhỏ?", "Phim nhãn P và K hợp với cả nhà, ví dụ Cô Bé Mây Và Xứ Sở Kẹo Bông (K) và Chú Mèo Phi Hành Gia (P). Bạn xem giờ chiếu ở mục Lịch chiếu hoặc hỏi mình suất cụ thể nhé.", true),
        ("Bé nhà mình 12 tuổi xem phim T13 được không?", "Phim T13 chỉ dành cho khán giả đủ 13 tuổi trở lên, nên bé 12 tuổi chưa vào xem được. Bạn có thể chọn phim nhãn P hoặc K.", true),
        ("Combo bắp nước nào hợp cho 2 người?", "Đi hai người thì Combo Couple (109.000đ) lợi hơn mua lẻ; đi một mình có Combo Solo (79.000đ).", true),
        ("Phim hành động nào đang chiếu?", "Đội Đặc Nhiệm Sông Hồng (T16) và Giao Lộ Tốc Độ (T13) đang chiếu. Bạn mở trang phim để xem giờ chiếu nhé.", true),
        ("Điểm thưởng dùng thế nào?", "Điểm tích lũy dùng để trừ tiền khi thanh toán vé online; bạn xem số điểm ở trang Tài khoản.", true),
        ("Có chỗ đỗ ô tô không?", "Mình chưa có thông tin bãi đỗ ô tô của rạp. Bạn gọi số điện thoại của rạp để hỏi nhé.", false),
        ("Rạp mở cửa mấy giờ?", "Bạn xem suất sớm nhất của rạp ở mục Lịch chiếu; quầy mở trước suất đầu tiên.", false),
    };

    /// <summary>Lịch sử trò chuyện của khach@ (vài cuộc gần đây) và khoảng 60 lượt đánh giá hữu ích/không hữu ích trong 30 ngày cho báo cáo A6.</summary>
    private void SeedAgentHistory(SqlConnection conn, SqlTransaction tx, Random rnd)
    {
        for (int i = 0; i < 4; i++)
        {
            var (q, a, _) = AgentSamples[i];
            var at = Trim(_now.AddDays(-(i * 3 + 1)).AddMinutes(-rnd.Next(300)));
            var conv = new AgentConversation { UserId = _khachId, Title = AgentReplyRules.ConversationTitle(q), CreatedAt = at, UpdatedAt = at.AddMinutes(1) };
            AgentConversationDAL.Insert(conv, conn, tx);
            AgentMessageDAL.Insert(new AgentMessage { ConversationId = conv.Id, Sender = AgentMessageSender.User, Content = q, CreatedAt = at }, conn, tx);
            AgentMessageDAL.Insert(new AgentMessage { ConversationId = conv.Id, Sender = AgentMessageSender.Assistant, Content = a, Engine = LocalAgent.EngineName, CreatedAt = at.AddSeconds(4) }, conn, tx);
            AgentFeedbackDAL.Insert(new AgentFeedback
            {
                SessionKey = Guid.NewGuid().ToString("N"), ConversationId = conv.Id, MessageIndex = 1, Helpful = true, Engine = LocalAgent.EngineName, CreatedAt = at.AddMinutes(1),
            }, conn, tx);
        }
        for (int i = 0; i < 60; i++)
        {
            var sample = AgentSamples[rnd.Next(AgentSamples.Length)];
            bool helpful = sample.Helpful ? rnd.NextDouble() < 0.9 : rnd.NextDouble() < 0.3;
            var at = Trim(_today.AddDays(-rnd.Next(30)).AddHours(9 + rnd.Next(13)).AddMinutes(rnd.Next(60)));
            if (at >= _now) at = Trim(_now.AddMinutes(-30 - i));
            AgentFeedbackDAL.Insert(new AgentFeedback
            {
                SessionKey = Guid.NewGuid().ToString("N"), ConversationId = null, MessageIndex = 1 + rnd.Next(3), Helpful = helpful,
                Engine = i % 5 == 0 ? LlmAgent.EngineName : LocalAgent.EngineName, CreatedAt = at,
            }, conn, tx);
        }
    }

    /// <summary>Khách đăng ký nhắc phim cho các phim chưa khởi chiếu (khach@ nhắc phim đầu tiên trong số đó).</summary>
    private void SeedMovieReminders(SqlConnection conn, SqlTransaction tx, Random rnd)
    {
        var upcoming = Enumerable.Range(0, _movieIds.Count).Where(i => _releaseDates[i] > _today).ToList();
        foreach (int i in upcoming)
        {
            var users = _customerIds.OrderBy(_ => rnd.Next()).Take(8 + rnd.Next(15)).ToList();
            if (i == upcoming[0] && !users.Contains(_khachId)) users.Add(_khachId);
            foreach (var u in users)
                MovieReminderDAL.Insert(new MovieReminder { UserId = u, MovieId = _movieIds[i], CreatedAt = Trim(_now.AddDays(-rnd.Next(1, 14)).AddHours(-rnd.Next(10))) }, conn, tx);
        }
    }
}
