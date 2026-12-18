using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Truy cập bảng MovieGenres (thể loại phim, SPEC 3.15-14..16).</summary>
public static class MovieGenreDAL
{
    public static MovieGenre FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        Code = row.GetString("Code"),
        Name = row.GetString("Name"),
        Description = row.GetStringN("Description"),
        Active = row.GetBool("Active"),
    };

    public static List<MovieGenre> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<MovieGenre> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, Code, Name, Description, Active FROM MovieGenres ORDER BY Name";
        return FromDataTable(DBUtil.QueryDataTable(sql, null, conn, tx));
    }

    public static MovieGenre? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT Id, Code, Name, Description, Active FROM MovieGenres WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(MovieGenre item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO MovieGenres (Code, Name, Description, Active) VALUES (@1, @2, @3, @4); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        var ps = new List<object> { item.Code, item.Name, DBUtil.Value(item.Description), item.Active };
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, ps, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(MovieGenre item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE MovieGenres SET Code = @1, Name = @2, Description = @3, Active = @4 WHERE Id = @5";
        var ps = new List<object> { item.Code, item.Name, DBUtil.Value(item.Description), item.Active, item.Id };
        return DBUtil.ExecuteNonQuery(sql, ps, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM MovieGenres WHERE Id = @1", new List<object> { id }, conn, tx);

    // ---------------------------------------------------------------- danh sách và quy tắc xóa
    public static List<MovieGenreRow> Search(string? query, bool? active, int offset, int limit, out int total)
    {
        var ps = new List<object> { DBUtil.Value(DalText.LikeContains(query)), DBUtil.Value(active) };
        const string countSql = "SELECT COUNT(*) FROM MovieGenres g WHERE (@1 IS NULL OR g.Name LIKE @1 ESCAPE '!') AND (@2 IS NULL OR g.Active = @2)";
        const string sql = "SELECT g.Id, g.Code, g.Name, g.Description, g.Active," +
                           " (SELECT COUNT(*) FROM Movies m WHERE CHARINDEX(',' + g.Code + ',', ',' + m.Genres + ',') > 0) AS MovieCount FROM MovieGenres g" +
                           " WHERE (@1 IS NULL OR g.Name LIKE @1 ESCAPE '!') AND (@2 IS NULL OR g.Active = @2)" +
                           " ORDER BY g.Name, g.Id OFFSET @3 ROWS FETCH NEXT @4 ROWS ONLY";
        total = Convert.ToInt32(DBUtil.ExecuteScalar(countSql, ps));
        var table = DBUtil.QueryDataTable(sql, new List<object>(ps) { offset, limit });
        return table.Rows.Cast<DataRow>().Select(r => new MovieGenreRow(FromDataRow(r), r.GetInt("MovieCount"))).ToList();
    }

    /// <summary>Số phim gắn mã này, căn cứ của quy tắc xóa (SPEC 3.14-07). Thêm dấu phẩy hai đầu để mã ngắn không khớp nhầm mã dài hơn.</summary>
    public static int CountMovies(string code, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT COUNT(*) FROM Movies WHERE CHARINDEX(',' + @1 + ',', ',' + Genres + ',') > 0";
        return Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { code }, conn, tx));
    }

    public static bool NameExists(string name, int? exceptId = null, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT COUNT(*) FROM MovieGenres WHERE Name = @1 AND (@2 IS NULL OR Id <> @2)";
        return Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { name, DBUtil.Value(exceptId) }, conn, tx)) > 0;
    }

    public static int SetActive(int id, bool active) =>
        DBUtil.ExecuteNonQuery("UPDATE MovieGenres SET Active = @1 WHERE Id = @2", new List<object> { active, id });

    // ---------------------------------------------------------------- khóa dòng
    // Movies.Genres không có khóa ngoại tới MovieGenres, nên giao dịch lưu phim và giao dịch xóa thể loại phải chờ nhau.

    /// <summary>Khóa ghi một thể loại trước khi đếm phim và xóa; chờ các giao dịch lưu phim đang dùng thể loại này.</summary>
    public static MovieGenre? LockForDelete(int id, SqlConnection conn, SqlTransaction tx)
    {
        const string sql = "SELECT Id, Code, Name, Description, Active FROM MovieGenres WITH (XLOCK, HOLDLOCK) WHERE Id = @1";
        var table = DBUtil.QueryDataTable(sql, new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Khóa đọc các thể loại được chọn tới hết giao dịch lưu phim; trả về những dòng còn tồn tại.</summary>
    public static List<MovieGenre> LockForMovie(IReadOnlyCollection<string> codes, SqlConnection conn, SqlTransaction tx)
    {
        if (codes.Count == 0) return new List<MovieGenre>();
        var ps = new List<object>();
        var sql = "SELECT Id, Code, Name, Description, Active FROM MovieGenres WITH (HOLDLOCK) WHERE Code IN (" + DBUtil.InParams(codes, ps) + ")";
        return FromDataTable(DBUtil.QueryDataTable(sql, ps, conn, tx));
    }
}
