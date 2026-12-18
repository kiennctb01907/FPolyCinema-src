using System.Net;
using System.Text.RegularExpressions;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của thể loại phim (SPEC 3.14-07, 3.15-14..16).</summary>
public class GenreRulesTests
{
    [Fact]
    public void Validate_NameRequired_LengthLimits()
    {
        Assert.Empty(GenreRules.Validate("Cổ trang", null));
        Assert.Contains("Name", GenreRules.Validate("", null).Keys);
        Assert.Empty(GenreRules.Validate(new string('a', 100), new string('b', 300)));
        Assert.Contains("Name", GenreRules.Validate(new string('a', 101), null).Keys);
        Assert.Contains("Description", GenreRules.Validate("Cổ trang", new string('b', 301)).Keys);
    }

    [Fact]
    public void NewCode_RemovesAccents_LimitsLength_AvoidsDuplicates()
    {
        Assert.Equal("CO_TRANG", GenreRules.NewCode("Cổ trang", Array.Empty<string>()));
        Assert.Equal("DA_SU_2", GenreRules.NewCode("Dã sử", new[] { "DA_SU" }));
        Assert.Equal("DA_SU_3", GenreRules.NewCode("Đa sự", new[] { "da_su", "DA_SU_2" }));
        Assert.Equal("GENRE", GenreRules.NewCode("???", Array.Empty<string>()));
        Assert.DoesNotContain(",", GenreRules.NewCode("Nhạc kịch, ca nhạc", Array.Empty<string>()));
        var first = GenreRules.NewCode(new string('a', 100), Array.Empty<string>());
        Assert.Equal(GenreRules.CodeMax, first.Length);
        var second = GenreRules.NewCode(new string('a', 100), new[] { first });
        Assert.Equal(GenreRules.CodeMax, second.Length);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Selectable_InactiveOnlyWhenMovieAlreadyHasIt()
    {
        Assert.True(GenreRules.Selectable("A", true, Array.Empty<string>()));
        Assert.False(GenreRules.Selectable("A", false, new[] { "AB" }));
        Assert.True(GenreRules.Selectable("A", false, new[] { "A" }));
    }

    [Fact]
    public void DeleteRule_OnlyWhenNoMovies()
    {
        Assert.True(DeleteRules.Genre(0, true).Allowed);
        var blocked = DeleteRules.Genre(3, true);
        Assert.False(blocked.Allowed);
        Assert.True(blocked.CanDeactivate);
        Assert.Contains("3 phim", blocked.Reason);
        Assert.False(DeleteRules.Genre(3, false).CanDeactivate);
    }
}

/// <summary>Thể loại phim trên CSDL thật: 11 thể loại gốc, CRUD, gắn với phim, chặn xóa.</summary>
[Collection("Database")]
public class GenreDatabaseTests
{
    private readonly SeededDatabaseFixture _db;
    private readonly MovieGenreService _genres = new();

    public GenreDatabaseTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
        MovieGenreLabels.Invalidate();
    }

    private static string Unique(string prefix) => prefix + " " + Guid.NewGuid().ToString("N")[..6];

    private static MovieInput Movie(string title, params string[] genres) => new(title, null, genres, 100, AgeRating.P, null, Array.Empty<string>(), false,
        new[] { LanguageFormat.Subtitled }, new DateTime(2026, 12, 1), null, 0, false, null, null, null, true, Array.Empty<RentalRuleInput>(), Array.Empty<KdmInput>());

    private MovieService Movies() =>
        new(new UploadService(new FakeWebEnv(_db.WebRoot), Microsoft.Extensions.Options.Options.Create(new UploadOptions { Path = Path.Combine(_db.WebRoot, "uploads") })));

    [Fact]
    public void Script_LoadsAllBaseGenres_WithSameNamesAsStatusDisplay()
    {
        var all = MovieGenreDAL.GetAll().ToDictionary(g => g.Code, g => g.Name);
        foreach (var code in Genre.All) Assert.Equal(StatusDisplay.Of(StatusDisplay.Genres, code).Label, all[code]);
        var used = MovieDAL.GetAll().SelectMany(m => CsvList.Split(m.Genres)).Distinct();
        Assert.All(used, code => Assert.True(all.ContainsKey(code), code));
    }

    [Fact]
    public void Crud_CodeStaysWhenRenamed_LabelUpdates_DuplicateNameRejected()
    {
        var name = Unique("Cổ trang");
        var g = _genres.Save(null, "  " + name + " ", "  ", true);
        try
        {
            Assert.Equal((name, (string?)null), (g.Name, g.Description));
            Assert.Equal(name, MovieGenreLabels.Of(g.Code));
            var dup = Assert.Throws<BusinessRuleException>(() => _genres.Save(null, name, null, true));
            Assert.Contains("Name", ((IDictionary<string, string>)dup.Details!).Keys);

            var renamed = Unique("Dã sử");
            _genres.Save(g.Id, renamed, "Mô tả mới", true);
            var saved = _genres.Get(g.Id);
            Assert.Equal((g.Code, renamed, "Mô tả mới"), (saved.Code, saved.Name, saved.Description));
            Assert.Equal(renamed, MovieGenreLabels.Of(g.Code));
            Assert.Single(_genres.Search(renamed, true, 1, 20).Items);
            _genres.SetActive(g.Id, false);
            Assert.Empty(_genres.Search(renamed, true, 1, 20).Items);
        }
        finally { _genres.Delete(g.Id); }
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<BusinessRuleException>(() => _genres.Get(g.Id)).Code);
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<BusinessRuleException>(() => _genres.SetActive(g.Id, true)).Code);
    }

    [Fact]
    public void Movie_UsesGenreTable_InactiveKept_FilterMatchesWholeCode_DeleteBlocked()
    {
        var movies = Movies();
        var now = new DateTime(2026, 11, 29, 10, 0, 0);
        var name = Unique("Thể loại thử");
        var g = _genres.Save(null, name, null, true);
        var longer = _genres.Save(null, name + " dài", null, true); // mã của g là phần đầu của mã này
        Assert.StartsWith(g.Code, longer.Code);
        int? a = null, b = null;
        try
        {
            a = movies.Save(null, Movie("Phim thử thể loại A", g.Code, Genre.Drama), Array.Empty<int>(), now).Id;
            Assert.Equal(1, movies.Search(null, null, null, 1, 20, g.Code).Total);
            Assert.Equal(0, movies.Search(null, null, null, 1, 20, longer.Code).Total);
            b = movies.Save(null, Movie("Phim thử thể loại B", longer.Code), Array.Empty<int>(), now).Id;
            Assert.Equal(1, MovieGenreDAL.CountMovies(g.Code));
            Assert.Equal(1, _genres.Search(name + " dài", null, 1, 20).Items.Single().MovieCount);

            Assert.False(_genres.CheckDelete(g.Id).Allowed);
            Assert.Equal(ErrorCodes.DeleteBlocked, Assert.Throws<BusinessRuleException>(() => _genres.Delete(g.Id)).Code);
            Assert.NotNull(MovieGenreDAL.GetById(g.Id));

            // Thể loại đã ngưng: phim đang gắn vẫn giữ và lưu được, phim khác không chọn mới được
            _genres.SetActive(g.Id, false);
            Assert.Contains(_genres.Options(movies.GenreCodes(a)), x => x.Code == g.Code);
            Assert.DoesNotContain(_genres.Options(movies.GenreCodes(b)), x => x.Code == g.Code);
            movies.Save(a, Movie("Phim thử thể loại A2", g.Code), Array.Empty<int>(), now);
            var bad = Assert.Throws<BusinessRuleException>(() => movies.Save(b, Movie("Phim thử thể loại B", g.Code), Array.Empty<int>(), now));
            Assert.Contains("Genres", ((IDictionary<string, string>)bad.Details!).Keys);
            Assert.Equal(longer.Code, movies.Get(b.Value).Genres);
            Assert.Throws<BusinessRuleException>(() => movies.Save(null, Movie("Phim thử", "KHONG_CO_MA_NAY"), Array.Empty<int>(), now));
        }
        finally
        {
            if (a != null) movies.Delete(a.Value);
            if (b != null) movies.Delete(b.Value);
            _genres.Delete(g.Id);
            _genres.Delete(longer.Id);
        }
        Assert.Empty(movies.GenreCodes(a));
    }
}

/// <summary>Trang thể loại phim qua HTTP: phân quyền, form, thêm, sửa, xóa.</summary>
[Collection("Database")]
public class GenreWebTests
{
    private readonly SeededDatabaseFixture _db;

    public GenreWebTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
        MovieGenreLabels.Invalidate();
    }

    private static HttpClient Client(WebAppFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    private static async Task<string> Html(HttpClient c, string url)
    {
        var res = await c.GetAsync(url);
        Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url} trả {(int)res.StatusCode}");
        return WebUtility.HtmlDecode(await res.Content.ReadAsStringAsync());
    }

    private static string Token(string html) => Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    [Fact]
    public async Task Staff_ViewOnly_Customer_And_Guest_Denied()
    {
        using var f = new WebAppFactory(_db.ConnectionString, tools: true);
        var id = MovieGenreDAL.GetAll().First(g => g.Code == Genre.Action).Id;
        foreach (var role in new[] { "cashier", "gate", "shift" })
        {
            var staff = Client(f);
            await staff.GetAsync($"/demo/switch-role?role={role}&returnUrl=%2Fme");
            Assert.DoesNotContain("Thêm thể loại", await Html(staff, "/admin/genres"));
            Assert.Contains("Các phim thuộc thể loại", await Html(staff, $"/admin/genres/{id}"));
            foreach (var url in new[] { "/admin/genres/create", $"/admin/genres/{id}/edit", $"/admin/genres/{id}/delete-check" })
                Assert.NotEqual(HttpStatusCode.OK, (await staff.GetAsync(url)).StatusCode);
            var token = Token(await Html(staff, "/me"));
            var post = new HttpRequestMessage(HttpMethod.Post, $"/admin/genres/{id}/delete");
            post.Headers.Add("RequestVerificationToken", token);
            post.Headers.Add("X-Requested-With", "XMLHttpRequest");
            Assert.Equal(HttpStatusCode.Forbidden, (await staff.SendAsync(post)).StatusCode);
        }
        var customer = Client(f);
        await customer.GetAsync("/demo/switch-role?role=khach&returnUrl=%2F");
        Assert.NotEqual(HttpStatusCode.OK, (await customer.GetAsync("/admin/genres")).StatusCode);
        var guest = await Client(f).GetAsync("/admin/genres");
        Assert.Contains("/Login/Login", guest.Headers.Location!.ToString());
        Assert.NotNull(MovieGenreDAL.GetById(id));
    }

    [Fact]
    public async Task Manager_CreateEditDelete_FromForms_MovieFormAndFilterShowGenre()
    {
        using var f = new WebAppFactory(_db.ConnectionString, tools: true);
        var mgr = Client(f);
        await mgr.GetAsync("/demo/switch-role?role=manager&returnUrl=%2Fme");
        var form = await Html(mgr, "/admin/genres/create");
        var token = Token(form);
        Assert.NotEmpty(token);
        var empty = await mgr.PostAsync("/admin/genres/create", new FormUrlEncodedContent(new Dictionary<string, string> { ["__RequestVerificationToken"] = token, ["Name"] = "" }));
        Assert.Contains("Bạn chưa nhập tên thể loại.", WebUtility.HtmlDecode(await empty.Content.ReadAsStringAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, (await mgr.PostAsync("/admin/genres/create", new FormUrlEncodedContent(new Dictionary<string, string> { ["Name"] = "Thiếu token" }))).StatusCode);

        var name = "Võ thuật " + Guid.NewGuid().ToString("N")[..6];
        var created = await mgr.PostAsync("/admin/genres/create", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["__RequestVerificationToken"] = token, ["Name"] = name, ["Description"] = "Phim võ", ["Active"] = "true" }));
        Assert.Equal("/admin/genres", created.Headers.Location!.ToString());
        var g = MovieGenreDAL.GetAll().Single(x => x.Name == name);
        try
        {
            Assert.Contains(name, await Html(mgr, "/admin/genres?q=" + Uri.EscapeDataString(name)));
            Assert.Contains($"value=\"{g.Code}\"", await Html(mgr, "/admin/movies/create"));
            Assert.Contains("Không có phim nào phù hợp", await Html(mgr, "/admin/movies?genre=" + g.Code));
            Assert.Contains(g.Code, await Html(mgr, $"/admin/genres/{g.Id}/edit"));

            // Gửi kèm mã khác cũng không đổi được mã
            await mgr.PostAsync($"/admin/genres/{g.Id}/edit", new FormUrlEncodedContent(new Dictionary<string, string>
            { ["__RequestVerificationToken"] = token, ["Name"] = name + " mới", ["Code"] = "MA_KHAC", ["Active"] = "true" }));
            Assert.Equal((g.Code, name + " mới"), (MovieGenreDAL.GetById(g.Id)!.Code, MovieGenreDAL.GetById(g.Id)!.Name));

            var del = new HttpRequestMessage(HttpMethod.Post, $"/admin/genres/{g.Id}/delete");
            del.Headers.Add("RequestVerificationToken", token);
            del.Headers.Add("X-Requested-With", "XMLHttpRequest");
            Assert.Equal(HttpStatusCode.OK, (await mgr.SendAsync(del)).StatusCode);
            Assert.Null(MovieGenreDAL.GetById(g.Id));
        }
        finally { MovieGenreDAL.Delete(g.Id); }
        Assert.Equal(HttpStatusCode.NotFound, (await mgr.GetAsync($"/admin/genres/{g.Id}")).StatusCode);
    }
}
