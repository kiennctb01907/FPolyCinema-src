using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Services;

/// <summary>Một phim trong khối MOVIE_LIST (SPEC 4.4-02): poster, tên, nhãn tuổi, điểm và số lượt đánh giá (khi có), số hạng khi sắp theo bán chạy.</summary>
public sealed record AgentMovieCard(int Id, string Title, string? PosterUrl, string AgeRating, string AgeExplanation, string? Score, int ReviewCount, int? Rank,
    string Url, string Subline);

/// <summary>Một diễn viên trong get_movie_detail: tên, tên nhân vật, trang nghệ sĩ.</summary>
public sealed record AgentPersonRole(string Name, string? Character, string Url);

/// <summary>Kết quả get_movie_detail (SPEC 4.4-03).</summary>
public sealed record AgentMovieDetail(int Id, string Title, string? PosterUrl, string AgeRating, string AgeExplanation, string Duration, DateTime ReleaseDate,
    string Genres, string Summary, List<string> Directors, List<AgentPersonRole> Actors, string? Score, int ReviewCount, string? ScoreLabel);

/// <summary>Một rạp trong khối CINEMA_LIST (SPEC 4.4-04): ảnh, tên, địa chỉ, khoảng cách (khi phiên có vị trí), số suất (khi lọc theo phim và ngày), chỉ đường.</summary>
public sealed record AgentCinemaCard(int Id, string Name, string Address, string? ImageUrl, double? DistanceKm, string? Distance, int? ShowtimeCount, string MapUrl);

/// <summary>Khối LOCATION_REQUEST (SPEC 4.4-05): câu giải thích và tối đa 3 tỉnh/thành có rạp đang hoạt động.</summary>
public sealed record AgentLocationRequest(string Reason, List<string> Cities);

/// <summary>Bộ công cụ khám phá của trợ lý (SPEC 4.4-02 → 4.4-05, 4.4-07), dùng chung cho LocalAgent và LlmAgent.</summary>
public partial class BookingTools
{
    public const int MaxMovies = 10;
    public const int MaxCinemas = 5;
    public const int MaxLocationCities = 3;
    public const int SummaryLength = 300;
    public const int MaxActors = 5;
    public const string DefaultLocationReason = "Mình cần vị trí hiện tại của bạn để tìm rạp gần nhất. Vị trí chỉ dùng trong cuộc trò chuyện này và không được lưu lại.";

    private MovieCatalogService WebCatalog => _catalog ??= new MovieCatalogService(_clock, new BoxOfficeService(_clock, _rules, new BoxOfficeOptions { CacheSeconds = 0 },
        new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));

    /// <summary>
    /// list_movies: phim đang chiếu (sort hot, rating hoặc newest như SPEC 3.23-30; hot có số hạng cho 10 phim đầu đã có vé) hoặc sắp chiếu (theo ngày khởi chiếu),
    /// lọc thể loại, tối đa 10 phim.
    /// </summary>
    public List<AgentMovieCard> ListMovies(string status, string? sort, string? genre, int limit)
    {
        limit = Math.Clamp(limit, 1, MaxMovies);
        var (now, soon) = WebCatalog.Movies();
        var scores = MovieReviewService.Scores();
        bool Keep(Entities.Movie m) => genre == null || CsvList.Split(m.Genres).Contains(genre);
        int Count(int id) => scores.TryGetValue(id, out var s) ? s.Count : 0;
        if (status == "soon")
            return soon.Where(Keep).Take(limit).Select(m => new AgentMovieCard(m.Id, m.Title, m.PosterUrl, m.AgeRating, StatusDisplay.AgeExplanation(m.AgeRating),
                MovieCatalogService.ScoreOf(scores, m.Id), Count(m.Id), null, $"/movies/{m.Id}", $"Khởi chiếu {Fmt.Date(m.ReleaseDate)}")).ToList();
        return WebCatalog.SortedNow(now.Where(Keep), sort, scores).Take(limit).Select(r => new AgentMovieCard(r.Movie.Id, r.Movie.Title, r.Movie.PosterUrl, r.Movie.AgeRating,
            StatusDisplay.AgeExplanation(r.Movie.AgeRating), MovieCatalogService.ScoreOf(scores, r.Movie.Id), Count(r.Movie.Id), r.Rank, $"/movies/{r.Movie.Id}",
            DevToolsService.MovieSubline(r.Movie))).ToList();
    }

    /// <summary>get_movie_detail: chỉ phim đang hiện trên web khách (đang chiếu hoặc sắp chiếu, khác C); không có thì null.</summary>
    public AgentMovieDetail? GetMovieDetail(int movieId)
    {
        var (now, soon) = WebCatalog.Movies();
        var m = now.Concat(soon).FirstOrDefault(x => x.Id == movieId);
        if (m == null) return null;
        var cast = MoviePersonDAL.CastOf(m.Id, activeOnly: true);
        var scores = MovieReviewService.Scores();
        var s = scores.TryGetValue(m.Id, out var r) && r.Count > 0 ? r : null;
        return new AgentMovieDetail(m.Id, m.Title, m.PosterUrl, m.AgeRating, StatusDisplay.AgeExplanation(m.AgeRating), MovieDisplayRules.Duration(m.DurationMinutes),
            m.ReleaseDate, string.Join(", ", MovieGenreLabels.OfCsv(m.Genres)), AgentReplyRules.Shorten(m.Description, SummaryLength),
            cast.Where(c => c.Role == PersonRole.Director).Select(c => c.Name).ToList(),
            cast.Where(c => c.Role == PersonRole.Actor).Take(MaxActors).Select(c => new AgentPersonRole(c.Name, c.CharacterName, $"/people/{c.Slug}")).ToList(),
            s == null ? null : ReviewRules.FormatScore(s.Average), s?.Count ?? 0, s == null ? null : MovieDisplayRules.RatingLabel(s.Average, s.Count));
    }

    /// <summary>
    /// find_cinemas: tối đa 5 rạp đang hoạt động sắp như SPEC 3.23-08 (vị trí của phiên, nếu không thì tâm tỉnh/thành, nếu không thì theo tên).
    /// Có phim và ngày thì chỉ giữ rạp còn suất mở bán của phim trong ngày đó và ghi số suất. Số km chỉ có khi phiên có vị trí.
    /// </summary>
    public List<AgentCinemaCard> FindCinemas(int? movieId, DateTime? date, string? city, string? query, GeoPoint? location)
    {
        var cities = CityDAL.WithActiveCinemas();
        var key = NlpParser.Normalize(city);
        var chosen = key.Length == 0 ? null : cities.FirstOrDefault(c => NlpParser.Normalize(c.Name) == key) ?? cities.FirstOrDefault(c => NlpParser.Normalize(c.Name).Contains(key));
        var q = MovieSearchRules.CleanQuery(query);
        var cinemas = CinemaDAL.GetActive().Where(c => (chosen == null || c.City == chosen.Name) && MovieSearchRules.Matches(c.Name + " " + c.Address, q)).ToList();
        Dictionary<int, int>? counts = null;
        if (movieId is int mid && date is DateTime d)
        {
            counts = SearchShowtimes(new ShowtimeSearch(new[] { d.Date }, MovieId: mid)).GroupBy(s => s.CinemaId).ToDictionary(g => g.Key, g => g.Count());
            cinemas = cinemas.Where(c => counts.ContainsKey(c.Id)).ToList();
        }
        var order = CinemaProximity.Order(cinemas.Select(c => new CinemaPlace(c.Id, c.Name, GeoDistance.Of(c.Latitude, c.Longitude))), location,
            chosen == null ? null : GeoDistance.Of(chosen.Latitude, chosen.Longitude));
        return order.Take(MaxCinemas).Select(o =>
        {
            var c = cinemas.First(x => x.Id == o.Id);
            return new AgentCinemaCard(c.Id, c.Name, c.Address, c.ImageUrl, o.DistanceKm is double km ? Math.Round(km, 3) : null,
                o.DistanceKm is double k ? GeoDistance.Format(k) : null, counts != null && counts.TryGetValue(c.Id, out var n) ? n : null, CinemaLinks.MapUrl(c));
        }).ToList();
    }

    /// <summary>request_location: câu giải thích và tối đa 3 tỉnh/thành có rạp đang hoạt động cho chip "Tìm rạp ở {tỉnh/thành}". Không đoán vị trí.</summary>
    public AgentLocationRequest RequestLocation(string? reason) =>
        new(string.IsNullOrWhiteSpace(reason) ? DefaultLocationReason : reason.Trim(), CityDAL.WithActiveCinemas().Take(MaxLocationCities).Select(c => c.Name).ToList());

    /// <summary>Khoảng cách (km) từ vị trí của phiên tới từng rạp đang hoạt động có tọa độ (để sắp khối SHOWTIME_LIST, SPEC 4.4-07).</summary>
    public Dictionary<int, double> CinemaDistances(GeoPoint location) =>
        CinemaDAL.GetActive().Select(c => (c.Id, P: GeoDistance.Of(c.Latitude, c.Longitude))).Where(x => x.P != null)
            .ToDictionary(x => x.Id, x => GeoDistance.Km(location, x.P!.Value));
}

/// <summary>
/// Bọc bộ công cụ để ghi các bước đã làm trong lượt (SPEC 4.4-08): mỗi lần gọi công cụ là một bước, đổi sang câu tiếng Việt (CONTRACTS C3-60)
/// kèm số kết quả. Bước không ghi tham số nào, kể cả vị trí; Catalog và CinemaDistances là tra cứu nội bộ nên không thành bước.
/// </summary>
public sealed class TracedTools : IBookingTools
{
    private readonly IBookingTools _inner;
    private readonly List<AgentStep> _steps;

    public TracedTools(IBookingTools inner, List<AgentStep> steps)
    {
        _inner = inner is TracedTools t ? t._inner : inner;
        _steps = steps;
    }

    private T Rec<T>(string tool, T result, Func<T, int?> count, bool located = false)
    {
        _steps.Add(AgentReplyRules.Step(tool, located, count(result)));
        return result;
    }

    public AgentCatalog Catalog(int? cinemaId) => _inner.Catalog(cinemaId);
    public DateTime Now => _inner.Now;
    public TimeSpan DayStart => _inner.DayStart;
    public List<AgentShowtime> SearchShowtimes(ShowtimeSearch q) => Rec("search_showtimes", _inner.SearchShowtimes(q), r => r.Count);
    public AgentSeatPick? GetBestSeats(int showtimeId, int quantity, string? persona) => Rec("get_best_seats", _inner.GetBestSeats(showtimeId, quantity, persona), r => r?.Seats.Count ?? 0);
    public AgentItem? FindCombo(string query, int quantity, int? cinemaId) => Rec("find_combo", _inner.FindCombo(query, quantity, cinemaId), r => r == null ? 0 : 1);
    public AgentRuleCheck CheckRules(int showtimeId, int quantity, int? userId, bool forChild) => Rec("check_rules", _inner.CheckRules(showtimeId, quantity, userId, forChild), _ => null);
    public AgentCard? BuildPreview(int showtimeId, IReadOnlyList<int> seatIds, IReadOnlyList<AgentItem> items, string? persona, IReadOnlyList<string>? notes = null) =>
        Rec("build_preview", _inner.BuildPreview(showtimeId, seatIds, items, persona, notes), r => r == null ? 0 : 1);
    public List<AgentMovieCard> ListMovies(string status, string? sort, string? genre, int limit) => Rec("list_movies", _inner.ListMovies(status, sort, genre, limit), r => r.Count);
    public AgentMovieDetail? GetMovieDetail(int movieId) => Rec("get_movie_detail", _inner.GetMovieDetail(movieId), r => r == null ? 0 : 1);
    public List<AgentCinemaCard> FindCinemas(int? movieId, DateTime? date, string? city, string? query, GeoPoint? location) =>
        Rec("find_cinemas", _inner.FindCinemas(movieId, date, city, query, location), r => r.Count, located: location != null);
    public AgentLocationRequest RequestLocation(string? reason) => Rec("request_location", _inner.RequestLocation(reason), _ => null);
    public Dictionary<int, double> CinemaDistances(GeoPoint location) => _inner.CinemaDistances(location);
}
