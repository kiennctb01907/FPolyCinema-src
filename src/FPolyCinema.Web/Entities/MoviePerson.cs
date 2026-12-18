namespace FPolyCinema.Web.Entities;

/// <summary>Một dòng của bảng MoviePeople: nghệ sĩ tham gia một phim với một vai trò (SPEC 3.23-13).</summary>
public class MoviePerson
{
    public int Id { get; set; }
    public int MovieId { get; set; }
    public int PersonId { get; set; }
    /// <summary>DIRECTOR hoặc ACTOR (CONTRACTS C3-58).</summary>
    public string Role { get; set; } = Domain.Constants.PersonRole.Actor;
    /// <summary>Tên nhân vật, chỉ cho ACTOR.</summary>
    public string? CharacterName { get; set; }
    public int DisplayOrder { get; set; }
}
