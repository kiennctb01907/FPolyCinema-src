using System.Net;
using System.Text;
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
using Microsoft.Extensions.Logging.Abstractions;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của các chức năng bổ sung 27/11/2026 (SPEC 3.15): voucher, che dữ liệu cá nhân, iCalendar, so sánh KPI, quy tắc xóa voucher.</summary>
public class Phase8FeatureRulesTests
{
    private static readonly DateTime T0 = new(2026, 11, 27, 10, 0, 0);

    private static VoucherInputData Input(string? code = "KM2026", string? type = VoucherType.Amount, long? value = 50_000, long? min = 0, DateTime? from = null, DateTime? until = null, int? limit = 100) =>
        new(code, type, value, min, from ?? T0, until ?? T0.AddDays(30), limit);

    [Fact]
    public void Voucher_Validate_CodeTypeValueDatesLimit()
    {
        Assert.Empty(VoucherAdminRules.Validate(Input(), null));
        Assert.Contains("Code", VoucherAdminRules.Validate(Input(code: "ab"), null).Keys);
        Assert.Contains("Code", VoucherAdminRules.Validate(Input(code: "KM 2026!"), null).Keys);
        Assert.Empty(VoucherAdminRules.Validate(Input(code: " km-2026 "), null));        // tự viết hoa, bỏ khoảng trắng
        Assert.Contains("Type", VoucherAdminRules.Validate(Input(type: VoucherType.FreeTicket), null).Keys);
        Assert.Contains("Value", VoucherAdminRules.Validate(Input(value: 500), null).Keys);
        Assert.Contains("Value", VoucherAdminRules.Validate(Input(type: VoucherType.Percent, value: 101), null).Keys);
        Assert.Empty(VoucherAdminRules.Validate(Input(type: VoucherType.Percent, value: 20), null));
        Assert.Contains("ValidUntil", VoucherAdminRules.Validate(Input(until: T0), null).Keys);
        Assert.Contains("UsageLimit", VoucherAdminRules.Validate(Input(limit: 0), null).Keys);
        Assert.Contains("MinBillAmount", VoucherAdminRules.Validate(Input(min: -1), null).Keys);
    }

    [Fact]
    public void Voucher_UsedVoucher_OnlyExpiryAndLimitChange_NonPromoReadOnly()
    {
        var used = new Voucher { Code = "KM2026", Type = VoucherType.Amount, Value = 50_000, MinBillAmount = 0, ValidFrom = T0, ValidUntil = T0.AddDays(30), UsageLimit = 100, UsedCount = 7, Source = VoucherSource.Promo, Active = true };
        Assert.True(VoucherAdminRules.TermsLocked(used));
        Assert.Empty(VoucherAdminRules.Validate(Input(until: T0.AddDays(60), limit: 200), used));
        Assert.Contains("Value", VoucherAdminRules.Validate(Input(value: 60_000), used).Keys);
        Assert.Contains("Type", VoucherAdminRules.Validate(Input(type: VoucherType.Percent, value: 50_000), used).Keys);
        Assert.Contains("UsageLimit", VoucherAdminRules.Validate(Input(limit: 5), used).Keys);
        var fresh = new Voucher { Code = "KM2027", Type = VoucherType.Amount, Value = 50_000, ValidFrom = T0, ValidUntil = T0.AddDays(1), UsageLimit = 10, Source = VoucherSource.Promo, Active = true };
        Assert.False(VoucherAdminRules.TermsLocked(fresh));
        Assert.Empty(VoucherAdminRules.Validate(Input(value: 70_000), fresh));
        Assert.False(VoucherAdminRules.Editable(new Voucher { Source = VoucherSource.Compensation }));
        Assert.True(VoucherAdminRules.TermsLocked(new Voucher { Source = VoucherSource.Corporate }));
    }

    [Fact]
    public void Voucher_Status_Order_And_RandomCode()
    {
        var v = new Voucher { ValidFrom = T0, ValidUntil = T0.AddDays(1), UsageLimit = 2, UsedCount = 0, Active = true };
        Assert.Equal(VoucherAdminRules.StatusUsable, VoucherAdminRules.Status(v, T0.AddHours(1)));
        Assert.Equal(VoucherAdminRules.StatusUpcoming, VoucherAdminRules.Status(v, T0.AddHours(-1)));
        Assert.Equal(VoucherAdminRules.StatusExpired, VoucherAdminRules.Status(v, T0.AddDays(1)));
        v.UsedCount = 2;
        Assert.Equal(VoucherAdminRules.StatusUsedUp, VoucherAdminRules.Status(v, T0.AddHours(1)));
        v.Active = false;
        Assert.Equal(VoucherAdminRules.StatusInactive, VoucherAdminRules.Status(v, T0.AddHours(1)));
        var code = VoucherAdminRules.RandomCode();
        Assert.Matches("^KM[A-HJ-NP-Z2-9]{6}$", code);
        Assert.True(VoucherAdminRules.IsCodeWellFormed(code));
        Assert.True(DeleteRules.Voucher(0, false, true).Allowed);
        Assert.False(DeleteRules.Voucher(3, false, true).Allowed);
        Assert.True(DeleteRules.Voucher(3, false, true).CanDeactivate);
        Assert.False(DeleteRules.Voucher(0, true, true).Allowed);
    }

    [Fact]
    public void PersonalDataMask_EmailAndPhone()
    {
        Assert.Equal("ng*********@gmail.com", PersonalDataMask.Email("nguyenthuha@gmail.com"));
        Assert.Equal("a*@x.vn", PersonalDataMask.Email("ab@x.vn"));
        Assert.Equal("090****567", PersonalDataMask.Phone("0901234567"));
        Assert.Equal("–", PersonalDataMask.Phone(null));
        Assert.Equal("–", PersonalDataMask.Email(""));
    }

    [Fact]
    public void ICalendar_EscapesFoldsAndUsesVietnamTimeZone()
    {
        var e = new CalendarEvent("HD1@fpolycinema.vn", new DateTime(2026, 11, 27, 19, 5, 0), new DateTime(2026, 11, 27, 21, 30, 0), "Phim; mới, hay",
            "FPoly Cinema Hà Nội, Tầng 5", new string('ê', 80) + "\nDòng 2", "https://x/tickets/HD1", T0);
        var ics = ICalendarBuilder.Build(e);
        Assert.StartsWith("BEGIN:VCALENDAR\r\n", ics);
        Assert.Contains("DTSTART;TZID=Asia/Ho_Chi_Minh:20261127T190500", ics);
        Assert.Contains("DTEND;TZID=Asia/Ho_Chi_Minh:20261127T213000", ics);
        Assert.Contains("DTSTAMP:20261127T030000Z", ics);
        Assert.Contains("SUMMARY:Phim\\; mới\\, hay", ics);
        Assert.Contains("TRIGGER:-PT60M", ics);
        Assert.All(ics.Split("\r\n"), line => Assert.True(Encoding.UTF8.GetByteCount(line) <= 75, line));
        // Gấp dòng rồi nối lại thì ra đúng mô tả đã thoát xuống dòng
        Assert.Contains("\\nDòng 2", ics.Replace("\r\n ", string.Empty));
    }

    [Fact]
    public void KpiComparison_SameTimeYesterday()
    {
        var now = new DateTime(2026, 11, 27, 10, 30, 0);
        Assert.Equal((new DateTime(2026, 11, 26), new DateTime(2026, 11, 26, 10, 30, 0)), KpiComparison.SameTimeYesterday(now.Date, now));
        Assert.Equal(25m, KpiComparison.ChangePercent(125, 100));
        Assert.Equal(-33.3m, KpiComparison.ChangePercent(2, 3));
        Assert.Null(KpiComparison.ChangePercent(10, 0));
    }
}

/// <summary>Tích hợp trên CSDL mẫu: voucher (tạo, khóa điều kiện khi đã dùng, xóa, nhật ký), khách hàng (xem ghi nhật ký, khóa cần lý do), nhắc phim, email vé, doanh thu theo rạp.</summary>
[Collection("Database")]
public class Phase8FeatureServiceTests : IClassFixture<Phase8DatabaseFixture>
{
    private readonly FakeClock _clock = new(Phase8DatabaseFixture.Now);
    private readonly CinemaRules _rules = new();

    public Phase8FeatureServiceTests(Phase8DatabaseFixture f) => DBUtil.Init(f.ConnectionString);

    private static int Manager => UserDAL.GetByEmail("manager@fpolycinema.vn")!.Id;

    [Fact]
    public void Voucher_CreateUpdateDelete_WritesAuditLog()
    {
        var svc = new VoucherAdminService(_clock);
        var code = "TEST-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var v = svc.Create(new VoucherInputData(code.ToLowerInvariant(), VoucherType.Percent, 15, 100_000, _clock.Now, _clock.Now.AddDays(10), 50), Manager);
        Assert.Equal((code, VoucherSource.Promo, (int?)null), (v.Code, v.Source, v.OwnerUserId));
        var dup = Assert.Throws<BusinessRuleException>(() => svc.Create(new VoucherInputData(code, VoucherType.Amount, 10_000, 0, _clock.Now, _clock.Now.AddDays(1), 1), Manager));
        Assert.Contains("Code", ((IDictionary<string, string>)dup.Details!).Keys);

        // Đã có lượt dùng: chỉ đổi hạn và số lượt
        DBUtil.ExecuteNonQuery("UPDATE Vouchers SET UsedCount = 3 WHERE Id = @1", new List<object> { v.Id });
        var bad = Assert.Throws<BusinessRuleException>(() => svc.Update(v.Id, new VoucherInputData(null, VoucherType.Percent, 20, 100_000, v.ValidFrom, v.ValidUntil, 50), Manager));
        Assert.Contains("Value", ((IDictionary<string, string>)bad.Details!).Keys);
        var ok = svc.Update(v.Id, new VoucherInputData(null, VoucherType.Percent, 15, 100_000, v.ValidFrom, v.ValidUntil.AddDays(5), 80), Manager);
        Assert.Equal(80, ok.UsageLimit);

        svc.SetActive(v.Id, false, Manager);
        Assert.False(VoucherDAL.GetById(v.Id)!.Active);
        Assert.True(svc.CheckDelete(v.Id).Allowed);                   // chưa gắn hóa đơn nào
        svc.Delete(v.Id, Manager);
        Assert.Null(VoucherDAL.GetById(v.Id));
        var logs = AuditLogDAL.GetAll().Where(l => l.EntityType == "Vouchers" && l.EntityId == v.Id.ToString()).Select(l => l.Action).ToList();
        Assert.Contains(AuditAction.VoucherCreated, logs);
        Assert.Contains(AuditAction.VoucherUpdated, logs);
        Assert.Contains(AuditAction.VoucherDeleted, logs);

        // Voucher đã gắn hóa đơn thì không xóa được
        var usedVoucher = VoucherDAL.GetAll().First(x => VoucherDAL.CountBills(x.Id) > 0);
        Assert.False(svc.CheckDelete(usedVoucher.Id).Allowed);
        Assert.Equal(ErrorCodes.DeleteBlocked, Assert.Throws<BusinessRuleException>(() => svc.Delete(usedVoucher.Id, Manager)).Code);
    }

    [Fact]
    public void Customer_SearchViewLogs_LockNeedsReason_LockedCannotLogin()
    {
        var svc = new CustomerAdminService(_clock, _rules);
        var page = svc.Search("TV00000001", null, null, 1, 20);
        var khach = Assert.Single(page.Items);
        Assert.Equal(Roles.Customer, khach.Role);
        Assert.DoesNotContain(svc.Search("manager@", null, null, 1, 20).Items, u => u.Role != Roles.Customer);

        var before = AuditLogDAL.GetAll().Count(l => l.Action == AuditAction.CustomerViewed);
        var profile = svc.View(khach.Id, Manager);
        Assert.Equal(khach.Id, profile.User.Id);
        Assert.Equal(before + 1, AuditLogDAL.GetAll().Count(l => l.Action == AuditAction.CustomerViewed));
        Assert.Equal(ErrorCodes.NotFound, Assert.Throws<BusinessRuleException>(() => svc.View(Manager, Manager)).Code);

        var target = UserDAL.GetByEmail("khach2@fpolycinema.vn")!;
        Assert.Equal(ErrorCodes.ValidationFailed, Assert.Throws<BusinessRuleException>(() => svc.SetActive(target.Id, false, "abc", Manager)).Code);
        svc.SetActive(target.Id, false, "Khách yêu cầu tạm khóa", Manager);
        try
        {
            Assert.False(UserDAL.GetById(target.Id)!.Active);
            Assert.Equal(LoginOutcome.Locked, new AuthService(_clock).Login(target.Email, "123456").Outcome);
            Assert.Contains(AuditLogDAL.GetAll(), l => l.Action == AuditAction.CustomerLocked && l.Detail!.Contains("Khách yêu cầu tạm khóa"));
        }
        finally
        {
            svc.SetActive(target.Id, true, "Mở lại sau khi kiểm tra", Manager);
        }
        Assert.True(UserDAL.GetById(target.Id)!.Active);
    }

    [Fact]
    public void AuditLog_SearchFiltersByActionAndText()
    {
        new VoucherAdminService(_clock).Create(new VoucherInputData("LOG-" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(), VoucherType.Amount, 10_000, 0, _clock.Now, _clock.Now.AddDays(1), 1), Manager);
        var range = new DateRange(_clock.Today.AddDays(-1), _clock.Today, StatisticsService.Custom);
        var svc = new AuditLogService();
        var r = svc.Search(range, AuditAction.VoucherCreated, null, null, "LOG-", 1, 20);
        Assert.NotEmpty(r.Items);
        Assert.All(r.Items, x => Assert.Equal(AuditAction.VoucherCreated, x.Action));
        Assert.Contains(svc.Actors(), a => a.Id == Manager);
        Assert.Contains("Vouchers", svc.EntityTypes());
        Assert.Empty(svc.Search(range, AuditAction.VoucherCreated, null, null, "khong-co-chuoi-nay", 1, 20).Items);
    }

    [Fact]
    public void MovieReminder_ToggleThenSendOnceWhenShowtimeOpens()
    {
        var email = new CapturingEmail();
        var svc = new MovieReminderService(_clock, email, NullLogger<MovieReminderService>.Instance);
        var khach = UserDAL.GetByEmail("khach@fpolycinema.vn")!;
        var movie = MovieDAL.GetAll().First(m => m.Active);
        Assert.True(svc.Toggle(khach.Id, movie.Id));
        Assert.True(svc.IsReminded(khach.Id, movie.Id));
        Assert.False(svc.Toggle(khach.Id, movie.Id));
        Assert.False(svc.IsReminded(khach.Id, movie.Id));
        Assert.True(svc.Toggle(khach.Id, movie.Id));

        // Phim mẫu đã có suất sau giờ hiện tại nên nhắc được gửi ngay, đúng một lần
        int sent = svc.SendDue();
        Assert.True(sent >= 1);
        Assert.Contains(email.Sent, m => m.To == khach.Email && m.Subject.Contains(movie.Title));
        Assert.NotNull(MovieReminderDAL.Find(khach.Id, movie.Id)!.NotifiedAt);
        Assert.Contains(NotificationDAL.ForUser(khach.Id), n => n.Title.Contains(movie.Title) && n.Link == $"/movies/{movie.Id}#lich-chieu");
        int count = email.Sent.Count;
        svc.SendDue();
        Assert.Equal(count, email.Sent.Count);
    }

    [Fact]
    public void TicketMailer_ConfirmsFinishedOnlineBill()
    {
        var email = new CapturingEmail();
        var mailer = new TicketMailer(email, new Microsoft.AspNetCore.Http.HttpContextAccessor(), NullLogger<TicketMailer>.Instance);
        var bill = BillDAL.GetAll().First(b => b.Channel == BillChannel.Online && b.Status == BillStatus.Finish && b.CustomerId != null);
        mailer.TicketConfirmed(bill.Id);
        var m = Assert.Single(email.Sent);
        Assert.Equal(UserDAL.GetById(bill.CustomerId!.Value)!.Email, m.To);
        Assert.Contains(bill.Code, m.Subject);
        Assert.Contains("Ghế:", m.Body);
        Assert.Contains($"/tickets/{bill.Code}", m.Body);
        mailer.Refunded(bill.Id, 100_000, "ví FPoly của bạn", "Bạn đã hủy đơn.");
        Assert.Contains(email.Sent, x => x.Subject.StartsWith("Hoàn tiền") && x.Body.Contains("100.000"));
        // Hóa đơn tại quầy không gửi email
        var pos = BillDAL.GetAll().First(b => b.Channel == BillChannel.Pos && b.Status == BillStatus.Finish);
        int n = email.Sent.Count;
        mailer.TicketConfirmed(pos.Id);
        Assert.Equal(n, email.Sent.Count);
    }

    [Fact]
    public void RevenueByCinema_SumsToChainKpi()
    {
        var from = _clock.Today.AddDays(-29);
        var to = _clock.Today.AddDays(1);
        var rows = StatisticDAL.RevenueByCinema(from, to);
        var kpi = StatisticDAL.Kpi(from, to, null);
        Assert.Equal(kpi.Revenue, rows.Sum(r => r.Total));
        Assert.Equal(kpi.Bills, rows.Sum(r => r.Bills));
        Assert.Equal(CinemaDAL.GetAll().Count, rows.Count);
    }

    private sealed class CapturingEmail : IEmailSender
    {
        public List<(string To, string Subject, string Body)> Sent { get; } = new();
        public void Send(string toEmail, string subject, string body) => Sent.Add((toEmail, subject, body));
    }
}

/// <summary>HTTP: trang A11–A13 chỉ quản lý rạp xem được; danh sách khách che dữ liệu; tệp .ics của vé; nút nhắc phim; KPI so với hôm qua.</summary>
[Collection("Database")]
public class Phase8FeatureWebTests
{
    private readonly SeededDatabaseFixture _db;

    public Phase8FeatureWebTests(SeededDatabaseFixture db)
    {
        _db = db;
        DBUtil.Init(db.ConnectionString);
    }

    private static HttpClient Client(WebAppFactory f) => f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    [Fact]
    public async Task AdminPages_ManagerOnly_RenderVietnamese_MaskCustomerData()
    {
        using var f = new WebAppFactory(_db.ConnectionString, tools: true);
        var mgr = Client(f);
        await mgr.GetAsync("/demo/switch-role?role=manager&returnUrl=%2Fme");
        var voucher = VoucherDAL.GetAll().First();
        var customer = UserDAL.GetByEmail("khach@fpolycinema.vn")!;
        var pages = new Dictionary<string, string>
        {
            ["/admin/vouchers"] = "Tạo voucher", ["/admin/vouchers/create"] = "Thể lệ chung", [$"/admin/vouchers/{voucher.Id}"] = "Hóa đơn đã gắn voucher",
            ["/admin/customers"] = "Khách hàng", [$"/admin/customers/{customer.Id}"] = "Lần xem này được ghi vào nhật ký",
            ["/admin/audit-log"] = "Xem hồ sơ khách", ["/admin"] = "Doanh thu hôm nay", ["/admin/reports"] = "Doanh thu theo rạp",
        };
        foreach (var (url, text) in pages)
        {
            var res = await mgr.GetAsync(url);
            Assert.True(res.StatusCode == HttpStatusCode.OK, $"{url} trả {(int)res.StatusCode}");
            var html = WebUtility.HtmlDecode(await res.Content.ReadAsStringAsync());
            Assert.Contains(text, html);
            var dupIds = Regex.Matches(html, "\\sid=\"([^\"]+)\"").Select(m => m.Groups[1].Value).GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            Assert.True(dupIds.Count == 0, $"{url} có id trùng: {string.Join(", ", dupIds)}");
        }
        // KPI có phần so sánh: phần trăm so với cùng giờ hôm qua, hoặc câu báo khi hôm qua chưa có số liệu (CSDL mẫu cũ hơn giờ thật)
        var dash = WebUtility.HtmlDecode(await (await mgr.GetAsync("/admin")).Content.ReadAsStringAsync());
        Assert.True(dash.Contains("so với cùng giờ hôm qua") || dash.Contains("Hôm qua cùng giờ chưa có"));
        // Danh sách che email, số điện thoại; trang chi tiết thì đầy đủ
        var list = WebUtility.HtmlDecode(await (await mgr.GetAsync("/admin/customers?q=TV00000001")).Content.ReadAsStringAsync());
        Assert.Contains(PersonalDataMask.Email(customer.Email), list);
        Assert.DoesNotContain(customer.Email, list);
        if (customer.Phone != null) Assert.DoesNotContain(customer.Phone, list);
        // Không có bộ lọc thì không hiện "Xóa bộ lọc" (tham số action từng bị gán tên action của MVC)
        Assert.DoesNotContain("Không có dòng nhật ký nào phù hợp", WebUtility.HtmlDecode(await (await mgr.GetAsync("/admin/audit-log")).Content.ReadAsStringAsync()));
        var csv = await mgr.GetAsync("/admin/audit-log/export");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        Assert.Contains("Xem hồ sơ khách", await csv.Content.ReadAsStringAsync());
        Assert.Equal("text/csv", (await mgr.GetAsync("/admin/reports/export?tab=cinemas")).Content.Headers.ContentType!.MediaType);

        var cashier = Client(f);
        await cashier.GetAsync("/demo/switch-role?role=cashier&returnUrl=%2Fme");
        foreach (var url in new[] { "/admin/vouchers", "/admin/customers", "/admin/audit-log" })
            Assert.NotEqual(HttpStatusCode.OK, (await cashier.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Ticket_CalendarIcs_And_PrintButton()
    {
        using var f = new WebAppFactory(_db.ConnectionString, tools: true);
        var c = Client(f);
        await c.GetAsync("/demo/switch-role?role=khach&returnUrl=%2F");
        var khach = UserDAL.GetByEmail("khach@fpolycinema.vn")!;
        var bill = BillDAL.GetAll().First(b => b.CustomerId == khach.Id && b.Channel == BillChannel.Online && b.Status == BillStatus.Finish);
        var page = WebUtility.HtmlDecode(await (await c.GetAsync($"/tickets/{bill.Code}")).Content.ReadAsStringAsync());
        Assert.Contains("Thêm vào lịch", page);
        Assert.Contains("In hoặc lưu PDF", page);
        var ics = await c.GetAsync($"/tickets/{bill.Code}/calendar.ics");
        Assert.Equal(HttpStatusCode.OK, ics.StatusCode);
        Assert.Equal("text/calendar", ics.Content.Headers.ContentType!.MediaType);
        var body = await ics.Content.ReadAsStringAsync();
        Assert.Contains("BEGIN:VEVENT", body);
        Assert.Contains(bill.Code, body.Replace("\r\n ", string.Empty));
        // Vé của khách khác thì không tải được
        var other = BillDAL.GetAll().First(b => b.CustomerId != null && b.CustomerId != khach.Id && b.Channel == BillChannel.Online && b.Status == BillStatus.Finish);
        Assert.NotEqual(HttpStatusCode.OK, (await c.GetAsync($"/tickets/{other.Code}/calendar.ics")).StatusCode);
    }
}
