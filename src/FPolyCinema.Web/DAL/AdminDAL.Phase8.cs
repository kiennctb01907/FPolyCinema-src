using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

// Truy vấn cho các màn hình quản trị bổ sung 27/11/2026 (SPEC 3.15, UI A11–A13, A1-06, A6-02).

public static partial class VoucherDAL
{
    /// <summary>Danh sách voucher cho quản lý (UI A11): tìm theo mã, lọc nguồn và tình trạng tại now; mới nhất trước.</summary>
    public static List<Voucher> Search(string? code, string? source, string? status, DateTime now, int offset, int limit, out int total)
    {
        var ps = new List<object> { DBUtil.Value(DalText.LikeContains(code)), DBUtil.Value(source), DBUtil.Value(status), now };
        // Tình trạng tính trong SQL theo đúng thứ tự của VoucherAdminRules.Status
        const string countSql = "SELECT COUNT(*) FROM Vouchers WHERE (@1 IS NULL OR Code LIKE @1 ESCAPE '!') AND (@2 IS NULL OR Source = @2) AND (@3 IS NULL OR (CASE WHEN Active = 0 THEN 'inactive' WHEN UsedCount >= UsageLimit THEN 'usedup' WHEN ValidUntil <= @4 THEN 'expired' WHEN ValidFrom > @4 THEN 'upcoming' ELSE 'usable' END) = @3)";
        const string sql = "SELECT * FROM Vouchers WHERE (@1 IS NULL OR Code LIKE @1 ESCAPE '!') AND (@2 IS NULL OR Source = @2) AND (@3 IS NULL OR (CASE WHEN Active = 0 THEN 'inactive' WHEN UsedCount >= UsageLimit THEN 'usedup' WHEN ValidUntil <= @4 THEN 'expired' WHEN ValidFrom > @4 THEN 'upcoming' ELSE 'usable' END) = @3) ORDER BY Id DESC OFFSET @5 ROWS FETCH NEXT @6 ROWS ONLY";
        total = Convert.ToInt32(DBUtil.ExecuteScalar(countSql, ps));
        var pagePs = new List<object>(ps) { offset, limit };
        return FromDataTable(DBUtil.QueryDataTable(sql, pagePs));
    }

    /// <summary>Số hóa đơn (mọi trạng thái) đang gắn voucher.</summary>
    public static int CountBills(int voucherId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM Bills WHERE VoucherId = @1", new List<object> { voucherId }, conn, tx));

    /// <summary>Các hóa đơn gắn voucher, mới nhất trước (tối đa limit dòng).</summary>
    public static List<VoucherBillRow> Bills(int voucherId, int limit = 50)
    {
        const string sql = "SELECT TOP (@2) b.Id, b.Code, b.Status, b.Channel, b.Total, b.CreatedAt, c.FullName AS CustomerName" +
                           " FROM Bills b LEFT JOIN Users c ON c.Id = b.CustomerId WHERE b.VoucherId = @1 ORDER BY b.Id DESC";
        return DBUtil.QueryDataTable(sql, new List<object> { voucherId, limit }).Rows.Cast<DataRow>()
            .Select(r => new VoucherBillRow(r.GetInt("Id"), r.GetString("Code"), r.GetString("Status"), r.GetString("Channel"), r.GetLong("Total"), r.GetDateTime("CreatedAt"), r.GetStringN("CustomerName"))).ToList();
    }

    public static bool CodeExists(string code) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM Vouchers WHERE Code = @1", new List<object> { code })) > 0;

    public static int SetActive(int id, bool active, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE Vouchers SET Active = @2 WHERE Id = @1", new List<object> { id, active }, conn, tx);
}

public static partial class UserDAL
{
    /// <summary>Khách hàng thành viên (UI A12): tìm theo tên, email, số điện thoại, mã thành viên; lọc hạng và trạng thái; theo tên.</summary>
    public static List<User> SearchCustomers(string? query, string? tier, bool? active, int offset, int limit, out int total)
    {
        var ps = new List<object> { Roles.Customer, DBUtil.Value(DalText.LikeContains(query)), DBUtil.Value(tier), DBUtil.Value(active) };
        const string countSql = "SELECT COUNT(*) FROM Users WHERE Role = @1 AND (@2 IS NULL OR FullName LIKE @2 ESCAPE '!' OR Email LIKE @2 ESCAPE '!' OR Phone LIKE @2 ESCAPE '!' OR MemberCode LIKE @2 ESCAPE '!')" +
                                " AND (@3 IS NULL OR Tier = @3) AND (@4 IS NULL OR Active = @4)";
        const string sql = "SELECT * FROM Users WHERE Role = @1 AND (@2 IS NULL OR FullName LIKE @2 ESCAPE '!' OR Email LIKE @2 ESCAPE '!' OR Phone LIKE @2 ESCAPE '!' OR MemberCode LIKE @2 ESCAPE '!')" +
                           " AND (@3 IS NULL OR Tier = @3) AND (@4 IS NULL OR Active = @4) ORDER BY FullName, Id OFFSET @5 ROWS FETCH NEXT @6 ROWS ONLY";
        total = Convert.ToInt32(DBUtil.ExecuteScalar(countSql, ps));
        var pagePs = new List<object>(ps) { offset, limit };
        return FromDataTable(DBUtil.QueryDataTable(sql, pagePs));
    }
}

public static partial class AuditLogDAL
{
    /// <summary>Nhật ký thao tác (UI A13) trong [from, toExclusive), lọc hành động, người thực hiện, loại đối tượng; mới nhất trước. limit = 0 là lấy hết (xuất CSV).</summary>
    public static List<AuditLogRow> Search(DateTime from, DateTime toExclusive, string? action, int? userId, string? entityType, string? text, int offset, int limit, out int total)
    {
        var ps = new List<object> { from, toExclusive, DBUtil.Value(action), DBUtil.Value(userId), DBUtil.Value(entityType), DBUtil.Value(DalText.LikeContains(text)) };
        const string countSql = "SELECT COUNT(*) FROM AuditLogs a WHERE a.CreatedAt >= @1 AND a.CreatedAt < @2 AND (@3 IS NULL OR a.Action = @3) AND (@4 IS NULL OR a.UserId = @4)" +
                                " AND (@5 IS NULL OR a.EntityType = @5) AND (@6 IS NULL OR a.Detail LIKE @6 ESCAPE '!')";
        // @8 = 0 là lấy hết (xuất CSV): FETCH NEXT số rất lớn
        const string sql = "SELECT a.Id, a.CreatedAt, a.UserId, u.FullName AS UserName, a.Action, a.EntityType, a.EntityId, a.Detail FROM AuditLogs a LEFT JOIN Users u ON u.Id = a.UserId" +
                           " WHERE a.CreatedAt >= @1 AND a.CreatedAt < @2 AND (@3 IS NULL OR a.Action = @3) AND (@4 IS NULL OR a.UserId = @4)" +
                           " AND (@5 IS NULL OR a.EntityType = @5) AND (@6 IS NULL OR a.Detail LIKE @6 ESCAPE '!')" +
                           " ORDER BY a.CreatedAt DESC, a.Id DESC OFFSET @7 ROWS FETCH NEXT (CASE WHEN @8 > 0 THEN @8 ELSE 2147483647 END) ROWS ONLY";
        total = Convert.ToInt32(DBUtil.ExecuteScalar(countSql, ps));
        var pagePs = new List<object>(ps) { limit > 0 ? offset : 0, limit };
        return DBUtil.QueryDataTable(sql, pagePs).Rows.Cast<DataRow>().Select(r => new AuditLogRow(r.GetInt("Id"), r.GetDateTime("CreatedAt"), r.GetIntN("UserId"), r.GetStringN("UserName"),
            r.GetString("Action"), r.GetString("EntityType"), r.GetStringN("EntityId"), r.GetStringN("Detail"))).ToList();
    }

    /// <summary>Những người đã có dòng nhật ký (cho ô lọc người thực hiện).</summary>
    public static List<(int Id, string Name)> Actors() =>
        DBUtil.QueryDataTable("SELECT DISTINCT u.Id, u.FullName FROM AuditLogs a JOIN Users u ON u.Id = a.UserId ORDER BY u.FullName", null).Rows.Cast<DataRow>()
            .Select(r => (r.GetInt("Id"), r.GetString("FullName"))).ToList();

    /// <summary>Các loại đối tượng đã có trong nhật ký.</summary>
    public static List<string> EntityTypes() =>
        DBUtil.QueryDataTable("SELECT DISTINCT EntityType FROM AuditLogs ORDER BY EntityType", null).Rows.Cast<DataRow>().Select(r => r.GetString("EntityType")).ToList();
}

public static partial class StatisticDAL
{
    /// <summary>Doanh thu theo rạp trong [from, toExclusive) (SPEC 3.15-13), cùng quy tắc với SPEC 3.12-02: hóa đơn finish, ngày theo PaidAt, vé SWAPPED và VOIDED không tính.</summary>
    public static List<CinemaRevenueRow> RevenueByCinema(DateTime from, DateTime toExclusive)
    {
        const string sql = "SELECT c.Id, c.Name," +
                           " (SELECT COUNT(*) FROM Bills b WHERE b.CinemaId = c.Id AND b.Status = @3 AND b.PaidAt >= @1 AND b.PaidAt < @2) AS Bills," +
                           " (SELECT COALESCE(SUM(t.FinalPrice), 0) FROM Tickets t JOIN Bills b ON b.Id = t.BillId WHERE b.CinemaId = c.Id AND b.Status = @3 AND t.CheckInStatus NOT IN (@4, @5) AND b.PaidAt >= @1 AND b.PaidAt < @2) AS TicketRevenue," +
                           " (SELECT COALESCE(SUM(bd.LineFinalAmount), 0) FROM BillDetails bd JOIN Bills b ON b.Id = bd.BillId WHERE b.CinemaId = c.Id AND b.Status = @3 AND b.PaidAt >= @1 AND b.PaidAt < @2) AS FnbRevenue" +
                           " FROM Cinemas c ORDER BY c.Id";
        return DBUtil.QueryDataTable(sql, new List<object> { from, toExclusive, BillStatus.Finish, TicketCheckInStatus.Swapped, TicketCheckInStatus.Voided }).Rows.Cast<DataRow>()
            .Select(r => new CinemaRevenueRow(r.GetInt("Id"), r.GetString("Name"), r.GetInt("Bills"), r.GetLong("TicketRevenue"), r.GetLong("FnbRevenue"))).ToList();
    }
}
