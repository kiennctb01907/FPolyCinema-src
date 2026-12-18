using FPolyCinema.Web.Domain.Constants;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một điểm kiểm: một mục (với mục theo phòng thì kèm phòng).</summary>
public sealed record CheckPoint(int ItemId, int? AuditoriumId, string Label, string Area, string Scope, bool Required);

/// <summary>Mục kiểm tra người quản lý nhập.</summary>
public sealed record ChecklistItemInput(string? Kind, string? Area, string? Name, string? Scope, bool Required, decimal? MinValue, decimal? MaxValue, string? Unit, int SortOrder);

/// <summary>
/// Kiểm tra mở rạp và đóng rạp (SPEC 3.17-12..16). Logic thuần, có unit test.
/// Kết quả mới nhất của mỗi điểm kiểm là kết quả có hiệu lực; mục có số đo được xét tự động theo khoảng cho phép.
/// </summary>
public static class ChecklistRules
{
    public static (int ItemId, int? AuditoriumId) Key(CheckPoint p) => (p.ItemId, p.AuditoriumId);

    /// <summary>Mục có số đo thì tự xét đạt theo khoảng; mục không có khoảng trả null (người kiểm chọn).</summary>
    public static bool? AutoPass(decimal? value, decimal? min, decimal? max)
    {
        if (min == null && max == null) return null;
        if (value == null) return false;
        return (min == null || value >= min) && (max == null || value <= max);
    }

    public static bool HasRange(decimal? min, decimal? max) => min != null || max != null;

    /// <summary>Lỗi của một kết quả (null khi hợp lệ). passed là lựa chọn của người kiểm, bỏ qua khi mục có số đo.</summary>
    public static string? ValidateResult(string label, decimal? min, decimal? max, bool? passed, decimal? value, string? note)
    {
        bool? result = HasRange(min, max) ? (value == null ? null : AutoPass(value, min, max)) : passed;
        if (HasRange(min, max) && value == null) return $"{label}: bạn nhập số đo.";
        if (result == null) return $"{label}: bạn chọn Đạt hoặc Không đạt.";
        var n = (note ?? string.Empty).Trim();
        if (result == false && n.Length < 3) return $"{label}: không đạt thì cần ghi chú (ít nhất 3 ký tự).";
        if (n.Length > 300) return $"{label}: ghi chú tối đa 300 ký tự.";
        return null;
    }

    /// <summary>Các điểm kiểm bắt buộc chưa có kết quả (để hoàn tất).</summary>
    public static List<string> Missing(IEnumerable<CheckPoint> points, IReadOnlyDictionary<(int, int?), bool> latest) =>
        points.Where(p => p.Required && !latest.ContainsKey(Key(p))).Select(p => p.Label).ToList();

    /// <summary>
    /// Lý do một phòng chưa đón khách được (SPEC 3.17-14): mục bắt buộc mở rạp của phòng đó và mục bắt buộc cả rạp ở khu vực an toàn
    /// chưa có kết quả hoặc kết quả mới nhất là không đạt. Danh sách rỗng là phòng sẵn sàng.
    /// </summary>
    public static List<string> RoomBlockers(IEnumerable<CheckPoint> openingPoints, int auditoriumId, IReadOnlyDictionary<(int, int?), bool> latest) =>
        openingPoints.Where(p => p.Required && (p.AuditoriumId == auditoriumId || (p.Scope == ChecklistScope.Cinema && p.Area == ChecklistArea.Safety)))
            .Where(p => !latest.TryGetValue(Key(p), out var ok) || !ok)
            .Select(p => latest.ContainsKey(Key(p)) ? $"{p.Label} (không đạt)" : $"{p.Label} (chưa kiểm)").ToList();

    /// <summary>Mục bắt buộc không đạt ở khu vực khác phòng chiếu và an toàn (chỉ cảnh báo, SPEC 3.17-15).</summary>
    public static List<string> AreaWarnings(IEnumerable<CheckPoint> points, IReadOnlyDictionary<(int, int?), bool> latest) =>
        points.Where(p => p.Required && p.Area is ChecklistArea.Concession or ChecklistArea.BoxOffice or ChecklistArea.Hygiene)
            .Where(p => latest.TryGetValue(Key(p), out var ok) && !ok).Select(p => p.Label).ToList();

    /// <summary>Lỗi theo ô khi lập hoặc sửa mục.</summary>
    public static Dictionary<string, string> ValidateItem(ChecklistItemInput x)
    {
        var e = new Dictionary<string, string>();
        if (!ChecklistKind.All.Contains(x.Kind)) e["Kind"] = "Bạn chọn loại kiểm tra.";
        if (!ChecklistArea.All.Contains(x.Area)) e["Area"] = "Bạn chọn khu vực.";
        if (!ChecklistScope.All.Contains(x.Scope)) e["Scope"] = "Bạn chọn phạm vi.";
        var name = (x.Name ?? string.Empty).Trim();
        if (name.Length is < 5 or > 200) e["Name"] = "Nội dung từ 5 đến 200 ký tự.";
        if (x.MinValue != null && x.MaxValue != null && x.MaxValue < x.MinValue) e["MaxValue"] = "Giá trị lớn nhất phải từ giá trị nhỏ nhất trở lên.";
        if (HasRange(x.MinValue, x.MaxValue) && string.IsNullOrWhiteSpace(x.Unit)) e["Unit"] = "Mục có số đo cần đơn vị, ví dụ °C.";
        if ((x.Unit?.Trim().Length ?? 0) > 20) e["Unit"] = "Đơn vị tối đa 20 ký tự.";
        if (x.SortOrder is < 0 or > 999) e["SortOrder"] = "Thứ tự từ 0 đến 999.";
        return e;
    }
}
