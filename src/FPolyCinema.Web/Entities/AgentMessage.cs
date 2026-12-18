namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng AgentMessages: một tin trong cuộc trò chuyện (SPEC 4.4-11).</summary>
public class AgentMessage
{
    public int Id { get; set; }
    public int ConversationId { get; set; }
    /// <summary>USER hoặc ASSISTANT (CONTRACTS C3-61).</summary>
    public string Sender { get; set; } = Domain.Constants.AgentMessageSender.User;
    /// <summary>Độ dài tối đa của Content (NVARCHAR(2000)).</summary>
    public const int ContentMaxLength = 2000;
    public string Content { get; set; } = string.Empty;
    /// <summary>Các khối của câu trả lời dạng JSON (CONTRACTS C3-59); null với tin của khách.</summary>
    public string? BlocksJson { get; set; }
    public string? Engine { get; set; }
    public DateTime CreatedAt { get; set; }
}
