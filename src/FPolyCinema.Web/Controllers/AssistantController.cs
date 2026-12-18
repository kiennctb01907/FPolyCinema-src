using System.Security.Cryptography;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FPolyCinema.Web.Controllers;

/// <summary>
/// C7. Trợ lý đặt vé (UC13, SPEC 4.2, 4.4): widget trên web khách gọi các API JSON dưới đây. Hội thoại gắn với cookie phiên fpc_agent và nằm trong bộ nhớ máy chủ;
/// khách đã đăng nhập thì lưu thêm lịch sử (SPEC 4.4-11). Hỏi đáp và đánh giá không cần đăng nhập; giữ ghế và lịch sử cần tài khoản khách hàng.
/// Vị trí (lat, lng) chỉ đi qua form POST, giữ trong phiên trong bộ nhớ, không ghi DB, không ghi log, không gửi cho LLM (SPEC 4.4-06).
/// </summary>
[Authorize(Policy = Policies.CustomerOnly)]
[Route("assistant")]
public class AssistantController : AppControllerBase
{
    private readonly BookingAgentService _agent;
    private readonly CinemaContextService _cinema;
    private readonly AgentHistoryService _history;

    public AssistantController(BookingAgentService agent, CinemaContextService cinema, AgentHistoryService history)
    {
        _agent = agent;
        _cinema = cinema;
        _history = history;
    }

    /// <summary>Mã phiên hội thoại trong cookie fpc_agent; chưa có thì tạo mới.</summary>
    private string SessionId()
    {
        if (Request.Cookies.TryGetValue(AgentSessionStore.CookieName, out var id) && id.Length == 32 && id.All(Uri.IsHexDigit)) return id;
        id = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Response.Cookies.Append(AgentSessionStore.CookieName, id, new CookieOptions
        {
            HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps, MaxAge = AgentSessionStore.Idle * 4,
        });
        return id;
    }

    private bool IsCustomer => CurrentRole == Roles.Customer;

    private AgentContext Context() => new(IsCustomer ? CurrentUserId : null, _cinema.CurrentCinemaId);

    /// <summary>Hội thoại hiện tại của phiên (mở lại widget sau khi chuyển trang): các mục đã có, chip gợi ý, lựa chọn đánh giá, phiên có vị trí chưa.</summary>
    [AllowAnonymous]
    [HttpGet("state")]
    public IActionResult State()
    {
        var s = _agent.Session(SessionId());
        lock (s)
        {
            return ApiOk(new
            {
                transcript = s.Transcript.Select(t => new { role = t.Role, text = t.Text, answer = t.Answer }).ToList(),
                chips = s.Chips ?? BookingAgentService.StartChips(),
                feedback = s.Feedback.ToDictionary(k => k.Key.ToString(), v => v.Value),
                conversationId = s.ConversationId,
            });
        }
    }

    /// <summary>
    /// Gửi một câu cho trợ lý, chọn một suất (showtimeId) hoặc một rạp (cinemaId) trong thẻ. lat, lng kiểm tra như SPEC 3.23-05 (sai thì coi như không có);
    /// city phải là tỉnh/thành có rạp đang hoạt động.
    /// </summary>
    [AllowAnonymous]
    [HttpPost("message")]
    public async Task<IActionResult> Message(string? text, int? showtimeId, int? cinemaId, double? lat, double? lng, string? city, CancellationToken ct) =>
        ApiOk(await _agent.Ask(SessionId(), text, showtimeId, Context(), ct, new AgentTurnInput(cinemaId, GeoDistance.Parse(lat, lng), city)));

    /// <summary>Bắt đầu lại hội thoại ("Cuộc trò chuyện mới").</summary>
    [AllowAnonymous]
    [HttpPost("reset")]
    public IActionResult Reset()
    {
        _agent.Reset(SessionId());
        return ApiOk(new { chips = BookingAgentService.StartChips() });
    }

    /// <summary>"Câu trả lời có hữu ích không?" (SPEC 4.4-12): helpful true là "Có", false là "Không"; bấm lại đúng lựa chọn đang có thì bỏ.</summary>
    [AllowAnonymous]
    [HttpPost("feedback")]
    public IActionResult Feedback(int index, bool helpful) => ApiOk(new { index, helpful = _agent.Feedback(SessionId(), index, helpful) });

    /// <summary>20 cuộc trò chuyện gần nhất của khách (ngăn kéo ☰, UI C7-08).</summary>
    [HttpGet("conversations")]
    public IActionResult Conversations() => ApiOk(new { items = _history.Recent(CurrentUserId) });

    /// <summary>Mở lại một cuộc của chính khách; của người khác là NOT_FOUND.</summary>
    [HttpGet("conversations/{id:int}")]
    public IActionResult Open(int id) => ApiOk(_agent.Open(SessionId(), CurrentUserId, id));

    /// <summary>Xóa một cuộc của chính khách (sau hộp xác nhận); của người khác là NOT_FOUND.</summary>
    [HttpPost("conversations/{id:int}/delete")]
    public IActionResult Delete(int id)
    {
        _agent.Delete(SessionId(), CurrentUserId, id);
        return ApiOk(new { id, chips = BookingAgentService.StartChips() });
    }

    /// <summary>"Giữ ghế &amp; thanh toán ngay": giữ ghế của thẻ đặt vé qua SeatHoldService rồi chuyển sang bước thanh toán.</summary>
    [HttpPost("hold")]
    public async Task<IActionResult> Hold()
    {
        var (redirect, notes) = await _agent.HoldCard(SessionId(), CurrentUserId);
        if (notes.Count > 0) Toast("warning", string.Join(" ", notes));
        return ApiOk(new { redirect });
    }
}
