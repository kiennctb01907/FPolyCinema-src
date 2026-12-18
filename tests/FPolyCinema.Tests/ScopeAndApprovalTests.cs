using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Infrastructure.Seed;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần: phạm vi rạp (SPEC 2.5-14..17), người duyệt khác người yêu cầu (SPEC 3.6-33), VAT vé và lễ 24/11 (BUG-094..097).</summary>
public class ScopeAndApprovalRulesTests
{
    [Fact]
    public void CinemaScope_ChainSeesAll_BranchSeesOnlyItsOwnCinema()
    {
        Assert.True(CinemaScopeRules.CanAccess(null, 2));
        Assert.True(CinemaScopeRules.CanAccess(1, 1));
        Assert.False(CinemaScopeRules.CanAccess(1, 2));
        CinemaScopeRules.EnsureAccess(1, 1);
        Assert.Equal(ErrorCodes.AccessDenied, Assert.Throws<BusinessRuleException>(() => CinemaScopeRules.EnsureAccess(1, 2)).Code);
        CinemaScopeRules.EnsureChain(null);
        Assert.Equal(ErrorCodes.AccessDenied, Assert.Throws<BusinessRuleException>(() => CinemaScopeRules.EnsureChain(1)).Code);
    }

    [Fact]
    public void CinemaScope_BranchManagerCannotManageChainAccounts()
    {
        Assert.True(CinemaScopeRules.CanManageStaff(null, null));
        Assert.True(CinemaScopeRules.CanManageStaff(1, 1));
        Assert.False(CinemaScopeRules.CanManageStaff(1, 2));
        Assert.False(CinemaScopeRules.CanManageStaff(1, null)); // tài khoản toàn chuỗi
    }

    [Fact]
    public void Approval_ApproverMustDifferFromRequester()
    {
        ApprovalRules.EnsureDifferentApprover(1, 2);
        var ex = Assert.Throws<BusinessRuleException>(() => ApprovalRules.EnsureDifferentApprover(5, 5));
        Assert.Equal((ErrorCodes.SelfApprovalNotAllowed, 422), (ex.Code, ex.HttpStatus));
    }

    [Fact]
    public void Session_LosesOldPermissionsWhenRoleOrCinemaChanges()
    {
        var chain = new User { Role = Roles.Manager, CinemaId = null };
        Assert.True(AuthService.HasCurrentPermissions(chain, Roles.Manager, null));
        chain.CinemaId = 1; // chuyển về rạp 1: phiên toàn chuỗi cũ hết hiệu lực
        Assert.False(AuthService.HasCurrentPermissions(chain, Roles.Manager, null));
        Assert.True(AuthService.HasCurrentPermissions(chain, Roles.Manager, "1"));
        chain.Role = Roles.POSCashier;
        Assert.False(AuthService.HasCurrentPermissions(chain, Roles.Manager, "1"));
        Assert.True(AuthService.HasCurrentPermissions(new User { Role = Roles.Customer, CinemaId = 1 }, Roles.Customer, null));
    }

    [Fact]
    public void TicketVat_Is5Percent_FnbStays8Percent()
    {
        var rules = new CinemaRules();
        Assert.Equal((5m, 8m), (rules.TicketVatPercent, rules.FnbVatPercent));
        Assert.Equal(100_000, PricingCalculator.PreTaxAmount(105_000, rules.TicketVatPercent));
        Assert.Equal(5_000, PricingCalculator.VatAmount(105_000, rules.TicketVatPercent));
    }

    [Fact]
    public void VietnamCultureDay_IsHoliday_NotHappyTuesday()
    {
        var day = new DateTime(2026, 11, 24);
        Assert.Equal(DayOfWeek.Tuesday, day.DayOfWeek);
        var holidays = SeedCatalog.Holidays2026.Select(h => h.Date).ToList();
        Assert.Contains(day, holidays);
        Assert.Equal(DayType.Holiday, PricingCalculator.DayTypeOf(day, holidays.ToHashSet()));
    }
}

/// <summary>
/// Test trên CSDL mẫu riêng: service và HTTP. Quản lý gắn rạp 1 gửi thẳng yêu cầu vào dữ liệu rạp 2 thì bị từ chối và dữ liệu không đổi;
/// người yêu cầu không tự duyệt được.
/// </summary>
[Collection("Database")]
public class ScopeAndApprovalTests : IClassFixture<Phase8DatabaseFixture>
{
    private const string Password = "123456";
    private const string Pin = "246810";
    private readonly Phase8DatabaseFixture _f;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Phase8DatabaseFixture.Now);
    private readonly RecordingHub _hub = new();

    public ScopeAndApprovalTests(Phase8DatabaseFixture f)
    {
        _f = f;
        DBUtil.Init(f.ConnectionString);
    }

    private RealtimeNotifier Notifier() => new(_hub, NullLogger<RealtimeNotifier>.Instance);
    private BillService Bills() => new(_clock, _rules, new BillStatusService(_clock), Notifier(), new InventoryService(), new LoyaltyService(_rules));
    private StaffService Staff() => new(_clock, Options.Create(new AuthOptions()), new CapturingEmailSender());

    private static User ByEmail(string email) => UserDAL.GetByEmail(email)!;

    /// <summary>Quản lý gắn một rạp (dữ liệu mẫu chỉ có quản lý toàn chuỗi).</summary>
    private User NewManager(string email, int? cinemaId)
    {
        if (UserDAL.GetByEmail(email) is { } existing) return existing;
        UserDAL.Insert(new User
        {
            Email = email, FullName = "Quản Lý " + email.Split('@')[0], Role = Roles.Manager, CinemaId = cinemaId, Active = true, Tier = LoyaltyTier.Member,
            PasswordHash = PasswordUtil.Hash(Password), ManagerPinHash = PasswordUtil.Hash(Pin), CreatedAt = _clock.Now,
        });
        return ByEmail(email);
    }

    private static string Denied(Action a) => Assert.Throws<BusinessRuleException>(a).Code;

    /// <summary>Hóa đơn rạp 1 đã thanh toán, không có khoản tiền mặt và chưa ai vào cửa (hủy không cần ca).</summary>
    private static int VoidableBill(int skip = 0) => DBUtil.QueryDataTable(
        "SELECT b.Id FROM Bills b WHERE b.Status = @1 AND b.CinemaId = 1 AND b.CheckInStatus IN (@2, @3)" +
        " AND NOT EXISTS (SELECT 1 FROM Payments p WHERE p.BillId = b.Id AND p.Method = @4) AND NOT EXISTS (SELECT 1 FROM Tickets t WHERE t.BillId = b.Id AND t.CheckInStatus = @5) ORDER BY b.Id DESC",
        new List<object> { BillStatus.Finish, BillCheckInStatus.None, BillCheckInStatus.NotCheckedIn, PaymentMethod.Cash, TicketCheckInStatus.CheckedIn })
        .Rows.Cast<System.Data.DataRow>().Select(r => Convert.ToInt32(r["Id"])).Skip(skip).First();

    // ------------------------------------------------------------------ phạm vi rạp: service

    [Fact]
    public void Pricing_BranchManagerCannotChangeOtherCinemaOrSharedRules()
    {
        var pricing = new PricingService(_rules);
        var other = pricing.Table(2);
        var changed = other.Select(c => c.RuleType == PricingRuleType.Base ? c with { Amount = c.Amount + 1_000 } : c).ToList();
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => pricing.SaveTable(2, changed, null, _clock.Now, 1)));
        Assert.Equal(other, pricing.Table(2));
        Assert.Equal(0, pricing.SaveTable(1, pricing.Table(1), null, _clock.Now, 1)); // rạp của mình thì lưu được

        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => pricing.SaveDiscounts(new Dictionary<string, decimal> { [AudienceType.U22] = 50 }, null, _clock.Now, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => pricing.AddHoliday(new DateTime(2026, 12, 25), "Thử", 1)));
        Assert.Null(HolidayDAL.GetById(new DateTime(2026, 12, 25)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => pricing.DeleteHoliday(new DateTime(2026, 11, 24), 1)));
        Assert.NotNull(HolidayDAL.GetById(new DateTime(2026, 11, 24)));
    }

    [Fact]
    public void Schedule_BranchManagerCannotCreateMoveOrDeleteOtherCinemaShowtimes()
    {
        var schedule = new ScheduleService(_rules);
        var room1 = AuditoriumDAL.GetActiveByCinema(1).First();
        var room2 = AuditoriumDAL.GetActiveByCinema(2).First();
        var show2 = ShowtimeDAL.ListForCinema(2, _clock.Now, _clock.Now.AddDays(6), _clock.Now).First(s => s.Showtime.StartTime > _clock.Now);
        var count = ShowtimeDAL.GetAll().Count;
        var input = new ShowtimeInput(room2.Id, show2.Showtime.MovieId, _clock.Now.Date.AddDays(5).AddHours(8), show2.Showtime.LanguageFormat);

        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => schedule.Save(null, input, _clock.Now, 1)));
        // Suất rạp 2 nhưng gửi phòng rạp 1 (và ngược lại) cũng bị chặn
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => schedule.Save(show2.Showtime.Id, input with { AuditoriumId = room1.Id }, _clock.Now, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => schedule.CheckDelete(show2.Showtime.Id, _clock.Now, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => schedule.Delete(show2.Showtime.Id, _clock.Now, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => schedule.ApplyAiDrafts(new List<ShowtimeInput> { input }, 2, _clock.Now, 1)));
        Assert.Equal(count, ShowtimeDAL.GetAll().Count);
        Assert.Equal(show2.Showtime.StartTime, ShowtimeDAL.GetById(show2.Showtime.Id)!.StartTime);
    }

    [Fact]
    public void Auditorium_BranchManagerCannotTouchOtherCinemaRooms()
    {
        var svc = new AuditoriumService(_rules);
        var room2 = AuditoriumDAL.GetActiveByCinema(2).First();
        var info = new AuditoriumInput(2, "Phòng lạ", AuditoriumFormat.F2D, 5, 5, 0.65m, true);
        var seats = svc.Seats(room2.Id).Select(s => new LayoutCell(s.RowIndex, s.ColIndex, s.SeatType, s.IsHouseSeat, true)).ToList();
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => svc.Create(info, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => svc.UpdateInfo(room2.Id, info with { CinemaId = 1 }, 1))); // giả rạp của mình
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => svc.Preview(room2.Id, room2.TotalRows, room2.TotalCols, seats, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => svc.SaveLayout(room2.Id, room2.TotalRows, room2.TotalCols, seats, _clock.Now, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => svc.SetActive(room2.Id, false, 1)));
        Assert.Equal(ErrorCodes.AccessDenied, Denied(() => svc.Delete(room2.Id, 1)));
        var after = AuditoriumDAL.GetById(room2.Id)!;
        Assert.Equal((room2.Name, true), (after.Name, after.Active));
        Assert.Contains(svc.Seats(room2.Id), s => !s.IsMaintenance);
    }

    [Fact]
    public void Staff_BranchManagerCannotEscalateOrManageOthers()
    {
        var svc = Staff();
        var branch = NewManager("ql1.service@fpolycinema.vn", 1);
        var chain = ByEmail("manager@fpolycinema.vn");
        var shift2 = ByEmail("shift2@fpolycinema.vn");

        // Không tạo được quản lý toàn chuỗi hay nhân viên rạp khác
        foreach (int? cinema in new int?[] { null, 2 })
        {
            var ex = Assert.Throws<BusinessRuleException>(() => svc.Create(new StaffInput("leo.quyen@fpolycinema.vn", "Leo Quyền", null, Roles.Manager, cinema, Pin), 1));
            Assert.Equal(CinemaScopeRules.StaffCinemaMessage, ((IDictionary<string, string>)ex.Details!)["CinemaId"]);
        }
        Assert.Null(UserDAL.GetByEmail("leo.quyen@fpolycinema.vn"));

        // Không tự nâng mình lên toàn chuỗi
        Assert.Equal(ErrorCodes.ValidationFailed, Denied(() => svc.Update(branch.Id, new StaffInput(branch.Email, branch.FullName, null, Roles.Manager, null), branch.Id, 1)));
        Assert.Equal(1, UserDAL.GetById(branch.Id)!.CinemaId);

        // Không xem, sửa (kể cả kéo về rạp mình và đổi PIN), khóa, xóa được quản lý toàn chuỗi và nhân viên rạp 2
        foreach (var u in new[] { chain, shift2 })
        {
            Assert.Equal(ErrorCodes.NotFound, Denied(() => svc.Get(u.Id, 1)));
            Assert.Equal(ErrorCodes.NotFound, Denied(() => svc.Update(u.Id, new StaffInput(u.Email, u.FullName, null, u.Role, 1, "111111"), branch.Id, 1)));
            Assert.Equal(ErrorCodes.NotFound, Denied(() => svc.SetActive(u.Id, false, branch.Id, 1)));
            Assert.Equal(ErrorCodes.NotFound, Denied(() => svc.CheckDelete(u.Id, branch.Id, 1)));
            Assert.Equal(ErrorCodes.NotFound, Denied(() => svc.Delete(u.Id, branch.Id, 1)));
            var after = UserDAL.GetById(u.Id)!;
            Assert.Equal((u.CinemaId, true, u.ManagerPinHash), (after.CinemaId, after.Active, after.ManagerPinHash));
        }

        // Nhân viên rạp mình thì vẫn thêm và xóa được
        var mine = svc.Create(new StaffInput("nv.rap1@fpolycinema.vn", "Nhân Viên Rạp Một", null, Roles.POSCashier, 1), 1);
        svc.Delete(mine.Id, branch.Id, 1);
        Assert.Null(UserDAL.GetById(mine.Id));
    }

    // ------------------------------------------------------------------ người duyệt khác người yêu cầu: service

    [Fact]
    public async Task Void_RequesterCannotApproveOwnRequest_ByPinOrRemote_OtherManagerCan()
    {
        var shift = ByEmail("shift@fpolycinema.vn");
        var manager = ByEmail("manager@fpolycinema.vn");
        var billId = VoidableBill();

        // PIN của chính mình
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, (await Assert.ThrowsAsync<BusinessRuleException>(
            () => Bills().VoidPaid(billId, "Khách đổi ý", shift, shift.Id, 1, null))).Code);
        Assert.Equal(BillStatus.Finish, BillDAL.GetById(billId)!.Status);
        Assert.Empty(SupervisorApprovalDAL.RowsByBill(billId));

        // Duyệt từ xa yêu cầu của chính mình: bị chặn, yêu cầu vẫn chờ; tự từ chối (rút lại) thì được
        var approvals = new ApprovalService(_clock, _rules, Notifier(), Bills());
        var first = await approvals.Request(billId, "Khách mua nhầm suất", shift.Id, 1);
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, (await Assert.ThrowsAsync<BusinessRuleException>(() => approvals.Decide(first.Id, true, shift.Id))).Code);
        Assert.Equal(BillStatus.Finish, BillDAL.GetById(billId)!.Status);
        Assert.Contains(approvals.Pending(1), a => a.Id == first.Id);
        Assert.Contains(SupervisorApprovalDAL.ListPending(1, _clock.Now, 5), a => a.Id == first.Id && a.RequestedBy == shift.Id); // chuông phê duyệt
        await approvals.Decide(first.Id, approve: false, shift.Id);
        Assert.Equal(BillStatus.Finish, BillDAL.GetById(billId)!.Status);

        // Quản lý khác duyệt thì hủy được
        var second = await approvals.Request(billId, "Khách mua nhầm suất", shift.Id, 1);
        await approvals.Decide(second.Id, true, manager.Id);
        Assert.Equal((BillStatus.Cancel, CancelReason.VoidedByPos), (BillDAL.GetById(billId)!.Status, BillDAL.GetById(billId)!.CancelReason));
    }

    [Fact]
    public void Supervisors_ListExcludesRequester()
    {
        var shift = ByEmail("shift@fpolycinema.vn");
        Assert.DoesNotContain(BillQueryService.Supervisors(1, shift.Id), s => s.Id == shift.Id);
        Assert.Contains(BillQueryService.Supervisors(1, ByEmail("cashier@fpolycinema.vn").Id), s => s.Id == shift.Id);
    }

    [Fact]
    public void Wastage_CreatorCannotApproveOwnSlip_ButCanReject_OtherManagerCanApprove()
    {
        var inv = new InventoryService();
        var shift = ByEmail("shift@fpolycinema.vn");
        var manager = ByEmail("manager@fpolycinema.vn");
        var m = RawMaterialDAL.ByCinema(1).First(x => x.Active && x.ActualStock - x.ReservedStock > 2);
        int Create() => inv.CreateWastage(1, new[] { new StockLineInput(m.Id, 1, "Hết hạn") }, null, shift.Id, _clock.Now);

        var own = Create();
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Denied(() => inv.DecideWastage(own, true, shift.Id, 1, _clock.Now)));
        Assert.Equal((WastageStatus.Pending, m.ActualStock), (WastageLogDAL.GetRow(own)!.Log.Status, RawMaterialDAL.GetById(m.Id)!.ActualStock));
        inv.DecideWastage(own, false, shift.Id, 1, _clock.Now);
        Assert.Equal((WastageStatus.Rejected, m.ActualStock), (WastageLogDAL.GetRow(own)!.Log.Status, RawMaterialDAL.GetById(m.Id)!.ActualStock));

        inv.DecideWastage(Create(), true, manager.Id, null, _clock.Now);
        Assert.Equal(m.ActualStock - 1, RawMaterialDAL.GetById(m.Id)!.ActualStock);
    }

    // ------------------------------------------------------------------ HTTP: gửi thẳng yêu cầu như kẻ tấn công

    private static HttpClient Client(WebAppFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>Trình duyệt đã được đăng ký làm máy của rạp: mang sẵn cookie máy (SPEC 3.17-21).</summary>
    private static HttpClient DeviceClient(WebAppFactory f, string kioskToken)
    {
        var jar = new CookieContainer();
        jar.Add(new Uri("http://localhost"), new Cookie(KioskService.CookieName, kioskToken, "/"));
        return f.CreateDefaultClient(new Uri("http://localhost"), new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler(jar));
    }

    /// <summary>Đăng nhập; có kioskToken thì trình duyệt là máy đã đăng ký của rạp (được tự bấm Vào ca, Ra ca).</summary>
    internal static async Task<HttpClient> Login(WebAppFactory f, string email, string? kioskToken = null)
    {
        var c = kioskToken == null ? Client(f) : DeviceClient(f, kioskToken);
        var html = await (await c.GetAsync("/Login/Login")).Content.ReadAsStringAsync();
        var token = Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
        var res = await c.PostAsync("/Login/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email, ["Password"] = Password, ["__RequestVerificationToken"] = token,
        }));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        return c;
    }

    internal static async Task<string> Csrf(HttpClient c, string url)
    {
        var res = await c.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return Regex.Match(await res.Content.ReadAsStringAsync(), "<meta name=\"csrf-token\" content=\"([^\"]+)\"").Groups[1].Value;
    }

    internal static async Task<(HttpStatusCode Status, string? Code)> Post(HttpClient c, string token, string url, params (string Key, string Value)[] body)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(body.ToDictionary(x => x.Key, x => x.Value)) };
        req.Headers.Add("X-Requested-With", "XMLHttpRequest");
        req.Headers.Add("Accept", "application/json");
        req.Headers.Add("RequestVerificationToken", token);
        var res = await c.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        string? code = null;
        if (res.Content.Headers.ContentType?.MediaType == "application/json" && JsonDocument.Parse(text).RootElement.TryGetProperty("error", out var e))
            code = e.GetProperty("code").GetString();
        return (res.StatusCode, code);
    }

    [Fact]
    public async Task Http_BranchManager_ForgedRequestsToOtherCinemaAreRefused()
    {
        NewManager("ql1.web@fpolycinema.vn", 1);
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var c = await Login(f, "ql1.web@fpolycinema.vn");
        var denied = (HttpStatusCode.Forbidden, (string?)ErrorCodes.AccessDenied);
        var pricing = new PricingService(_rules);
        var (before1, before2) = (pricing.Table(1), pricing.Table(2));
        var token = await Csrf(c, "/admin/pricing?cinemaId=2");

        // Sửa giá rạp 2: từ chối, không ghi nhầm vào rạp 1
        Assert.Equal(denied, await Post(c, token, "/admin/pricing", ("cinemaId", "2"), ("amounts[BASE.DEFAULT]", "1000")));
        Assert.Equal(before1, pricing.Table(1));
        Assert.Equal(before2, pricing.Table(2));
        Assert.Equal(denied, await Post(c, token, "/admin/pricing/audiences", ("discounts[U22]", "90")));
        Assert.Equal(denied, await Post(c, token, "/admin/pricing/holidays", ("holidayDate", "2026-12-25"), ("name", "Thử")));
        Assert.Equal(denied, await Post(c, token, "/admin/pricing/holidays/2026-11-24/delete"));
        Assert.NotNull(HolidayDAL.GetById(new DateTime(2026, 11, 24)));

        // Lịch chiếu, phòng chiếu, nguyên liệu rạp 2
        var room2 = AuditoriumDAL.GetActiveByCinema(2).First();
        var show2 = ShowtimeDAL.GetAll().First(s => s.AuditoriumId == room2.Id);
        var material2 = RawMaterialDAL.ByCinema(2).First(m => m.Active);
        var slot = new[] { ("auditoriumId", room2.Id.ToString()), ("movieId", show2.MovieId.ToString()), ("startTime", "2027-01-05T10:00"), ("languageFormat", show2.LanguageFormat) };
        foreach (var url in new[] { "/scheduler/save", "/scheduler/check", "/scheduler/validate" }) Assert.Equal(denied, await Post(c, token, url, slot));
        Assert.Equal(denied, await Post(c, token, "/scheduler/ai/generate", ("cinemaId", "2"), ("fromDate", "2027-01-05"), ("days", "1")));
        Assert.Equal(denied, await Post(c, token, "/scheduler/ai/apply", ("cinemaId", "2"), ("drafts", "[]")));
        Assert.Equal(denied, await Post(c, token, $"/scheduler/{show2.Id}/delete"));
        Assert.Equal(denied, await Post(c, token, $"/admin/auditoriums/{room2.Id}/set-active", ("active", "false")));
        Assert.Equal(denied, await Post(c, token, $"/admin/auditoriums/{room2.Id}/delete"));
        Assert.Equal(denied, await Post(c, token, $"/admin/materials/{material2.Id}/set-active", ("active", "false")));
        Assert.Equal(denied, await Post(c, token, "/admin/materials/create", ("CinemaId", "2"), ("Name", "Nguyên liệu lạ"), ("Unit", "kg"), ("MinThreshold", "1"), ("Active", "true")));
        Assert.DoesNotContain(RawMaterialDAL.ByCinema(1), m => m.Name == "Nguyên liệu lạ");
        Assert.Equal(denied, await Post(c, token, "/admin/materials/import", ("cinemaId", "2"), ("materialIds", material2.Id.ToString()), ("quantities", "5")));
        Assert.Equal(material2.ActualStock, RawMaterialDAL.GetById(material2.Id)!.ActualStock);
        Assert.Equal(HttpStatusCode.NotFound, (await Post(c, token, $"/admin/materials/{material2.Id}/edit", ("Name", "Đổi tên"), ("Unit", "kg"))).Status);
        Assert.Equal(material2.Name, RawMaterialDAL.GetById(material2.Id)!.Name);
        Assert.True(AuditoriumDAL.GetById(room2.Id)!.Active);
        Assert.True(RawMaterialDAL.GetById(material2.Id)!.Active);
        Assert.NotNull(ShowtimeDAL.GetById(show2.Id));

        // Nhân viên: không mở được hồ sơ quản lý toàn chuỗi, không khóa được, danh sách chỉ có rạp mình kể cả khi đòi rạp 2
        var chain = ByEmail("manager@fpolycinema.vn");
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/admin/users/{chain.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/admin/users/{chain.Id}/edit")).StatusCode);
        Assert.Equal((HttpStatusCode.NotFound, (string?)ErrorCodes.NotFound), await Post(c, token, $"/admin/users/{chain.Id}/set-active", ("active", "false")));
        Assert.True(UserDAL.GetById(chain.Id)!.Active);
        var list = await (await c.GetAsync("/admin/users?cinemaId=2")).Content.ReadAsStringAsync();
        Assert.Contains("cashier@fpolycinema.vn", list);
        Assert.DoesNotContain("cashier2@fpolycinema.vn", list);
        Assert.DoesNotContain("manager@fpolycinema.vn", list);
        Assert.DoesNotContain("Toàn chuỗi (chỉ dành cho quản lý rạp)", await (await c.GetAsync("/admin/users/create")).Content.ReadAsStringAsync());
        await Post(c, token, "/admin/users/create", ("Email", "leo.web@fpolycinema.vn"), ("FullName", "Leo Web"), ("Role", Roles.Manager), ("CinemaId", ""), ("ManagerPin", Pin));
        Assert.Null(UserDAL.GetByEmail("leo.web@fpolycinema.vn"));

        // Màn hình dùng chung chỉ xem; trang của rạp mình vẫn mở bình thường
        Assert.DoesNotContain("Lưu mức giảm", await (await c.GetAsync("/admin/pricing/audiences")).Content.ReadAsStringAsync());
        Assert.DoesNotContain("data-holiday-delete", await (await c.GetAsync("/admin/pricing/holidays?year=2026")).Content.ReadAsStringAsync());
        foreach (var url in new[] { "/admin", "/ops", "/scheduler?cinemaId=2", "/admin/auditoriums?cinemaId=2", "/admin/materials", "/admin/corporate" })
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/admin/auditoriums/{room2.Id}/edit")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/admin/auditoriums/{room2.Id}/design")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync($"/scheduler/{show2.Id}/edit")).StatusCode);
    }

    [Fact]
    public async Task Http_ChainManager_StillManagesEveryCinema()
    {
        NewManager("qlchuoi.web@fpolycinema.vn", null);
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var c = await Login(f, "qlchuoi.web@fpolycinema.vn");
        var token = await Csrf(c, "/admin/pricing?cinemaId=2");
        Assert.Equal(HttpStatusCode.Redirect, (await Post(c, token, "/admin/pricing", ("cinemaId", "2"))).Status); // không đổi dòng nào
        Assert.Contains("Lưu mức giảm", await (await c.GetAsync("/admin/pricing/audiences")).Content.ReadAsStringAsync());
        Assert.Contains("Ngày Văn hóa Việt Nam", await (await c.GetAsync("/admin/pricing/holidays?year=2026")).Content.ReadAsStringAsync());
        Assert.Contains("cashier2@fpolycinema.vn", await (await c.GetAsync("/admin/users?cinemaId=2")).Content.ReadAsStringAsync());
        Assert.Contains("Toàn chuỗi (chỉ dành cho quản lý rạp)", await (await c.GetAsync("/admin/users/create")).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Http_ChainManagerMovedToOneCinema_OldSessionEndsImmediately()
    {
        var u = NewManager("qlchuyen.web@fpolycinema.vn", null);
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var c = await Login(f, u.Email);
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/admin/pricing")).StatusCode);
        UserDAL.UpdateStaff(u.Id, u.Email, u.FullName, null, Roles.Manager, 1);
        var res = await c.GetAsync("/admin/pricing?cinemaId=2");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/Login/Login", res.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Http_AdminBillCancel_NeedsAnotherManagersPin_AndOwnPinAttemptIsNotCounted()
    {
        var me = NewManager("qlhuy.web@fpolycinema.vn", null);
        var shift = ByEmail("shift@fpolycinema.vn");
        using var f = new WebAppFactory(_f.ConnectionString, tools: false);
        var c = await Login(f, me.Email);
        var billId = VoidableBill(skip: 3);
        var url = $"/admin/bills/{billId}/cancel";
        var token = await Csrf(c, $"/admin/bills/{billId}");
        var html = await (await c.GetAsync($"/admin/bills/{billId}")).Content.ReadAsStringAsync();
        Assert.Contains($"<option value=\"{shift.Id}\">", html);
        Assert.DoesNotContain($"<option value=\"{me.Id}\">", html);

        Assert.Equal(ErrorCodes.ApprovalRequired, (await Post(c, token, url, ("reason", "Khách khiếu nại"), ("pin", Pin))).Code);
        Assert.Equal((HttpStatusCode.UnprocessableEntity, (string?)ErrorCodes.SelfApprovalNotAllowed),
            await Post(c, token, url, ("reason", "Khách khiếu nại"), ("approverId", me.Id.ToString()), ("pin", "000000")));
        Assert.Equal(0, UserDAL.GetById(me.Id)!.PinFailedCount);
        Assert.Equal(BillStatus.Finish, BillDAL.GetById(billId)!.Status);

        Assert.Equal(HttpStatusCode.OK, (await Post(c, token, url, ("reason", "Khách khiếu nại"), ("approverId", shift.Id.ToString()), ("pin", Pin))).Status);
        var approval = SupervisorApprovalDAL.RowsByBill(billId).Single();
        Assert.Equal(ApprovalStatus.Approved, approval.Status);
        Assert.Equal((me.Id, (int?)shift.Id), (SupervisorApprovalDAL.GetById(approval.Id)!.RequestedBy, SupervisorApprovalDAL.GetById(approval.Id)!.DecidedBy));
    }
}
