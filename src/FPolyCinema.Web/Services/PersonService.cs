using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Dữ liệu nhập của form nghệ sĩ (A25).</summary>
public sealed record PersonInput(string? Name, string? RealName, DateTime? BirthDate, string? Hometown, string? Gender, string? Region, string? PhotoUrl, string? Bio, bool Active);

/// <summary>Một mục trong khối "Sinh nhật tháng này" (SPEC 3.23-17): ngày sinh, tuổi sẽ tròn năm nay.</summary>
public sealed record BirthdayItem(Person Person, DateTime BirthDate, int TurningAge);

/// <summary>
/// Nghệ sĩ (SPEC 3.23-13..18): quản lý ở A25 (thêm, sửa, ngưng, xóa bị chặn khi đã gắn với phim), trang danh sách C13 và trang một nghệ sĩ.
/// </summary>
public class PersonService
{
    private readonly UploadService _uploads;
    private readonly IClock _clock;

    public PersonService(UploadService uploads, IClock clock)
    {
        _uploads = uploads;
        _clock = clock;
    }

    public Person Get(int id) => PersonDAL.GetById(id) ?? throw CategoryService.NotFound("Không tìm thấy nghệ sĩ.");

    /// <summary>
    /// Danh sách có lọc khu vực, vai trò (đã từng làm đạo diễn hay diễn viên), trạng thái và tên không dấu (SPEC 3.23-14, 3.23-17).
    /// </summary>
    public PagedResult<PersonRow> SearchPage(string? region, bool? active, string? query, int page)
    {
        var all = Search(region, null, active, query);
        var size = Paging.DefaultPageSize;
        var count = Paging.PageCount(all.Count, size);
        page = Math.Min(Paging.ClampPage(page), count);
        return new PagedResult<PersonRow>(all.Skip(Paging.Offset(page, size)).Take(size).ToList(), page, size, all.Count);
    }

    /// <summary>Danh sách đầy đủ theo bộ lọc (trang /people của khách và trang quản lý).</summary>
    public List<PersonRow> Search(string? region, string? role, bool? active, string? query)
    {
        var q = MovieSearchRules.CleanQuery(query);
        region = PersonRegion.IsValid(region) ? region : null;
        return PersonDAL.WithStats(region, active)
            .Where(r => role == null || (role == PersonRole.Director && r.IsDirector) || (role == PersonRole.Actor && r.IsActor))
            .Where(r => MovieSearchRules.Matches(r.Person.Name + " " + r.Person.RealName, q))
            .ToList();
    }

    /// <summary>Nghệ sĩ đang hoạt động có ngày sinh trong tháng hiện tại (giờ Việt Nam), theo ngày (SPEC 3.23-17).</summary>
    public List<BirthdayItem> BirthdaysThisMonth()
    {
        var today = _clock.Today;
        return PersonDAL.WithStats(null, true).Select(r => r.Person)
            .Where(p => PersonRules.BirthdayInMonth(p.BirthDate, today))
            .OrderBy(p => p.BirthDate!.Value.Day).ThenBy(p => p.Name)
            .Select(p => new BirthdayItem(p, p.BirthDate!.Value, PersonRules.AgeThisYear(p.BirthDate.Value, today))).ToList();
    }

    /// <summary>Nghệ sĩ đang hoạt động theo slug; không có hoặc đã ngưng thì null (trang trả 404, SPEC 3.23-18).</summary>
    public Person? ActiveBySlug(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug) || slug.Length > 120) return null;
        var p = PersonDAL.GetBySlug(slug.Trim().ToLowerInvariant());
        return p is { Active: true } ? p : null;
    }

    /// <summary>Gợi ý nghệ sĩ đang hoạt động cho ô tìm ở form phim (SPEC 3.23-15): tối đa 8 người.</summary>
    public List<Person> Suggest(string? query)
    {
        var q = MovieSearchRules.CleanQuery(query);
        if (q == null) return new();
        return PersonDAL.Active().Where(p => MovieSearchRules.Matches(p.Name + " " + p.RealName, q)).Take(8).ToList();
    }

    /// <summary>Lưu nghệ sĩ: kiểm độ dài, khu vực, giới tính, ngày sinh không ở tương lai, ảnh phải là ảnh đã tải lên; slug sinh từ tên bỏ dấu, trùng thì thêm số.</summary>
    public Person Save(int? id, PersonInput input)
    {
        var now = _clock.Now;
        var errors = new Dictionary<string, string>();
        var name = (input.Name ?? string.Empty).Trim();
        if (name.Length == 0) errors["Name"] = "Bạn chưa nhập tên nghệ sĩ.";
        else if (name.Length > PersonRules.NameMaxLength) errors["Name"] = $"Tên tối đa {PersonRules.NameMaxLength} ký tự.";
        var realName = Clean(input.RealName);
        if (realName?.Length > PersonRules.RealNameMaxLength) errors["RealName"] = $"Tên thật tối đa {PersonRules.RealNameMaxLength} ký tự.";
        var hometown = Clean(input.Hometown);
        if (hometown?.Length > PersonRules.HometownMaxLength) errors["Hometown"] = $"Quê quán tối đa {PersonRules.HometownMaxLength} ký tự.";
        var bio = Clean(input.Bio);
        if (bio?.Length > PersonRules.BioMaxLength) errors["Bio"] = $"Tiểu sử tối đa {PersonRules.BioMaxLength} ký tự.";
        if (!PersonRegion.IsValid(input.Region)) errors["Region"] = "Bạn chọn khu vực của nghệ sĩ.";
        var gender = Clean(input.Gender);
        if (gender != null && !PersonGender.IsValid(gender)) errors["Gender"] = "Giới tính không hợp lệ.";
        if (input.BirthDate is DateTime b && b.Date > now.Date) errors["BirthDate"] = "Ngày sinh không được ở tương lai.";
        else if (input.BirthDate is DateTime b2 && b2.Year < 1900) errors["BirthDate"] = "Ngày sinh không hợp lệ.";
        var photo = Clean(input.PhotoUrl);
        if (photo != null && !UploadService.IsUploadPath(photo)) errors["PhotoUrl"] = "Ảnh không hợp lệ. Bạn tải ảnh lên lại.";
        if (errors.Count > 0) throw FieldErrors.Of(errors);

        string? oldPhoto = null;
        var saved = DBUtil.InTransaction((conn, tx) =>
        {
            Person p;
            if (id is null) p = new Person { CreatedAt = now };
            else
            {
                p = PersonDAL.GetById(id.Value, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy nghệ sĩ.");
                oldPhoto = p.PhotoUrl;
            }
            // Slug giữ nguyên khi tên không đổi để liên kết cũ vẫn mở được
            if (id is null || p.Name != name)
            {
                var baseSlug = PersonRules.Slugify(name);
                var slug = baseSlug;
                for (int n = 2; PersonDAL.SlugExists(slug, p.Id, conn, tx); n++) slug = baseSlug + "-" + n;
                p.Slug = slug;
            }
            p.Name = name;
            p.RealName = realName;
            p.BirthDate = input.BirthDate?.Date;
            p.Hometown = hometown;
            p.Gender = gender;
            p.Region = input.Region!;
            p.PhotoUrl = photo;
            p.Bio = bio;
            p.Active = input.Active;
            if (id is null) PersonDAL.Insert(p, conn, tx); else PersonDAL.Update(p, conn, tx);
            return p;
        });
        if (oldPhoto != null && oldPhoto != saved.PhotoUrl) _uploads.DeleteIfUnused(oldPhoto);
        return saved;
    }

    public DeleteDecision CheckDelete(int id)
    {
        var p = Get(id);
        return DeleteRules.Person(MoviePersonDAL.CountByPerson(id), p.Active);
    }

    /// <summary>Xóa nghệ sĩ chưa gắn với phim nào; đã gắn thì DELETE_BLOCKED kèm gợi ý ngưng hoạt động (SPEC 3.23-14).</summary>
    public void Delete(int id)
    {
        var photo = DBUtil.InTransaction((conn, tx) =>
        {
            var p = PersonDAL.GetById(id, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy nghệ sĩ.");
            var d = DeleteRules.Person(MoviePersonDAL.CountByPerson(id, conn, tx), p.Active);
            if (!d.Allowed) throw CategoryService.Blocked(d);
            PersonDAL.Delete(id, conn, tx);
            return p.PhotoUrl;
        });
        if (photo != null) _uploads.DeleteIfUnused(photo);
    }

    public void SetActive(int id, bool active)
    {
        var p = Get(id);
        p.Active = active;
        PersonDAL.Update(p);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
