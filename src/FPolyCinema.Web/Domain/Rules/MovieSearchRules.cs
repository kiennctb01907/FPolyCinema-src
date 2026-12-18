namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Tìm phim theo tên trên web khách (SPEC 3.22-03): không phân biệt hoa thường và dấu tiếng Việt ("dem" tìm được "Đêm"),
/// mọi từ của ô tìm đều phải có trong tên. Dùng chung cách chuẩn hóa với NlpParser. Logic thuần, có unit test.
/// </summary>
public static class MovieSearchRules
{
    public const int MaxQueryLength = 100;

    /// <summary>Ô tìm sau khi bỏ khoảng trắng thừa và cắt còn tối đa 100 ký tự; rỗng thành null.</summary>
    public static string? CleanQuery(string? q)
    {
        var t = string.Join(' ', (q ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        if (t.Length > MaxQueryLength) t = t[..MaxQueryLength].TrimEnd();
        return t.Length == 0 ? null : t;
    }

    /// <summary>Tên phim khớp ô tìm: mọi từ (đã bỏ dấu, chữ thường) của ô tìm đều nằm trong tên đã chuẩn hóa. Ô tìm rỗng thì luôn khớp.</summary>
    public static bool Matches(string title, string? query)
    {
        var q = NlpParser.Normalize(query);
        if (q.Length == 0) return true;
        var t = NlpParser.Normalize(title);
        return q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => t.Contains(word, StringComparison.Ordinal));
    }
}
