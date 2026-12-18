using System.Data;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Một đánh giá kèm tên khách, tên phim và tên người ẩn (danh sách trên web khách và trang quản lý A24).</summary>
public sealed record MovieReviewRow(MovieReview Review, string CustomerName, string MovieTitle, string? HiddenByName);

/// <summary>Truy cập bảng MovieReviews (đánh giá phim của khách đã xem, SPEC 3.22-04..07).</summary>
public static class MovieReviewDAL
{
    public static MovieReview FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        MovieId = row.GetInt("MovieId"),
        UserId = row.GetInt("UserId"),
        Rating = row.GetInt("Rating"),
        Content = row.GetStringN("Content"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        UpdatedAt = row.GetDateTimeN("UpdatedAt"),
        HiddenBy = row.GetIntN("HiddenBy"),
        HiddenAt = row.GetDateTimeN("HiddenAt"),
        HiddenReason = row.GetStringN("HiddenReason"),
    };

    public static List<MovieReview> FromDataTable(DataTable table) => table.Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static List<MovieReview> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        FromDataTable(DBUtil.QueryDataTable("SELECT Id, MovieId, UserId, Rating, Content, CreatedAt, UpdatedAt, HiddenBy, HiddenAt, HiddenReason FROM MovieReviews ORDER BY Id", null, conn, tx));

    public static MovieReview? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var table = DBUtil.QueryDataTable("SELECT Id, MovieId, UserId, Rating, Content, CreatedAt, UpdatedAt, HiddenBy, HiddenAt, HiddenReason FROM MovieReviews WHERE Id = @1", new List<object> { id }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>Thêm dòng mới, gán và trả về Id vừa tạo.</summary>
    public static int Insert(MovieReview item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO MovieReviews (MovieId, UserId, Rating, Content, CreatedAt, UpdatedAt, HiddenBy, HiddenAt, HiddenReason)" +
                           " VALUES (@1, @2, @3, @4, @5, @6, @7, @8, @9); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object>
        {
            item.MovieId, item.UserId, item.Rating, DBUtil.Value(item.Content), item.CreatedAt, DBUtil.Value(item.UpdatedAt),
            DBUtil.Value(item.HiddenBy), DBUtil.Value(item.HiddenAt), DBUtil.Value(item.HiddenReason),
        }, conn, tx));
        return item.Id;
    }

    /// <summary>Cập nhật theo khóa chính; trả về số dòng bị ảnh hưởng.</summary>
    public static int Update(MovieReview item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "UPDATE MovieReviews SET MovieId = @1, UserId = @2, Rating = @3, Content = @4, CreatedAt = @5, UpdatedAt = @6, HiddenBy = @7, HiddenAt = @8, HiddenReason = @9 WHERE Id = @10";
        return DBUtil.ExecuteNonQuery(sql, new List<object>
        {
            item.MovieId, item.UserId, item.Rating, DBUtil.Value(item.Content), item.CreatedAt, DBUtil.Value(item.UpdatedAt),
            DBUtil.Value(item.HiddenBy), DBUtil.Value(item.HiddenAt), DBUtil.Value(item.HiddenReason), item.Id,
        }, conn, tx);
    }

    /// <summary>Xóa theo khóa chính; trả về số dòng đã xóa.</summary>
    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM MovieReviews WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Đánh giá của một khách cho một phim (null nếu chưa có); khóa dòng khi đọc trong transaction để hai lần gửi cùng lúc không tạo hai dòng.</summary>
    public static MovieReview? Find(int userId, int movieId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var sql = tx == null
            ? "SELECT Id, MovieId, UserId, Rating, Content, CreatedAt, UpdatedAt, HiddenBy, HiddenAt, HiddenReason FROM MovieReviews WHERE UserId = @1 AND MovieId = @2"
            : "SELECT Id, MovieId, UserId, Rating, Content, CreatedAt, UpdatedAt, HiddenBy, HiddenAt, HiddenReason FROM MovieReviews WITH (UPDLOCK, HOLDLOCK) WHERE UserId = @1 AND MovieId = @2";
        var table = DBUtil.QueryDataTable(sql, new List<object> { userId, movieId }, conn, tx);
        return table.Rows.Count == 0 ? null : FromDataRow(table.Rows[0]);
    }

    /// <summary>
    /// Số vé đã soát vào phòng (CHECKED_IN) của khách cho các suất của phim, thuộc hóa đơn finish của chính khách (SPEC 3.22-04).
    /// </summary>
    public static int CheckedInTickets(int userId, int movieId, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT COUNT(*) FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                           " WHERE b.CustomerId = @1 AND s.MovieId = @2 AND b.Status = @3 AND t.CheckInStatus = @4";
        return Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { userId, movieId, BillStatus.Finish, TicketCheckInStatus.CheckedIn }, conn, tx));
    }

    /// <summary>Các phim khách đã xem tại rạp (có vé CHECKED_IN trong hóa đơn finish của mình).</summary>
    public static HashSet<int> WatchedMovieIds(int userId)
    {
        const string sql = "SELECT DISTINCT s.MovieId FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                           " WHERE b.CustomerId = @1 AND b.Status = @2 AND t.CheckInStatus = @3";
        return DBUtil.QueryDataTable(sql, new List<object> { userId, BillStatus.Finish, TicketCheckInStatus.CheckedIn }).Rows.Cast<DataRow>().Select(r => r.GetInt("MovieId")).ToHashSet();
    }

    /// <summary>Hóa đơn đã xem của khách (hóa đơn finish có vé CHECKED_IN) kèm phim, cho nút "Đánh giá phim" ở tài khoản (SPEC 3.22-08).</summary>
    public static Dictionary<int, int> WatchedBillMovies(int userId)
    {
        const string sql = "SELECT DISTINCT b.Id AS BillId, s.MovieId FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                           " WHERE b.CustomerId = @1 AND b.Status = @2 AND t.CheckInStatus = @3";
        return DBUtil.QueryDataTable(sql, new List<object> { userId, BillStatus.Finish, TicketCheckInStatus.CheckedIn }).Rows.Cast<DataRow>()
            .GroupBy(r => r.GetInt("BillId")).ToDictionary(g => g.Key, g => g.First().GetInt("MovieId"));
    }

    /// <summary>Mọi cặp khách và phim đã xem (vé CHECKED_IN của hóa đơn finish có CustomerId) kèm giờ kết thúc suất muộn nhất; dùng cho dữ liệu mẫu (SPEC 3.22-13).</summary>
    public static List<(int UserId, int MovieId, DateTime LastEnd)> WatchedPairs(SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "SELECT b.CustomerId, s.MovieId, MAX(s.EndTime) AS LastEnd FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                           " WHERE b.CustomerId IS NOT NULL AND b.Status = @1 AND t.CheckInStatus = @2 GROUP BY b.CustomerId, s.MovieId ORDER BY b.CustomerId, s.MovieId";
        return DBUtil.QueryDataTable(sql, new List<object> { BillStatus.Finish, TicketCheckInStatus.CheckedIn }, conn, tx).Rows.Cast<DataRow>()
            .Select(r => (r.GetInt("CustomerId"), r.GetInt("MovieId"), Convert.ToDateTime(r["LastEnd"]))).ToList();
    }

    /// <summary>Các phim khách đã đánh giá (kể cả đánh giá đã bị ẩn).</summary>
    public static HashSet<int> ReviewedMovieIds(int userId) =>
        DBUtil.QueryDataTable("SELECT MovieId FROM MovieReviews WHERE UserId = @1", new List<object> { userId }).Rows.Cast<DataRow>().Select(r => r.GetInt("MovieId")).ToHashSet();

    /// <summary>Số sao của các đánh giá đang hiện của một phim.</summary>
    public static List<int> VisibleRatings(int movieId) =>
        DBUtil.QueryDataTable("SELECT Rating FROM MovieReviews WHERE MovieId = @1 AND HiddenAt IS NULL", new List<object> { movieId }).Rows.Cast<DataRow>().Select(r => r.GetInt("Rating")).ToList();

    /// <summary>Số lượt và tổng số sao đang hiện của mọi phim có đánh giá (chip điểm trên thẻ phim, UI C8-02).</summary>
    public static Dictionary<int, (int Count, int Sum)> VisibleTotalsByMovie()
    {
        const string sql = "SELECT MovieId, COUNT(*) AS Cnt, SUM(Rating) AS Total FROM MovieReviews WHERE HiddenAt IS NULL GROUP BY MovieId";
        return DBUtil.QueryDataTable(sql).Rows.Cast<DataRow>().ToDictionary(r => r.GetInt("MovieId"), r => (r.GetInt("Cnt"), r.GetInt("Total")));
    }

    private const string RowSelect = "SELECT r.Id, r.MovieId, r.UserId, r.Rating, r.Content, r.CreatedAt, r.UpdatedAt, r.HiddenBy, r.HiddenAt, r.HiddenReason," +
                                     " u.FullName AS CustomerName, m.Title AS MovieTitle, h.FullName AS HiddenByName" +
                                     " FROM MovieReviews r JOIN Users u ON u.Id = r.UserId JOIN Movies m ON m.Id = r.MovieId LEFT JOIN Users h ON h.Id = r.HiddenBy";

    private static MovieReviewRow ToRow(DataRow r) => new(FromDataRow(r), r.GetString("CustomerName"), r.GetString("MovieTitle"), r.GetStringN("HiddenByName"));

    /// <summary>Đánh giá đang hiện của một phim, mới nhất trước (theo lúc gửi hoặc lúc sửa), từ vị trí offset, tối đa take dòng.</summary>
    public static List<MovieReviewRow> VisibleForMovie(int movieId, int offset, int take)
    {
        var sql = RowSelect + " WHERE r.MovieId = @1 AND r.HiddenAt IS NULL ORDER BY COALESCE(r.UpdatedAt, r.CreatedAt) DESC, r.Id DESC OFFSET @2 ROWS FETCH NEXT @3 ROWS ONLY";
        return DBUtil.QueryDataTable(sql, new List<object> { movieId, offset, take }).Rows.Cast<DataRow>().Select(ToRow).ToList();
    }

    /// <summary>Danh sách cho quản lý (UI A24): tìm trong nhận xét, lọc phim, số sao, trạng thái (visible, hidden); mới nhất trước.</summary>
    public static List<MovieReviewRow> Search(string? q, int? movieId, int? rating, string? state, int offset, int limit, out int total)
    {
        const string where = " WHERE (@1 IS NULL OR r.Content LIKE @1 ESCAPE '!') AND (@2 IS NULL OR r.MovieId = @2) AND (@3 IS NULL OR r.Rating = @3)" +
                             " AND (@4 IS NULL OR (@4 = 'hidden' AND r.HiddenAt IS NOT NULL) OR (@4 = 'visible' AND r.HiddenAt IS NULL))";
        var ps = new List<object> { DBUtil.Value(DalText.LikeContains(q)), DBUtil.Value(movieId), DBUtil.Value(rating), DBUtil.Value(state) };
        const string countSelect = "SELECT COUNT(*) FROM MovieReviews r";
        total = Convert.ToInt32(DBUtil.ExecuteScalar(countSelect + where, ps));
        var sql = RowSelect + where + " ORDER BY COALESCE(r.UpdatedAt, r.CreatedAt) DESC, r.Id DESC OFFSET @5 ROWS FETCH NEXT @6 ROWS ONLY";
        return DBUtil.QueryDataTable(sql, new List<object>(ps) { offset, limit }).Rows.Cast<DataRow>().Select(ToRow).ToList();
    }

    /// <summary>Tổng số đánh giá, số đã ẩn, tổng sao và số lượt đang hiện (thẻ tóm tắt UI A24-02).</summary>
    public static (int Total, int Hidden, int VisibleCount, int VisibleSum) Totals()
    {
        const string sql = "SELECT COUNT(*) AS Total, SUM(CASE WHEN HiddenAt IS NULL THEN 0 ELSE 1 END) AS Hidden," +
                           " SUM(CASE WHEN HiddenAt IS NULL THEN 1 ELSE 0 END) AS VisibleCount, SUM(CASE WHEN HiddenAt IS NULL THEN Rating ELSE 0 END) AS VisibleSum FROM MovieReviews";
        var r = DBUtil.QueryDataTable(sql).Rows[0];
        int N(string c) => r.GetIntN(c) ?? 0;
        return (N("Total"), N("Hidden"), N("VisibleCount"), N("VisibleSum"));
    }

    /// <summary>Phim đã có đánh giá (bộ lọc phim ở A24), theo tên.</summary>
    public static List<(int Id, string Title)> ReviewedMovies() =>
        DBUtil.QueryDataTable("SELECT DISTINCT m.Id, m.Title FROM MovieReviews r JOIN Movies m ON m.Id = r.MovieId ORDER BY m.Title").Rows.Cast<DataRow>()
            .Select(r => (r.GetInt("Id"), r.GetString("Title"))).ToList();

    /// <summary>Ẩn (hiddenBy khác null) hoặc hiện lại (null) một đánh giá; trả số dòng đổi.</summary>
    public static int SetHidden(int id, int? hiddenBy, DateTime? hiddenAt, string? reason, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE MovieReviews SET HiddenBy = @2, HiddenAt = @3, HiddenReason = @4 WHERE Id = @1",
            new List<object> { id, DBUtil.Value(hiddenBy), DBUtil.Value(hiddenAt), DBUtil.Value(reason) }, conn, tx);
}
