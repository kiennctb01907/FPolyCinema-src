namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng Cinemas: rạp.</summary>
public class Cinema
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public bool Active { get; set; } = true;

    /// <summary>Vùng lương tối thiểu nơi đặt rạp (SPEC 3.18-04).</summary>
    public string WageRegion { get; set; } = Domain.Constants.WageRegion.I;

    /// <summary>Tỉnh/thành, đúng tên ở bảng Cities (SPEC 3.23-01).</summary>
    public string? City { get; set; }
    public string? District { get; set; }
    /// <summary>Vĩ độ và kinh độ; cùng có hoặc cùng null (CK_Cinemas_Coordinates).</summary>
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public string? ImageUrl { get; set; }

    /// <summary>Cho nhân viên chấm công trên điện thoại đã duyệt (SPEC 3.25-01).</summary>
    public bool MobilePunchEnabled { get; set; }

    public bool HasCoordinates => Latitude.HasValue && Longitude.HasValue;
}
