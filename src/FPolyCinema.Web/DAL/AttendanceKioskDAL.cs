using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>
/// Truy cập bảng AttendanceKiosks (một máy chấm công đã đăng ký (SPEC 3.20-01)). Các hàm nhận conn và tx tùy chọn để service gom nhiều bước vào một transaction.
/// Cột nhị phân có thể NULL được ép kiểu VARBINARY(MAX) trong câu lệnh vì tham số NULL mặc định là NVARCHAR.
/// </summary>
public static partial class AttendanceKioskDAL
{
    public static AttendanceKiosk FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        CinemaId = row.GetInt("CinemaId"),
        Name = row.GetString("Name"),
        TokenHash = row.GetString("TokenHash"),
        CreatedBy = row.GetInt("CreatedBy"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        RevokedBy = row.GetIntN("RevokedBy"),
        RevokedAt = row.GetDateTimeN("RevokedAt"),
        LastSeenAt = row.GetDateTimeN("LastSeenAt"),
        OwnerUserId = row.GetIntN("OwnerUserId"),
        ApprovedBy = row.GetIntN("ApprovedBy"),
        ApprovedAt = row.GetDateTimeN("ApprovedAt"),
    };

    public static List<AttendanceKiosk> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<AttendanceKiosk> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt FROM AttendanceKiosks ORDER BY Id";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static AttendanceKiosk? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt FROM AttendanceKiosks WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(AttendanceKiosk item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO AttendanceKiosks (CinemaId, Name, TokenHash, CreatedBy, CreatedAt, RevokedBy, RevokedAt, LastSeenAt, OwnerUserId, ApprovedBy, ApprovedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.CinemaId, item.Name, item.TokenHash, item.CreatedBy, item.CreatedAt, DBUtil.Value(item.RevokedBy), DBUtil.Value(item.RevokedAt), DBUtil.Value(item.LastSeenAt), DBUtil.Value(item.OwnerUserId), DBUtil.Value(item.ApprovedBy), DBUtil.Value(item.ApprovedAt) };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(AttendanceKiosk item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE AttendanceKiosks SET CinemaId = @1, Name = @2, TokenHash = @3, CreatedBy = @4, CreatedAt = @5, RevokedBy = @6, RevokedAt = @7, LastSeenAt = @8, OwnerUserId = @9, ApprovedBy = @10, ApprovedAt = @11 WHERE Id = @12";
        var ps = new List<object> { item.CinemaId, item.Name, item.TokenHash, item.CreatedBy, item.CreatedAt, DBUtil.Value(item.RevokedBy), DBUtil.Value(item.RevokedAt), DBUtil.Value(item.LastSeenAt), DBUtil.Value(item.OwnerUserId), DBUtil.Value(item.ApprovedBy), DBUtil.Value(item.ApprovedAt), item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa. Nghiệp vụ không gọi hàm này: máy chỉ bị thu hồi để giữ lịch sử lượt chấm.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "DELETE FROM AttendanceKiosks WHERE Id = @1";
        return DBUtil.ExecuteNonQuery(sql, new List<object> { id }, conn, tx);
    }
}
