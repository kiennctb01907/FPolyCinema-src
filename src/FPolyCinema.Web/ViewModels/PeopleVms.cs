using System.ComponentModel.DataAnnotations;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

/// <summary>Trang danh sách nghệ sĩ C13 (SPEC 3.23-17, UI C13-02).</summary>
public class PeopleVm
{
    public string? Region { get; set; }
    public string? Role { get; set; }
    public string? Q { get; set; }
    public List<PersonRow> People { get; set; } = new();
    public List<BirthdayItem> Birthdays { get; set; } = new();
    public DateTime Today { get; set; }
    public bool HasFilter => Region != null || Role != null || Q != null;
}

/// <summary>Trang một nghệ sĩ C13 (SPEC 3.23-18, UI C13-03).</summary>
public class PersonPageVm
{
    public Person Person { get; set; } = new();
    public List<string> Roles { get; set; } = new();
    public int? Age { get; set; }
    /// <summary>Phim tham gia, mỗi phim một dòng (vai trò gộp lại), mới trước; kèm điểm và cờ đang có suất mở bán.</summary>
    public List<PersonFilmVm> Films { get; set; } = new();
}

/// <summary>Một phim ở trang nghệ sĩ: tên, năm, thể loại, vai ("Vai: …" hoặc "Đạo diễn"), điểm, nút "Đặt vé" khi đang bán.</summary>
public sealed record PersonFilmVm(int MovieId, string Title, string? PosterUrl, int Year, string Genres, string AgeRating, string RoleText, string? Score, bool OnSale);

/// <summary>Danh sách A25 (SPEC 3.23-14, UI A25-01).</summary>
public class PersonListVm
{
    public string? Q { get; set; }
    public string? Region { get; set; }
    public string? Status { get; set; }
    /// <summary>Trang hiện tại của danh sách (mẫu A2-02: 20 dòng mỗi trang).</summary>
    public PagedResult<PersonRow> Result { get; set; } = new(new List<PersonRow>(), 1, Paging.DefaultPageSize, 0);
    public IReadOnlyList<PersonRow> People => Result.Items;
    public bool HasFilter => Q != null || Region != null || Status != null;
}

/// <summary>Form A25 theo mẫu A3: các trường của SPEC 3.23-13, ảnh tải qua FileController.</summary>
public class PersonFormVm
{
    public int? Id { get; set; }

    [Display(Name = "Tên thường dùng")]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Tên thật")]
    public string? RealName { get; set; }

    [Display(Name = "Ngày sinh")]
    public DateTime? BirthDate { get; set; }

    [Display(Name = "Quê quán")]
    public string? Hometown { get; set; }

    [Display(Name = "Giới tính")]
    public string? Gender { get; set; }

    [Display(Name = "Khu vực")]
    public string Region { get; set; } = Domain.Constants.PersonRegion.Vietnam;

    public string? PhotoUrl { get; set; }

    [Display(Name = "Tiểu sử")]
    public string? Bio { get; set; }

    public bool Active { get; set; } = true;

    /// <summary>Đường dẫn trang khách của nghệ sĩ (khi sửa).</summary>
    public string? Slug { get; set; }
}
