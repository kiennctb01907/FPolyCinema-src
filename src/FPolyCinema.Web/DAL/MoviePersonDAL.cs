using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Nghệ sĩ của một phim kèm thông tin hiển thị (UI C2-16, form phim A3-06).</summary>
public sealed record MovieCastRow(int PersonId, string Name, string Slug, string? PhotoUrl, bool PersonActive, string Role, string? CharacterName, int DisplayOrder, DateTime? BirthDate);

/// <summary>Truy cập bảng MoviePeople (nghệ sĩ tham gia phim, SPEC 3.23-13).</summary>
public static class MoviePersonDAL
{
    public static MoviePerson FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        MovieId = row.GetInt("MovieId"),
        PersonId = row.GetInt("PersonId"),
        Role = row.GetString("Role"),
        CharacterName = row.GetStringN("CharacterName"),
        DisplayOrder = row.GetInt("DisplayOrder"),
    };

    public static List<MoviePerson> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT Id, MovieId, PersonId, Role, CharacterName, DisplayOrder FROM MoviePeople ORDER BY MovieId, DisplayOrder, Id", null, conn, tx)
            .Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static MoviePerson? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, MovieId, PersonId, Role, CharacterName, DisplayOrder FROM MoviePeople WHERE Id = @1", new List<object> { id }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static int Update(MoviePerson item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE MoviePeople SET MovieId = @1, PersonId = @2, Role = @3, CharacterName = @4, DisplayOrder = @5 WHERE Id = @6",
            new List<object> { item.MovieId, item.PersonId, item.Role, DBUtil.Value(item.CharacterName), item.DisplayOrder, item.Id }, conn, tx);

    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM MoviePeople WHERE Id = @1", new List<object> { id }, conn, tx);

    public static int Insert(MoviePerson item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO MoviePeople (MovieId, PersonId, Role, CharacterName, DisplayOrder) VALUES (@1, @2, @3, @4, @5); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.MovieId, item.PersonId, item.Role, DBUtil.Value(item.CharacterName), item.DisplayOrder }, conn, tx));
        return item.Id;
    }

    /// <summary>Xóa mọi nghệ sĩ của phim (form phim lưu lại toàn bộ danh sách trong cùng transaction, SPEC 3.23-15).</summary>
    public static int DeleteByMovie(int movieId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM MoviePeople WHERE MovieId = @1", new List<object> { movieId }, conn, tx);

    public static int CountByPerson(int personId, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM MoviePeople WHERE PersonId = @1", new List<object> { personId }, conn, tx));

    /// <summary>Đạo diễn trước, rồi diễn viên; trong mỗi vai trò theo DisplayOrder. activeOnly bỏ nghệ sĩ ngưng hoạt động.</summary>
    public static List<MovieCastRow> CastOf(int movieId, bool activeOnly)
    {
        const string sql = "SELECT mp.PersonId, p.Name, p.Slug, p.PhotoUrl, p.Active, mp.Role, mp.CharacterName, mp.DisplayOrder, p.BirthDate" +
                           " FROM MoviePeople mp JOIN People p ON p.Id = mp.PersonId" +
                           " WHERE mp.MovieId = @1 AND (@2 = 0 OR p.Active = 1)" +
                           " ORDER BY CASE mp.Role WHEN 'DIRECTOR' THEN 0 ELSE 1 END, mp.DisplayOrder, p.Name";
        return DBUtil.QueryDataTable(sql, new List<object> { movieId, activeOnly ? 1 : 0 }).Rows.Cast<DataRow>()
            .Select(r => new MovieCastRow(r.GetInt("PersonId"), r.GetString("Name"), r.GetString("Slug"), r.GetStringN("PhotoUrl"), r.GetBool("Active"),
                r.GetString("Role"), r.GetStringN("CharacterName"), r.GetInt("DisplayOrder"), r.GetDateTimeN("BirthDate"))).ToList();
    }
}
