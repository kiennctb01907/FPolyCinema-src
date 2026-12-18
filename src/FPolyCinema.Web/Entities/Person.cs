namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng People: nghệ sĩ (SPEC 3.23-13).</summary>
public class Person
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? RealName { get; set; }
    public string Slug { get; set; } = string.Empty;
    public DateTime? BirthDate { get; set; }
    public string? Hometown { get; set; }
    /// <summary>MALE, FEMALE, OTHER (CONTRACTS C3-62).</summary>
    public string? Gender { get; set; }
    /// <summary>VIETNAM hoặc INTERNATIONAL (CONTRACTS C3-57).</summary>
    public string Region { get; set; } = Domain.Constants.PersonRegion.Vietnam;
    public string? PhotoUrl { get; set; }
    public string? Bio { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}
