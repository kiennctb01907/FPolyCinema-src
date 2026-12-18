namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng MovieGenres: thể loại phim (SPEC 3.15-14). Movies.Genres lưu danh sách Code cách nhau dấu phẩy.</summary>
public class MovieGenre
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool Active { get; set; } = true;
}
