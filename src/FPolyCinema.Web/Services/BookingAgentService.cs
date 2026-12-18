using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using Microsoft.Extensions.Options;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Phần thêm của một lượt hỏi (SPEC 4.4-04, 4.4-06): rạp khách bấm trong thẻ rạp, vị trí đã kiểm tra (GeoDistance.Parse), tỉnh/thành đã chọn.
/// Vị trí chỉ giữ trong phiên trong bộ nhớ.
/// </summary>
public sealed record AgentTurnInput(int? CinemaId = null, GeoPoint? Location = null, string? City = null);

/// <summary>
/// BookingAgentService (SPEC 4.2, 4.4, UC13): trợ lý đặt vé bằng tiếng Việt với hai bộ máy dùng chung một bộ công cụ (IBookingTools).
/// - Có Llm:ApiKey thì dùng LlmAgent; gặp lỗi mạng hoặc hết hạn mức thì tự chuyển sang LocalAgent, khách không thấy lỗi (SPEC 4.2-02).
/// - Không có khóa thì dùng LocalAgent (SPEC 4.2-01).
/// - Câu trả lời gồm các khối dựng từ dữ liệu công cụ, chip do server chọn theo trạng thái, các bước đã làm, bộ máy (SPEC 4.4-01, 4.4-08, 4.4-09).
/// - Hội thoại giữ trong bộ nhớ theo phiên (AgentSessionStore); khách đã đăng nhập thì lưu thêm lịch sử (AgentHistoryService, SPEC 4.4-11).
/// - Agent không giữ ghế, không thanh toán (SPEC 4.2-08); chỉ HoldCard – gọi khi khách bấm "Giữ ghế &amp; thanh toán ngay" – mới giữ ghế qua
///   OnlineBookingService.Hold (SeatHoldService, giống luồng đặt vé thường) rồi chuyển sang bước thanh toán (SPEC 4.2-26).
/// </summary>
public class BookingAgentService
{
    private readonly LocalAgent _local;
    private readonly LlmAgent _llm;
    private readonly LlmOptions _options;
    private readonly AgentSessionStore _store;
    private readonly OnlineBookingService _booking;
    private readonly ILogger<BookingAgentService> _log;
    private readonly AgentHistoryService? _history;

    public BookingAgentService(LocalAgent local, LlmAgent llm, IOptions<LlmOptions> options, AgentSessionStore store, OnlineBookingService booking,
        ILogger<BookingAgentService> log, AgentHistoryService? history = null)
    {
        _local = local;
        _llm = llm;
        _options = options.Value;
        _store = store;
        _booking = booking;
        _log = log;
        _history = history;
    }

    public const int MaxMessageLength = 500;
    public const int MaxTranscript = 40;

    public AgentSession Session(string sessionId) => _store.Get(sessionId);

    /// <summary>Chip lúc mở widget hoặc bắt đầu cuộc mới.</summary>
    public static List<AgentChip> StartChips() => AgentReplyRules.Chips(new AgentChipState(false, null, 2, false, false, Array.Empty<AgentChipCinema>()));

    /// <summary>Xử lý một câu của khách, lần chọn một suất trong danh sách gợi ý, hoặc lần bấm một rạp trong thẻ rạp.</summary>
    public async Task<AgentAnswer> Ask(string sessionId, string? text, int? showtimeId, AgentContext ctx, CancellationToken ct = default, AgentTurnInput? input = null)
    {
        input ??= new AgentTurnInput();
        text = (text ?? string.Empty).Trim();
        if (text.Length > MaxMessageLength) text = text[..MaxMessageLength];
        int? cinemaId = input.CinemaId is int cid && CinemaDAL.GetById(cid) is { Active: true } ? cid : null;
        if (text.Length == 0 && showtimeId == null && cinemaId == null)
            throw FieldErrors.Of("text", "Bạn nhập câu hỏi cho trợ lý.");
        var session = _store.Get(sessionId);
        AgentReply reply;
        lock (session)
        {
            if (showtimeId != null && session.LastShowtimes.All(s => s.ShowtimeId != showtimeId)) showtimeId = null;
            if (input.Location is GeoPoint p) session.Location = p;
            if (!string.IsNullOrWhiteSpace(input.City) && CityDAL.WithActiveCinemas().FirstOrDefault(c => c.Name == input.City) is { } city) session.City = city.Name;
            session.Steps.Clear();
        }
        if (_options.Enabled)
        {
            try { reply = await _llm.Handle(session, text, showtimeId, ctx, ct, cinemaId); }
            catch (LlmUnavailableException ex)
            {
                _log.LogWarning(ex, "LlmAgent không dùng được, chuyển sang LocalAgent");
                lock (session)
                {
                    session.Steps.Clear();
                    reply = _local.Handle(session, text, showtimeId, ctx, cinemaId);
                }
            }
        }
        else
        {
            lock (session) reply = _local.Handle(session, text, showtimeId, ctx, cinemaId);
        }

        AgentAnswer answer;
        string asked;
        lock (session)
        {
            if (reply.Showtimes.Count > 0) session.LastShowtimes = reply.Showtimes.ToList();
            if (reply.Cinemas.Count > 0) session.LastCinemas = reply.Cinemas.ToList();
            asked = text.Length > 0 ? text
                : showtimeId is int id ? $"Chọn suất {session.LastShowtimes.FirstOrDefault(s => s.ShowtimeId == id)?.Label}"
                : $"Xem suất tại {session.LastCinemas.FirstOrDefault(c => c.Id == cinemaId)?.Name ?? CinemaDAL.GetById(cinemaId!.Value)?.Name}";
            session.History.Add(new ChatTurn("user", asked));
            session.History.Add(new ChatTurn("assistant", reply.Text));
            if (session.History.Count > MaxTranscript) session.History.RemoveRange(0, session.History.Count - MaxTranscript);

            var index = ++session.AnswerCount;
            session.Engines[index] = reply.Engine;
            var c = session.Criteria;
            var chips = AgentReplyRules.Chips(new AgentChipState(reply.Card != null, reply.Card == null ? reply.Showtimes.FirstOrDefault()?.ShowtimeId : null,
                c.Quantity ?? 2, c.MovieId != null, c.CinemaId != null, session.LastCinemas.Select(x => new AgentChipCinema(x.Id, x.Name)).ToList()));
            session.Chips = chips;
            answer = new AgentAnswer(index, reply.Engine, AgentBlocks.Build(reply), chips, session.Steps.ToList()) { Text = reply.Text };
            session.Transcript.Add(new AgentLogEntry("user", asked, null));
            session.Transcript.Add(new AgentLogEntry("assistant", reply.Text, answer));
            if (session.Transcript.Count > MaxTranscript) session.Transcript.RemoveRange(0, session.Transcript.Count - MaxTranscript);
        }

        // Khách đã đăng nhập: lưu lượt này (đăng nhập giữa chừng thì lưu từ lượt kế tiếp, SPEC 4.4-11)
        if (_history != null && ctx.UserId is int uid)
        {
            int? conv;
            lock (session) conv = session.ConversationUserId == uid ? session.ConversationId : null;
            try
            {
                var saved = _history.Save(uid, conv, asked, answer);
                lock (session) { session.ConversationId = saved; session.ConversationUserId = uid; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Không lưu được lịch sử trò chuyện; câu trả lời vẫn hiện cho khách");
            }
        }
        return answer;
    }

    /// <summary>Xóa hội thoại và thẻ đặt vé của phiên ("Cuộc trò chuyện mới").</summary>
    public void Reset(string sessionId) => _store.Clear(sessionId);

    /// <summary>Mở lại cuộc trò chuyện cũ (chủ sở hữu): phiên tiếp tục cuộc đó; ngữ cảnh đặt vé làm mới, thẻ đặt vé cũ chỉ đọc.</summary>
    public AgentHistory Open(string sessionId, int userId, int conversationId)
    {
        var history = (_history ?? throw new InvalidOperationException("Chưa cấu hình lịch sử trò chuyện.")).Open(userId, conversationId);
        var session = _store.Get(sessionId);
        lock (session)
        {
            session.ClearBooking();
            session.Transcript.Clear();
            session.History.Clear();
            // Khung chat giữ mốc thời gian và các tin cũ (thẻ chỉ đọc, không nút đánh giá) để chuyển trang vẫn vẽ lại được (UI C7-08)
            session.Transcript.Add(new AgentLogEntry("divider", "Cuộc trò chuyện " + history.Started, null));
            foreach (var m in history.Messages.TakeLast(MaxTranscript - 1))
            {
                var user = m.Sender == AgentMessageSender.User;
                session.History.Add(new ChatTurn(user ? "user" : "assistant", m.Text));
                session.Transcript.Add(user ? new AgentLogEntry("user", m.Text, null)
                    : new AgentLogEntry("assistant", m.Text, new AgentAnswer(0, m.Engine ?? LocalAgent.EngineName, m.Blocks, new List<AgentChip>(), new List<AgentStep>())));
            }
            session.ConversationId = history.Id;
            session.ConversationUserId = userId;
            session.Chips = StartChips();
        }
        return history;
    }

    /// <summary>Xóa một cuộc của khách; đang mở cuộc đó thì phiên bắt đầu cuộc mới.</summary>
    public void Delete(string sessionId, int userId, int conversationId)
    {
        (_history ?? throw new InvalidOperationException("Chưa cấu hình lịch sử trò chuyện.")).Delete(userId, conversationId);
        var session = _store.Get(sessionId);
        bool current;
        lock (session) current = session.ConversationId == conversationId;
        if (current) Reset(sessionId);
    }

    /// <summary>Đánh giá câu trả lời thứ index của phiên (SPEC 4.4-12). Không cần đăng nhập. Trả về lựa chọn còn lại.</summary>
    public bool? Feedback(string sessionId, int index, bool helpful)
    {
        var session = _store.Get(sessionId);
        string engine;
        int? conv;
        lock (session)
        {
            if (!session.Engines.TryGetValue(index, out engine!))
                throw new BusinessRuleException(ErrorCodes.NotFound, "Không tìm thấy câu trả lời này. Bạn tải lại trang rồi thử lại nhé.");
            conv = session.ConversationId;
        }
        var result = (_history ?? throw new InvalidOperationException("Chưa cấu hình lịch sử trò chuyện.")).Feedback(session.FeedbackKey, conv, index, helpful, engine);
        lock (session)
        {
            if (result is bool b) session.Feedback[index] = b;
            else session.Feedback.Remove(index);
        }
        return result;
    }

    /// <summary>
    /// "Giữ ghế &amp; thanh toán ngay": giữ đúng các ghế trên thẻ đặt vé hiện tại của phiên bằng OnlineBookingService.Hold (SeatHoldService, kênh ONLINE),
    /// thêm các món của thẻ vào hóa đơn, rồi trả đường dẫn bước thanh toán của trang đặt vé. Món hết nguyên liệu thì bỏ qua và báo lại.
    /// </summary>
    public async Task<(string Redirect, List<string> Notes)> HoldCard(string sessionId, int userId)
    {
        var session = _store.Get(sessionId);
        var card = session.Card ?? throw new BusinessRuleException(ErrorCodes.ValidationFailed, "Thẻ đặt vé đã hết hạn. Bạn hỏi lại trợ lý để tìm suất nhé.");
        await _booking.Hold(userId, card.ShowtimeId, card.Seats.Select(s => s.SeatId).ToList());
        var notes = new List<string>();
        foreach (var item in card.Items)
        {
            try
            {
                for (int i = 0; i < item.Quantity; i++) await _booking.UpdateQuantity(userId, card.ShowtimeId, item.DrinkId, "incr");
            }
            catch (BusinessRuleException ex) when (ex.Code is ErrorCodes.StockInsufficient or ErrorCodes.ValidationFailed)
            {
                notes.Add(ex.Message);
            }
        }
        lock (session) session.Card = null;
        return ($"/booking/{card.ShowtimeId}?step=4", notes);
    }
}
