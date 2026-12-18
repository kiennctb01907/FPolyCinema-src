using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Truy cập bảng People (nghệ sĩ, SPEC 3.23-13).</summary>
public static partial class PersonDAL
{
    public static Person FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        Name = row.GetString("Name"),
        RealName = row.GetStringN("RealName"),
        Slug = row.GetString("Slug"),
        BirthDate = row.GetDateTimeN("BirthDate"),
        Hometown = row.GetStringN("Hometown"),
        Gender = row.GetStringN("Gender"),
        Region = row.GetString("Region"),
        PhotoUrl = row.GetStringN("PhotoUrl"),
        Bio = row.GetStringN("Bio"),
        Active = row.GetBool("Active"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<Person> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<Person> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, Name, RealName, Slug, BirthDate, Hometown, Gender, Region, PhotoUrl, Bio, Active, CreatedAt FROM People ORDER BY Name", null, conn, tx));

    public static Person? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, Name, RealName, Slug, BirthDate, Hometown, Gender, Region, PhotoUrl, Bio, Active, CreatedAt FROM People WHERE Id = @1", new List<object> { id }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static Person? GetBySlug(string slug)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, Name, RealName, Slug, BirthDate, Hometown, Gender, Region, PhotoUrl, Bio, Active, CreatedAt FROM People WHERE Slug = @1", new List<object> { slug });
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    /// <summary>Có nghệ sĩ khác (khác excludeId) đang dùng slug này không.</summary>
    public static bool SlugExists(string slug, int excludeId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM People WHERE Slug = @1 AND Id <> @2", new List<object> { slug, excludeId }, conn, tx)) > 0;

    public static int Insert(Person item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO People (Name, RealName, Slug, BirthDate, Hometown, Gender, Region, PhotoUrl, Bio, Active, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.Name, DBUtil.Value(item.RealName), item.Slug, DBUtil.Value(item.BirthDate), DBUtil.Value(item.Hometown), DBUtil.Value(item.Gender), item.Region, DBUtil.Value(item.PhotoUrl), DBUtil.Value(item.Bio), item.Active, item.CreatedAt };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    public static int Update(Person item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE People SET Name = @1, RealName = @2, Slug = @3, BirthDate = @4, Hometown = @5, Gender = @6, Region = @7, PhotoUrl = @8, Bio = @9, Active = @10 WHERE Id = @11";
        var ps = new List<object> { item.Name, DBUtil.Value(item.RealName), item.Slug, DBUtil.Value(item.BirthDate), DBUtil.Value(item.Hometown), DBUtil.Value(item.Gender), item.Region, DBUtil.Value(item.PhotoUrl), DBUtil.Value(item.Bio), item.Active, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM People WHERE Id = @1", new List<object> { id }, conn, tx);
}
