using System.Text.Json;
using System.Text.Json.Serialization;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Một khối của câu trả lời (SPEC 4.4-01, CONTRACTS C3-59). TEXT mang Html đã mã hóa (chỉ có chữ đậm và xuống dòng); các khối thẻ mang dữ liệu
/// do công cụ trả về, không dựng từ chữ của LLM. ReadOnly: thẻ đặt vé của cuộc trò chuyện cũ mở lại (ẩn nút giữ ghế, SPEC 4.4-11).
/// </summary>
public sealed record AgentBlock(string Type)
{
    public string? Html { get; init; }
    public List<AgentMovieCard>? Movies { get; init; }
    public List<AgentCinemaCard>? Cinemas { get; init; }
    public List<AgentShowtime>? Showtimes { get; init; }
    public AgentCard? Card { get; init; }
    public AgentLocationRequest? Location { get; init; }
    public bool ReadOnly { get; init; }
}

/// <summary>Câu trả lời gửi cho widget: thứ tự câu trả lời (để đánh giá), bộ máy, các khối, chip gợi ý và các bước đã làm.</summary>
public sealed record AgentAnswer(int Index, string Engine, List<AgentBlock> Blocks, List<AgentChip> Chips, List<AgentStep> Steps)
{
    /// <summary>Thẻ đặt vé của câu trả lời (nếu có).</summary>
    [JsonIgnore]
    public AgentCard? Card => Blocks.FirstOrDefault(b => b.Type == AgentBlockType.BookingCard)?.Card;

    /// <summary>Lời nhắn chữ thường của câu trả lời (lưu ở AgentMessages.Content).</summary>
    [JsonIgnore]
    public string Text { get; init; } = string.Empty;
}

/// <summary>Dựng khối từ câu trả lời của bộ máy, và đổi qua lại JSON để lưu ở AgentMessages.BlocksJson.</summary>
public static class AgentBlocks
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>TEXT trước, rồi lời xin vị trí, thẻ phim, thẻ rạp, danh sách suất, thẻ đặt vé.</summary>
    public static List<AgentBlock> Build(AgentReply r)
    {
        var list = new List<AgentBlock>();
        if (!string.IsNullOrWhiteSpace(r.Text)) list.Add(new AgentBlock(AgentBlockType.Text) { Html = AgentReplyRules.FormatText(r.Text) });
        if (r.Location != null) list.Add(new AgentBlock(AgentBlockType.LocationRequest) { Location = r.Location });
        if (r.Movies.Count > 0) list.Add(new AgentBlock(AgentBlockType.MovieList) { Movies = r.Movies });
        if (r.Cinemas.Count > 0) list.Add(new AgentBlock(AgentBlockType.CinemaList) { Cinemas = r.Cinemas });
        if (r.Card == null && r.Showtimes.Count > 0) list.Add(new AgentBlock(AgentBlockType.ShowtimeList) { Showtimes = r.Showtimes });
        if (r.Card != null) list.Add(new AgentBlock(AgentBlockType.BookingCard) { Card = r.Card });
        return list;
    }

    /// <summary>JSON để lưu lịch sử: bỏ mọi số km (suy ra từ vị trí của khách), vì vị trí không được ghi vào DB (SPEC 4.4-06).</summary>
    public static string ToStoredJson(IEnumerable<AgentBlock> blocks) => JsonSerializer.Serialize(blocks.Select(b => b with
    {
        Html = b.Type == AgentBlockType.Text ? AgentReplyRules.StripDistances(b.Html) : b.Html,
        Cinemas = b.Cinemas?.Select(c => c with { DistanceKm = null, Distance = null }).ToList(),
        Showtimes = b.Showtimes?.Select(s => s with { DistanceKm = null }).ToList(),
    }).ToList(), Json);

    /// <summary>Đọc khối đã lưu; thẻ đặt vé thành chỉ đọc. JSON hỏng thì trả danh sách rỗng.</summary>
    public static List<AgentBlock> FromStoredJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<AgentBlock>();
        try
        {
            var list = JsonSerializer.Deserialize<List<AgentBlock>>(json, Json) ?? new List<AgentBlock>();
            return list.Select(b => b.Type == AgentBlockType.BookingCard ? b with { ReadOnly = true } : b).ToList();
        }
        catch (JsonException) { return new List<AgentBlock>(); }
    }
}
