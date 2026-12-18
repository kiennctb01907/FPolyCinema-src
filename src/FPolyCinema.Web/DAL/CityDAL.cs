using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Truy cập bảng Cities (tâm tỉnh/thành, SPEC 3.23-01).</summary>
public static class CityDAL
{
    public static City FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        Name = row.GetString("Name"),
        Latitude = row.GetDecimal("Latitude"),
        Longitude = row.GetDecimal("Longitude"),
        DisplayOrder = row.GetInt("DisplayOrder"),
    };

    public static List<City> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT Id, Name, Latitude, Longitude, DisplayOrder FROM Cities ORDER BY DisplayOrder, Name", null, conn, tx).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    /// <summary>Tỉnh/thành có ít nhất một rạp đang hoạt động (bộ chọn ở trang rạp, SPEC 3.23-07).</summary>
    public static List<City> WithActiveCinemas()
    {
        const string sql = "SELECT Id, Name, Latitude, Longitude, DisplayOrder FROM Cities ci WHERE EXISTS (SELECT 1 FROM Cinemas c WHERE c.Active = 1 AND c.City = ci.Name) ORDER BY DisplayOrder, Name";
        return DBUtil.QueryDataTable(sql).Rows.Cast<DataRow>().Select(FromDataRow).ToList();
    }

    public static int Insert(City item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO Cities (Name, Latitude, Longitude, DisplayOrder) VALUES (@1, @2, @3, @4); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.Name, item.Latitude, item.Longitude, item.DisplayOrder }, conn, tx));
        return item.Id;
    }

    public static City? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, Name, Latitude, Longitude, DisplayOrder FROM Cities WHERE Id = @1", new List<object> { id }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static int Update(City item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE Cities SET Name = @1, Latitude = @2, Longitude = @3, DisplayOrder = @4 WHERE Id = @5",
            new List<object> { item.Name, item.Latitude, item.Longitude, item.DisplayOrder, item.Id }, conn, tx);

    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM Cities WHERE Id = @1", new List<object> { id }, conn, tx);
}
