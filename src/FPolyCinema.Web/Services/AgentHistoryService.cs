using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Một cuộc trò chuyện trong ngăn kéo ☰ (UI C7-08): tiêu đề, thời gian tương đối.</summary>
public sealed record AgentConversationItem(int Id, string Title, string When, DateTime UpdatedAt);

/// <summary>Một tin của cuộc trò chuyện cũ mở lại: người gửi, chữ, các khối (thẻ đặt vé chỉ đọc), thời điểm.</summary>
public sealed record AgentHistoryMessage(string Sender, string Text, List<AgentBlock> Blocks, string? Engine, DateTime At);

/// <summary>Cuộc trò chuyện mở lại: tiêu đề, mốc thời gian (UI C7-08) và các tin.</summary>
public sealed record AgentHistory(int Id, string Title, string Started, List<AgentHistoryMessage> Messages);

/// <summary>Số liệu đánh giá câu trả lời theo bộ máy cho báo cáo của quản lý (UI A6-03).</summary>
public sealed record AgentFeedbackRow(string Engine, string Label, int Rated, int Helpful)
{
    public int Percent => Rated == 0 ? 0 : (int)Math.Round(100.0 * Helpful / Rated, MidpointRounding.AwayFromZero);
}

public sealed record AgentFeedbackSummary(int Rated, int Helpful, List<AgentFeedbackRow> ByEngine)
{
    public int Percent => Rated == 0 ? 0 : (int)Math.Round(100.0 * Helpful / Rated, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Lịch sử hội thoại và đánh giá câu trả lời của trợ lý (SPEC 4.4-11, 4.4-12):
/// - Khách đã đăng nhập: mỗi lượt ghi tin của khách và câu trả lời (khối JSON, bộ máy) trong một transaction; tiêu đề là 60 ký tự đầu của câu hỏi đầu tiên.
///   Mọi thao tác trên cuộc trò chuyện kiểm tra chủ sở hữu; của người khác là NOT_FOUND. Không ghi vị trí (số km bị bỏ khỏi khối trước khi lưu).
/// - Đánh giá: mỗi câu trả lời một dòng AgentFeedback (UNIQUE mã phiên và thứ tự); bấm lại đúng lựa chọn đang có thì bỏ.
/// - DeleteStale: xóa cuộc không cập nhật quá Assistant:HistoryDays ngày (dịch vụ nền AgentHistoryCleaner).
/// </summary>
public class AgentHistoryService
{
    public const int RecentCount = 20;
    private readonly IClock _clock;
    private readonly AssistantOptions _options;

    public AgentHistoryService(IClock clock, AssistantOptions options)
    {
        _clock = clock;
        _options = options;
    }

    private static BusinessRuleException NotFound() => new(ErrorCodes.NotFound, ApiResponseText.NotFound);

    /// <summary>Ghi một lượt (tin của khách và câu trả lời) vào cuộc đang mở của khách; chưa có cuộc (hoặc cuộc đã bị xóa, hoặc của người khác) thì tạo mới. Trả về mã cuộc.</summary>
    public int Save(int userId, int? conversationId, string question, AgentAnswer answer)
    {
        var now = _clock.Now;
        var json = AgentBlocks.ToStoredJson(answer.Blocks);
        return DBUtil.InTransaction((conn, tx) =>
        {
            var conv = conversationId is int cid ? AgentConversationDAL.GetById(cid, conn, tx) : null;
            if (conv == null || conv.UserId != userId)
            {
                conv = new AgentConversation { UserId = userId, Title = AgentReplyRules.ConversationTitle(question), CreatedAt = now, UpdatedAt = now };
                AgentConversationDAL.Insert(conv, conn, tx);
            }
            AgentMessageDAL.Insert(new AgentMessage { ConversationId = conv.Id, Sender = AgentMessageSender.User, Content = AgentReplyRules.Clip(question, AgentMessage.ContentMaxLength), CreatedAt = now }, conn, tx);
            AgentMessageDAL.Insert(new AgentMessage
            {
                ConversationId = conv.Id, Sender = AgentMessageSender.Assistant,
                Content = AgentReplyRules.Clip(AgentReplyRules.StripDistances(answer.Text), AgentMessage.ContentMaxLength), BlocksJson = json, Engine = answer.Engine, CreatedAt = now,
            }, conn, tx);
            AgentConversationDAL.Touch(conv.Id, now, conn, tx);
            return conv.Id;
        });
    }

    /// <summary>20 cuộc gần nhất của khách (mới cập nhật trước).</summary>
    public List<AgentConversationItem> Recent(int userId)
    {
        var now = _clock.Now;
        return AgentConversationDAL.Recent(userId, RecentCount).Select(c => new AgentConversationItem(c.Id, c.Title, AgentReplyRules.Relative(c.UpdatedAt, now), c.UpdatedAt)).ToList();
    }

    /// <summary>Mở lại một cuộc của đúng chủ sở hữu; của người khác hoặc không có là NOT_FOUND.</summary>
    public AgentHistory Open(int userId, int conversationId)
    {
        var conv = AgentConversationDAL.GetOwned(conversationId, userId) ?? throw NotFound();
        var messages = AgentMessageDAL.OfConversation(conv.Id).Select(m => new AgentHistoryMessage(m.Sender, m.Content,
            m.Sender == AgentMessageSender.Assistant ? AgentBlocks.FromStoredJson(m.BlocksJson) : new List<AgentBlock>(), m.Engine, m.CreatedAt)).ToList();
        return new AgentHistory(conv.Id, conv.Title, Fmt.WeekdayDate(conv.CreatedAt) + " " + Fmt.Time(conv.CreatedAt), messages);
    }

    /// <summary>Xóa một cuộc của đúng chủ sở hữu (tin bị xóa theo).</summary>
    public void Delete(int userId, int conversationId)
    {
        if (AgentConversationDAL.DeleteOwned(conversationId, userId) == 0) throw NotFound();
    }

    /// <summary>
    /// Ghi đánh giá của một câu trả lời: chưa có thì thêm, khác lựa chọn cũ thì đổi, trùng lựa chọn cũ thì bỏ. Trả về lựa chọn còn lại (null là đã bỏ).
    /// </summary>
    public bool? Feedback(string sessionKey, int? conversationId, int index, bool helpful, string engine)
    {
        var current = AgentFeedbackDAL.Get(sessionKey, index);
        if (current != null && current.Helpful == helpful)
        {
            AgentFeedbackDAL.DeleteChoice(sessionKey, index);
            return null;
        }
        AgentFeedbackDAL.Upsert(new AgentFeedback
        {
            SessionKey = sessionKey, ConversationId = conversationId, MessageIndex = index, Helpful = helpful, Engine = engine, CreatedAt = _clock.Now,
        });
        return helpful;
    }

    /// <summary>Tên bộ máy trên báo cáo.</summary>
    public static string EngineLabel(string engine) => engine == LlmAgent.EngineName ? "LlmAgent" : "LocalAgent";

    /// <summary>Thống kê đánh giá trong khoảng [from, to) (UI A6-03): luôn có hai dòng LocalAgent và LlmAgent.</summary>
    public static AgentFeedbackSummary Summary(DateTime from, DateTime to)
    {
        var stats = AgentFeedbackDAL.Stats(from, to);
        var rows = new[] { LocalAgent.EngineName, LlmAgent.EngineName }.Select(e =>
        {
            var s = stats.Where(x => (x.Engine == LlmAgent.EngineName ? LlmAgent.EngineName : LocalAgent.EngineName) == e).ToList();
            return new AgentFeedbackRow(e, EngineLabel(e), s.Sum(x => x.Rated), s.Sum(x => x.Helpful));
        }).ToList();
        return new AgentFeedbackSummary(rows.Sum(r => r.Rated), rows.Sum(r => r.Helpful), rows);
    }

    /// <summary>Xóa các cuộc không cập nhật quá Assistant:HistoryDays ngày; trả về số cuộc đã xóa.</summary>
    public int DeleteStale() => AgentConversationDAL.DeleteStale(_clock.Now.AddDays(-Math.Max(1, _options.HistoryDays)));
}
