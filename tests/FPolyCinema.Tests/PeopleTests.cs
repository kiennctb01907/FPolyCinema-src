using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Tests;

/// <summary>Nghệ sĩ và diễn viên của phim (SPEC 3.23-13..20) trên DB mẫu.</summary>
[Collection("Database")]
public class PeopleDatabaseTests
{
    private readonly SeededDatabaseFixture _db;

    public PeopleDatabaseTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private UploadService Uploads() =>
        new(new FakeWebEnv(_db.WebRoot), Microsoft.Extensions.Options.Options.Create(new UploadOptions { Path = Path.Combine(_db.WebRoot, "uploads") }));

    private PersonService People() => new(Uploads(), _db.Clock);

    private MovieService Movies() => new(Uploads());

    private static string Unique(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..6];

    private static PersonInput Input(string name, string region = PersonRegion.Vietnam, DateTime? birth = null, bool active = true) =>
        new(name, null, birth, "Huế", PersonGender.Female, region, null, "Tiểu sử thử.", active);

    private static MovieInput MovieWith(string title, IReadOnlyList<CastInput>? cast, string? tagline = null, string? backdrop = null, DateTime? early = null) =>
        new(title, null, new[] { Genre.Drama }, 123, AgeRating.T13, "GP-THU", Array.Empty<string>(), true, new[] { LanguageFormat.Subtitled },
            new DateTime(2026, 12, 11), null, 0, false, null, null, null, true, Array.Empty<RentalRuleInput>(), Array.Empty<KdmInput>(), tagline, backdrop, early, cast);

    [Fact]
    public void Seed_AtLeast20FictionalPeople_BothRegions_BirthdaysThisMonth_CastPerMovie()
    {
        var people = PersonDAL.GetAll();
        Assert.True(people.Count >= 20);
        Assert.Contains(people, p => p.Region == PersonRegion.Vietnam);
        Assert.Contains(people, p => p.Region == PersonRegion.International);
        Assert.True(people.Count(p => PersonRules.BirthdayInMonth(p.BirthDate, _db.Clock.Today)) >= 2);
        Assert.All(people, p => { Assert.StartsWith("/uploads/seed/person-", p.PhotoUrl); Assert.EndsWith(".svg", p.PhotoUrl); });
        Assert.Equal(people.Count, people.Select(p => p.Slug).Distinct().Count());
        // Mỗi phim mẫu khác nhãn C: 1 đạo diễn, 3–6 diễn viên; ít nhất 3 nghệ sĩ đóng từ 2 phim
        var titles = SeedCatalog.Movies.Select(m => m.Title).Concat(DiscoveryCatalog.Upcoming.Select(u => u.Title)).ToHashSet();
        foreach (var m in MovieDAL.GetAll().Where(m => titles.Contains(m.Title) && m.AgeRating != AgeRating.C))
        {
            var cast = MoviePersonDAL.CastOf(m.Id, false);
            Assert.Equal(1, cast.Count(c => c.Role == PersonRole.Director));
            Assert.InRange(cast.Count(c => c.Role == PersonRole.Actor), 3, 6);
        }
        var actorMovies = MoviePersonDAL.GetAll().Where(x => x.Role == PersonRole.Actor).GroupBy(x => x.PersonId).Count(g => g.Select(x => x.MovieId).Distinct().Count() >= 2);
        Assert.True(actorMovies >= 3);
    }

    [Fact]
    public void Person_Save_ValidatesFields_SlugFromAccentlessName_UniqueWithSuffix()
    {
        var service = People();
        var bad = Assert.Throws<BusinessRuleException>(() => service.Save(null, new PersonInput("", null, _db.Clock.Today.AddDays(1), null, "X", "MARS", "http://ngoai.vn/a.png", new string('a', 4001), true)));
        Assert.Equal(ErrorCodes.ValidationFailed, bad.Code);
        var fields = Assert.IsAssignableFrom<IDictionary<string, string>>(bad.Details);
        foreach (var k in new[] { "Name", "BirthDate", "Gender", "Region", "PhotoUrl", "Bio" }) Assert.True(fields.ContainsKey(k), k);

        var name = Unique("Lê Thị Ánh Dương");
        var a = service.Save(null, Input(name));
        var b = service.Save(null, Input(name));
        try
        {
            Assert.Equal(PersonRules.Slugify(name), a.Slug);
            Assert.Equal(a.Slug + "-2", b.Slug);
            Assert.DoesNotContain("đ", a.Slug);
            // Đổi tiểu sử thì slug giữ nguyên để liên kết cũ vẫn mở được
            var again = service.Save(a.Id, Input(name) with { Bio = "Đã sửa" });
            Assert.Equal(a.Slug, again.Slug);
            Assert.Equal("Đã sửa", PersonDAL.GetById(a.Id)!.Bio);
        }
        finally
        {
            service.Delete(a.Id);
            service.Delete(b.Id);
        }
        Assert.Null(PersonDAL.GetById(a.Id));
    }

    [Fact]
    public void Person_Delete_BlockedWhenAttachedToMovie_SuggestsDeactivate()
    {
        var service = People();
        var director = PersonDAL.GetAll().First(p => MoviePersonDAL.CountByPerson(p.Id) > 0);
        var d = service.CheckDelete(director.Id);
        Assert.False(d.Allowed);
        Assert.True(d.CanDeactivate);
        var ex = Assert.Throws<BusinessRuleException>(() => service.Delete(director.Id));
        Assert.Equal(ErrorCodes.DeleteBlocked, ex.Code);
        Assert.NotNull(PersonDAL.GetById(director.Id));
        // Ngưng hoạt động thì trang khách trả 404, bật lại thì mở được
        service.SetActive(director.Id, false);
        try { Assert.Null(service.ActiveBySlug(director.Slug)); }
        finally { service.SetActive(director.Id, true); }
        Assert.NotNull(service.ActiveBySlug(director.Slug));
    }

    [Fact]
    public void AdminList_Paged_TwentyPerPage_PageClampedToLast()
    {
        var service = People();
        var total = service.Search(null, null, null, null).Count;
        Assert.True(total > Paging.DefaultPageSize);   // dữ liệu mẫu có hơn 20 nghệ sĩ
        var first = service.SearchPage(null, null, null, 1);
        Assert.Equal(Paging.DefaultPageSize, first.Items.Count);
        Assert.Equal(total, first.Total);
        Assert.Equal(2, first.PageCount);
        var last = service.SearchPage(null, null, null, 99);   // trang vượt quá thì về trang cuối
        Assert.Equal(2, last.Page);
        Assert.Equal(total - Paging.DefaultPageSize, last.Items.Count);
        Assert.Empty(first.Items.Select(r => r.Person.Id).Intersect(last.Items.Select(r => r.Person.Id)));
    }

    [Fact]
    public void People_Search_ByRegionRoleAccentlessName_AndBirthdaysThisMonth()
    {
        var service = People();
        var all = service.Search(null, null, true, null);
        Assert.All(all, r => Assert.True(r.Person.Active));
        var intl = service.Search(PersonRegion.International, null, true, null);
        Assert.NotEmpty(intl);
        Assert.All(intl, r => Assert.Equal(PersonRegion.International, r.Person.Region));
        var directors = service.Search(null, PersonRole.Director, true, null);
        Assert.NotEmpty(directors);
        Assert.All(directors, r => Assert.True(r.IsDirector));
        Assert.All(service.Search(null, PersonRole.Actor, true, null), r => Assert.True(r.IsActor));
        // Gõ không dấu vẫn tìm được tên có dấu
        var someone = all.First(r => r.Person.Name.ToLowerInvariant() != NlpParser.Normalize(r.Person.Name));
        var found = service.Search(null, null, true, NlpParser.Normalize(someone.Person.Name));
        Assert.Contains(found, r => r.Person.Id == someone.Person.Id);

        var today = _db.Clock.Today;
        var birthdays = service.BirthdaysThisMonth();
        Assert.True(birthdays.Count >= 2);
        Assert.All(birthdays, b => Assert.Equal(today.Month, b.BirthDate.Month));
        Assert.Equal(birthdays.OrderBy(b => b.BirthDate.Day).Select(b => b.Person.Id), birthdays.Select(b => b.Person.Id));
        Assert.All(birthdays, b => Assert.Equal(today.Year - b.BirthDate.Year, b.TurningAge));
    }

    [Fact]
    public void PersonPage_FilmsActiveAndNotC_NewestFirst_MissingOrInactiveIsNull()
    {
        var service = People();
        Assert.Null(service.ActiveBySlug("khong-co-nghe-si-nay"));
        Assert.Null(service.ActiveBySlug(null));
        var withFilms = PersonDAL.GetAll().First(p => p.Active && PersonDAL.Films(p.Id).Count >= 2);
        var films = PersonDAL.Films(withFilms.Id);
        Assert.Equal(films.OrderByDescending(f => f.ReleaseDate).Select(f => f.MovieId), films.Select(f => f.MovieId));
        var movies = MovieDAL.GetAll().ToDictionary(m => m.Id);
        Assert.All(films, f => { Assert.True(movies[f.MovieId].Active); Assert.NotEqual(AgeRating.C, f.AgeRating); });
        // Phim ngưng hoạt động thì không còn trong danh sách
        var m = movies[films[0].MovieId];
        m.Active = false;
        MovieDAL.Update(m);
        try { Assert.DoesNotContain(PersonDAL.Films(withFilms.Id), f => f.MovieId == m.Id); }
        finally { m.Active = true; MovieDAL.Update(m); }
    }

    [Fact]
    public void Movie_SaveCast_SameTransaction_DirectorsFirst_InactiveHiddenOnDetail()
    {
        var people = PersonDAL.GetAll().Where(p => p.Active).Take(4).ToList();
        var cast = new List<CastInput>
        {
            new(people[1].Id, PersonRole.Actor, "  Bà Tư  "),
            new(people[0].Id, PersonRole.Director, "bị bỏ vì là đạo diễn"),
            new(people[2].Id, PersonRole.Actor, null),
        };
        var service = Movies();
        var m = service.Save(null, MovieWith(Unique("Phim có diễn viên"), cast, "Một câu giới thiệu", "/uploads/seed/backdrop-01.svg", new DateTime(2026, 12, 9)), Array.Empty<int>(), _db.Clock.Now);
        try
        {
            var saved = MovieDAL.GetById(m.Id)!;
            Assert.Equal("Một câu giới thiệu", saved.Tagline);
            Assert.Equal("/uploads/seed/backdrop-01.svg", saved.BackdropUrl);
            Assert.Equal(new DateTime(2026, 12, 9), saved.EarlyShowDate);
            var rows = MoviePersonDAL.CastOf(m.Id, false);
            Assert.Equal(new[] { people[0].Id, people[1].Id, people[2].Id }, rows.Select(r => r.PersonId));
            Assert.Null(rows[0].CharacterName);
            Assert.Equal("Bà Tư", rows[1].CharacterName);
            Assert.Equal(new[] { 1, 1, 2 }, rows.Select(r => r.DisplayOrder));

            // Đổi thứ tự diễn viên: lưu lại toàn bộ danh sách
            service.Save(m.Id, MovieWith(saved.Title, new List<CastInput> { cast[2], cast[0] }), Array.Empty<int>(), _db.Clock.Now);
            Assert.Equal(new[] { people[2].Id, people[1].Id }, MoviePersonDAL.CastOf(m.Id, false).Select(r => r.PersonId));

            // Nghệ sĩ ngưng hoạt động không hiện ở trang phim nhưng vẫn giữ trong form
            var p2 = PersonDAL.GetById(people[2].Id)!;
            p2.Active = false;
            PersonDAL.Update(p2);
            try
            {
                Assert.DoesNotContain(MoviePersonDAL.CastOf(m.Id, true), r => r.PersonId == p2.Id);
                Assert.Contains(MoviePersonDAL.CastOf(m.Id, false), r => r.PersonId == p2.Id);
                // Người đã gắn sẵn vẫn lưu lại được; người ngưng chưa gắn thì bị từ chối
                service.Save(m.Id, MovieWith(saved.Title, new List<CastInput> { cast[2] }), Array.Empty<int>(), _db.Clock.Now);
            }
            finally { p2.Active = true; PersonDAL.Update(p2); }

            // Cast = null thì giữ nguyên danh sách
            service.Save(m.Id, MovieWith(saved.Title, null), Array.Empty<int>(), _db.Clock.Now);
            Assert.Single(MoviePersonDAL.CastOf(m.Id, false));
        }
        finally
        {
            MoviePersonDAL.DeleteByMovie(m.Id);
            MovieDAL.Delete(m.Id);
        }
    }

    [Fact]
    public void Movie_SaveCast_Limits_Duplicates_TaglineBackdropEarlyDate_AreValidationFailed()
    {
        var service = Movies();
        var people = PersonDAL.GetAll().Where(p => p.Active).Take(4).ToList();
        var fourDirectors = people.Select(p => new CastInput(p.Id, PersonRole.Director, null)).ToList();
        var ex = Assert.Throws<BusinessRuleException>(() => service.Save(null, MovieWith(Unique("Quá nhiều đạo diễn"), fourDirectors), Array.Empty<int>(), _db.Clock.Now));
        Assert.Equal(ErrorCodes.ValidationFailed, ex.Code);
        Assert.Contains("3 đạo diễn", Assert.IsAssignableFrom<IDictionary<string, string>>(ex.Details)["Cast"]);

        var dup = new List<CastInput> { new(people[0].Id, PersonRole.Actor, null), new(people[0].Id, PersonRole.Actor, "Khác") };
        ex = Assert.Throws<BusinessRuleException>(() => service.Save(null, MovieWith(Unique("Trùng diễn viên"), dup), Array.Empty<int>(), _db.Clock.Now));
        Assert.True(Assert.IsAssignableFrom<IDictionary<string, string>>(ex.Details).ContainsKey("Cast"));

        var bad = new List<CastInput> { new(people[0].Id, "PRODUCER", null), new(people[1].Id, PersonRole.Actor, new string('x', 101)), new(999_999, PersonRole.Actor, null) };
        ex = Assert.Throws<BusinessRuleException>(() => service.Save(null, MovieWith(Unique("Sai vai"), bad, new string('t', 151), "http://ngoai.vn/a.png", new DateTime(2026, 12, 11)), Array.Empty<int>(), _db.Clock.Now));
        var f = Assert.IsAssignableFrom<IDictionary<string, string>>(ex.Details);
        foreach (var k in new[] { "Cast[0].Role", "Cast[1].CharacterName", "Cast", "Tagline", "BackdropUrl", "EarlyShowDate" }) Assert.True(f.ContainsKey(k), k);
        // 20 diễn viên là tối đa (giới hạn đơn vị kiểm ở PersonRules)
        Assert.Null(PersonRules.CastLimitError(3, 20));
        Assert.NotNull(PersonRules.CastLimitError(0, 21));
    }

    [Fact]
    public void Upload_PersonPhotoAndBackdrop_CountAsInUse()
    {
        var photo = PersonDAL.GetAll().First().PhotoUrl!;
        Assert.True(PersonDAL.CountByPhoto(photo) > 0);
        var backdrop = MovieDAL.GetAll().First(m => m.BackdropUrl != null).BackdropUrl!;
        Assert.True(MovieDAL.CountByPoster(backdrop) > 0);
    }
}
