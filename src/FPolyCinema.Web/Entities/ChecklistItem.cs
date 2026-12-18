namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng ChecklistItems: một mục trong danh mục kiểm tra mở hoặc đóng rạp (SPEC 3.17-12).</summary>
public class ChecklistItem
{
    public int Id { get; set; }
    public int CinemaId { get; set; }
    public string Kind { get; set; } = string.Empty;
    public string Area { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Scope { get; set; } = string.Empty;
    public bool Required { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    public string? Unit { get; set; }
    public int SortOrder { get; set; }
    public bool Active { get; set; }
}
