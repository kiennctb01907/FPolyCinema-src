using System.Data;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.DAL;

/// <summary>Truy cập bảng AgentConversations (cuộc trò chuyện với trợ lý, SPEC 4.4-11).</summary>
public static class AgentConversationDAL
{
    public static AgentConversation FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        UserId = row.GetInt("UserId"),
        Title = row.GetString("Title"),
        CreatedAt = row.GetDateTime("CreatedAt"),
        UpdatedAt = row.GetDateTime("UpdatedAt"),
    };

    public static List<AgentConversation> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT Id, UserId, Title, CreatedAt, UpdatedAt FROM AgentConversations ORDER BY Id", null, conn, tx).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static AgentConversation? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, UserId, Title, CreatedAt, UpdatedAt FROM AgentConversations WHERE Id = @1", new List<object> { id }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static int Update(AgentConversation item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE AgentConversations SET Title = @1, UpdatedAt = @2 WHERE Id = @3", new List<object> { item.Title, item.UpdatedAt, item.Id }, conn, tx);

    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AgentConversations WHERE Id = @1", new List<object> { id }, conn, tx);

    /// <summary>Cuộc trò chuyện của đúng chủ sở hữu; của người khác thì null.</summary>
    public static AgentConversation? GetOwned(int id, int userId)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, UserId, Title, CreatedAt, UpdatedAt FROM AgentConversations WHERE Id = @1 AND UserId = @2", new List<object> { id, userId });
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    /// <summary>Các cuộc gần nhất của khách, mới cập nhật trước.</summary>
    public static List<AgentConversation> Recent(int userId, int take) =>
        DBUtil.QueryDataTable("SELECT TOP (@2) Id, UserId, Title, CreatedAt, UpdatedAt FROM AgentConversations WHERE UserId = @1 ORDER BY UpdatedAt DESC, Id DESC",
            new List<object> { userId, take }).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static int Insert(AgentConversation item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO AgentConversations (UserId, Title, CreatedAt, UpdatedAt) VALUES (@1, @2, @3, @4); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.UserId, item.Title, item.CreatedAt, item.UpdatedAt }, conn, tx));
        return item.Id;
    }

    public static int Touch(int id, DateTime at, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE AgentConversations SET UpdatedAt = @1 WHERE Id = @2", new List<object> { at, id }, conn, tx);

    /// <summary>Xóa cuộc của đúng chủ sở hữu (tin bị xóa theo ON DELETE CASCADE); trả về số dòng đã xóa.</summary>
    public static int DeleteOwned(int id, int userId) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AgentConversations WHERE Id = @1 AND UserId = @2", new List<object> { id, userId });

    /// <summary>Xóa các cuộc không cập nhật từ trước mốc (dịch vụ nền, Assistant:HistoryDays).</summary>
    public static int DeleteStale(DateTime before) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AgentConversations WHERE UpdatedAt < @1", new List<object> { before });
}

/// <summary>Truy cập bảng AgentMessages (tin trong cuộc trò chuyện, SPEC 4.4-11).</summary>
public static class AgentMessageDAL
{
    public static AgentMessage FromDataRow(DataRow row) => new()
    {
        Id = row.GetInt("Id"),
        ConversationId = row.GetInt("ConversationId"),
        Sender = row.GetString("Sender"),
        Content = row.GetString("Content"),
        BlocksJson = row.GetStringN("BlocksJson"),
        Engine = row.GetStringN("Engine"),
        CreatedAt = row.GetDateTime("CreatedAt"),
    };

    public static List<AgentMessage> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT Id, ConversationId, Sender, Content, BlocksJson, Engine, CreatedAt FROM AgentMessages ORDER BY Id", null, conn, tx).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static AgentMessage? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, ConversationId, Sender, Content, BlocksJson, Engine, CreatedAt FROM AgentMessages WHERE Id = @1", new List<object> { id }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static int Update(AgentMessage item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE AgentMessages SET Content = @1, BlocksJson = @2, Engine = @3 WHERE Id = @4",
            new List<object> { item.Content, DBUtil.Value(item.BlocksJson), DBUtil.Value(item.Engine), item.Id }, conn, tx);

    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AgentMessages WHERE Id = @1", new List<object> { id }, conn, tx);

    public static List<AgentMessage> OfConversation(int conversationId) =>
        DBUtil.QueryDataTable("SELECT Id, ConversationId, Sender, Content, BlocksJson, Engine, CreatedAt FROM AgentMessages WHERE ConversationId = @1 ORDER BY Id",
            new List<object> { conversationId }).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static int Insert(AgentMessage item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO AgentMessages (ConversationId, Sender, Content, BlocksJson, Engine, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.ConversationId, item.Sender, item.Content, DBUtil.Value(item.BlocksJson), DBUtil.Value(item.Engine), item.CreatedAt }, conn, tx));
        return item.Id;
    }
}

/// <summary>Số câu trả lời được đánh giá và số câu hữu ích theo bộ máy (UI A6-03).</summary>
public sealed record AgentFeedbackStat(string Engine, int Rated, int Helpful);

/// <summary>Truy cập bảng AgentFeedback (đánh giá câu trả lời, SPEC 4.4-12).</summary>
public static class AgentFeedbackDAL
{
    public static AgentFeedback FromDataRow(DataRow r) => new()
    {
        Id = r.GetInt("Id"), SessionKey = r.GetString("SessionKey"), ConversationId = r.GetIntN("ConversationId"), MessageIndex = r.GetInt("MessageIndex"),
        Helpful = r.GetBool("Helpful"), Engine = r.GetStringN("Engine"), CreatedAt = r.GetDateTime("CreatedAt"),
    };

    public static List<AgentFeedback> GetAll(SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.QueryDataTable("SELECT Id, SessionKey, ConversationId, MessageIndex, Helpful, Engine, CreatedAt FROM AgentFeedback ORDER BY Id", null, conn, tx).Rows.Cast<DataRow>().Select(FromDataRow).ToList();

    public static AgentFeedback? GetById(int id, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, SessionKey, ConversationId, MessageIndex, Helpful, Engine, CreatedAt FROM AgentFeedback WHERE Id = @1", new List<object> { id }, conn, tx);
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    public static int Insert(AgentFeedback item, SqlConnection? conn = null, SqlTransaction? tx = null)
    {
        const string sql = "INSERT INTO AgentFeedback (SessionKey, ConversationId, MessageIndex, Helpful, Engine, CreatedAt) VALUES (@1, @2, @3, @4, @5, @6); SELECT CAST(SCOPE_IDENTITY() AS INT);";
        item.Id = Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { item.SessionKey, DBUtil.Value(item.ConversationId), item.MessageIndex, item.Helpful, DBUtil.Value(item.Engine), item.CreatedAt }, conn, tx));
        return item.Id;
    }

    public static int Update(AgentFeedback item, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("UPDATE AgentFeedback SET Helpful = @1, Engine = @2, ConversationId = @3, CreatedAt = @4 WHERE Id = @5",
            new List<object> { item.Helpful, DBUtil.Value(item.Engine), DBUtil.Value(item.ConversationId), item.CreatedAt, item.Id }, conn, tx);

    public static int Delete(int id, SqlConnection? conn = null, SqlTransaction? tx = null) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AgentFeedback WHERE Id = @1", new List<object> { id }, conn, tx);

    public static AgentFeedback? Get(string sessionKey, int messageIndex)
    {
        var t = DBUtil.QueryDataTable("SELECT Id, SessionKey, ConversationId, MessageIndex, Helpful, Engine, CreatedAt FROM AgentFeedback WHERE SessionKey = @1 AND MessageIndex = @2",
            new List<object> { sessionKey, messageIndex });
        return t.Rows.Count == 0 ? null : FromDataRow(t.Rows[0]);
    }

    /// <summary>Ghi hoặc đổi lựa chọn của một câu trả lời (UNIQUE SessionKey, MessageIndex).</summary>
    public static void Upsert(AgentFeedback f)
    {
        const string sql = "MERGE AgentFeedback WITH (HOLDLOCK) AS t USING (SELECT @1 AS SessionKey, @2 AS MessageIndex) AS s" +
                           " ON t.SessionKey = s.SessionKey AND t.MessageIndex = s.MessageIndex" +
                           " WHEN MATCHED THEN UPDATE SET Helpful = @3, Engine = @4, ConversationId = @5, CreatedAt = @6" +
                           " WHEN NOT MATCHED THEN INSERT (SessionKey, ConversationId, MessageIndex, Helpful, Engine, CreatedAt) VALUES (@1, @5, @2, @3, @4, @6);";
        DBUtil.ExecuteNonQuery(sql, new List<object> { f.SessionKey, f.MessageIndex, f.Helpful, DBUtil.Value(f.Engine), DBUtil.Value(f.ConversationId), f.CreatedAt });
    }

    /// <summary>Bỏ lựa chọn của một câu trả lời (bấm lại nút đã chọn).</summary>
    public static int DeleteChoice(string sessionKey, int messageIndex) =>
        DBUtil.ExecuteNonQuery("DELETE FROM AgentFeedback WHERE SessionKey = @1 AND MessageIndex = @2", new List<object> { sessionKey, messageIndex });

    /// <summary>Thống kê theo bộ máy trong khoảng [from, to) (báo cáo của quản lý).</summary>
    public static List<AgentFeedbackStat> Stats(DateTime from, DateTime to) =>
        DBUtil.QueryDataTable("SELECT ISNULL(Engine, '') AS Engine, COUNT(*) AS Rated, SUM(CASE WHEN Helpful = 1 THEN 1 ELSE 0 END) AS Helpful" +
                              " FROM AgentFeedback WHERE CreatedAt >= @1 AND CreatedAt < @2 GROUP BY ISNULL(Engine, '') ORDER BY Engine",
            new List<object> { from, to }).Rows.Cast<DataRow>().Select(r => new AgentFeedbackStat(r.GetString("Engine"), r.GetInt("Rated"), r.GetInt("Helpful"))).ToList();
}
