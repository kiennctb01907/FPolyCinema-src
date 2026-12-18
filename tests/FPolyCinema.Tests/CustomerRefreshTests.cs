using System.Net;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Utils;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FPolyCinema.Tests;

/// <summary>
/// Làm mới giao diện web khách (11/12/2026): nhóm vé theo tháng và thu gọn đơn cũ (UI C5-06), chân dung minh họa không in chữ cái đầu (U7.ART-04).
/// </summary>
public class CustomerRefreshRulesTests
{
    private static CustomerBillRow Bill(int id, DateTime start) =>
        new(id, $"HD{id}", "ONLINE", "FINISH", null, 100_000, start.AddDays(-1), "NONE", "ALL_IN", id, start, start.AddHours(2), "Phim", "P", null, "Phòng 1", "Rạp", 2);

    [Fact]
    public void Account_PastBills_FirstSixOpenByMonth_RestCollapsed()
    {
        var past = Enumerable.Range(0, 9).Select(i => Bill(i + 1, new DateTime(2026, 12, 5).AddDays(-i * 4))).ToList(); // 05/12 → 04/11
        var vm = new AccountVm { Past = past, WatchedBills = new() { [1] = 10, [2] = 11 } };

        Assert.Equal(AccountVm.OpenBills, vm.PastOpen.Sum(g => g.Bills.Count));
        Assert.Equal(past.Count - AccountVm.OpenBills, vm.PastOlder.Sum(g => g.Bills.Count));
        Assert.Equal(new[] { new DateTime(2026, 12, 1), new DateTime(2026, 11, 1) }, vm.PastOpen.Select(g => g.Month));
        Assert.All(vm.PastOpen.Concat(vm.PastOlder), g => Assert.All(g.Bills, b => Assert.Equal(g.Month.Month, b.StartTime!.Value.Month)));
        Assert.Equal((2, 4), vm.WatchedStats);
    }

    [Fact]
    public void Account_FnbOnlyBill_GroupedByCreatedAt()
    {
        var fnb = Bill(1, new DateTime(2026, 12, 1)) with { StartTime = null, CreatedAt = new DateTime(2026, 10, 20) };
        var vm = new AccountVm { Past = new() { fnb } };
        Assert.Equal(new DateTime(2026, 10, 1), Assert.Single(vm.PastOpen).Month);
        Assert.Empty(vm.PastOlder);
    }

    [Fact]
    public void Portrait_IsSilhouette_WithoutInitials()
    {
        var svg = SvgArtGenerator.Portrait("Đàm Khánh Linh");
        Assert.Contains("aria-label=\"Đàm Khánh Linh\"", svg);
        Assert.DoesNotContain("<text", svg);
        Assert.Contains("<path", svg);
        Assert.NotEqual(svg, SvgArtGenerator.Portrait("Tôn Gia Khải")); // màu, ánh đèn khác nhau theo tên
    }

    [Fact]
    public void SeedImages_CinemasBackdropsUpcomingPosters_ArePhotosWithCredits()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "FPolyCinema.Web", "wwwroot"));
        var credits = File.ReadAllText(Path.Combine(root, "uploads", "seed", "photos", "CREDITS.md"));
        var paths = Enumerable.Range(0, 7).Select(DiscoveryCatalog.CinemaImagePath)
            .Concat(Enumerable.Range(0, SeedCatalog.Movies.Length).Select(DiscoveryCatalog.BackdropPath))
            .Concat(Enumerable.Range(0, DiscoveryCatalog.Upcoming.Length).Select(DiscoveryCatalog.UpcomingPosterPath));
        foreach (var p in paths)
        {
            Assert.StartsWith("/uploads/seed/photos/", p);
            Assert.EndsWith(".jpg", p);
            Assert.True(File.Exists(Path.Combine(root, p.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))), p + " không có trong repo");
            Assert.Contains("| " + Path.GetFileName(p) + " |", credits);
        }
    }
}

/// <summary>Trang chủ, tài khoản và chọn ghế sau khi làm mới giao diện (UI C1-02, C1-08, C3-16, C5-06, U4-17, U5-44).</summary>
[Collection("Database")]
public class CustomerRefreshWebTests
{
    private readonly SeededDatabaseFixture _db;

    public CustomerRefreshWebTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private static HttpClient Client(WebAppFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>App chạy với đồng hồ lệch về giờ của dữ liệu mẫu (SeededDatabaseFixture.Now) qua Demo:ClockOffsetMinutes, để có phim đang chiếu.</summary>
    private WebAppFactory AtSeedTime() => new(_db.ConnectionString, tools: true, new Dictionary<string, string?>
    {
        ["Demo:ClockOffsetMinutes"] = ((int)(SeededDatabaseFixture.Now - DateTime.UtcNow.AddHours(7)).TotalMinutes).ToString(),
    });

    private static int Count(string html, string needle)
    {
        int n = 0, i = 0;
        while ((i = html.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
        return n;
    }

    [Fact]
    public async Task Home_HeroRotatesUpToFiveMovies_GridEndsWithSeeAllTile_FooterCompact()
    {
        using var f = AtSeedTime();
        var html = await (await Client(f).GetAsync("/")).Content.ReadAsStringAsync();

        int slides = Count(html, "data-hero-slide");
        Assert.InRange(slides, 1, FPolyCinema.Web.Controllers.CustomerCatalogPages.HeroSlides);
        Assert.Contains("home-hero-bg is-backdrop", html);       // ảnh ngang rõ nét
        Assert.Contains("class=\"home-hero-poster\"", html);
        Assert.Equal(1, Count(html, "class=\"home-hero-title\"") - Count(html, "<h2 class=\"home-hero-title\""));  // chỉ phim đầu là h1
        if (slides > 1) Assert.Contains("data-hero-go=\"1\"", html);
        Assert.Contains("/js/pages/home-hero.js", html);
        // Hero tràn hết chiều ngang: nằm ngoài container của trang, nội dung canh theo container riêng (UI C1-02)
        int main = html.IndexOf("class=\"site-main has-hero\"", StringComparison.Ordinal), hero = html.IndexOf("<section class=\"home-hero\"", StringComparison.Ordinal);
        Assert.True(main >= 0 && hero > main, "thiếu main.has-hero");
        Assert.DoesNotContain("<div class=\"container-xl\">", html[main..hero]);
        Assert.Contains("container-xl home-hero-inner", html);

        Assert.Contains("class=\"movie-more-tile\" href=\"/movies?tab=now\"", html);
        Assert.True(Count(html, "class=\"movie-card\"") <= 9);
        Assert.Contains("btn btn-book", html);

        // Footer gọn: không còn liệt kê địa chỉ, có liên kết tới từng rạp và email hỗ trợ
        var footer = html[html.IndexOf("<footer class=\"site-footer\"", StringComparison.Ordinal)..];
        foreach (var c in CinemaDAL.GetActive())
        {
            Assert.Contains($"href=\"/cinemas/{c.Id}\"", footer);
            Assert.DoesNotContain(c.Address, footer);
        }
        Assert.Contains(SiteInfo.SupportEmail, footer);
    }

    [Fact]
    public async Task Account_TicketsTab_GroupsByMonth_ReviewButtonInsideCard()
    {
        using var f = new WebAppFactory(_db.ConnectionString, tools: true);
        var c = Client(f);
        await c.GetAsync("/demo/switch-role?role=khach&returnUrl=%2F");
        var html = await (await c.GetAsync("/account?tab=tickets")).Content.ReadAsStringAsync();
        Assert.Contains("account-month-title", html);
        Assert.Contains("Đã xem ", html);
        Assert.Contains("class=\"user-name\" title=\"", html); // tên dài cắt dấu ba chấm, đủ tên trong tooltip (U4-18)
        Assert.DoesNotContain("has-hero", html);                         // trang khác vẫn nằm trong container
        if (html.Contains("account-bill-review"))
            Assert.Contains("<div class=\"account-bill-item\">", html);
    }

    [Fact]
    public async Task Booking_StepNextButtons_MarkedForDesktopHide()
    {
        using var f = new WebAppFactory(_db.ConnectionString, tools: false);
        var show = ShowtimeDAL.GetAll().First(s => MovieDAL.GetById(s.MovieId)!.AgeRating != FPolyCinema.Web.Domain.Constants.AgeRating.C);
        var html = await (await Client(f).GetAsync($"/booking/{show.Id}")).Content.ReadAsStringAsync();
        Assert.Equal(2, Count(html, "booking-nav-next"));
    }
}
