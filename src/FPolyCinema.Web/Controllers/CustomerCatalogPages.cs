using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.ViewModels;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// Dựng ViewModel cho các trang web khách (lớp giao diện, dùng chung cho các controller của khách; SPEC 8.5-01, UI C1, C2): trang chủ, danh sách phim, chi tiết phim, lịch chiếu lọc theo rạp, ngày, định dạng, ngôn ngữ, thực đơn bắp nước.
/// Ngày là ngày vận hành (suất trước 06:00 thuộc ngày hôm trước). Suất đã qua giờ bán online thì ẩn; suất hết ghế hiện "Hết vé".
/// </summary>
public class CustomerCatalogPages
{
    private readonly IClock _clock;
    private readonly CinemaRules _rules;
    private readonly InventoryService _inventory;
    private readonly DiscoveryOptions _discovery;
    private readonly MovieCatalogService _catalog;

    public CustomerCatalogPages(IClock clock, CinemaRules rules, InventoryService inventory, DiscoveryOptions? discovery = null, BoxOfficeService? boxOffice = null)
    {
        _clock = clock;
        _rules = rules;
        _inventory = inventory;
        _discovery = discovery ?? new DiscoveryOptions();
        _catalog = new MovieCatalogService(clock, boxOffice ?? new BoxOfficeService(clock, rules, new BoxOfficeOptions { CacheSeconds = 0 },
            new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions())));
    }

    /// <summary>Số ngày tối thiểu của dải chip ngày và khoảng xét phim đang chiếu.</summary>
    public const int ScheduleDays = MovieCatalogService.ScheduleDays;

    public static string BookUrl(int movieId) => $"/movies/{movieId}#lich-chieu";

    /// <summary>Thẻ phim; scores là điểm đánh giá đang hiện theo phim (chip "★ 4,3" khi phim có đánh giá, UI C8-02).</summary>
    public static MovieCardVm Card(Movie m, bool bookable, IReadOnlyDictionary<int, ReviewSummary>? scores = null) =>
        new(m.Id, m.Title, m.PosterUrl, m.AgeRating, DevToolsService.MovieSubline(m), bookable ? BookUrl(m.Id) : $"/movies/{m.Id}", bookable ? "Đặt vé" : "Xem chi tiết",
            ScoreOf(scores, m.Id));

    /// <summary>Điểm đã định dạng ("4,3") của một phim, null nếu chưa có đánh giá đang hiện.</summary>
    public static string? ScoreOf(IReadOnlyDictionary<int, ReviewSummary>? scores, int movieId) => MovieCatalogService.ScoreOf(scores, movieId);

    /// <summary>
    /// Danh sách phim C8 (SPEC 3.22-03): tìm theo tên không phân biệt hoa thường và dấu; lọc thể loại, nhãn tuổi;
    /// định dạng chỉ áp cho phim đang chiếu (có suất định dạng đó trong 7 ngày tới). Tham số lạ bị bỏ qua.
    /// </summary>
    public MoviesVm MovieList(string? tab, string? q, string? genre, string? age, string? format, string? sort = null)
    {
        var (now, soon) = Movies();
        var genres = MovieGenreDAL.GetAll().Where(g => g.Active).OrderBy(g => g.Name).Select(g => (g.Code, g.Name)).ToList();
        var ages = AgeRating.All.Where(a => a != AgeRating.C).ToList();
        var vm = new MoviesVm
        {
            Tab = tab == "soon" ? "soon" : "now",
            Q = MovieSearchRules.CleanQuery(q),
            Genre = genres.Any(g => g.Code == genre) ? genre : null,
            Age = ages.Contains(age ?? string.Empty) ? age : null,
            Format = AuditoriumFormat.All.Contains(format) ? format : null,
            Sort = BoxOfficeRules.NormalizeSort(sort),
            Genres = genres, Ages = ages, Formats = AuditoriumFormat.All.ToList(),
        };
        bool Keep(Movie m) => MovieSearchRules.Matches(m.Title, vm.Q)
            && (vm.Genre == null || CsvList.Split(m.Genres).Contains(vm.Genre))
            && (vm.Age == null || m.AgeRating == vm.Age);
        var formatsByMovie = vm.Format == null ? null : UpcomingFormatsByMovie();
        var scores = MovieReviewService.Scores();
        vm.NowShowing = SortedNow(now.Where(Keep).Where(m => formatsByMovie == null || (formatsByMovie.TryGetValue(m.Id, out var fs) && fs.Contains(vm.Format!))), vm.Sort, scores);
        vm.ComingSoon = soon.Where(Keep).Select(m => Card(m, false, scores) with { Subline = $"Khởi chiếu {Fmt.Date(m.ReleaseDate)}" }).ToList();
        return vm;
    }

    /// <summary>Định dạng phòng của các suất còn bán trong 7 ngày tới, theo phim.</summary>
    private Dictionary<int, HashSet<string>> UpcomingFormatsByMovie()
    {
        var now = _clock.Now;
        var to = PricingCalculator.OperatingDate(now).AddDays(ScheduleDays).Add(PricingCalculator.NightCutoff);
        return ShowtimeDAL.ForCustomer(null, null, now, to, now)
            .Where(r => SeatHoldRules.IsSalesOpen(r.FeatureStartTime, r.OperationalStatus, BillChannel.Online, now, _rules))
            .GroupBy(r => r.MovieId).ToDictionary(g => g.Key, g => g.Select(r => r.AuditoriumFormat).ToHashSet());
    }

    // ------------------------------------------------------------------ rạp (UI C9, SPEC 3.22-01, 3.22-02)

    /// <summary>
    /// Liên kết "Chỉ đường" (SPEC 3.23-09): rạp có tọa độ thì mở chỉ đường tới tọa độ; chưa có thì tìm theo tên và địa chỉ (SPEC 3.22-01).
    /// Chỉ chứa tọa độ, địa chỉ công khai của rạp, không có dữ liệu của khách.
    /// </summary>
    public static string MapUrl(Cinema c) => CinemaLinks.MapUrl(c);

    /// <summary>Địa chỉ iframe bản đồ của rạp (SPEC 3.23-10); rạp chưa có tọa độ thì null (không hiện nút "Bản đồ").</summary>
    public static string? MapEmbedUrl(Cinema c) => CinemaLinks.MapEmbedUrl(c);

    /// <summary>Tọa độ của thẻ rạp, null khi chưa có.</summary>
    private static GeoPoint? PointOf(CinemaCardVm c) => GeoDistance.Of(c.Lat, c.Lng);

    /// <summary>Giờ mở cửa hằng ngày theo OperatingDayStart.</summary>
    public string OpenHours() => $"Mở cửa từ {_rules.OperatingDayStart:hh\\:mm} hằng ngày";

    /// <summary>
    /// Danh sách rạp đang hoạt động (SPEC 3.22-01, 3.23-07, 3.23-08): lọc theo tỉnh/thành (tên lạ bị bỏ qua) và ô tìm tên hoặc địa chỉ
    /// (không phân biệt hoa thường và dấu); đã chọn tỉnh/thành thì sắp theo khoảng cách tới tâm tỉnh/thành, còn lại theo tên.
    /// Sắp theo vị trí của khách do NearbyCinemas trả về cho trình duyệt (vị trí không qua đường dẫn của trang).
    /// </summary>
    public CinemasVm Cinemas(string? city = null, string? q = null)
    {
        var cities = CityDAL.WithActiveCinemas();
        var chosen = cities.FirstOrDefault(c => c.Name == city);
        var query = MovieSearchRules.CleanQuery(q);
        var cards = FilterCards(CinemaCards(null), chosen?.Name, query);
        var order = CinemaProximity.Order(cards.Select(c => new CinemaPlace(c.Id, c.Name, PointOf(c))), null, chosen == null ? null : GeoDistance.Of(chosen.Latitude, chosen.Longitude));
        return new CinemasVm { Cinemas = order.Select(o => cards.First(c => c.Id == o.Id)).ToList(), Cities = cities, City = chosen?.Name, Q = query };
    }

    private static List<CinemaCardVm> FilterCards(List<CinemaCardVm> cards, string? city, string? query) =>
        cards.Where(c => (city == null || c.City == city) && MovieSearchRules.Matches(c.Name + " " + c.Address, query)).ToList();

    /// <summary>
    /// Rạp đang hoạt động sắp theo khoảng cách tới vị trí của khách (SPEC 3.23-05, 3.23-08), cùng bộ lọc tỉnh/thành và ô tìm như trang rạp.
    /// Tọa độ sai thì như không có vị trí (sắp theo tâm tỉnh/thành hoặc theo tên, không có số km). Không ghi vị trí vào đâu cả.
    /// </summary>
    public List<NearbyCinemaVm> NearbyCinemas(double? lat, double? lng, string? city = null, string? q = null)
    {
        var user = GeoDistance.Parse(lat, lng);
        var cities = CityDAL.WithActiveCinemas();
        var chosen = cities.FirstOrDefault(c => c.Name == city);
        var cinemas = CinemaDAL.GetActive().Select(c => (c.Id, c.Name, c.Address, c.City, Point: GeoDistance.Of(c.Latitude, c.Longitude))).ToList();
        var query = MovieSearchRules.CleanQuery(q);
        var kept = cinemas.Where(c => (chosen == null || c.City == chosen.Name) && MovieSearchRules.Matches(c.Name + " " + c.Address, query)).ToList();
        var order = CinemaProximity.Order(kept.Select(c => new CinemaPlace(c.Id, c.Name, c.Point)), user,
            chosen == null ? null : GeoDistance.Of(chosen.Latitude, chosen.Longitude));
        return order.Select((o, i) => new NearbyCinemaVm(o.Id, kept.First(c => c.Id == o.Id).Name, o.DistanceKm is double km ? Math.Round(km, 3) : null,
            o.DistanceKm is double d ? GeoDistance.Format(d) : null, i == 0 && o.DistanceKm != null)).ToList();
    }

    private List<CinemaCardVm> CinemaCards(int? cinemaId)
    {
        var now = _clock.Now;
        var from = PricingCalculator.OperatingDate(now).Add(PricingCalculator.NightCutoff);
        var open = ShowtimeDAL.ForCustomer(cinemaId, null, from, from.AddDays(1), now)
            .Where(r => r.FreeSeats > 0 && SeatHoldRules.IsSalesOpen(r.FeatureStartTime, r.OperationalStatus, BillChannel.Online, now, _rules))
            .GroupBy(r => r.CinemaId).ToDictionary(g => g.Key, g => g.Count());
        var rooms = CinemaDAL.ActiveRooms(cinemaId);
        var order = AuditoriumFormat.All.ToList();
        return CinemaDAL.GetActive().Where(c => cinemaId == null || c.Id == cinemaId).Select(c =>
        {
            var mine = rooms.Where(r => r.CinemaId == c.Id).ToList();
            var formats = mine.Select(r => r.Format).Distinct().OrderBy(f => order.IndexOf(f) is var i && i < 0 ? 99 : i).ToList();
            return new CinemaCardVm(c.Id, c.Name, c.Address, c.Phone, OpenHours(), formats, mine.Count, open.TryGetValue(c.Id, out var n) ? n : 0, MapUrl(c),
                c.City, c.District, c.ImageUrl, MapEmbedUrl(c), c.Latitude, c.Longitude);
        }).ToList();
    }

    /// <summary>Chi tiết rạp: phòng đang hoạt động và lịch chiếu 7 ngày gom theo phim; rạp không có hoặc đã ngưng thì null.</summary>
    public CinemaDetailVm? CinemaDetail(int id, DateTime? date, string? format, string? language)
    {
        var card = CinemaCards(id).FirstOrDefault();
        if (card == null) return null;
        var f = Filter(date, format, language, id, $"/cinemas/{id}");
        var movies = MovieDAL.GetAll().ToDictionary(m => m.Id);
        var scores = MovieReviewService.Scores();
        var rows = Rows(f, null);
        return new CinemaDetailVm
        {
            Cinema = card,
            Rooms = CinemaDAL.ActiveRooms(id),
            Filter = f,
            Groups = rows.GroupBy(r => r.MovieId).Select(g => (Movie: movies[g.Key], Rows: g)).OrderBy(x => x.Movie.Title).Select(x =>
                new ScheduleGroupVm(x.Movie.Title, Meta(x.Movie, Array.Empty<string>()), x.Movie.AgeRating, x.Movie.PosterUrl, $"/movies/{x.Movie.Id}",
                    ByFormat(x.Rows), ScoreOf(scores, x.Movie.Id))).ToList(),
        };
    }

    /// <summary>Phim đang chiếu (có suất trong 7 ngày tới) và sắp chiếu (khởi chiếu sau hôm nay, chưa có suất).</summary>
    public (List<Movie> Now, List<Movie> Soon) Movies() => _catalog.Movies();

    /// <summary>
    /// Thẻ phim đang chiếu theo cách sắp (SPEC 3.23-30): "Bán chạy" dùng số vé 7 ngày vận hành gần nhất (BoxOfficeService) và gắn số thứ hạng
    /// cho 10 thẻ đầu (chỉ phim đã có vé); "Đánh giá cao", "Mới nhất" không có số thứ hạng.
    /// </summary>
    public List<MovieCardVm> SortedNow(IEnumerable<Movie> movies, string? sort, IReadOnlyDictionary<int, ReviewSummary> scores)
        => _catalog.SortedNow(movies, sort, scores).Select(r => Card(r.Movie, true, scores) with { Rank = r.Rank }).ToList();

    /// <summary>Số phim tối đa của hero xoay vòng trang chủ (UI C1-02).</summary>
    public const int HeroSlides = 5;

    public HomeVm Home(int? cinemaId, string? tab, string? sort = null)
    {
        var (nowShowing, soon) = Movies();
        var drinks = DrinkDAL.GetAll().Where(d => d.Active && d.IsCombo).OrderBy(d => d.Price).ToList();
        var portions = cinemaId is int cid ? _inventory.Portions(cid, drinks) : drinks.ToDictionary(d => d.Id, d => d.IsSoldOut ? 0 : 1);
        var scores = MovieReviewService.Scores();
        return new HomeVm
        {
            Slides = _catalog.SortedNow(nowShowing, BoxOfficeRules.SortHot, scores).Take(HeroSlides).Select(r => new FeaturedMovieVm(r.Movie.Id, r.Movie.Title, r.Movie.AgeRating,
                r.Movie.PosterUrl, Meta(r.Movie, FeaturedFormats(r.Movie.Id, cinemaId)), r.Movie.TrailerUrl, BookUrl(r.Movie.Id), r.Movie.BackdropUrl, r.Movie.Tagline,
                ScoreOf(scores, r.Movie.Id), r.Rank)).ToList(),
            NowShowing = SortedNow(nowShowing, sort, scores),
            Sort = BoxOfficeRules.NormalizeSort(sort),
            ComingSoon = soon.Select(m => Card(m, false, scores) with { Subline = $"Khởi chiếu {Fmt.Date(m.ReleaseDate)}" }).ToList(),
            Combos = drinks.Take(4).Select(d => new FoodCardVm(d.Id, d.Name, d.Image, d.Price, portions.TryGetValue(d.Id, out var p) && p <= 0)).ToList(),
            Promos = VoucherDAL.PublicPromos(_clock.Now).Take(4).ToList(),
            Cinemas = CinemaDAL.GetActive(),
            CinemaId = cinemaId,
            Tab = tab == "soon" ? "soon" : "now",
        };
    }

    /// <summary>Dòng "thể loại · thời lượng · định dạng" của hero (UI C1-02); định dạng là định dạng phòng của các suất sắp tới, ví dụ "2D, IMAX".</summary>
    public static string Meta(Movie m, IEnumerable<string> formats)
    {
        var genres = MovieGenreLabels.OfCsv(m.Genres).Take(2);
        return string.Join(" · ", new[] { string.Join(", ", genres), Fmt.Duration(m.DurationMinutes), string.Join(", ", formats) }.Where(x => !string.IsNullOrEmpty(x)));
    }

    /// <summary>Định dạng phòng (2D, 3D, IMAX, 4DX) của các suất còn bán trong 7 ngày tới, theo rạp đang chọn.</summary>
    private List<string> FeaturedFormats(int movieId, int? cinemaId)
    {
        var now = _clock.Now;
        var to = PricingCalculator.OperatingDate(now).AddDays(ScheduleDays).Add(PricingCalculator.NightCutoff);
        var order = new[] { "2D", "3D", "IMAX", "4DX" };
        return ShowtimeDAL.ForCustomer(cinemaId, movieId, now, to, now).Select(r => r.AuditoriumFormat).Distinct()
            .OrderBy(x => Array.IndexOf(order, x) is var i && i < 0 ? 99 : i).ToList();
    }

    // ------------------------------------------------------------------ lịch chiếu

    /// <summary>
    /// Số ngày của dải chip ngày (SPEC 3.23-34): tới ngày vận hành xa nhất có suất công khai của rạp, phim đang xem; tối thiểu 7, tối đa Discovery:ScheduleDaysAhead.
    /// </summary>
    public int DayCount(int? cinemaId, int? movieId, DateTime now, DateTime today)
    {
        int max = Math.Max(ScheduleDays, _discovery.ScheduleDaysAhead);
        var last = ShowtimeDAL.LastPublicStart(cinemaId, movieId, now, today.AddDays(max).Add(PricingCalculator.NightCutoff));
        int need = last is DateTime l ? (PricingCalculator.OperatingDate(l) - today).Days + 1 : ScheduleDays;
        return Math.Clamp(need, ScheduleDays, max);
    }

    private ScheduleFilterVm Filter(DateTime? date, string? format, string? language, int? cinemaId, string basePath, int? movieId = null)
    {
        var now = _clock.Now;
        var today = PricingCalculator.OperatingDate(now);
        int days = DayCount(cinemaId, movieId, now, today);
        var d = date?.Date ?? today;
        if (d < today || d >= today.AddDays(days)) d = today;
        return new ScheduleFilterVm
        {
            Days = Enumerable.Range(0, days).Select(i => today.AddDays(i)).ToList(),
            Date = d, Today = today,
            Format = AuditoriumFormat.All.Contains(format) ? format : null,
            Language = LanguageFormat.All.Contains(language) ? language : null,
            CinemaId = cinemaId, Cinemas = CinemaDAL.GetActive(), BasePath = basePath, Cities = CityDAL.WithActiveCinemas(),
            Formats = AuditoriumFormat.All.ToList(), Languages = LanguageFormat.All.ToList(),
        };
    }

    /// <summary>Các suất của một ngày vận hành đã lọc; bỏ suất đã hết giờ bán online.</summary>
    private List<CustomerShowtimeRow> Rows(ScheduleFilterVm f, int? movieId)
    {
        var now = _clock.Now;
        var from = f.Date.Add(PricingCalculator.NightCutoff);
        return ShowtimeDAL.ForCustomer(f.CinemaId, movieId, from, from.AddDays(1), now)
            .Where(r => SeatHoldRules.IsSalesOpen(r.FeatureStartTime, r.OperationalStatus, BillChannel.Online, now, _rules))
            .Where(r => f.Format == null || r.AuditoriumFormat == f.Format)
            .Where(r => f.Language == null || r.LanguageFormat == f.Language)
            .ToList();
    }

    private ShowtimeChipVm Chip(CustomerShowtimeRow r) => new(r.ShowtimeId, r.StartTime, r.EndTime, r.FreeSeats, r.FreeSeats <= 0,
        OnlineAgeRules.CurfewNotice(r.StartTime, r.EndTime, _rules.ChildU13LatestEnd, _rules.ChildU16LatestEnd), $"/booking/{r.ShowtimeId}", r.TotalSeats);

    private List<FormatGroupVm> ByFormat(IEnumerable<CustomerShowtimeRow> rows) =>
        rows.GroupBy(r => (r.AuditoriumFormat, r.LanguageFormat)).OrderBy(g => g.Key.AuditoriumFormat).ThenBy(g => g.Key.LanguageFormat)
            .Select(g => new FormatGroupVm($"{g.Key.AuditoriumFormat} · {StatusDisplay.Of(StatusDisplay.Language, g.Key.LanguageFormat).Label}",
                g.OrderBy(r => r.StartTime).Select(Chip).ToList())).ToList();

    public MovieDetailVm? MovieDetail(int id, DateTime? date, string? format, string? language, int? cinemaId)
    {
        var m = MovieDAL.GetById(id);
        if (m == null || !m.Active || m.AgeRating == AgeRating.C) return null;
        var f = Filter(date, format, language, cinemaId, $"/movies/{id}", id);
        var rows = Rows(f, id);
        var now = _clock.Now;
        var today = PricingCalculator.OperatingDate(now);
        // SPEC 3.23-23: phim khởi chiếu sau hôm nay có khối đếm ngược; có suất chiếu sớm thì đếm tới suất chiếu sớm đầu tiên
        DateTime? early = m.ReleaseDate.Date > today ? ShowtimeDAL.FirstEarlyShowStart(m.Id, now, m.ReleaseDate) : null;
        var target = m.ReleaseDate.Date > today ? MovieDisplayRules.CountdownTarget(m.ReleaseDate, early, now) : null;
        return new MovieDetailVm
        {
            Cast = MoviePersonDAL.CastOf(m.Id, activeOnly: true),
            CountdownTarget = target,
            CountdownToEarlyShow = early != null && target == early,
            EarlyShowDate = m.EarlyShowDate is DateTime e && e.Date >= today ? e.Date : null,
            TrailerEmbedUrl = MovieDisplayRules.TrailerEmbedUrl(m.TrailerUrl),
            Movie = m,
            DistributorName = m.DistributorId is int did ? DistributorDAL.GetById(did)?.Name : null,
            Genres = MovieGenreLabels.OfCsv(m.Genres).ToList(),
            Languages = StatusDisplay.LabelsOfCsv(StatusDisplay.Language, m.LanguageFormats).ToList(),
            Warnings = StatusDisplay.LabelsOfCsv(StatusDisplay.Warning, m.ContentWarnings).ToList(),
            Filter = f,
            Groups = rows.GroupBy(r => (r.CinemaId, r.CinemaName)).Select(g => new ScheduleGroupVm(g.Key.CinemaName, null, null, null, null, ByFormat(g), CinemaId: g.Key.CinemaId)).ToList(),
        };
    }

    public ShowtimesVm Showtimes(DateTime? date, string? format, string? language, int? cinemaId)
    {
        var f = Filter(date, format, language, cinemaId, "/showtimes");
        var rows = Rows(f, null);
        var movies = MovieDAL.GetAll().ToDictionary(m => m.Id);
        return new ShowtimesVm
        {
            Filter = f,
            Groups = rows.GroupBy(r => r.MovieId).OrderByDescending(g => g.Count()).Select(g =>
            {
                var m = movies[g.Key];
                // Tất cả rạp: mỗi rạp có suất là một chip để trình duyệt thêm số km khi khách đã cho vị trí (SPEC 3.23-11)
                var cinemas = f.CinemaId == null ? g.Select(r => (r.CinemaId, r.CinemaName)).Distinct().OrderBy(c => c.CinemaName).ToList() : null;
                var sub = f.CinemaId == null ? null : DevToolsService.MovieSubline(m);
                return new ScheduleGroupVm(m.Title, sub, m.AgeRating, m.PosterUrl, $"/movies/{m.Id}", ByFormat(g), Cinemas: cinemas);
            }).ToList(),
        };
    }

    /// <summary>Mua vé nhanh (C1): danh sách phim của rạp, ngày có suất của phim, suất của ngày.</summary>
    public object QuickBuy(int? cinemaId, int? movieId, DateTime? date)
    {
        var now = _clock.Now;
        var today = PricingCalculator.OperatingDate(now);
        var rows = ShowtimeDAL.ForCustomer(cinemaId, movieId, now, today.AddDays(ScheduleDays).Add(PricingCalculator.NightCutoff), now)
            .Where(r => SeatHoldRules.IsSalesOpen(r.FeatureStartTime, r.OperationalStatus, BillChannel.Online, now, _rules)).ToList();
        var movies = rows.GroupBy(r => r.MovieId).Select(g => new { id = g.Key, title = g.First().MovieTitle }).OrderBy(x => x.title).ToList();
        var days = rows.Select(r => PricingCalculator.OperatingDate(r.StartTime)).Distinct().OrderBy(d => d)
            .Select(d => new { value = d.ToString("yyyy-MM-dd"), label = DayLabel(d, today) }).ToList();
        var times = date == null ? new List<object>() : rows.Where(r => PricingCalculator.OperatingDate(r.StartTime) == date.Value.Date)
            .OrderBy(r => r.StartTime).Select(r => (object)new
            {
                id = r.ShowtimeId, label = $"{Fmt.Time(r.StartTime)} · {r.AuditoriumFormat} · {StatusDisplay.Of(StatusDisplay.Language, r.LanguageFormat).Label}" + (r.FreeSeats <= 0 ? " · Hết vé" : string.Empty),
                soldOut = r.FreeSeats <= 0,
            }).ToList();
        return new { movies, days, times };
    }

    /// <summary>"Hôm nay 06/11", "T7 07/11".</summary>
    public static string DayLabel(DateTime d, DateTime today) => (d == today ? "Hôm nay" : Fmt.WeekdayShort(d.DayOfWeek)) + " " + d.ToString("dd/MM");

    /// <summary>
    /// Sơ đồ ghế web khách (UI C3): thêm vùng trung tâm (ghế có BaseViewScore từ Discovery:CenterZoneMinScore, SPEC 3.23-31)
    /// và liên kết "Xem chi tiết loại ghế" (SPEC 3.23-32). POS và màn hình phụ dùng SeatMapVm.From trực tiếp nên không có hai phần này.
    /// </summary>
    public SeatMapVm CustomerSeatMap(SeatMapModel m)
    {
        var vm = SeatMapVm.From(m, showLegend: true);
        vm.CenterZone = CenterZone.Compute(m.Seats.Select(s => (s.Row, s.Col, s.Score)), _discovery.CenterZoneMinScore);
        vm.ShowSeatTypeLink = true;
        return vm;
    }

    /// <summary>Các loại ghế có trong phòng đang xem, theo thứ tự CONTRACTS C3-06, kèm giá vé người lớn thấp nhất của loại đó cho suất này (SPEC 3.23-32).</summary>
    public static List<SeatTypeCardVm> SeatTypes(SeatMapModel m)
    {
        var infos = SeatTypeInfoDAL.GetAll().ToDictionary(i => i.SeatType);
        return SeatType.All.Where(t => m.Seats.Any(s => s.SeatType == t)).Select(t =>
        {
            var info = infos.TryGetValue(t, out var i) ? i : null;
            var price = m.Seats.Where(s => s.SeatType == t && s.Price > 0).Select(s => s.Price).DefaultIfEmpty(0).Min();
            return new SeatTypeCardVm(t, info?.Title ?? StatusDisplay.Of(StatusDisplay.Seat, t).Label, info?.Description ?? string.Empty, info?.ImageUrl, price);
        }).ToList();
    }

    /// <summary>Các suất khác cùng phim, cùng rạp, cùng ngày (bước 1 của C3: đổi suất).</summary>
    public List<CustomerShowtimeRow> OtherTimes(ShowtimeInfo info)
    {
        var now = _clock.Now;
        var day = PricingCalculator.OperatingDate(info.Showtime.StartTime).Add(PricingCalculator.NightCutoff);
        return ShowtimeDAL.ForCustomer(info.Auditorium.CinemaId, info.Movie.Id, day, day.AddDays(1), now)
            .Where(r => SeatHoldRules.IsSalesOpen(r.FeatureStartTime, r.OperationalStatus, BillChannel.Online, now, _rules)).ToList();
    }

    // ------------------------------------------------------------------ thực đơn

    /// <summary>Thực đơn bắp nước; món hết nguyên liệu ở rạp đang chọn hiện "Tạm hết" và không chọn được (SPEC 3.11-13).</summary>
    public MenuVm Menu(int? cinemaId, int? categoryId)
    {
        var drinks = DrinkDAL.GetAll().Where(d => d.Active).OrderBy(d => d.IsCombo ? 0 : 1).ThenBy(d => d.Name).ToList();
        var cid = cinemaId ?? CinemaDAL.GetActive().First().Id;
        var portions = _inventory.Portions(cid, drinks);
        var cats = CategoryDAL.GetActive();
        return new MenuVm
        {
            Categories = cats, CategoryId = categoryId, CinemaName = CinemaDAL.GetById(cid)?.Name ?? string.Empty,
            Items = drinks.Where(d => categoryId == null || d.CategoryId == categoryId)
                .Select(d => (new FoodCardVm(d.Id, d.Name, d.Image, d.Price, portions[d.Id] <= 0), d.CategoryId, d.Description)).ToList(),
        };
    }

    /// <summary>Món bán online của rạp (bước 3 của C3) kèm số lượng đã có trong giỏ.</summary>
    public List<FoodCardVm> BookingDrinks(int cinemaId, Cart? cart)
    {
        var drinks = DrinkDAL.GetAll().Where(d => d.Active).OrderBy(d => d.IsCombo ? 0 : 1).ThenBy(d => d.Price).ToList();
        var portions = _inventory.Portions(cinemaId, drinks);
        return drinks.Select(d => new FoodCardVm(d.Id, d.Name, d.Image, d.Price, portions[d.Id] <= 0, cart?.Items.FirstOrDefault(i => i.DrinkId == d.Id)?.Quantity ?? 0)).ToList();
    }

    /// <summary>Số phần còn bán của từng món (cập nhật "Tạm hết" sau khi giỏ đổi).</summary>
    public Dictionary<int, int> Portions(int cinemaId) => _inventory.Portions(cinemaId, DrinkDAL.GetAll().Where(d => d.Active));

    public static Movie? ActiveMovie(int id) => MovieDAL.GetById(id) is { Active: true } m ? m : null;

    public static BusinessRuleException ShowtimeNotFound() => CategoryService.NotFound("Không tìm thấy suất chiếu.");
}
