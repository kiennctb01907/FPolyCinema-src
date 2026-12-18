namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Quy tắc nghệ sĩ (SPEC 3.23-13..18): đường dẫn thân thiện sinh từ tên bỏ dấu, tuổi theo ngày hiện tại,
/// sinh nhật trong tháng, giới hạn số đạo diễn và diễn viên của một phim. Logic thuần, có unit test.
/// </summary>
public static class PersonRules
{
    public const int NameMaxLength = 100;
    public const int RealNameMaxLength = 150;
    public const int HometownMaxLength = 150;
    public const int BioMaxLength = 4000;
    public const int CharacterMaxLength = 100;
    public const int MaxDirectors = 3;
    public const int MaxActors = 20;

    /// <summary>"Kha Ngọc Diệp" → "kha-ngoc-diep"; chỉ còn a–z, 0–9 và dấu gạch ngang, tối đa 100 ký tự.</summary>
    public static string Slugify(string? name)
    {
        var n = NlpParser.Normalize(name);
        var chars = n.Select(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') ? c : '-').ToArray();
        var s = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (s.Length > 100) s = s[..100].TrimEnd('-');
        return s.Length == 0 ? "nghe-si" : s;
    }

    /// <summary>Tuổi tròn tại ngày today.</summary>
    public static int Age(DateTime birth, DateTime today)
    {
        int age = today.Year - birth.Year;
        if (today.Month < birth.Month || (today.Month == birth.Month && today.Day < birth.Day)) age--;
        return Math.Max(0, age);
    }

    /// <summary>Tuổi sẽ tròn trong năm của today (khối "Sinh nhật tháng này").</summary>
    public static int AgeThisYear(DateTime birth, DateTime today) => Math.Max(0, today.Year - birth.Year);

    public static bool BirthdayInMonth(DateTime? birth, DateTime today) => birth is DateTime b && b.Month == today.Month;

    /// <summary>Lỗi khi danh sách vượt giới hạn 3 đạo diễn hoặc 20 diễn viên (SPEC 3.23-15); hợp lệ thì null.</summary>
    public static string? CastLimitError(int directors, int actors)
    {
        if (directors > MaxDirectors) return $"Một phim tối đa {MaxDirectors} đạo diễn.";
        if (actors > MaxActors) return $"Một phim tối đa {MaxActors} diễn viên.";
        return null;
    }
}
