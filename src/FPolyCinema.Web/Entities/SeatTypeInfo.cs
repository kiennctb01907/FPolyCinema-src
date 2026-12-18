namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng SeatTypeInfos: ảnh và mô tả một loại ghế cho khách (SPEC 3.23-32).</summary>
public class SeatTypeInfo
{
    public string SeatType { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? ImageUrl { get; set; }
}
