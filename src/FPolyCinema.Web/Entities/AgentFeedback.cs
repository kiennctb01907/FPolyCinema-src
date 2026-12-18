namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng AgentFeedback: khách đánh giá một câu trả lời của trợ lý là hữu ích hay không (SPEC 4.4-12).</summary>
public class AgentFeedback
{
    public int Id { get; set; }
    public string SessionKey { get; set; } = string.Empty;
    public int? ConversationId { get; set; }
    public int MessageIndex { get; set; }
    public bool Helpful { get; set; }
    public string? Engine { get; set; }
    public DateTime CreatedAt { get; set; }
}
