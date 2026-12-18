using System.Text.RegularExpressions;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Quy tắc thuần của thể loại phim (SPEC 3.15-14..16): kiểm tra ô nhập, sinh mã từ tên, chọn thể loại cho phim.</summary>
public static class GenreRules
{
    public const int NameMax = 100;
    public const int DescriptionMax = 300;
    public const int CodeMax = 30;
    /// <summary>Độ dài cột Movies.Genres (danh sách mã cách nhau dấu phẩy).</summary>
    public const int MovieGenresMax = 200;

    /// <summary>Lỗi theo từng ô của form thể loại (tên và mô tả đã cắt khoảng trắng); rỗng là hợp lệ.</summary>
    public static Dictionary<string, string> Validate(string name, string? description)
    {
        var errors = new Dictionary<string, string>();
        if (name.Length == 0) errors["Name"] = "Bạn chưa nhập tên thể loại.";
        else if (name.Length > NameMax) errors["Name"] = $"Tên thể loại tối đa {NameMax} ký tự.";
        if (description?.Length > DescriptionMax) errors["Description"] = $"Mô tả tối đa {DescriptionMax} ký tự.";
        return errors;
    }

    /// <summary>Mã sinh từ tên, ví dụ "Cổ trang" thành CO_TRANG; trùng mã đã có thì thêm _2, _3… (SPEC 3.15-15).</summary>
    public static string NewCode(string name, IEnumerable<string> existingCodes)
    {
        var used = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        var root = Regex.Replace(NlpParser.Normalize(name).ToUpperInvariant(), "[^A-Z0-9]+", "_").Trim('_');
        root = root.Length == 0 ? "GENRE" : Cut(root, CodeMax);
        if (!used.Contains(root)) return root;
        for (int i = 2; ; i++)
        {
            var suffix = "_" + i;
            var code = Cut(root, CodeMax - suffix.Length) + suffix;
            if (!used.Contains(code)) return code;
        }
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max].TrimEnd('_');

    /// <summary>Thể loại chọn được cho phim: đang hoạt động, hoặc đã ngưng nhưng phim đang gắn sẵn (SPEC 3.15-16).</summary>
    public static bool Selectable(string code, bool active, IReadOnlyCollection<string> currentCodes) => active || currentCodes.Contains(code);
}
