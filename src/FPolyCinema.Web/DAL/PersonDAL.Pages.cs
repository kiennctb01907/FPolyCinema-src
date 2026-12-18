using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Một nghệ sĩ kèm số phim tham gia và các vai trò đã từng đảm nhận (danh sách A25, C13).</summary>
public sealed record PersonRow(Entities.Person Person, int MovieCount, bool IsDirector, bool IsActor);

/// <summary>Một phim của nghệ sĩ (trang C13 một nghệ sĩ, SPEC 3.23-18).</summary>
public sealed record PersonFilmRow(int MovieId, string Title, string? PosterUrl, DateTime ReleaseDate, string Genres, string AgeRating, string Role, string? CharacterName);

/// <summary>Truy vấn của trang nghệ sĩ (SPEC 3.23-14, 3.23-17, 3.23-18).</summary>
public static partial class PersonDAL
{
    /// <summary>Mọi nghệ sĩ kèm số phim và vai trò, sắp theo tên. Lọc theo tên không dấu làm ở service (MovieSearchRules).</summary>
    public static List<PersonRow> WithStats(string? region, bool? active)
    {
        const string sql = "SELECT p.Id, p.Name, p.RealName, p.Slug, p.BirthDate, p.Hometown, p.Gender, p.Region, p.PhotoUrl, p.Bio, p.Active, p.CreatedAt," +
                           " (SELECT COUNT(DISTINCT mp.MovieId) FROM MoviePeople mp WHERE mp.PersonId = p.Id) AS MovieCount," +
                           " CASE WHEN EXISTS (SELECT 1 FROM MoviePeople mp WHERE mp.PersonId = p.Id AND mp.Role = @3) THEN 1 ELSE 0 END AS IsDirector," +
                           " CASE WHEN EXISTS (SELECT 1 FROM MoviePeople mp WHERE mp.PersonId = p.Id AND mp.Role = @4) THEN 1 ELSE 0 END AS IsActor" +
                           " FROM People p WHERE (@1 IS NULL OR p.Region = @1) AND (@2 IS NULL OR p.Active = @2) ORDER BY p.Name, p.Id";
        return DBUtil.QueryDataTable(sql, new List<object> { DBUtil.Value(region), DBUtil.Value(active), PersonRole.Director, PersonRole.Actor }).Rows.Cast<DataRow>()
            .Select(r => new PersonRow(FromDataRow(r), r.GetInt("MovieCount"), r.GetInt("IsDirector") == 1, r.GetInt("IsActor") == 1)).ToList();
    }

    /// <summary>Số nghệ sĩ dùng ảnh này (UploadService chỉ xóa ảnh không còn ai dùng).</summary>
    public static int CountByPhoto(string path) =>
        Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM People WHERE PhotoUrl = @1", new List<object> { path }));

    /// <summary>Nghệ sĩ đang hoạt động cho ô tìm ở form phim (tên chứa từ khóa, có dấu hay không đều được lọc lại ở service).</summary>
    public static List<Entities.Person> Active(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, Name, RealName, Slug, BirthDate, Hometown, Gender, Region, PhotoUrl, Bio, Active, CreatedAt FROM People WHERE Active = 1 ORDER BY Name", null, conn, tx));

    /// <summary>Phim đang hoạt động khác nhãn C mà nghệ sĩ tham gia, mới khởi chiếu trước (SPEC 3.23-18).</summary>
    public static List<PersonFilmRow> Films(int personId)
    {
        const string sql = "SELECT m.Id, m.Title, m.PosterUrl, m.ReleaseDate, m.Genres, m.AgeRating, mp.Role, mp.CharacterName" +
                           " FROM MoviePeople mp JOIN Movies m ON m.Id = mp.MovieId" +
                           " WHERE mp.PersonId = @1 AND m.Active = 1 AND m.AgeRating <> @2" +
                           " ORDER BY m.ReleaseDate DESC, m.Title, CASE mp.Role WHEN 'DIRECTOR' THEN 0 ELSE 1 END";
        return DBUtil.QueryDataTable(sql, new List<object> { personId, AgeRating.C }).Rows.Cast<DataRow>()
            .Select(r => new PersonFilmRow(r.GetInt("Id"), r.GetString("Title"), r.GetStringN("PosterUrl"), r.GetDateTime("ReleaseDate"), r.GetString("Genres"),
                r.GetString("AgeRating"), r.GetString("Role"), r.GetStringN("CharacterName"))).ToList();
    }
}
