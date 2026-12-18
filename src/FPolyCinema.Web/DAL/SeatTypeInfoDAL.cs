using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Truy cập bảng SeatTypeInfos (ảnh và mô tả loại ghế, SPEC 3.23-32).</summary>
public static class SeatTypeInfoDAL
{
    public static SeatTypeInfo FromDataRow(DataRow row) => new()
    {
        SeatType = row.GetString("SeatType"),
        Title = row.GetString("Title"),
        Description = row.GetString("Description"),
        ImageUrl = row.GetStringN("ImageUrl"),
    };

    public static List<SeatTypeInfo> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT SeatType, Title, Description, ImageUrl FROM SeatTypeInfos", null, conn, tx).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    /// <summary>Khóa chính là mã loại ghế (CONTRACTS C3-06).</summary>
    public static SeatTypeInfo? GetById(string seatType, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT SeatType, Title, Description, ImageUrl FROM SeatTypeInfos WHERE SeatType = @1", new List<object> { seatType }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static int Update(SeatTypeInfo item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE SeatTypeInfos SET Title = @1, Description = @2, ImageUrl = @3 WHERE SeatType = @4",
            new List<object> { item.Title, item.Description, DBUtil.Value(item.ImageUrl), item.SeatType }, conn, tx);

    public static int Delete(string seatType, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM SeatTypeInfos WHERE SeatType = @1", new List<object> { seatType }, conn, tx);

    public static int Insert(SeatTypeInfo item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("INSERT INTO SeatTypeInfos (SeatType, Title, Description, ImageUrl) VALUES (@1, @2, @3, @4)",
            new List<object> { item.SeatType, item.Title, item.Description, DBUtil.Value(item.ImageUrl) }, conn, tx);
}
