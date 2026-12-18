using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using Microsoft.Extensions.Options;

namespace FPolyCinema.Web.Services;

/// <summary>LlmAgent không dùng được (lỗi mạng, hết hạn mức, khóa sai, trả lời hỏng): BookingAgentService chuyển sang LocalAgent.</summary>
public class LlmUnavailableException : Exception
{
    public LlmUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// LlmAgent (SPEC 4.2-02): một client duy nhất theo chuẩn OpenAI Chat Completions có function calling (POST {Llm:BaseUrl}/chat/completions,
/// model Llm:Model, khóa Llm:ApiKey). Dùng được với OpenAI, Gemini qua endpoint tương thích OpenAI, hoặc Ollama chạy cục bộ.
/// Mô hình gọi cùng bộ công cụ với LocalAgent (search_showtimes, get_best_seats, find_combo, check_rules, build_preview, và từ Phase 9 list_movies,
/// get_movie_detail, find_cinemas, request_location); không có công cụ giữ ghế hay thanh toán (SPEC 4.2-08). Thẻ phim, rạp, suất, đặt vé chỉ dựng từ kết quả
/// công cụ, không từ chữ mô hình viết (SPEC 4.4-01). Tọa độ của khách không gửi cho mô hình: system prompt chỉ ghi "khách đã chia sẻ vị trí" hoặc tên tỉnh/thành,
/// công cụ tự dùng vị trí của phiên và trả khoảng cách đã tính (SPEC 4.4-06). Mọi lỗi ném LlmUnavailableException để BookingAgentService chuyển sang LocalAgent.
/// </summary>
public class LlmAgent
{
    public const string EngineName = "llm";
    public const int MaxToolRounds = 6;

    private readonly HttpClient _http;
    private readonly LlmOptions _options;
    private readonly IBookingTools _tools;
    private IBookingTools _t;

    public LlmAgent(HttpClient http, IOptions<LlmOptions> options, IBookingTools tools)
    {
        _http = http;
        _options = options.Value;
        _tools = tools;
        _t = tools;
    }

    /// <summary>Kết quả công cụ gom trong một lượt để dựng khối.</summary>
    private sealed class Turn
    {
        public AgentCard? Built;
        public readonly List<AgentShowtime> Found = new();
        public List<AgentMovieCard> Movies = new();
        public List<AgentCinemaCard> Cinemas = new();
        public AgentLocationRequest? Location;
    }

    /// <summary>Định nghĩa 9 công cụ theo JSON Schema của function calling.</summary>
    public static JsonArray ToolDefinitions()
    {
        static JsonObject Fn(string name, string description, JsonObject properties, params string[] required) => new()
        {
            ["type"] = "function",
            ["function"] = new JsonObject
            {
                ["name"] = name,
                ["description"] = description,
                ["parameters"] = new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = new JsonArray(required.Select(r => (JsonNode)r).ToArray()) },
            },
        };
        static JsonObject P(string type, string description, params string[] values)
        {
            var o = new JsonObject { ["type"] = type, ["description"] = description };
            if (values.Length > 0) o["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray());
            return o;
        }
        return new JsonArray(
            Fn("list_movies", "Danh sách phim đang chiếu hoặc sắp chiếu (tối đa 10).", new JsonObject
            {
                ["status"] = P("string", "now: đang chiếu; soon: sắp chiếu.", "now", "soon"),
                ["sort"] = P("string", "hot: bán chạy 7 ngày qua; rating: đánh giá cao; newest: mới nhất.", BoxOfficeRules.SortHot, BoxOfficeRules.SortRating, BoxOfficeRules.SortNewest),
                ["genre"] = P("string", "Thể loại.", Genre.All),
                ["limit"] = P("integer", "Số phim, tối đa 10."),
            }),
            Fn("get_movie_detail", "Thông tin một phim: nhãn tuổi, thời lượng, khởi chiếu, thể loại, tóm tắt, đạo diễn, diễn viên, điểm.", new JsonObject
            {
                ["movieId"] = P("integer", "Mã phim (từ list_movies hoặc search_showtimes)."),
                ["movieQuery"] = P("string", "Tên phim (gần đúng) khi chưa biết mã."),
            }),
            Fn("find_cinemas", "Tìm tối đa 5 rạp đang hoạt động, sắp theo khoảng cách nếu khách đã chia sẻ vị trí; có movieId và date thì chỉ giữ rạp còn suất của phim ngày đó.", new JsonObject
            {
                ["movieId"] = P("integer", "Mã phim."),
                ["date"] = P("string", "Ngày yyyy-MM-dd."),
                ["city"] = P("string", "Tỉnh/thành."),
                ["query"] = P("string", "Tên hoặc địa chỉ rạp."),
            }),
            Fn("request_location", "Xin khách chia sẻ vị trí (khi khách hỏi rạp gần mà chưa chia sẻ vị trí). Không tự đoán vị trí.", new JsonObject
            {
                ["reason"] = P("string", "Câu giải thích ngắn vì sao cần vị trí."),
            }),
            Fn("search_showtimes", "Tìm suất chiếu còn bán online.", new JsonObject
            {
                ["date"] = P("string", "Ngày yyyy-MM-dd; nhiều ngày cách nhau dấu phẩy; bỏ trống là 7 ngày tới."),
                ["timeFrom"] = P("string", "Giờ bắt đầu sớm nhất HH:mm."),
                ["timeTo"] = P("string", "Giờ bắt đầu muộn nhất HH:mm."),
                ["genre"] = P("string", "Thể loại.", Genre.All),
                ["languageFormat"] = P("string", "Bản ngôn ngữ.", LanguageFormat.All),
                ["format"] = P("string", "Định dạng phòng.", AuditoriumFormat.All),
                ["movieQuery"] = P("string", "Tên phim (gần đúng)."),
                ["cinemaId"] = P("integer", "Mã rạp."),
                ["quantity"] = P("integer", "Số ghế trống tối thiểu."),
            }),
            Fn("get_best_seats", "Cụm ghế liền nhau tốt nhất theo sở thích.", new JsonObject
            {
                ["showtimeId"] = P("integer", "Mã suất."),
                ["quantity"] = P("integer", "Số ghế."),
                ["persona"] = P("string", "Sở thích ghế.", SeatPersona.All),
            }, "showtimeId", "quantity"),
            Fn("find_combo", "Tìm món bắp nước đang bán.", new JsonObject
            {
                ["query"] = P("string", "Tên món, ví dụ 'combo bắp phô mai', 'nước suối'."),
                ["quantity"] = P("integer", "Số lượng."),
            }, "query"),
            Fn("check_rules", "Kiểm tra độ tuổi và giờ chiếu cho trẻ em của suất.", new JsonObject
            {
                ["showtimeId"] = P("integer", "Mã suất."),
                ["quantity"] = P("integer", "Số vé."),
            }, "showtimeId"),
            Fn("build_preview", "Dựng thẻ đặt vé để khách xem (không giữ ghế).", new JsonObject
            {
                ["showtimeId"] = P("integer", "Mã suất."),
                ["seatIds"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["description"] = "Mã ghế từ get_best_seats." },
                ["items"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "Món từ find_combo.",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject { ["drinkId"] = P("integer", "Mã món."), ["quantity"] = P("integer", "Số lượng.") },
                    },
                },
                ["persona"] = P("string", "Sở thích ghế.", SeatPersona.All),
            }, "showtimeId", "seatIds"));
    }

    /// <summary>System prompt: không bao giờ chứa tọa độ, chỉ ghi khách đã chia sẻ vị trí hoặc tên tỉnh/thành đã chọn (SPEC 4.4-06).</summary>
    public string SystemPrompt(AgentContext ctx, AgentSession? session = null)
    {
        var now = _tools.Now;
        var where = session?.Location != null ? "Khách đã chia sẻ vị trí; find_cinemas và search_showtimes tự sắp rạp theo khoảng cách. "
            : session?.City != null ? $"Khách đã chọn tỉnh/thành {session.City}. "
            : "Khách chưa chia sẻ vị trí: khi khách hỏi rạp gần thì gọi request_location, không tự đoán vị trí. ";
        return "Bạn là trợ lý đặt vé của chuỗi rạp FPoly Cinema, trả lời ngắn gọn bằng tiếng Việt, chỉ dùng **chữ đậm** và xuống dòng, không dùng HTML hay bảng. " +
               $"Bây giờ là {now.ToString("dddd dd/MM/yyyy HH:mm", Fmt.Vi)} (giờ Việt Nam). " +
               (ctx.CinemaId is int c ? $"Khách đang chọn rạp có mã {c}. " : string.Empty) + where +
               "Danh sách phim, rạp, suất và thẻ đặt vé được hiện thành thẻ từ kết quả công cụ, nên câu trả lời chỉ cần tóm tắt ngắn, không liệt kê lại và không nhắc phim, rạp không có trong kết quả. " +
               "Phim hot dùng list_movies sort hot; phim sắp chiếu dùng list_movies status soon; hỏi ai đóng, đạo diễn, nội dung phim dùng get_movie_detail. " +
               "Quy trình: search_showtimes → check_rules → get_best_seats → find_combo (nếu khách muốn bắp nước) → build_preview. " +
               "Thiếu ngày hoặc số người thì hỏi lại đúng một câu ngắn. Bạn không giữ ghế và không thanh toán; khách tự bấm nút \"Giữ ghế & thanh toán ngay\" trên thẻ đặt vé. " +
               "Sở thích ghế: giữa phòng, đẹp nhất là BEST_VIEW_AUDIO; gần màn hình, bị cận là NEAR_SCREEN; riêng tư, ghế đôi là PRIVATE_COUPLE; gần lối đi là NEAR_AISLE. " +
               "Buổi sáng 08:00–12:00, chiều 12:00–18:00, tối 18:00–23:59; \"8 giờ tối\" là 19:00–21:00.";
    }

    public async Task<AgentReply> Handle(AgentSession session, string? text, int? pickShowtimeId, AgentContext ctx, CancellationToken ct = default, int? pickCinemaId = null)
    {
        _t = new TracedTools(_tools, session.Steps);
        var messages = new JsonArray { new JsonObject { ["role"] = "system", ["content"] = SystemPrompt(ctx, session) } };
        foreach (var t in session.History.TakeLast(12)) messages.Add(new JsonObject { ["role"] = t.Role, ["content"] = t.Text });
        var userText = text ?? string.Empty;
        if (pickShowtimeId is int pick) userText = $"Tôi chọn suất có showtimeId = {pick}. {userText}".Trim();
        if (pickCinemaId is int pc) userText = $"Tôi chọn rạp có cinemaId = {pc}, tìm suất tại rạp này. {userText}".Trim();
        if (session.Card != null) userText += $"\n(Thẻ đặt vé hiện tại: showtimeId {session.Card.ShowtimeId}, ghế {string.Join(",", session.Card.Seats.Select(s => s.SeatId))}, món {JsonSerializer.Serialize(session.Card.Items.Select(i => new { i.DrinkId, i.Quantity }))}.)";
        messages.Add(new JsonObject { ["role"] = "user", ["content"] = userText });

        var turn = new Turn();
        for (int round = 0; round < MaxToolRounds; round++)
        {
            var msg = await Complete(messages, ct);
            var calls = msg["tool_calls"] as JsonArray;
            if (calls == null || calls.Count == 0)
            {
                var content = msg["content"] is JsonValue cv && cv.TryGetValue<string>(out var reply) ? reply.Trim() : null;
                if (string.IsNullOrEmpty(content)) throw new LlmUnavailableException("Mô hình không trả lời nội dung.");
                if (turn.Built != null) session.Card = turn.Built;
                var card = turn.Built;
                return new AgentReply(content, card, card == null ? turn.Found.Take(6).ToList() : new List<AgentShowtime>(), EngineName)
                {
                    Movies = turn.Movies, Cinemas = turn.Cinemas, Location = turn.Location,
                };
            }
            messages.Add(msg.DeepClone());
            foreach (var call in calls)
            {
                var id = call?["id"]?.GetValue<string>() ?? string.Empty;
                var name = call?["function"]?["name"]?.GetValue<string>() ?? string.Empty;
                JsonObject args;
                try { args = JsonNode.Parse(call?["function"]?["arguments"]?.GetValue<string>() ?? "{}") as JsonObject ?? new JsonObject(); }
                catch (JsonException) { args = new JsonObject(); }
                var result = Execute(name, args, ctx, session, turn);
                messages.Add(new JsonObject { ["role"] = "tool", ["tool_call_id"] = id, ["content"] = JsonSerializer.Serialize(result) });
            }
        }
        throw new LlmUnavailableException("Mô hình gọi công cụ quá nhiều lượt.");
    }

    /// <summary>Thực hiện một lời gọi công cụ của mô hình bằng bộ công cụ chung.</summary>
    private object Execute(string name, JsonObject a, AgentContext ctx, AgentSession session, Turn turn)
    {
        int? I(string k) => a[k] is JsonValue v && v.TryGetValue<int>(out var n) ? n : a[k] is JsonValue s && s.TryGetValue<string>(out var str) && int.TryParse(str, out var m) ? m : null;
        string? S(string k) => a[k] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;
        TimeSpan? T(string k) => TimeSpan.TryParseExact(S(k), "hh\\:mm", CultureInfo.InvariantCulture, out var t) ? t : null;
        switch (name)
        {
            case "search_showtimes":
            {
                var dates = (S("date") ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(d => DateTime.TryParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) ? x : (DateTime?)null)
                    .OfType<DateTime>().ToList();
                var list = _t.SearchShowtimes(new ShowtimeSearch(dates, T("timeFrom"), T("timeTo"), Valid(S("genre"), Genre.All), Valid(S("languageFormat"), LanguageFormat.All),
                    Valid(S("format"), AuditoriumFormat.All), null, S("movieQuery"), I("cinemaId") ?? ctx.CinemaId, I("quantity")));
                // Phiên có vị trí: thêm số km và sắp rạp gần trước (SPEC 4.4-07)
                if (session.Location is GeoPoint p && list.Count > 0)
                {
                    var dist = _t.CinemaDistances(p);
                    list = list.Select(s => s with { DistanceKm = dist.TryGetValue(s.CinemaId, out var d) ? Math.Round(d, 3) : null })
                        .OrderBy(s => s.DistanceKm ?? double.MaxValue).ThenBy(s => s.StartTime).ToList();
                }
                turn.Found.Clear();
                turn.Found.AddRange(list);
                if (list.Count > 0 && list.All(s => s.MovieId == list[0].MovieId)) { session.Criteria.MovieId = list[0].MovieId; session.Criteria.MovieTitle = list[0].MovieTitle; }
                return list.Take(15).Select(s => new { s.ShowtimeId, s.MovieTitle, s.AgeRating, s.CinemaName, s.AuditoriumName, s.Format, s.LanguageFormat,
                    start = s.StartTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), s.FreeSeats, distance = s.Distance }).ToList();
            }
            case "list_movies":
            {
                var status = S("status") == "soon" ? "soon" : "now";
                var list = _t.ListMovies(status, Valid(S("sort"), BoxOfficeRules.Sorts), Valid(S("genre"), Genre.All), Math.Clamp(I("limit") ?? 6, 1, BookingTools.MaxMovies));
                turn.Movies = list;
                return list.Select(m => new { movieId = m.Id, m.Title, m.AgeRating, score = m.Score, reviews = m.ReviewCount, rank = m.Rank }).ToList();
            }
            case "get_movie_detail":
            {
                var id = I("movieId") ?? MovieIdOf(S("movieQuery"), ctx);
                var d = id is int mid ? _t.GetMovieDetail(mid) : null;
                if (d == null) return new { error = "Không tìm thấy phim này trên web." };
                session.Criteria.MovieId = d.Id;
                session.Criteria.MovieTitle = d.Title;
                turn.Movies = new List<AgentMovieCard> { new(d.Id, d.Title, d.PosterUrl, d.AgeRating, d.AgeExplanation, d.Score, d.ReviewCount, null, $"/movies/{d.Id}", d.Duration) };
                return new { movieId = d.Id, d.Title, d.AgeRating, d.AgeExplanation, d.Duration, releaseDate = Fmt.Date(d.ReleaseDate), d.Genres, d.Summary, d.Directors,
                    actors = d.Actors.Select(x => new { x.Name, x.Character }), d.Score, d.ReviewCount, d.ScoreLabel };
            }
            case "find_cinemas":
            {
                DateTime? date = DateTime.TryParseExact(S("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dd) ? dd : null;
                var city = S("city") ?? (session.Location == null ? session.City : null);
                var list = _t.FindCinemas(I("movieId") ?? session.Criteria.MovieId, date, city, S("query"), session.Location);
                turn.Cinemas = list;
                session.LastCinemas = list;
                return list.Select(c => new { cinemaId = c.Id, c.Name, c.Address, distance = c.Distance, showtimes = c.ShowtimeCount }).ToList();
            }
            case "request_location":
            {
                var req = _t.RequestLocation(S("reason"));
                turn.Location = req;
                return new { ok = true, cities = req.Cities };
            }
            case "get_best_seats":
            {
                var pick = _t.GetBestSeats(I("showtimeId") ?? 0, Math.Clamp(I("quantity") ?? 2, 1, 10), Valid(S("persona"), SeatPersona.All));
                return pick == null ? new { error = "Không còn cụm ghế liền nhau phù hợp." } : new { pick.Persona, pick.Range, pick.Score, seats = pick.Seats };
            }
            case "find_combo":
            {
                var item = _t.FindCombo(S("query") ?? string.Empty, Math.Clamp(I("quantity") ?? 1, 1, 20), ctx.CinemaId);
                return item == null ? new { error = "Không có món này hoặc món đang hết." } : new { item.DrinkId, item.Name, item.Quantity, item.Price };
            }
            case "check_rules":
            {
                var r = _t.CheckRules(I("showtimeId") ?? 0, Math.Clamp(I("quantity") ?? 1, 1, 10), ctx.UserId, false);
                return new { r.Ok, r.Message, r.Notes };
            }
            case "build_preview":
            {
                var seatIds = (a["seatIds"] as JsonArray ?? new JsonArray()).Select(x => x is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0).Where(n => n > 0).ToList();
                var items = new List<AgentItem>();
                var drinks = _tools.Catalog(ctx.CinemaId).Drinks;
                foreach (var it in a["items"] as JsonArray ?? new JsonArray())
                {
                    var did = it?["drinkId"] is JsonValue dv && dv.TryGetValue<int>(out var d) ? d : 0;
                    var qty = it?["quantity"] is JsonValue qv && qv.TryGetValue<int>(out var q) ? q : 1;
                    var drink = drinks.FirstOrDefault(x => x.Id == did);
                    if (drink != null && _t.FindCombo(drink.Name, qty, ctx.CinemaId) is AgentItem found1) items.Add(found1);
                }
                var showtimeId = I("showtimeId") ?? 0;
                var rules = _t.CheckRules(showtimeId, Math.Max(seatIds.Count, 1), ctx.UserId, false);
                if (!rules.Ok) return new { error = rules.Message };
                var card = _t.BuildPreview(showtimeId, seatIds, items, Valid(S("persona"), SeatPersona.All), rules.Notes);
                if (card == null) return new { error = "Không dựng được thẻ đặt vé: suất hoặc ghế không hợp lệ." };
                turn.Built = card;
                return new { ok = true, card.Title, card.Date, card.Time, card.Range, card.Score, card.Total };
            }
            default:
                return new { error = "Không có công cụ này." };
        }
    }

    private static string? Valid(string? value, string[] allowed) => value != null && allowed.Contains(value) ? value : null;

    /// <summary>Mã phim theo tên gần đúng, không dấu (khi mô hình chỉ đưa tên).</summary>
    private int? MovieIdOf(string? query, AgentContext ctx)
    {
        if (string.IsNullOrWhiteSpace(query)) return null;
        var key = NlpParser.Normalize(query);
        return _t.Catalog(ctx.CinemaId).Movies
            .Select(m => (m.Id, s: NlpParser.Normalize(m.Name).Contains(key) ? 1 : NlpParser.Similarity(NlpParser.Normalize(m.Name), key)))
            .Where(x => x.s >= 0.6).OrderByDescending(x => x.s).Select(x => (int?)x.Id).FirstOrDefault();
    }

    /// <summary>Gọi /chat/completions một lần; trả message đầu tiên. Lỗi mạng, hết giờ, mã HTTP lỗi hay JSON hỏng đều ném LlmUnavailableException.</summary>
    private async Task<JsonObject> Complete(JsonArray messages, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = _options.Model,
            ["messages"] = messages.DeepClone(),
            ["tools"] = ToolDefinitions(),
            ["tool_choice"] = "auto",
            ["temperature"] = 0.2,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, _options.BaseUrl.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.ApiKey);
        try
        {
            using var res = await _http.SendAsync(req, ct);
            var json = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode) throw new LlmUnavailableException($"Máy chủ mô hình trả mã {(int)res.StatusCode}.");
            var msg = JsonNode.Parse(json)?["choices"]?[0]?["message"] as JsonObject;
            return msg ?? throw new LlmUnavailableException("Trả lời của mô hình không đúng định dạng.");
        }
        catch (LlmUnavailableException) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            throw new LlmUnavailableException("Không gọi được mô hình.", ex);
        }
    }
}
