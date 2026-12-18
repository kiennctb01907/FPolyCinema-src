namespace FPolyCinema.Web.Entities.ReadModels;

/// <summary>Hóa đơn có gắn một voucher (chi tiết voucher, UI A11-03).</summary>
public sealed record VoucherBillRow(int BillId, string Code, string Status, string Channel, long Total, DateTime CreatedAt, string? CustomerName);

/// <summary>Một dòng nhật ký thao tác kèm tên người thực hiện (UI A13).</summary>
public sealed record AuditLogRow(int Id, DateTime CreatedAt, int? UserId, string? UserName, string Action, string EntityType, string? EntityId, string? Detail);

/// <summary>Một thể loại phim kèm số phim đang gắn (UI A14).</summary>
public sealed record MovieGenreRow(MovieGenre Genre, int MovieCount);

/// <summary>Doanh thu của một rạp trong khoảng ngày (SPEC 3.15-13).</summary>
public sealed record CinemaRevenueRow(int CinemaId, string CinemaName, int Bills, long TicketRevenue, long FnbRevenue)
{
    public long Total => TicketRevenue + FnbRevenue;
}
