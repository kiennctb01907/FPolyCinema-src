namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng AgentConversations: cuộc trò chuyện với trợ lý của khách đã đăng nhập (SPEC 4.4-11).</summary>
public class AgentConversation
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public string Title { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
