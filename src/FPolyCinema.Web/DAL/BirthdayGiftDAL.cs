using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Khách đến lượt nhận quà sinh nhật (dịch vụ nền, SPEC 3.22-09).</summary>
public sealed record BirthdayCandidate(int UserId, string Email, string FullName, string Tier, DateTime BirthDate);

/// <summary>Truy cập bảng BirthdayGifts (quà sinh nhật đã tặng, SPEC 3.22-09..11).</summary>
public static class BirthdayGiftDAL
{
    public static BirthdayGift FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        Year = row.GetInt("Year"),
        VoucherId = row.GetInt("VoucherId"),
        Tier = row.GetString("Tier"),
        IssuedAt = row.GetDateTime("IssuedAt"),
    };

    public static List<BirthdayGift> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<BirthdayGift> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, UserId, Year, VoucherId, Tier, IssuedAt FROM BirthdayGifts ORDER BY Id", null, conn, tx));

    public static BirthdayGift? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, UserId, Year, VoucherId, Tier, IssuedAt FROM BirthdayGifts WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo. Trùng (UserId, Year) thì SQL Server báo lỗi UNIQUE.</summary>
    public static int Insert(BirthdayGift item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO BirthdayGifts (UserId, Year, VoucherId, Tier, IssuedAt) VALUES (@1, @2, @3, @4, @5); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.UserId, item.Year, item.VoucherId, item.Tier, item.IssuedAt }, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(BirthdayGift item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE BirthdayGifts SET UserId = @1, Year = @2, VoucherId = @3, Tier = @4, IssuedAt = @5 WHERE Id = @6",
            new List<object> { item.UserId, item.Year, item.VoucherId, item.Tier, item.IssuedAt, item.Id }, conn, tx);

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM BirthdayGifts WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Quà của khách trong một năm (null nếu chưa nhận); trong transaction thì khóa khoảng khóa để hai lượt quét không cùng tặng.</summary>
    public static BirthdayGift? Find(int userId, int year, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var sql = tx == null
            ? "SELECT Id, UserId, Year, VoucherId, Tier, IssuedAt FROM BirthdayGifts WHERE UserId = @1 AND Year = @2"
            : "SELECT Id, UserId, Year, VoucherId, Tier, IssuedAt FROM BirthdayGifts WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @1 AND Year = @2";
        var table = DBUtil.QueryDataTable(sql, new List<object> { userId, year }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Khách hàng đang hoạt động, có ngày sinh thuộc tháng month, chưa nhận quà của năm year.</summary>
    public static List<BirthdayCandidate> DueCustomers(int month, int year)
    {
        const string sql = "SELECT u.Id, u.Email, u.FullName, u.Tier, u.BirthDate FROM Users u" +
                           " WHERE u.Role = @1 AND u.Active = 1 AND u.BirthDate IS NOT NULL AND MONTH(u.BirthDate) = @2" +
                           " AND NOT EXISTS (SELECT 1 FROM BirthdayGifts g WHERE g.UserId = u.Id AND g.Year = @3) ORDER BY u.Id";
        return DBUtil.QueryDataTable(sql, new List<object> { Roles.Customer, month, year }).Rows.Cast<DataRow>()
            .Select(r => new BirthdayCandidate(r.GetInt("Id"), r.GetString("Email"), r.GetString("FullName"), r.GetString("Tier"), r.GetDateTime("BirthDate"))).ToList();
    }
}
