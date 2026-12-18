using System.Text.Json.Nodes;
using FPolyCinema.Web.Controllers;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của câu trả lời dạng khối (SPEC 4.4-01, 4.4-08, 4.4-09, 4.4-11; CONTRACTS C3-60).</summary>
public class AgentReplyRulesTests
{
    private static readonly AgentChipCinema[] Two = { new(5, "FPoly Hà Đông"), new(6, "FPoly Cầu Giấy"), new(7, "FPoly Long Biên") };

    [Fact]
    public void Chips_ByState_ServerChosen_AtMostFour()
    {
        Assert.Equal(AgentReplyRules.CardChipTexts, AgentReplyRules.Chips(new AgentChipState(true, 101, 2, true, true, Two)).Select(c => c.Text));

        var seats = Assert.Single(AgentReplyRules.Chips(new AgentChipState(false, 101, 3, true, true, Two)));
        Assert.Equal("Chọn 3 ghế đẹp nhất", seats.Text);
        Assert.Equal(101, seats.ShowtimeId);

        var movieNoCinema = AgentReplyRules.Chips(new AgentChipState(false, null, 2, true, false, Two));
        Assert.Equal(new[] { AgentReplyRules.NearestCinemaChip, "Xem suất tại FPoly Hà Đông", "Xem suất tại FPoly Cầu Giấy" }, movieNoCinema.Select(c => c.Text));
        Assert.Equal(new int?[] { null, 5, 6 }, movieNoCinema.Select(c => c.CinemaId));

        var start = AgentReplyRules.Chips(new AgentChipState(false, null, 2, false, false, Array.Empty<AgentChipCinema>()));
        Assert.Equal(new[] { "Phim đang hot", "Phim sắp chiếu", "Rạp gần tôi" }, start.Select(c => c.Text));
        Assert.All(new[] { start, movieNoCinema }, l => Assert.True(l.Count <= AgentReplyRules.MaxChips));
    }

    [Theory]
    [InlineData("FPoly Cầu Giấy (cách bạn 7,5 km) còn 2 suất.", "FPoly Cầu Giấy còn 2 suất.")]
    [InlineData("Rạp gần nhất: Cầu Giấy · 850 m, Hà Nội · 11,2 km.", "Rạp gần nhất: Cầu Giấy, Hà Nội.")]
    [InlineData("Rạp Hà Nội cách bạn 12 km, có 3 món combo.", "Rạp Hà Nội, có 3 món combo.")]
    [InlineData("Suất 19:30 phòng 2, 4 vé.", "Suất 19:30 phòng 2, 4 vé.")]
    public void StripDistances_RemovesKmAndMeters_KeepsOtherNumbers(string text, string expected)
    {
        Assert.Equal(expected, AgentReplyRules.StripDistances(text));
    }

    [Fact]
    public void Clip_CutsToMaxWithEllipsis()
    {
        Assert.Equal("abc", AgentReplyRules.Clip("abc", 5));
        var clipped = AgentReplyRules.Clip(new string('a', 2500), AgentMessage.ContentMaxLength);
        Assert.Equal(AgentMessage.ContentMaxLength, clipped.Length);
        Assert.EndsWith("…", clipped);
    }

    [Fact]
    public void SessionStore_NewSessionAfterClear_HasNewFeedbackKey()
    {
        var store = new AgentSessionStore(new MemoryCache(new MemoryCacheOptions()));
        var first = store.Get("cookie-1").FeedbackKey;
        Assert.Equal(first, store.Get("cookie-1").FeedbackKey);
        store.Clear("cookie-1");   // "Cuộc trò chuyện mới": cookie giữ nguyên, phiên mới
        Assert.NotEqual(first, store.Get("cookie-1").FeedbackKey);
        Assert.True(first.Length <= 64);
    }

    [Fact]
    public void FormatText_EscapesHtml_OnlyBoldAndLineBreaks()
    {
        var html = AgentReplyRules.FormatText("Suất **19:30** <script>alert(1)</script>\nDòng 2");
        Assert.Equal("Suất <strong>19:30</strong> &lt;script&gt;alert(1)&lt;/script&gt;<br>Dòng 2", html);
    }

    [Theory]
    [InlineData("list_movies", false, "Tìm phim")]
    [InlineData("get_movie_detail", false, "Xem thông tin phim")]
    [InlineData("find_cinemas", true, "Tìm rạp gần bạn")]
    [InlineData("find_cinemas", false, "Tìm rạp")]
    [InlineData("request_location", false, "Hỏi vị trí của bạn")]
    [InlineData("search_showtimes", false, "Tìm suất chiếu")]
    [InlineData("get_best_seats", false, "Chọn ghế đẹp")]
    [InlineData("find_combo", false, "Xem combo")]
    [InlineData("build_preview", false, "Tạo thẻ đặt vé")]
    [InlineData("check_rules", false, "Tra cứu dữ liệu")]
    public void StepLabel_VietnamesePerTool_C3_60(string tool, bool located, string label) => Assert.Equal(label, AgentReplyRules.StepLabel(tool, located));

    [Fact]
    public void Step_WithCount_AndTitle_AndRelativeTime()
    {
        Assert.Equal("Tìm rạp gần bạn · 5 kết quả", AgentReplyRules.Step("find_cinemas", true, 5).Text);
        Assert.Equal("Hỏi vị trí của bạn", AgentReplyRules.Step("request_location", false, null).Text);

        var title = AgentReplyRules.ConversationTitle("  Tối   thứ 7 này 3 người xem phim hành động phụ đề sau 19h, 3 ghế đẹp nhất nhé bạn ơi ");
        Assert.Equal(AgentReplyRules.TitleLength, title.Length);
        Assert.StartsWith("Tối thứ 7 này 3 người", title);
        Assert.Equal("Cuộc trò chuyện", AgentReplyRules.ConversationTitle("   "));

        var now = new DateTime(2026, 11, 12, 15, 0, 0);
        Assert.Equal("Vừa xong", AgentReplyRules.Relative(now.AddSeconds(-20), now));
        Assert.Equal("5 phút trước", AgentReplyRules.Relative(now.AddMinutes(-5), now));
        Assert.Equal("3 giờ trước", AgentReplyRules.Relative(now.AddHours(-3), now));
        Assert.Equal("Hôm qua", AgentReplyRules.Relative(now.AddDays(-1), now));
        Assert.Equal("4 ngày trước", AgentReplyRules.Relative(now.AddDays(-4), now));
        Assert.Equal("01/10/2026", AgentReplyRules.Relative(new DateTime(2026, 10, 1, 9, 0, 0), now));
    }
}

/// <summary>NlpParser nhận các ý khám phá (SPEC 4.4-10).</summary>
public class NlpDiscoveryTests
{
    private static readonly DateTime Today = new(2026, 11, 12);
    private static readonly List<NlpCatalogItem> Movies = new() { new(1, "Lật Mặt 8"), new(2, "Hành Tinh Cát") };
    private static readonly List<NlpCatalogItem> Drinks = new() { new(13, "Nước suối") };
    private static readonly List<NlpCatalogItem> Cities = new() { new(1, "Hà Nội"), new(2, "Hồ Chí Minh") };

    private static BookingIntent P(string text) => NlpParser.Parse(text, Today, new TimeSpan(8, 0, 0), Movies, Drinks, Cities);

    [Theory]
    [InlineData("Có phim gì hay không", AgentAsk.HotMovies)]
    [InlineData("Phim đang hot", AgentAsk.HotMovies)]
    [InlineData("Phim sắp chiếu", AgentAsk.SoonMovies)]
    [InlineData("Sắp có phim gì vậy", AgentAsk.SoonMovies)]
    [InlineData("Rạp nào gần mình nhất", AgentAsk.NearCinemas)]
    [InlineData("Rạp gần tôi", AgentAsk.NearCinemas)]
    [InlineData("Ở Hà Nội có rạp nào", AgentAsk.CityCinemas)]
    [InlineData("Lật mặt 8 ai đóng", AgentAsk.MovieDetail)]
    [InlineData("Đặt 2 vé phim hành động tối nay ở rạp gần tôi", AgentAsk.None)]
    public void Discovery_Intents(string text, AgentAsk ask) => Assert.Equal(ask, P(text).Ask);

    [Fact]
    public void Discovery_Fields_CityAlias_Nearest_MovieId()
    {
        var hcm = P("Rạp ở Sài Gòn");
        Assert.Equal(AgentAsk.CityCinemas, hcm.Ask);
        Assert.Equal("Hồ Chí Minh", hcm.City);

        var near = P("Rạp nào gần mình nhất");
        Assert.True(near.Nearest);
        Assert.False(near.Earliest); // "gần nhất" nói về rạp, không phải suất sớm nhất

        Assert.Equal(1, P("Lật mặt 8 ai đóng").MovieId);

        var booking = P("Đặt 2 vé phim hành động tối nay ở rạp gần tôi");
        Assert.True(booking.Nearest);
        Assert.Equal(2, booking.Quantity);
    }
}

/// <summary>Luồng khám phá của LocalAgent, LlmAgent và BookingAgentService với bộ công cụ giả (SPEC 4.4-01 → 4.4-10).</summary>
public partial class BookingAgentTests
{
    private static readonly GeoPoint NearCinema2 = new(21.0410, 105.7810);

    [Fact]
    public void Discovery_HotMovies_MovieList_AndOneStepPerToolCall()
    {
        var session = new AgentSession("d1");
        var r = new LocalAgent(new FakeTools()).Handle(session, "Có phim gì hay không", null, Ctx);
        Assert.Equal(new[] { 1, 2 }, r.Movies.Select(m => m.Id));
        Assert.Null(r.Card);
        var step = Assert.Single(session.Steps);
        Assert.Equal("list_movies", step.Tool);
        Assert.Equal("Tìm phim · 2 kết quả", step.Text);
    }

    [Fact]
    public void Discovery_NearCinemas_WithoutLocation_RequestsLocation_NoGuess()
    {
        var tools = new FakeTools();
        var session = new AgentSession("d1");
        var r = new LocalAgent(tools).Handle(session, "Rạp nào gần mình nhất", null, Ctx);
        Assert.NotNull(r.Location);
        Assert.Equal(new[] { "Hà Nội", "Hồ Chí Minh" }, r.Location!.Cities);
        Assert.Empty(r.Cinemas);
        Assert.Equal("Hỏi vị trí của bạn", Assert.Single(session.Steps).Text);
    }

    [Fact]
    public void Discovery_NearCinemas_WithLocation_SortedByDistance_WithKm()
    {
        var tools = new FakeTools();
        var session = new AgentSession("d1") { Location = NearCinema2 };
        var r = new LocalAgent(tools).Handle(session, "Rạp gần tôi", null, Ctx);
        Assert.Equal(2, r.Cinemas[0].Id);
        Assert.True(r.Cinemas.Select(c => c.DistanceKm!.Value).SequenceEqual(r.Cinemas.Select(c => c.DistanceKm!.Value).OrderBy(x => x)));
        Assert.NotNull(r.Cinemas[0].Distance);
        Assert.Equal("Tìm rạp gần bạn · 3 kết quả", Assert.Single(session.Steps).Text);
    }

    [Fact]
    public void Discovery_CityCinemas_FiltersByCity_RemembersCity()
    {
        var tools = new FakeTools();
        var session = new AgentSession("d1");
        var r = new LocalAgent(tools).Handle(session, "Rạp ở Sài Gòn", null, Ctx);
        Assert.Equal("Hồ Chí Minh", tools.LastFindCity);
        Assert.Equal(3, Assert.Single(r.Cinemas).Id);
        Assert.Equal("Hồ Chí Minh", session.City);
        Assert.Equal("Tìm rạp · 1 kết quả", Assert.Single(session.Steps).Text);
    }

    [Fact]
    public void Discovery_MovieDetail_CastAndDirector_SetsMovieForNextTurn()
    {
        var session = new AgentSession("d1");
        var r = new LocalAgent(new FakeTools()).Handle(session, "Phim kinh dị ai đóng", null, Ctx);
        Assert.Contains("Diễn viên B (vai Vai C)", r.Text);
        Assert.Contains("Đạo diễn A", r.Text);
        Assert.Equal(2, Assert.Single(r.Movies).Id);
        Assert.Equal(2, session.Criteria.MovieId);
    }

    [Fact]
    public void Discovery_PickCinema_ShowtimesAtCinema_WithDistance_NearestFirst()
    {
        var tools = new FakeTools();
        var session = new AgentSession("d1") { Location = NearCinema2 };
        session.Criteria.MovieId = 1;
        var r = new LocalAgent(tools).Handle(session, "Xem suất tại Rạp 1", null, Ctx, pickCinemaId: 1);
        Assert.Equal(1, session.Criteria.CinemaId);
        Assert.NotEmpty(r.Showtimes);
        Assert.All(r.Showtimes, s => Assert.NotNull(s.Distance));
        Assert.Contains(session.Steps, s => s.Tool == "search_showtimes");
    }

    private static BookingAgentService Service(FakeTools tools, IOptions<LlmOptions> llm, HttpMessageHandler handler, AgentSessionStore? store = null) =>
        new(new LocalAgent(tools), new LlmAgent(new HttpClient(handler), llm, tools), llm, store ?? new AgentSessionStore(new MemoryCache(new MemoryCacheOptions())), null!,
            NullLogger<BookingAgentService>.Instance);

    [Fact]
    public async Task Service_Answer_Blocks_Chips_Steps_Index()
    {
        var noKey = Options.Create(new LlmOptions());
        var service = Service(new FakeTools(), noKey, new ScriptedHandler());
        var a1 = await service.Ask("s1", "Phim đang hot", null, Ctx);
        Assert.Equal(1, a1.Index);
        Assert.Equal(new[] { AgentBlockType.Text, AgentBlockType.MovieList }, a1.Blocks.Select(b => b.Type));
        Assert.Equal(AgentReplyRules.StartChipTexts, a1.Chips.Select(c => c.Text));
        Assert.Single(a1.Steps);

        var a2 = await service.Ask("s1", "Đặt 4 vé suất gần nhất, ghế gần lối đi", null, Ctx);
        Assert.Equal(2, a2.Index);
        Assert.Equal(AgentBlockType.BookingCard, a2.Blocks.Last().Type);
        Assert.Equal(AgentReplyRules.CardChipTexts, a2.Chips.Select(c => c.Text));
        // Các bước của luồng đặt vé: tìm suất, kiểm tra quy tắc, chọn ghế, tạo thẻ (mỗi lần gọi công cụ một bước, chỉ của lượt này)
        Assert.Equal(new[] { "search_showtimes", "check_rules", "get_best_seats", "build_preview" }, a2.Steps.Select(s => s.Tool));
        Assert.Equal(4, service.Session("s1").Transcript.Count);
    }

    [Fact]
    public async Task Service_Location_KeptInSession_NeverSentToLlm()
    {
        var handler = new ScriptedHandler(
            _ => Json(ToolCall("find_cinemas", "{}")),
            _ => Json(Answer("Đây là các rạp gần bạn.")));
        var tools = new FakeTools();
        var service = Service(tools, Llm(), handler);
        var a = await service.Ask("s1", "Rạp gần tôi", null, Ctx, default, new AgentTurnInput(Location: NearCinema2));

        Assert.Equal(LlmAgent.EngineName, a.Engine);
        var cinemas = a.Blocks.Single(b => b.Type == AgentBlockType.CinemaList).Cinemas!;
        Assert.Equal(2, cinemas[0].Id);
        Assert.Equal(NearCinema2, tools.LastFindLocation);
        Assert.Contains("Khách đã chia sẻ vị trí", handler.Requests[0]["messages"]![0]!["content"]!.GetValue<string>());
        // Tọa độ không có trong bất kỳ yêu cầu nào gửi cho LLM
        Assert.All(handler.Requests, req => Assert.DoesNotContain("21.04", req.ToJsonString()));
        Assert.All(handler.Requests, req => Assert.DoesNotContain("105.78", req.ToJsonString()));
        Assert.Equal("Tìm rạp gần bạn · 3 kết quả", Assert.Single(a.Steps).Text);
    }

    [Fact]
    public void Llm_SystemPrompt_NoLocation_TellsToRequestLocation_CityWhenChosen()
    {
        var agent = new LlmAgent(new HttpClient(new ScriptedHandler()), Llm(), new FakeTools());
        Assert.Contains("request_location", agent.SystemPrompt(Ctx, new AgentSession("x")));
        Assert.Contains("Hồ Chí Minh", agent.SystemPrompt(Ctx, new AgentSession("x") { City = "Hồ Chí Minh" }));
    }

    [Fact]
    public void Blocks_StoredJson_DropsDistance_BookingCardReadOnly()
    {
        var tools = new FakeTools();
        var reply = new AgentReply("Rạp gần bạn", null, new List<AgentShowtime>(), LocalAgent.EngineName)
        {
            Cinemas = tools.FindCinemas(null, null, null, null, NearCinema2),
        };
        var json = AgentBlocks.ToStoredJson(AgentBlocks.Build(reply));
        var back = AgentBlocks.FromStoredJson(json);
        Assert.All(back.Single(b => b.Type == AgentBlockType.CinemaList).Cinemas!, c => { Assert.Null(c.DistanceKm); Assert.Null(c.Distance); });

        var card = tools.BuildPreview(101, new[] { 10101 }, Array.Empty<AgentItem>(), null)!;
        var stored = AgentBlocks.FromStoredJson(AgentBlocks.ToStoredJson(AgentBlocks.Build(new AgentReply("Thẻ", card, new(), LocalAgent.EngineName))));
        Assert.True(stored.Single(b => b.Type == AgentBlockType.BookingCard).ReadOnly);
        Assert.Empty(AgentBlocks.FromStoredJson("{hỏng"));
    }
}

/// <summary>Lịch sử hội thoại, đánh giá câu trả lời và find_cinemas trên DB mẫu (SPEC 4.4-04, 4.4-11, 4.4-12).</summary>
[Collection("Database")]
public class AgentHistoryDatabaseTests
{
    private readonly SeededDatabaseFixture _db;

    public AgentHistoryDatabaseTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private List<int> Customers() => DBUtil.QueryDataTable("SELECT TOP 2 Id FROM Users WHERE Role = @1 ORDER BY Id", new List<object> { Roles.Customer })
        .Rows.Cast<System.Data.DataRow>().Select(r => Convert.ToInt32(r["Id"])).ToList();

    private AgentHistoryService Service(int days = 90) => new(_db.Clock, new AssistantOptions { HistoryDays = days });

    private static AgentAnswer Answer(string text, List<AgentCinemaCard>? cinemas = null) =>
        new(1, LocalAgent.EngineName, AgentBlocks.Build(new AgentReply(text, null, new(), LocalAgent.EngineName) { Cinemas = cinemas ?? new() }), new(), new()) { Text = text };

    [Fact]
    public void History_SaveOpenDelete_OwnerOnly_NoLocationStored()
    {
        var ids = Customers();
        int me = ids[0], other = ids[1];
        var svc = Service();
        var cinemas = new List<AgentCinemaCard> { new(1, "FPoly", "Địa chỉ", null, 2.345, "2,3 km", null, "https://maps.test") };
        var conv = svc.Save(me, null, "Rạp nào gần mình nhất để xem phim tối nay", Answer("Các rạp gần bạn nhất", cinemas));
        Assert.Equal(conv, svc.Save(me, conv, "Còn suất 21h không", Answer("Có 2 suất")));
        // Cuộc của người khác: lượt mới tạo cuộc mới cho đúng chủ
        Assert.NotEqual(conv, svc.Save(other, conv, "Phim đang hot", Answer("Các phim đang chiếu")));

        var item = svc.Recent(me).First(c => c.Id == conv);
        Assert.Equal("Rạp nào gần mình nhất để xem phim tối nay", item.Title);
        Assert.Equal("Vừa xong", item.When);

        var h = svc.Open(me, conv);
        Assert.Equal(new[] { AgentMessageSender.User, AgentMessageSender.Assistant, AgentMessageSender.User, AgentMessageSender.Assistant }, h.Messages.Select(m => m.Sender));
        Assert.Equal(LocalAgent.EngineName, h.Messages[1].Engine);
        // Không ghi vị trí hay khoảng cách vào DB (SPEC 4.4-06)
        Assert.All(AgentMessageDAL.OfConversation(conv), m => Assert.DoesNotContain("2,3 km", m.BlocksJson ?? string.Empty));
        Assert.Null(h.Messages[1].Blocks.Single(b => b.Type == AgentBlockType.CinemaList).Cinemas![0].DistanceKm);

        var e1 = Assert.Throws<BusinessRuleException>(() => svc.Open(other, conv));
        Assert.Equal(ErrorCodes.NotFound, e1.Code);
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<BusinessRuleException>(() => svc.Delete(other, conv)).Code);
        svc.Delete(me, conv);
        Assert.Empty(AgentMessageDAL.OfConversation(conv));
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<BusinessRuleException>(() => svc.Open(me, conv)).Code);
    }

    private BookingAgentService Agent(AgentSessionStore store)
    {
        var noKey = Options.Create(new LlmOptions());
        return new BookingAgentService(new LocalAgent(null!), new LlmAgent(new HttpClient(), noKey, null!), noKey, store, null!,
            NullLogger<BookingAgentService>.Instance, Service());
    }

    [Fact]
    public void Save_TextWithoutDistance_LongTextClipped()
    {
        var me = Customers()[0];
        var svc = Service();
        var conv = svc.Save(me, null, "Rạp nào gần mình", Answer("FPoly Cầu Giấy (cách bạn 7,5 km) còn **2 suất**."));
        var longText = new string('x', 2600);
        svc.Save(me, conv, longText, Answer(longText));
        var rows = AgentMessageDAL.OfConversation(conv);
        Assert.Equal("FPoly Cầu Giấy còn **2 suất**.", rows[1].Content);
        Assert.DoesNotContain("7,5", rows[1].BlocksJson);
        Assert.Equal(AgentMessage.ContentMaxLength, rows[2].Content.Length);
        Assert.Equal(AgentMessage.ContentMaxLength, rows[3].Content.Length);
    }

    [Fact]
    public void Open_KeepsOldMessagesInTranscript_ForRedraw()
    {
        var me = Customers()[0];
        var conv = Service().Save(me, null, "Phim đang hot", Answer("Các phim đang chiếu"));
        var store = new AgentSessionStore(new MemoryCache(new MemoryCacheOptions()));
        var h = Agent(store).Open("c-open", me, conv);
        var s = store.Get("c-open");
        Assert.Equal(conv, s.ConversationId);
        Assert.Equal(new[] { "divider", "user", "assistant" }, s.Transcript.Select(t => t.Role));
        Assert.Equal("Cuộc trò chuyện " + h.Started, s.Transcript[0].Text);
        Assert.Equal(0, s.Transcript[2].Answer!.Index);   // câu cũ: không có nút đánh giá
        Assert.Equal(AgentBlockType.Text, s.Transcript[2].Answer!.Blocks[0].Type);
    }

    [Fact]
    public void Feedback_NewConversationSameCookie_DoesNotTouchOldAnswer()
    {
        var store = new AgentSessionStore(new MemoryCache(new MemoryCacheOptions()));
        var agent = Agent(store);
        var cookie = "c-" + Guid.NewGuid().ToString("N")[..20];
        var old = store.Get(cookie);
        old.Engines[1] = LocalAgent.EngineName;
        Assert.True(agent.Feedback(cookie, 1, true));
        var oldKey = old.FeedbackKey;

        agent.Reset(cookie);   // "Cuộc trò chuyện mới": cookie fpc_agent giữ nguyên
        store.Get(cookie).Engines[1] = LocalAgent.EngineName;
        Assert.True(agent.Feedback(cookie, 1, true));   // câu số 1 của cuộc mới: thêm dòng mới, không bỏ dòng cũ
        var count = Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM AgentFeedback WHERE SessionKey IN (@1, @2) AND Helpful = 1",
            new List<object> { oldKey, store.Get(cookie).FeedbackKey }));
        Assert.Equal(2, count);
    }

    [Fact]
    public void Feedback_OneRowPerAnswer_ToggleOff_Change_Summary()
    {
        var svc = Service();
        var key = "test" + Guid.NewGuid().ToString("N")[..28];
        Assert.True(svc.Feedback(key, null, 1, true, LocalAgent.EngineName));
        Assert.Null(svc.Feedback(key, null, 1, true, LocalAgent.EngineName));   // bấm lại "Có" thì bỏ
        Assert.False(svc.Feedback(key, null, 1, false, LocalAgent.EngineName));
        Assert.True(svc.Feedback(key, null, 1, true, LocalAgent.EngineName));   // đổi sang "Có"
        Assert.False(svc.Feedback(key, null, 2, false, LlmAgent.EngineName));
        Assert.Equal(2, Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM AgentFeedback WHERE SessionKey = @1", new List<object> { key })));

        var sum = AgentHistoryService.Summary(_db.Clock.Today, _db.Clock.Today.AddDays(1));
        Assert.True(sum.Rated >= 2);
        Assert.Equal(new[] { "LocalAgent", "LlmAgent" }, sum.ByEngine.Select(e => e.Label));
        Assert.True(sum.ByEngine[0].Helpful >= 1);
        Assert.True(sum.ByEngine[1].Rated >= 1);
    }

    [Fact]
    public void DeleteStale_RemovesConversationsOlderThanHistoryDays()
    {
        var me = Customers()[0];
        var old = new AgentConversation { UserId = me, Title = "Cũ", CreatedAt = _db.Clock.Now.AddDays(-120), UpdatedAt = _db.Clock.Now.AddDays(-91) };
        var fresh = new AgentConversation { UserId = me, Title = "Mới", CreatedAt = _db.Clock.Now.AddDays(-10), UpdatedAt = _db.Clock.Now.AddDays(-89) };
        AgentConversationDAL.Insert(old);
        AgentConversationDAL.Insert(fresh);
        Assert.True(Service(90).DeleteStale() >= 1);
        Assert.Null(AgentConversationDAL.GetById(old.Id));
        Assert.NotNull(AgentConversationDAL.GetById(fresh.Id));
    }

    [Fact]
    public void FindCinemas_ByDistance_AtMostFive_ShowtimeCountWhenMovieAndDate()
    {
        var tools = new BookingTools(_db.Clock, _db.Rules, new SeatSuggestService(_db.Clock, _db.Rules), new InventoryService());
        var target = CinemaDAL.GetAll().First(c => c.Active && c.HasCoordinates);
        var at = new GeoPoint((double)target.Latitude!.Value, (double)target.Longitude!.Value);

        var near = tools.FindCinemas(null, null, null, null, at);
        Assert.InRange(near.Count, 1, BookingTools.MaxCinemas);
        Assert.Equal(target.Id, near[0].Id);
        Assert.True(near[0].DistanceKm < 0.01);
        Assert.Equal(near.Select(c => c.DistanceKm ?? double.MaxValue).OrderBy(x => x), near.Select(c => c.DistanceKm ?? double.MaxValue));

        var show = DBUtil.QueryDataTable("SELECT TOP 1 s.MovieId, s.StartTime FROM Showtimes s WHERE s.OperationalStatus <> 'CANCELLED' AND s.StartTime > @1 ORDER BY s.StartTime",
            new List<object> { _db.Clock.Now }).Rows[0];
        var date = PricingCalculator.OperatingDate((DateTime)show["StartTime"]);
        var withShows = tools.FindCinemas(Convert.ToInt32(show["MovieId"]), date, null, null, null);
        Assert.NotEmpty(withShows);
        Assert.All(withShows, c => Assert.True(c.ShowtimeCount > 0));
        Assert.All(withShows, c => Assert.Null(c.DistanceKm));
    }
}
