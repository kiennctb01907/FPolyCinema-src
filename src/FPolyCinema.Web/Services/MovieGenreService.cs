using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Quản lý thể loại phim (SPEC 3.15-14..16): danh sách, thêm, sửa, ngưng hoặc bật lại, xóa theo SPEC 3.14-07.</summary>
public class MovieGenreService
{
    public PagedResult<MovieGenreRow> Search(string? query, bool? active, int page, int pageSize)
    {
        var items = MovieGenreDAL.Search(query, active, Paging.Offset(page, pageSize), pageSize, out int total);
        return new PagedResult<MovieGenreRow>(items, page, pageSize, total);
    }

    public MovieGenre Get(int id) => MovieGenreDAL.GetById(id) ?? throw CategoryService.NotFound();

    /// <summary>Mọi thể loại, sắp theo tên (bộ lọc của danh sách phim).</summary>
    public List<MovieGenre> All() => MovieGenreDAL.GetAll();

    /// <summary>Thể loại cho form phim: đang hoạt động, cộng thêm thể loại đã ngưng mà phim đang gắn.</summary>
    public List<MovieGenre> Options(IReadOnlyCollection<string> currentCodes) =>
        MovieGenreDAL.GetAll().Where(g => GenreRules.Selectable(g.Code, g.Active, currentCodes)).ToList();

    public MovieGenre Save(int? id, string? name, string? description, bool active)
    {
        var n = (name ?? string.Empty).Trim();
        var d = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        var errors = GenreRules.Validate(n, d);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
        var saved = DBUtil.InTransaction((conn, tx) =>
        {
            if (MovieGenreDAL.NameExists(n, id, conn, tx)) throw FieldErrors.Of("Name", "Đã có thể loại cùng tên. Bạn đặt tên khác.");
            if (id is null)
            {
                var g = new MovieGenre { Code = GenreRules.NewCode(n, MovieGenreDAL.GetAll(conn, tx).Select(x => x.Code)), Name = n, Description = d, Active = active };
                MovieGenreDAL.Insert(g, conn, tx);
                return g;
            }
            // Mã giữ nguyên khi đổi tên, vì Movies.Genres lưu mã (SPEC 3.15-15)
            var item = MovieGenreDAL.GetById(id.Value, conn, tx) ?? throw CategoryService.NotFound();
            item.Name = n;
            item.Description = d;
            item.Active = active;
            MovieGenreDAL.Update(item, conn, tx);
            return item;
        });
        MovieGenreLabels.Invalidate();
        return saved;
    }

    public DeleteDecision CheckDelete(int id)
    {
        var item = Get(id);
        return DeleteRules.Genre(MovieGenreDAL.CountMovies(item.Code), item.Active);
    }

    /// <summary>Xóa thể loại: chỉ khi chưa có phim nào; bị chặn thì DELETE_BLOCKED kèm lý do và gợi ý ngưng hoạt động.</summary>
    public void Delete(int id)
    {
        DBUtil.InTransaction((conn, tx) =>
        {
            var item = MovieGenreDAL.LockForDelete(id, conn, tx) ?? throw CategoryService.NotFound();
            var decision = DeleteRules.Genre(MovieGenreDAL.CountMovies(item.Code, conn, tx), item.Active);
            if (!decision.Allowed) throw CategoryService.Blocked(decision);
            MovieGenreDAL.Delete(id, conn, tx);
            return 0;
        });
        MovieGenreLabels.Invalidate();
    }

    public void SetActive(int id, bool active)
    {
        if (MovieGenreDAL.SetActive(id, active) == 0) throw CategoryService.NotFound();
    }
}

/// <summary>
/// Tên hiển thị của mã thể loại, đọc từ bảng MovieGenres và giữ trong bộ nhớ để trang nhiều phim không truy vấn lặp lại.
/// Thêm, sửa, xóa thể loại thì nạp lại. Mã không có trong bảng thì dùng nhãn gốc của StatusDisplay.
/// </summary>
public static class MovieGenreLabels
{
    private static readonly object Gate = new();
    private static Dictionary<string, string>? _names;

    public static string Of(string code)
    {
        Dictionary<string, string> names;
        lock (Gate) names = _names ??= MovieGenreDAL.GetAll().ToDictionary(g => g.Code, g => g.Name);
        return names.TryGetValue(code, out var name) ? name : StatusDisplay.Of(StatusDisplay.Genres, code).Label;
    }

    public static IReadOnlyList<string> OfCsv(string? csv) => CsvList.Split(csv).Select(Of).ToList();

    public static void Invalidate()
    {
        lock (Gate) _names = null;
    }
}
