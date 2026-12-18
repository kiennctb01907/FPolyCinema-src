using System.Text.RegularExpressions;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using Microsoft.Extensions.Caching.Memory;

namespace FPolyCinema.Web.Services;

/// <summary>Tiêu chí tìm suất đã gộp qua các câu của một phiên hội thoại.</summary>
public sealed class AgentCriteria
{
    public List<DateTime> Dates { get; set; } = new();
    public TimeSpan? TimeFrom { get; set; }
    public TimeSpan? TimeTo { get; set; }
    public int? Quantity { get; set; }
    public string? Genre { get; set; }
    public string? LanguageFormat { get; set; }
    public string? Format { get; set; }
    public string? Persona { get; set; }
    public int? MovieId { get; set; }
    public string? MovieTitle { get; set; }
    public bool Earliest { get; set; }
    public bool ForChild { get; set; }
    public List<ParsedItem> Items { get; set; } = new();
    /// <summary>Suất khách đã chọn từ danh sách gợi ý.</summary>
    public int? ShowtimeId { get; set; }
    /// <summary>Rạp khách đã chọn trong thẻ rạp hoặc chip "Xem suất tại {rạp}" (SPEC 4.4-04).</summary>
    public int? CinemaId { get; set; }
    /// <summary>Khách muốn rạp gần nhất: suất ở rạp gần nhất được ưu tiên (SPEC 4.4-07).</summary>
    public bool Nearest { get; set; }
}

/// <summary>Một lượt trong hội thoại (role là user hoặc assistant).</summary>
public sealed record ChatTurn(string Role, string Text);

/// <summary>Một mục của khung chat để vẽ lại khi mở widget ở trang khác: tin của khách (Answer null) hoặc câu trả lời dạng khối.</summary>
public sealed record AgentLogEntry(string Role, string Text, AgentAnswer? Answer);

/// <summary>
/// Phiên hội thoại của trợ lý (SPEC 4.2-15): giữ trong bộ nhớ của máy chủ theo phiên (cookie fpc_agent). Khách đã đăng nhập thì các tin được lưu thêm vào
/// AgentConversations, AgentMessages (SPEC 4.4-11). Vị trí (Location) chỉ nằm ở đây, không ghi DB, không gửi cho LLM (SPEC 4.4-06).
/// </summary>
public sealed class AgentSession
{
    public AgentSession(string id) => Id = id;
    public string Id { get; }
    /// <summary>
    /// Khóa đánh giá của phiên (AgentFeedback.SessionKey, SPEC 4.4-12): sinh mới mỗi khi phiên được tạo lại (cuộc mới, hết hạn) dù cookie fpc_agent giữ nguyên,
    /// nên câu trả lời số 1 của cuộc mới không trùng khóa với câu trả lời số 1 của cuộc trước.
    /// </summary>
    public string FeedbackKey { get; } = Guid.NewGuid().ToString("N");
    public List<ChatTurn> History { get; } = new();
    public AgentCriteria Criteria { get; set; } = new();
    public AgentCard? Card { get; set; }
    /// <summary>Câu hỏi lại đang chờ khách trả lời: "date", "quantity" hoặc null.</summary>
    public string? Pending { get; set; }
    /// <summary>Danh sách suất vừa gợi ý cho khách chọn.</summary>
    public List<AgentShowtime> LastShowtimes { get; set; } = new();
    /// <summary>Thẻ rạp vừa trả (chip "Xem suất tại {rạp}").</summary>
    public List<AgentCinemaCard> LastCinemas { get; set; } = new();
    /// <summary>Vị trí khách đã chia sẻ trong phiên (chỉ trong bộ nhớ).</summary>
    public GeoPoint? Location { get; set; }
    /// <summary>Tỉnh/thành khách đã chọn khi không chia sẻ vị trí.</summary>
    public string? City { get; set; }
    /// <summary>Các bước của lượt đang trả lời (SPEC 4.4-08).</summary>
    public List<AgentStep> Steps { get; } = new();
    /// <summary>Chip của câu trả lời gần nhất.</summary>
    public List<AgentChip>? Chips { get; set; }
    /// <summary>Cuộc trò chuyện đang lưu (khách đã đăng nhập) và chủ của nó.</summary>
    public int? ConversationId { get; set; }
    public int? ConversationUserId { get; set; }
    /// <summary>Số câu trả lời đã có trong phiên: thứ tự câu trả lời cho AgentFeedback (SPEC 4.4-12).</summary>
    public int AnswerCount { get; set; }
    /// <summary>Bộ máy đã trả lời từng câu (theo thứ tự câu trả lời).</summary>
    public Dictionary<int, string> Engines { get; } = new();
    /// <summary>Lựa chọn "Có ích" của khách theo thứ tự câu trả lời.</summary>
    public Dictionary<int, bool> Feedback { get; } = new();
    /// <summary>Khung chat để vẽ lại (tối đa 40 mục).</summary>
    public List<AgentLogEntry> Transcript { get; } = new();

    /// <summary>Xóa ngữ cảnh tìm suất và thẻ đặt vé, giữ vị trí và cuộc trò chuyện.</summary>
    public void ClearBooking()
    {
        Card = null;
        Criteria = new AgentCriteria();
        Pending = null;
        LastShowtimes.Clear();
        LastCinemas.Clear();
    }
}

/// <summary>
/// Câu trả lời của một bộ máy: lời nhắn, thẻ đặt vé (nếu có), danh sách suất, cùng các danh sách phim, rạp và lời xin vị trí lấy từ kết quả công cụ.
/// BookingAgentService đổi nó thành các khối (AgentBlock), chip và bước.
/// </summary>
public sealed record AgentReply(string Text, AgentCard? Card, List<AgentShowtime> Showtimes, string Engine)
{
    public List<AgentMovieCard> Movies { get; init; } = new();
    public List<AgentCinemaCard> Cinemas { get; init; } = new();
    public AgentLocationRequest? Location { get; init; }
}

/// <summary>Ngữ cảnh người hỏi: tài khoản khách (nếu đã đăng nhập) và rạp đang chọn.</summary>
public sealed record AgentContext(int? UserId, int? CinemaId);

/// <summary>Kho phiên hội thoại trong bộ nhớ (IMemoryCache, hết hạn trượt 30 phút).</summary>
public class AgentSessionStore
{
    public const string CookieName = "fpc_agent";
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);
    private readonly IMemoryCache _cache;

    public AgentSessionStore(IMemoryCache cache) => _cache = cache;

    public AgentSession Get(string id) =>
        _cache.GetOrCreate("agent:" + id, e => { e.SlidingExpiration = Idle; return new AgentSession(id); })!;

    public void Clear(string id) => _cache.Remove("agent:" + id);
}

/// <summary>
/// LocalAgent (SPEC 4.2-01): bộ máy mặc định, không cần mạng. NlpParser trích các trường rồi gọi bộ công cụ theo luồng cố định:
/// search_showtimes → check_rules → get_best_seats → find_combo → build_preview. Thiếu thông tin bắt buộc (ngày, số người) thì hỏi lại đúng một câu ngắn.
/// Các ý khám phá (SPEC 4.4-10): phim hot, phim sắp chiếu (list_movies), thông tin phim (get_movie_detail), rạp gần hoặc rạp ở một tỉnh/thành (find_cinemas,
/// chưa có vị trí thì request_location). Mọi lời gọi công cụ đi qua TracedTools để ghi bước (SPEC 4.4-08). Không giữ ghế, không thanh toán (SPEC 4.2-08).
/// </summary>
public class LocalAgent
{
    public const string EngineName = "local";
    public const int MovieListSize = 6;

    private readonly IBookingTools _tools;
    private IBookingTools _t;

    public LocalAgent(IBookingTools tools)
    {
        _tools = tools;
        _t = tools;
    }

    private static AgentReply Reply(string text, AgentCard? card = null, List<AgentShowtime>? list = null) =>
        new(text, card, list ?? new List<AgentShowtime>(), EngineName);

    public AgentReply Handle(AgentSession session, string? text, int? pickShowtimeId, AgentContext ctx, int? pickCinemaId = null)
    {
        _t = new TracedTools(_tools, session.Steps);
        var catalog = _t.Catalog(ctx.CinemaId);
        var today = PricingCalculator.OperatingDate(_t.Now);
        var intent = NlpParser.Parse(text, today, _t.DayStart, catalog.Movies, catalog.Drinks, catalog.Cities);

        switch (intent.Command)
        {
            case AgentCommand.Reset:
                session.ClearBooking();
                return Reply("Mình đã xóa thẻ đặt vé. Bạn muốn xem phim gì, vào lúc nào?");
            case AgentCommand.AddItems:
                return AddItems(session, intent, ctx);
            case AgentCommand.NextShowtime:
                return NextShowtime(session, ctx);
        }

        switch (intent.Ask)
        {
            case AgentAsk.HotMovies: return MovieList(session, "now", intent.Genre);
            case AgentAsk.SoonMovies: return MovieList(session, "soon", intent.Genre);
            case AgentAsk.MovieDetail: return Detail(session, intent);
            case AgentAsk.NearCinemas:
            case AgentAsk.CityCinemas:
                if (pickCinemaId == null && pickShowtimeId == null) return Cinemas(session, intent, today);
                break;
        }

        // Câu yêu cầu mới đủ ý (có số người và tiêu chí tìm suất) thì bắt đầu tiêu chí mới; câu ngắn bổ sung thì gộp vào tiêu chí đang có
        if (intent.Quantity != null && intent.HasSearchCriteria) session.Criteria = new AgentCriteria();
        var c = session.Criteria;
        // Trả lời câu hỏi lại bằng một con số ("3")
        if (session.Pending == "quantity" && intent.Quantity == null && Regex.Match(text ?? string.Empty, @"^\s*(\d{1,2})\s*$") is { Success: true } bare)
            intent.Quantity = Math.Clamp(int.Parse(bare.Groups[1].Value), 1, 10);

        bool understood = intent.HasSearchCriteria || intent.Quantity != null || intent.Persona != null || intent.Items.Count > 0 || pickShowtimeId != null
                          || pickCinemaId != null || intent.Nearest;
        if (!understood)
            return Reply("Mình chưa hiểu ý bạn. Bạn có thể nói như: \"Tối thứ 7 này 3 người xem phim hành động phụ đề sau 19h, 3 ghế đẹp nhất\", \"Phim đang hot\" hoặc \"Rạp gần tôi\".");

        Merge(c, intent);
        if (pickShowtimeId is int picked) c.ShowtimeId = picked;
        if (pickCinemaId is int pc) { c.CinemaId = pc; c.ShowtimeId = null; }

        // Chỉ tìm suất (câu hỏi, hoặc vừa chọn một rạp mà chưa nói số người)
        if ((intent.SearchOnly || (pickCinemaId != null && c.Quantity == null)) && c.ShowtimeId == null)
        {
            session.Pending = null;
            var found = Located(session, _t.SearchShowtimes(Search(c, ctx)), byDistance: true);
            session.LastShowtimes = found.Take(6).ToList();
            if (found.Count == 0) return Reply($"Mình chưa tìm thấy suất nào {Describe(c)}{AtCinema(session, c)}. Bạn thử đổi ngày, giờ hoặc thể loại nhé.");
            return Reply($"Có {found.Count} suất {Describe(c)}{AtCinema(session, c)}. Bạn chọn một suất để mình gợi ý ghế:", list: session.LastShowtimes);
        }

        // Đặt vé: cần ngày (hoặc "suất gần nhất" hay đã chọn suất) và số người
        bool hasWhen = c.Dates.Count > 0 || c.Earliest || c.ShowtimeId != null || c.Nearest;
        if (!hasWhen && c.Quantity == null) { session.Pending = "date"; return Reply("Bạn muốn xem ngày nào và đi mấy người?"); }
        if (!hasWhen) { session.Pending = "date"; return Reply("Bạn muốn xem vào ngày nào?"); }
        if (c.Quantity == null) { session.Pending = "quantity"; return Reply("Bạn đi mấy người?"); }
        session.Pending = null;

        List<AgentShowtime> candidates;
        if (c.ShowtimeId is int sid)
        {
            candidates = _t.SearchShowtimes(new ShowtimeSearch(Array.Empty<DateTime>(), CinemaId: null)).Where(s => s.ShowtimeId == sid).ToList();
            if (candidates.Count == 0) { c.ShowtimeId = null; return Reply("Suất này đã hết giờ bán online. Bạn chọn suất khác nhé."); }
        }
        else candidates = _t.SearchShowtimes(Search(c, ctx));
        if (candidates.Count == 0 && ctx.CinemaId != null && c.ShowtimeId == null && c.CinemaId == null)
            candidates = _t.SearchShowtimes(Search(c, ctx) with { CinemaId = null });
        // "Gần nhất" khi phiên có vị trí: rạp gần nhất còn suất phù hợp (SPEC 4.4-07)
        candidates = Located(session, candidates, byDistance: c.Nearest);
        if (candidates.Count == 0) return Reply($"Mình chưa tìm thấy suất nào còn đủ {c.Quantity} ghế {Describe(c)}. Bạn thử đổi ngày, giờ hoặc bớt điều kiện nhé.");

        string? blocked = null;
        foreach (var st in candidates.Take(12))
        {
            var card = TryBuild(st, c, ctx, ref blocked);
            if (card == null) continue;
            session.Card = card;
            session.LastShowtimes = candidates.Where(x => x.ShowtimeId != st.ShowtimeId).Take(3).ToList();
            return Reply(CardText(card, c, st), card);
        }
        return Reply(blocked ?? $"Các suất {Describe(c)} không còn cụm {c.Quantity} ghế liền nhau. Bạn thử suất khác hoặc bớt số người nhé.");
    }

    /// <summary>check_rules → get_best_seats → find_combo → build_preview cho một suất; null nếu suất không phù hợp.</summary>
    private AgentCard? TryBuild(AgentShowtime st, AgentCriteria c, AgentContext ctx, ref string? blocked)
    {
        var rules = _t.CheckRules(st.ShowtimeId, c.Quantity!.Value, ctx.UserId, c.ForChild);
        if (!rules.Ok) { blocked ??= rules.Message; return null; }
        var seats = _t.GetBestSeats(st.ShowtimeId, c.Quantity.Value, c.Persona);
        if (seats == null || seats.Seats.Count < c.Quantity.Value) return null;
        var items = c.Items.Select(i => _t.FindCombo(i.Query, i.Quantity, st.CinemaId)).OfType<AgentItem>().ToList();
        return _t.BuildPreview(st.ShowtimeId, seats.Seats.Select(x => x.SeatId).ToList(), items, seats.Persona, rules.Notes);
    }

    private AgentReply AddItems(AgentSession session, BookingIntent intent, AgentContext ctx)
    {
        var card = session.Card;
        if (card == null)
        {
            session.Criteria.Items.AddRange(intent.Items);
            return Reply("Bạn chưa có thẻ đặt vé nào. Bạn muốn xem phim gì, ngày nào và đi mấy người?");
        }
        var items = card.Items.ToList();
        var added = new List<string>();
        foreach (var i in intent.Items)
        {
            var f = _t.FindCombo(i.Query, i.Quantity, ctx.CinemaId);
            if (f == null) continue;
            var idx = items.FindIndex(x => x.DrinkId == f.DrinkId);
            if (idx >= 0) items[idx] = items[idx] with { Quantity = items[idx].Quantity + f.Quantity };
            else items.Add(f);
            added.Add($"{f.Quantity} × {f.Name}");
        }
        if (added.Count == 0) return Reply("Món này hiện không còn bán ở rạp. Bạn chọn món khác nhé.", card);
        var updated = _t.BuildPreview(card.ShowtimeId, card.Seats.Select(s => s.SeatId).ToList(), items, card.Persona, card.Notes);
        if (updated == null) return Reply("Suất này không còn bán online. Bạn nói \"Thôi, làm lại\" để tìm suất khác nhé.", card);
        session.Card = updated;
        session.Criteria.Items = items.Select(x => new ParsedItem(x.DrinkId, x.Name, x.Quantity)).ToList();
        return Reply($"Đã thêm {string.Join(", ", added)} vào thẻ đặt vé. Tổng tạm tính **{Fmt.Money(updated.Total)}**.", updated);
    }

    private AgentReply NextShowtime(AgentSession session, AgentContext ctx)
    {
        var card = session.Card;
        if (card == null) return Reply("Bạn chưa có thẻ đặt vé nào để đổi suất. Bạn muốn xem phim gì, ngày nào?");
        var c = session.Criteria;
        c.Quantity ??= card.Quantity;
        c.Persona ??= card.Persona;
        var next = _t.SearchShowtimes(new ShowtimeSearch(Array.Empty<DateTime>(), MovieId: card.MovieId, Quantity: card.Quantity, After: card.StartTime))
            .Where(s => s.StartTime > card.StartTime).ToList();
        string? blocked = null;
        foreach (var st in next.Take(8))
        {
            var rules = _t.CheckRules(st.ShowtimeId, card.Quantity, ctx.UserId, c.ForChild);
            if (!rules.Ok) { blocked ??= rules.Message; continue; }
            var seats = _t.GetBestSeats(st.ShowtimeId, card.Quantity, card.Persona);
            if (seats == null || seats.Seats.Count < card.Quantity) continue;
            var updated = _t.BuildPreview(st.ShowtimeId, seats.Seats.Select(x => x.SeatId).ToList(), card.Items, seats.Persona, rules.Notes);
            if (updated == null) continue;
            session.Card = updated;
            c.ShowtimeId = st.ShowtimeId;
            return Reply($"Đã đổi sang suất kế tiếp **{updated.Time} {updated.Date}** tại {updated.Cinema} – {updated.Room}. Ghế đề xuất {updated.Range} ({updated.Score}/100).", updated);
        }
        return Reply(blocked ?? $"Phim {card.Title} không còn suất nào sau {card.Time} {card.Date} đủ {card.Quantity} ghế liền nhau.", card);
    }

    // ------------------------------------------------------------------ khám phá (SPEC 4.4-02 → 4.4-05, 4.4-10)

    private AgentReply MovieList(AgentSession session, string status, string? genre)
    {
        var list = _t.ListMovies(status, status == "now" ? BoxOfficeRules.SortHot : null, genre, MovieListSize);
        if (list.Count == 0) return Reply(status == "soon" ? "Hiện chưa có phim sắp chiếu nào." : "Hiện chưa có phim nào đang chiếu phù hợp.");
        var text = status == "soon"
            ? $"Có **{list.Count} phim sắp chiếu** trên FPoly Cinema:"
            : list.Any(m => m.Rank != null) ? "Các phim **bán chạy nhất 7 ngày qua** đang chiếu:" : "Các phim đang chiếu:";
        return Reply(text + " Bạn bấm vào phim để xem chi tiết, hoặc nói tên phim và ngày để mình tìm suất.") with { Movies = list };
    }

    private AgentReply Detail(AgentSession session, BookingIntent intent)
    {
        var d = _t.GetMovieDetail(intent.MovieId!.Value);
        if (d == null) return Reply("Phim này hiện không có trên web của FPoly Cinema.");
        session.Criteria.MovieId = d.Id;
        session.Criteria.MovieTitle = d.Title;
        session.Criteria.CinemaId = null;
        session.LastCinemas.Clear();
        var lines = new List<string> { $"**{d.Title}** · {d.AgeExplanation}", $"{d.Duration} · Khởi chiếu {Fmt.Date(d.ReleaseDate)} · {d.Genres}" };
        if (d.Directors.Count > 0) lines.Add("Đạo diễn: " + string.Join(", ", d.Directors));
        if (d.Actors.Count > 0) lines.Add("Diễn viên: " + string.Join(", ", d.Actors.Select(a => string.IsNullOrEmpty(a.Character) ? a.Name : $"{a.Name} (vai {a.Character})")));
        if (d.Score != null) lines.Add($"Điểm khán giả: ★ {d.Score} ({d.ReviewCount} đánh giá){(d.ScoreLabel != null ? " – " + d.ScoreLabel : null)}");
        if (d.Summary.Length > 0) lines.Add(d.Summary);
        var card = new AgentMovieCard(d.Id, d.Title, d.PosterUrl, d.AgeRating, d.AgeExplanation, d.Score, d.ReviewCount, null, $"/movies/{d.Id}", d.Duration);
        return Reply(string.Join("\n", lines)) with { Movies = new List<AgentMovieCard> { card } };
    }

    private AgentReply Cinemas(AgentSession session, BookingIntent intent, DateTime today)
    {
        var c = session.Criteria;
        Merge(c, intent);
        c.CinemaId = null;
        if (intent.City != null) session.City = intent.City;
        string? city = intent.Ask == AgentAsk.CityCinemas ? intent.City : session.Location == null ? session.City : null;
        // Rạp gần mà phiên chưa có vị trí, cũng chưa chọn tỉnh/thành: xin vị trí, không tự đoán (SPEC 4.4-05)
        if (intent.Ask == AgentAsk.NearCinemas && session.Location == null && city == null)
        {
            var req = _t.RequestLocation(null);
            return Reply("Mình chưa biết bạn đang ở đâu.") with { Location = req };
        }
        DateTime? date = c.Dates.Count == 1 ? c.Dates[0] : null;
        var list = _t.FindCinemas(c.MovieId, date, city, null, intent.Ask == AgentAsk.CityCinemas ? null : session.Location);
        session.LastCinemas = list;
        var film = c.MovieId != null && date != null ? $" còn suất phim {c.MovieTitle} {Fmt.WeekdayDate(date.Value)}" : string.Empty;
        if (list.Count == 0) return Reply($"Mình chưa tìm thấy rạp nào{film}{(city != null ? " ở " + city : null)}. Bạn thử ngày khác nhé.");
        var head = list[0].Distance != null ? "Các rạp gần bạn nhất" : city != null ? $"Các rạp ở {city}" : "Các rạp của FPoly Cinema";
        return Reply($"{head}{film}. Bạn bấm vào một rạp để xem suất chiếu tại đó:") with { Cinemas = list };
    }

    /// <summary>Thêm số km tới rạp khi phiên có vị trí; byDistance thì sắp rạp gần trước rồi theo giờ chiếu (SPEC 4.4-07).</summary>
    private List<AgentShowtime> Located(AgentSession session, List<AgentShowtime> list, bool byDistance)
    {
        if (session.Location is not GeoPoint p || list.Count == 0) return list;
        var dist = _t.CinemaDistances(p);
        var withKm = list.Select(s => s with { DistanceKm = dist.TryGetValue(s.CinemaId, out var d) ? Math.Round(d, 3) : null }).ToList();
        return byDistance ? withKm.OrderBy(s => s.DistanceKm ?? double.MaxValue).ThenBy(s => s.StartTime).ToList() : withKm;
    }

    private static string AtCinema(AgentSession session, AgentCriteria c) =>
        c.CinemaId is int id && session.LastCinemas.FirstOrDefault(x => x.Id == id) is { } cin ? $" tại {cin.Name}" : string.Empty;

    /// <summary>Gộp các trường mới vào tiêu chí của phiên; câu có tiêu chí tìm suất mới thì bỏ suất đã chọn trước đó.</summary>
    public static void Merge(AgentCriteria c, BookingIntent i)
    {
        if (i.HasSearchCriteria) c.ShowtimeId = null;
        if (i.Dates.Count > 0) { c.Dates = i.Dates.ToList(); c.Earliest = false; }
        if (i.Earliest) { c.Earliest = true; c.Dates.Clear(); }
        if (i.TimeFrom != null || i.TimeTo != null) { c.TimeFrom = i.TimeFrom; c.TimeTo = i.TimeTo; }
        if (i.Quantity != null) c.Quantity = i.Quantity;
        if (i.Genre != null) c.Genre = i.Genre;
        if (i.LanguageFormat != null) c.LanguageFormat = i.LanguageFormat;
        if (i.Format != null) c.Format = i.Format;
        if (i.Persona != null) c.Persona = i.Persona;
        if (i.MovieId != null) { c.MovieId = i.MovieId; c.MovieTitle = i.MovieTitle; }
        if (i.ForChild) c.ForChild = true;
        if (i.Items.Count > 0) c.Items = i.Items.ToList();
        if (i.Nearest) c.Nearest = true;
    }

    public static ShowtimeSearch Search(AgentCriteria c, AgentContext ctx) =>
        new(c.Earliest ? Array.Empty<DateTime>() : c.Dates, c.TimeFrom, c.TimeTo, c.Genre, c.LanguageFormat, c.Format, c.MovieId, null, c.CinemaId ?? ctx.CinemaId, c.Quantity);

    /// <summary>Mô tả ngắn tiêu chí, ví dụ "phim Hành động, Phụ đề, thứ Bảy 15/11 từ 19:00".</summary>
    public static string Describe(AgentCriteria c)
    {
        var parts = new List<string>();
        if (c.MovieTitle != null) parts.Add($"phim {c.MovieTitle}");
        else if (c.Genre != null) parts.Add($"phim {StatusDisplay.Of(StatusDisplay.Genres, c.Genre).Label.ToLowerInvariant()}");
        if (c.LanguageFormat != null) parts.Add(StatusDisplay.Of(StatusDisplay.Language, c.LanguageFormat).Label.ToLowerInvariant());
        if (c.Format != null) parts.Add(c.Format);
        if (c.Earliest) parts.Add("gần nhất");
        else if (c.Dates.Count > 0) parts.Add(string.Join(" và ", c.Dates.Select(Fmt.WeekdayDate)));
        if (c.TimeFrom != null && c.TimeTo != null) parts.Add($"{c.TimeFrom:hh\\:mm}–{c.TimeTo:hh\\:mm}");
        return parts.Count == 0 ? "phù hợp" : string.Join(", ", parts);
    }

    /// <summary>Tên sở thích ghế dùng trong câu trả lời (cùng nhãn với segmented persona ở trang đặt vé).</summary>
    public static string PersonaLabel(string? persona) => persona switch
    {
        SeatPersona.NearScreen => "gần màn hình",
        SeatPersona.PrivateCouple => "đôi riêng tư",
        SeatPersona.NearAisle => "gần lối đi",
        _ => "đẹp nhất",
    };

    private static string CardText(AgentCard card, AgentCriteria c, AgentShowtime st)
    {
        var persona = PersonaLabel(card.Persona);
        var km = st.Distance != null ? $" (cách bạn {st.Distance})" : string.Empty;
        var text = $"Mình tìm được suất **{card.Time} {card.Date}** phim {card.Title} tại {card.Cinema}{km} – {card.Room}. {card.Quantity} ghế {persona}: **{card.Range}** ({card.Score}/100).";
        if (c.Items.Count > 0 && card.Items.Count == 0) text += " Món bạn chọn hiện không còn bán ở rạp này.";
        return text + " Bấm \"Giữ ghế & thanh toán ngay\" để giữ ghế.";
    }
}
