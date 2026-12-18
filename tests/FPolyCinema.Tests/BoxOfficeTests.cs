using System.Data;
using FPolyCinema.Web.Controllers;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using FPolyCinema.Web.ViewModels;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace FPolyCinema.Tests;

/// <summary>Sắp xếp tab "Đang chiếu" (SPEC 3.23-30), logic thuần.</summary>
public class MovieSortRulesTests
{
    private sealed record M(string Title, int Tickets, decimal? Rating, DateTime Release);

    private static readonly M[] Items =
    {
        new("Bình", 10, 4.0m, new DateTime(2026, 11, 1)),
        new("An", 10, null, new DateTime(2026, 12, 1)),
        new("Cúc", 30, 3.5m, new DateTime(2026, 10, 1)),
        new("Dũng", 0, 4.8m, new DateTime(2026, 11, 20)),
    };

    private static List<string> Sort(string? s) => BoxOfficeRules.SortMovies(Items, s, m => m.Tickets, m => m.Rating, m => m.Release, m => m.Title).Select(m => m.Title).ToList();

    [Fact]
    public void Sort_Hot_IsDefault_TicketsDesc_ThenTitle()
    {
        Assert.Equal(new[] { "Cúc", "An", "Bình", "Dũng" }, Sort(null));
        Assert.Equal(Sort(null), Sort("la"));
        Assert.Equal(BoxOfficeRules.SortHot, BoxOfficeRules.NormalizeSort("xyz"));
    }

    [Fact]
    public void Sort_Rating_UnratedLast_Newest_ReleaseDesc()
    {
        Assert.Equal(new[] { "Dũng", "Bình", "Cúc", "An" }, Sort(BoxOfficeRules.SortRating));
        Assert.Equal(new[] { "An", "Dũng", "Bình", "Cúc" }, Sort(BoxOfficeRules.SortNewest));
        Assert.Equal("Bán chạy", BoxOfficeRules.SortLabel(BoxOfficeRules.SortHot));
        Assert.Equal("Đánh giá cao", BoxOfficeRules.SortLabel(BoxOfficeRules.SortRating));
        Assert.Equal("Mới nhất", BoxOfficeRules.SortLabel(BoxOfficeRules.SortNewest));
    }
}

/// <summary>Xếp hạng phòng vé trên DB mẫu (SPEC 3.23-25..30).</summary>
[Collection("Database")]
public class BoxOfficeDatabaseTests
{
    private readonly SeededDatabaseFixture _db;

    public BoxOfficeDatabaseTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private BoxOfficeService Service(bool revenue = false, int cacheSeconds = 0) =>
        new(_db.Clock, _db.Rules, new BoxOfficeOptions { ShowRevenue = revenue, CacheSeconds = cacheSeconds }, new MemoryCache(new MemoryCacheOptions()));

    /// <summary>Đếm độc lập theo đúng định nghĩa của spec: hóa đơn finish, vé khác VOIDED và SWAPPED, suất khác CANCELLED, ngày vận hành theo OperatingDayStart.</summary>
    private int ExpectedTickets(DateTime day, int? cinemaId)
    {
        const string sql = "SELECT COUNT(*) FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId JOIN Auditoriums a ON a.Id = s.AuditoriumId" +
                           " WHERE b.Status = 'finish' AND t.CheckInStatus NOT IN ('VOIDED', 'SWAPPED') AND s.OperationalStatus <> 'CANCELLED'" +
                           " AND CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) = @2 AND (@3 IS NULL OR a.CinemaId = @3)";
        return Convert.ToInt32(DBUtil.ExecuteScalar(sql, new List<object> { (int)_db.Rules.OperatingDayStart.TotalMinutes, day, DBUtil.Value(cinemaId) }));
    }

    private DateTime BusiestDay() => Convert.ToDateTime(DBUtil.ExecuteScalar(
        "SELECT TOP 1 CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
        " WHERE b.Status = 'finish' GROUP BY CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) ORDER BY COUNT(*) DESC",
        new List<object> { (int)_db.Rules.OperatingDayStart.TotalMinutes }));

    [Fact]
    public void Day_CountsFinishedNotVoidedTickets_ByOperatingDay_AndCinemaFilter()
    {
        var service = Service();
        var day = BusiestDay();
        var d = service.Day(day, null);
        Assert.True(d.Tickets > 0);
        Assert.Equal(ExpectedTickets(day, null), d.Tickets);
        Assert.Equal(ExpectedTickets(day, 1), service.Day(day, 1).Tickets);
        Assert.Null(d.Revenue);
        Assert.All(d.Rows, r => Assert.Equal(0, r.Revenue));
        // Ngày trước để tính phần trăm
        Assert.Equal(ExpectedTickets(day.AddDays(-1), null), d.PrevTickets);
        // Bảy ngày vận hành gần nhất, hôm nay cuối cùng
        var days = service.LastSevenDays();
        Assert.Equal(7, days.Count);
        Assert.Equal(service.Today, days[^1]);
    }

    [Fact]
    public void Day_VoidedTicket_And_CancelledShowtime_AreNotCounted()
    {
        var day = BusiestDay();
        var before = Service().Day(day, null);
        var row = DBUtil.QueryDataTable("SELECT TOP 1 t.Id, t.CheckInStatus, t.ShowtimeId FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                                        " WHERE b.Status = 'finish' AND t.CheckInStatus = 'CHECKED_IN' AND CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) = @2",
            new List<object> { (int)_db.Rules.OperatingDayStart.TotalMinutes, day }).Rows.Cast<DataRow>().FirstOrDefault()
            ?? DBUtil.QueryDataTable("SELECT TOP 1 t.Id, t.CheckInStatus, t.ShowtimeId FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                                     " WHERE b.Status = 'finish' AND t.CheckInStatus = 'NOT_CHECKED_IN' AND CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) = @2",
                new List<object> { (int)_db.Rules.OperatingDayStart.TotalMinutes, day }).Rows[0];
        int ticketId = Convert.ToInt32(row["Id"]);
        var status = (string)row["CheckInStatus"];
        DBUtil.ExecuteNonQuery("UPDATE Tickets SET CheckInStatus = 'VOIDED' WHERE Id = @1", new List<object> { ticketId });
        try { Assert.Equal(before.Tickets - 1, Service().Day(day, null).Tickets); }
        finally { DBUtil.ExecuteNonQuery("UPDATE Tickets SET CheckInStatus = @1 WHERE Id = @2", new List<object> { status, ticketId }); }

        int showtimeId = Convert.ToInt32(row["ShowtimeId"]);
        var op = (string)DBUtil.ExecuteScalar("SELECT OperationalStatus FROM Showtimes WHERE Id = @1", new List<object> { showtimeId })!;
        int ticketsOfShow = Convert.ToInt32(DBUtil.ExecuteScalar("SELECT COUNT(*) FROM Tickets t JOIN Bills b ON b.Id = t.BillId WHERE t.ShowtimeId = @1 AND b.Status = 'finish' AND t.CheckInStatus NOT IN ('VOIDED', 'SWAPPED')", new List<object> { showtimeId }));
        DBUtil.ExecuteNonQuery("UPDATE Showtimes SET OperationalStatus = 'CANCELLED' WHERE Id = @1", new List<object> { showtimeId });
        try
        {
            var after = Service().Day(day, null);
            Assert.Equal(before.Tickets - ticketsOfShow, after.Tickets);
            Assert.Equal(before.Showtimes - 1, after.Showtimes);
        }
        finally { DBUtil.ExecuteNonQuery("UPDATE Showtimes SET OperationalStatus = @1 WHERE Id = @2", new List<object> { op, showtimeId }); }
    }

    [Fact]
    public void Revenue_OnlyWhenEnabled_EqualsFinalPriceSum()
    {
        var day = BusiestDay();
        var on = Service(revenue: true).Day(day, null);
        var expected = Convert.ToInt64(DBUtil.ExecuteScalar(
            "SELECT COALESCE(SUM(t.FinalPrice), 0) FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
            " WHERE b.Status = 'finish' AND t.CheckInStatus NOT IN ('VOIDED', 'SWAPPED') AND s.OperationalStatus <> 'CANCELLED' AND CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) = @2",
            new List<object> { (int)_db.Rules.OperatingDayStart.TotalMinutes, day }));
        Assert.Equal(expected, on.Revenue);
        Assert.True(on.Revenue > 0);
        var off = Service(revenue: false).Day(day, null);
        Assert.Null(off.Revenue);
        Assert.All(off.Rows, r => Assert.Equal(0, r.Revenue));
        // "revenue" khi chưa bật thì xếp theo vé
        Assert.Equal(Service().Ranked(off, BoxOfficeRules.ByTickets).Select(r => r.MovieId), Service().Ranked(off, BoxOfficeRules.ByRevenue).Select(r => r.MovieId));
    }

    [Fact]
    public void Cache_KeepsDayNumbers_ForCacheSeconds()
    {
        var day = BusiestDay();
        var service = Service(cacheSeconds: 60);
        var first = service.Day(day, null);
        var row = DBUtil.QueryDataTable("SELECT TOP 1 t.Id, t.CheckInStatus FROM Tickets t JOIN Bills b ON b.Id = t.BillId JOIN Showtimes s ON s.Id = t.ShowtimeId" +
                                        " WHERE b.Status = 'finish' AND t.CheckInStatus IN ('CHECKED_IN', 'NOT_CHECKED_IN') AND CAST(DATEADD(MINUTE, -@1, s.StartTime) AS DATE) = @2",
            new List<object> { (int)_db.Rules.OperatingDayStart.TotalMinutes, day }).Rows[0];
        DBUtil.ExecuteNonQuery("UPDATE Tickets SET CheckInStatus = 'VOIDED' WHERE Id = @1", new List<object> { row["Id"] });
        try
        {
            Assert.Same(first, service.Day(day, null));
            Assert.Equal(first.Tickets - 1, Service().Day(day, null).Tickets);
        }
        finally { DBUtil.ExecuteNonQuery("UPDATE Tickets SET CheckInStatus = @1 WHERE Id = @2", new List<object> { row["CheckInStatus"], row["Id"] }); }
    }

    [Fact]
    public void Hero_TopMovieOfTodayOrLatestDayWithTickets_Cumulative_SortedDesc()
    {
        var service = Service();
        var hero = service.Hero(null);
        Assert.NotNull(hero);
        var day = service.Day(hero!.Day, null);
        Assert.Equal(service.Ranked(day, BoxOfficeRules.ByTickets)[0].MovieId, hero.Movie.MovieId);
        if (!hero.IsToday)
        {
            Assert.True(hero.Day < service.Today);
            Assert.Equal(0, service.Day(service.Today, null).Tickets);
        }
        Assert.Equal(BoxOfficeRules.DayNumber(hero.Movie.ReleaseDate, hero.Day), hero.DayNumber);
        Assert.True(hero.TotalTickets >= hero.Movie.Tickets);

        var cum = service.Cumulative(null);
        Assert.NotEmpty(cum);
        Assert.Equal(cum.OrderByDescending(c => c.Tickets).Select(c => c.Tickets), cum.Select(c => c.Tickets));
    }

    [Fact]
    public void Page_NoRevenueByDefault_UnknownParamsIgnored_RankBarsAndTop10()
    {
        var controller = new BoxOfficeController(Service());
        var view = Assert.IsType<ViewResult>(controller.Index(new DateTime(2000, 1, 1), BoxOfficeRules.ByRevenue, 999_999, null));
        var vm = Assert.IsType<BoxOfficeVm>(view.Model);
        Assert.Equal(vm.Today, vm.Day);
        Assert.Equal(BoxOfficeRules.ByTickets, vm.By);
        Assert.Null(vm.CinemaId);
        Assert.False(vm.ShowRevenue);
        Assert.Equal(2, vm.Totals.Count);
        Assert.DoesNotContain(vm.Totals, t => t.Value.Contains('₫'));
        Assert.True(vm.Ranking.Count <= 10);
        if (vm.Ranking.Count > 0) Assert.Equal(vm.Ranking[0].Movie.Tickets > 0 ? 100 : 0, vm.Ranking[0].BarPercent);

        var withRevenue = new BoxOfficeController(Service(revenue: true));
        var vm2 = Assert.IsType<BoxOfficeVm>(Assert.IsType<ViewResult>(withRevenue.Index(null, BoxOfficeRules.ByRevenue, null, 1)).Model);
        Assert.Equal(BoxOfficeRules.ByRevenue, vm2.By);
        Assert.Equal(3, vm2.Totals.Count);
        Assert.Equal(vm2.RankingTotal, vm2.Ranking.Count);
    }

    [Fact]
    public void NowShowing_SortHot_RanksTop10ByLastSevenDays_RatingAndNewest()
    {
        var service = Service();
        var pages = new CustomerCatalogPages(_db.Clock, _db.Rules, new InventoryService(), new DiscoveryOptions(), service);
        var hot = service.TicketsLastSevenDays();
        var list = pages.MovieList("now", null, null, null, null, null);
        Assert.Equal(BoxOfficeRules.SortHot, list.Sort);
        var tickets = list.NowShowing.Select(c => hot.TryGetValue(c.Id, out var t) ? t : 0).ToList();
        Assert.Equal(tickets.OrderByDescending(t => t), tickets);
        Assert.All(list.NowShowing.Take(10).Where(c => hot.GetValueOrDefault(c.Id) > 0), c => Assert.NotNull(c.Rank));
        Assert.All(list.NowShowing.Skip(10), c => Assert.Null(c.Rank));

        var newest = pages.MovieList("now", null, null, null, null, BoxOfficeRules.SortNewest);
        Assert.All(newest.NowShowing, c => Assert.Null(c.Rank));
        Assert.Contains("sort=newest", newest.Url());
        var movies = MovieDAL.GetAll().ToDictionary(m => m.Id);
        var releases = newest.NowShowing.Select(c => movies[c.Id].ReleaseDate).ToList();
        Assert.Equal(releases.OrderByDescending(d => d), releases);

        var rating = pages.MovieList("now", null, null, null, null, BoxOfficeRules.SortRating);
        var seenUnrated = false;
        foreach (var c in rating.NowShowing)
        {
            if (c.Score == null) seenUnrated = true;
            else Assert.False(seenUnrated, "Phim chưa có đánh giá phải xếp cuối");
        }
        var home = pages.Home(null, "now", "lạ");
        Assert.Equal(BoxOfficeRules.SortHot, home.Sort);
    }
}

/// <summary>Chọn ghế web khách (SPEC 3.23-31..33): vùng trung tâm, hộp thoại loại ghế.</summary>
[Collection("Database")]
public class CustomerSeatMapTests
{
    private readonly SeededDatabaseFixture _db;

    public CustomerSeatMapTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private int AnyShowtime() => Convert.ToInt32(DBUtil.ExecuteScalar(
        "SELECT TOP 1 s.Id FROM Showtimes s WHERE s.OperationalStatus <> 'CANCELLED' AND s.StartTime > @1 ORDER BY s.StartTime", new List<object> { _db.Clock.Now }));

    [Fact]
    public void CustomerSeatMap_HasCenterZoneFromMinScore_PosMapHasNone()
    {
        var model = new SeatMapService(_db.Clock, _db.Rules).Build(AnyShowtime(), null);
        var options = new DiscoveryOptions();
        var pages = new CustomerCatalogPages(_db.Clock, _db.Rules, new InventoryService(), options);
        var vm = pages.CustomerSeatMap(model);
        Assert.True(vm.ShowSeatTypeLink);
        Assert.NotNull(vm.CenterZone);
        var good = model.Seats.Where(s => s.Score >= options.CenterZoneMinScore).ToList();
        Assert.Equal(new SeatRect(good.Min(s => s.Row), good.Max(s => s.Row), good.Min(s => s.Col), good.Max(s => s.Col)), vm.CenterZone);
        Assert.True(vm.CenterZone!.RowFrom > 1);
        // POS và màn hình phụ dùng SeatMapVm.From: không có khung, không có liên kết
        var pos = SeatMapVm.From(model);
        Assert.Null(pos.CenterZone);
        Assert.False(pos.ShowSeatTypeLink);
    }

    [Fact]
    public void SeatTypes_SeedHasFourRows_DialogListsTypesInRoom_WithShowtimePrice()
    {
        Assert.Equal(SeatType.All.OrderBy(t => t), SeatTypeInfoDAL.GetAll().Select(i => i.SeatType).OrderBy(t => t));
        Assert.All(SeatTypeInfoDAL.GetAll(), i => { Assert.False(string.IsNullOrWhiteSpace(i.Title)); Assert.False(string.IsNullOrWhiteSpace(i.Description)); Assert.NotNull(i.ImageUrl); });
        var model = new SeatMapService(_db.Clock, _db.Rules).Build(AnyShowtime(), null);
        var cards = CustomerCatalogPages.SeatTypes(model);
        Assert.Equal(SeatType.All.Where(t => model.Seats.Any(s => s.SeatType == t)), cards.Select(c => c.SeatType));
        foreach (var c in cards)
            Assert.Equal(model.Seats.Where(s => s.SeatType == c.SeatType && s.Price > 0).Min(s => s.Price), c.Price);
        // Loại không có trong phòng thì không liệt kê
        var onlyStandard = model with { Seats = model.Seats.Where(s => s.SeatType == SeatType.Standard).ToList() };
        Assert.Equal(new[] { SeatType.Standard }, CustomerCatalogPages.SeatTypes(onlyStandard).Select(c => c.SeatType));
    }
}
