namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng Cities: tâm tỉnh/thành có rạp, dùng để sắp rạp khi khách chưa cho dùng vị trí (SPEC 3.23-01).</summary>
public class City
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public int DisplayOrder { get; set; }
}
