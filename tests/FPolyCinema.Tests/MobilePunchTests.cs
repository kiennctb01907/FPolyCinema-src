using System.Text.Json;
using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;
using FPolyCinema.Web.Utils;
using Microsoft.AspNetCore.DataProtection;

namespace FPolyCinema.Tests;

/// <summary>Quy tắc thuần của SPEC 3.25: điều kiện chấm trên điện thoại, nhận diện không chọn tên (1:N), hiệu chỉnh và xử lý lần chấm gửi bù.</summary>
public class MobilePunchRulesTests
{
    private static readonly CinemaRules Rules = new();
    private static readonly GeoPoint Cinema = new(21.028511, 105.804817);

    /// <summary>Điểm cách rạp khoảng meters mét về phía bắc.</summary>
    private static PhoneLocation North(double meters, double accuracy = 20) => new(Cinema.Lat + meters / 111_195.0, Cinema.Lng, accuracy);

    [Fact]
    public void Phone_AllConditions()
    {
        var ok = new PhoneState(7, 1, true, false, "Máy của Lan");
        var r = MobilePunchRules.Check(7, 1, true, Cinema, ok, North(150), Rules);
        Assert.True(r.Ok);
        Assert.InRange(r.DistanceMeters!.Value, 148, 152);
        Assert.Equal(20, r.AccuracyMeters);

        // Rạp chưa bật, chưa có điện thoại, điện thoại người khác, chờ duyệt, rạp khác, đã thu hồi
        Assert.Contains(MobilePunchRules.Check(7, 1, false, Cinema, ok, North(10), Rules).Reasons, x => x.Contains("chưa bật"));
        Assert.Contains(MobilePunchRules.Check(7, 1, true, Cinema, null, North(10), Rules).Reasons, x => x.Contains("chưa được đăng ký"));
        Assert.Contains(MobilePunchRules.Check(8, 1, true, Cinema, ok, North(10), Rules).Reasons, x => x.Contains("người khác"));
        Assert.Contains(MobilePunchRules.Check(7, 1, true, Cinema, ok with { Approved = false }, North(10), Rules).Reasons, x => x.Contains("chờ quản lý rạp duyệt"));
        Assert.Contains(MobilePunchRules.Check(7, 2, true, Cinema, ok, North(10), Rules).Reasons, x => x.Contains("rạp khác"));
        Assert.Contains(MobilePunchRules.Check(7, 1, true, Cinema, ok with { Revoked = true }, North(10), Rules).Reasons, x => x.Contains("thu hồi"));

        // Vị trí: thiếu, sai số lớn, xa rạp (đủ lý do cùng lúc)
        Assert.Contains(MobilePunchRules.Check(7, 1, true, Cinema, ok, new PhoneLocation(null, null, null), Rules).Reasons, x => x.Contains("Chưa lấy được vị trí"));
        var bad = MobilePunchRules.Check(7, 1, true, Cinema, ok, North(450, 180), Rules);
        Assert.False(bad.Ok);
        Assert.Equal(2, bad.Reasons.Count);
        Assert.Contains(bad.Reasons, x => x.Contains("sai số 180 m"));
        Assert.Contains(bad.Reasons, x => x.Contains("cách rạp 45") && x.Contains("200 m"));
        Assert.Contains(MobilePunchRules.Check(7, 1, true, null, ok, North(10), Rules).Reasons, x => x.Contains("chưa có tọa độ"));
        Assert.NotNull(MobilePunchRules.NameError("A"));
        Assert.Null(MobilePunchRules.NameError("iPhone của Lan"));
    }

    [Fact]
    public void Identify_BestAboveThreshold_AndMargin()
    {
        var lan = FakeFaces.Base(11);
        var minh = FakeFaces.Base(12);
        var gallery = new[]
        {
            new FaceCandidate(1, new[] { FakeFaces.Shot(lan, 1), FakeFaces.Shot(lan, 2) }),
            new FaceCandidate(2, new[] { FakeFaces.Shot(minh, 3) }),
        };
        var r = FaceIdentifyRules.Identify(new FaceSample(FakeFaces.Shot(lan, 9), 0.9m, 0.9m), gallery, Rules);
        Assert.Equal(1, r.UserId);
        Assert.True(r.Best - r.Second >= (double)Rules.FaceIdentifyMargin);

        // Người lạ: không ai đủ giống
        var stranger = FaceIdentifyRules.Identify(new FaceSample(FakeFaces.Base(99), 0.9m, 0.9m), gallery, Rules);
        Assert.Null(stranger.UserId);
        Assert.Contains(stranger.Reasons, x => x.Contains("Không giống"));

        // Hai mẫu gần như nhau của hai người: không đoán
        var twins = new[] { new FaceCandidate(1, new[] { FakeFaces.Shot(lan, 1) }), new FaceCandidate(3, new[] { FakeFaces.Shot(lan, 2) }) };
        var t = FaceIdentifyRules.Identify(new FaceSample(FakeFaces.Shot(lan, 9), 0.9m, 0.9m), twins, Rules);
        Assert.Null(t.UserId);
        Assert.Contains(t.Reasons, x => x.Contains("hai người"));

        // Ảnh, màn hình (chống giả mạo dưới ngưỡng) và danh sách rỗng
        Assert.Null(FaceIdentifyRules.Identify(new FaceSample(FakeFaces.Shot(lan, 9), 0.1m, 0.9m), gallery, Rules).UserId);
        Assert.Null(FaceIdentifyRules.Identify(new FaceSample(FakeFaces.Shot(lan, 9), 0.9m, 0.9m), Array.Empty<FaceCandidate>(), Rules).UserId);
    }

    [Fact]
    public void Offline_AdjustTime_AndDecide()
    {
        var server = new DateTime(2026, 12, 16, 9, 0, 0);
        // Máy chậm 3 phút: giờ chấm cộng thêm 3 phút
        Assert.Equal(new DateTime(2026, 12, 16, 8, 5, 0), OfflinePunchRules.AdjustedAt(new DateTime(2026, 12, 16, 8, 2, 0), new DateTime(2026, 12, 16, 8, 57, 0), server));
        Assert.Contains("tương lai", OfflinePunchRules.TimeProblem(server.AddMinutes(1), server, false, Rules));
        Assert.Contains("24 giờ", OfflinePunchRules.TimeProblem(server.AddHours(-25), server, false, Rules));
        Assert.Contains("đã chốt", OfflinePunchRules.TimeProblem(server.AddHours(-2), server, true, Rules));
        Assert.Null(OfflinePunchRules.TimeProblem(server.AddHours(-2), server, false, Rules));
        Assert.True(OfflinePunchRules.ValidClientId("1b2c3d4e-aaaa"));
        Assert.False(OfflinePunchRules.ValidClientId("x'; drop"));

        var at = server.AddHours(-1);
        var none = new OfflineState(null, false, null, false);
        Assert.Equal(OfflineOutcome.In, OfflinePunchRules.Decide(true, at, none, Rules).Outcome);
        var open = new OfflineState(at.AddHours(-8), false, new AttendanceRules.LastPunch(at.AddHours(-8), true), false);
        Assert.Equal(OfflineOutcome.Out, OfflinePunchRules.Decide(true, at, open, Rules).Outcome);
        // Lặp lại trong vài phút: bỏ
        var repeat = new OfflineState(at.AddMinutes(-1), false, new AttendanceRules.LastPunch(at.AddMinutes(-1), true), false);
        Assert.Equal(OfflineOutcome.Drop, OfflinePunchRules.Decide(true, at, repeat, Rules).Outcome);
        // Không khớp mặt, còn giữ két, đã có lần chấm sau: chờ duyệt, chiều theo trạng thái lúc chấm
        var notMatched = OfflinePunchRules.Decide(false, at, open, Rules);
        Assert.Equal((OfflineOutcome.Pending, FacePunchDirection.Out), (notMatched.Outcome, notMatched.Direction));
        Assert.Equal(OfflineOutcome.Pending, OfflinePunchRules.Decide(true, at, open with { HoldsCash = true }, Rules).Outcome);
        var later = OfflinePunchRules.Decide(true, at, none with { LaterPunch = true }, Rules);
        Assert.Equal((OfflineOutcome.Pending, FacePunchDirection.In), (later.Outcome, later.Direction));
        // Lượt mở vào sau giờ chấm: trạng thái đã khác
        Assert.Equal(OfflineOutcome.Pending, OfflinePunchRules.Decide(true, at, new OfflineState(at.AddMinutes(30), false, null, false), Rules).Outcome);
        // Lượt mở quá AttendanceStaleHours giờ: coi như quên ra ca, lần chấm là vào ca
        var stale = new OfflineState(at.AddHours(-Rules.AttendanceStaleHours - 2), false, new AttendanceRules.LastPunch(at.AddHours(-Rules.AttendanceStaleHours - 2), true), false);
        Assert.Equal(OfflineOutcome.In, OfflinePunchRules.Decide(true, at, stale, Rules).Outcome);
    }
}

/// <summary>Chấm công trên điện thoại, nhận diện không chọn tên, nội dung đồng ý mới và gửi bù khi mất mạng trên CSDL (SPEC 3.25-01..10).</summary>
[Collection("Database")]
public class MobilePunchDbTests : IClassFixture<Phase8DatabaseFixture>
{
    private static readonly DateTime Day = new(2026, 11, 12);
    private static int _seq;
    private readonly CinemaRules _rules = new();
    private readonly FakeClock _clock = new(Day.AddHours(9));
    private readonly FaceTemplateProtector _protector = new(new EphemeralDataProtectionProvider());

    public MobilePunchDbTests(Phase8DatabaseFixture f) => DBUtil.Init(f.ConnectionString);

    private sealed record Branch(Cinema Cinema, User Cashier, User Gate, User ShiftManager, User Manager);

    private Branch NewBranch(bool coordinates = true)
    {
        int n = Interlocked.Increment(ref _seq);
        var c = new Cinema { City = "Hà Nội", Name = $"FPoly Điện thoại {n:D2}", Address = "Địa chỉ thử", Phone = "0240000000", Active = true };
        if (coordinates) (c.Latitude, c.Longitude) = (21.028511m, 105.804817m);
        CinemaDAL.Insert(c);
        User U(string p, string role)
        {
            var email = $"{p}{n}.mobile@fpolycinema.vn";
            UserDAL.Insert(new User { Email = email, FullName = $"{p} Điện thoại {n}", Role = role, CinemaId = c.Id, Active = true, Tier = LoyaltyTier.Member,
                BirthDate = new DateTime(1996, 1, 1), PasswordHash = PasswordUtil.Hash("123456"), CreatedAt = _clock.Now });
            return UserDAL.GetByEmail(email)!;
        }
        return new Branch(c, U("tn", Roles.POSCashier), U("sv", Roles.TicketInspector), U("qlc", Roles.ShiftManager), U("qlr", Roles.Manager));
    }

    private MobilePunchService Mobile() => new(_clock, _rules);
    private FaceAttendanceService Face() => new(_clock, _rules, _protector);
    private AttendanceService Attendance() => new(_clock, _rules);
    private static string Code(Action a) => Assert.Throws<BusinessRuleException>(a).Code;
    private static string[] Reasons(BusinessRuleException e) =>
        JsonSerializer.SerializeToElement(e.Details).GetProperty("reasons").EnumerateArray().Select(x => x.GetString()!).ToArray();
    private static PhoneLocation Near(double meters = 60) => new(21.028511 + meters / 111_195.0, 105.804817, 25);
    private static int Audits(string action, int id) => AuditLogDAL.GetAll().Count(a => a.Action == action && a.EntityId == id.ToString());

    /// <summary>Đăng ký và được duyệt một điện thoại cho u; trả về mã cookie.</summary>
    private string Phone(Branch b, User u)
    {
        var r = Mobile().Register(u.Id, b.Cinema.Id, "Điện thoại thử", null);
        Mobile().Approve(r.Phone.Id, b.Manager.Id, b.Cinema.Id);
        return r.Token;
    }

    [Fact]
    public void Settings_Register_Approve_Revoke()
    {
        var b = NewBranch();
        var svc = Mobile();
        // Rạp chưa có tọa độ thì không bật được; quản lý rạp khác không bật được
        var noCoords = NewBranch(coordinates: false);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.SetEnabled(noCoords.Cinema.Id, true, noCoords.Manager.Id, noCoords.Cinema.Id)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.SetEnabled(b.Cinema.Id, true, noCoords.Manager.Id, noCoords.Cinema.Id)));
        svc.SetEnabled(b.Cinema.Id, true, b.Manager.Id, b.Cinema.Id);
        Assert.True(CinemaDAL.GetById(b.Cinema.Id)!.MobilePunchEnabled);
        Assert.Equal(1, Audits(AuditAction.MobilePunchSettingsSaved, b.Cinema.Id));

        // Trình duyệt đang là máy của rạp thì không đăng ký làm điện thoại
        var kiosk = new KioskService(_clock).Register(b.Cinema.Id, "Máy phòng nhân viên", b.Manager.Id, b.Cinema.Id);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Register(b.Gate.Id, b.Cinema.Id, "Máy của tôi", kiosk.Token)));
        Assert.Equal(ErrorCodes.ValidationFailed, Code(() => svc.Register(b.Gate.Id, b.Cinema.Id, "A", null)));
        Assert.Equal(ErrorCodes.AccessDenied, Code(() => svc.Register(b.Gate.Id, NewBranch().Cinema.Id, "Máy của tôi", null)));

        // Mỗi người một yêu cầu chờ duyệt: đăng ký mới thì yêu cầu cũ bị thu hồi
        var first = svc.Register(b.Gate.Id, b.Cinema.Id, "Máy cũ", null);
        var second = svc.Register(b.Gate.Id, b.Cinema.Id, "Máy mới", null);
        Assert.NotNull(AttendanceKioskDAL.GetById(first.Phone.Id)!.RevokedAt);
        Assert.Equal(second.Phone.Id, Assert.Single(AttendanceKioskDAL.PhonesOf(b.Gate.Id)).Id);
        Assert.Equal(1, Audits(AuditAction.DeviceRegistered, second.Phone.Id));
        // Điện thoại không bao giờ là máy của rạp
        Assert.Null(KioskService.Find(second.Token));
        Assert.Equal(ErrorCodes.KioskRequired, Code(() => new KioskService(_clock).Require(second.Token)));

        // Không tự duyệt điện thoại của mình; quản lý rạp khác không thấy
        var mine = svc.Register(b.Manager.Id, b.Cinema.Id, "Máy quản lý", null);
        Assert.Equal(ErrorCodes.SelfApprovalNotAllowed, Code(() => svc.Approve(mine.Phone.Id, b.Manager.Id, b.Cinema.Id)));
        Assert.Equal(ErrorCodes.NotFound, Code(() => svc.Approve(second.Phone.Id, noCoords.Manager.Id, noCoords.Cinema.Id)));
        svc.Approve(second.Phone.Id, b.Manager.Id, b.Cinema.Id);
        Assert.Equal(1, Audits(AuditAction.DeviceApproved, second.Phone.Id));
        var page = svc.Mine(b.Gate.Id, b.Cinema.Id, second.Token, null);
        Assert.True(page.CanPunch);
        Assert.Equal(second.Phone.Id, MobilePunchService.Manage(b.Cinema.Id).Active.Single(p => p.OwnerUserId == b.Gate.Id).Id);

        // Duyệt điện thoại mới thì điện thoại đang dùng trước đó bị thu hồi
        var third = svc.Register(b.Gate.Id, b.Cinema.Id, "Máy thay thế", null);
        svc.Approve(third.Phone.Id, b.Manager.Id, b.Cinema.Id);
        Assert.NotNull(AttendanceKioskDAL.GetById(second.Phone.Id)!.RevokedAt);
        Assert.False(svc.Mine(b.Gate.Id, b.Cinema.Id, second.Token, null).CanPunch);

        // Quản lý thu hồi; nhân viên tự gỡ
        svc.Revoke(third.Phone.Id, b.Manager.Id, b.Cinema.Id);
        Assert.Empty(AttendanceKioskDAL.PhonesOf(b.Gate.Id));
        var c = svc.Register(b.Cashier.Id, b.Cinema.Id, "Máy thu ngân", null);
        svc.Remove(b.Cashier.Id);
        Assert.NotNull(AttendanceKioskDAL.GetById(c.Phone.Id)!.RevokedAt);
        Assert.True(Audits(AuditAction.DeviceRevoked, c.Phone.Id) >= 1);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => svc.Remove(b.Cashier.Id)));
    }

    [Fact]
    public void ClockInOutAndBreak_OnPhone_WithLocation()
    {
        var b = NewBranch();
        var svc = Mobile();
        var token = Phone(b, b.Gate);
        // Rạp chưa bật: báo đủ lý do
        var off = Assert.Throws<BusinessRuleException>(() => svc.Require(token, b.Gate.Id, b.Cinema.Id, Near()));
        Assert.Equal(ErrorCodes.PunchLocationInvalid, off.Code);
        Assert.Contains(Reasons(off), x => x.Contains("chưa bật"));
        svc.SetEnabled(b.Cinema.Id, true, b.Manager.Id, b.Cinema.Id);
        // Xa rạp, sai số lớn; người khác cầm điện thoại này
        var far = Assert.Throws<BusinessRuleException>(() => svc.Require(token, b.Gate.Id, b.Cinema.Id, new PhoneLocation(21.04, 105.804817, 150)));
        Assert.Equal(2, Reasons(far).Length);
        Assert.Contains(Reasons(Assert.Throws<BusinessRuleException>(() => svc.Require(token, b.Cashier.Id, b.Cinema.Id, Near()))), x => x.Contains("người khác"));

        var att = Attendance();
        var a = att.ClockIn(b.Gate.Id, b.Cinema.Id, svc.Require(token, b.Gate.Id, b.Cinema.Id, Near(60)));
        Assert.Equal(AttendanceSource.Mobile, a.Source);
        _clock.Now = Day.AddHours(12);
        att.StartBreak(b.Gate.Id, b.Cinema.Id, svc.Require(token, b.Gate.Id, b.Cinema.Id, Near(80)));
        _clock.Now = Day.AddHours(12).AddMinutes(35);
        att.EndBreak(b.Gate.Id, svc.Require(token, b.Gate.Id, b.Cinema.Id, Near(80)));
        _clock.Now = Day.AddHours(17);
        att.ClockOut(b.Gate.Id, svc.Require(token, b.Gate.Id, b.Cinema.Id, Near(40)));
        var punches = MobilePunchDAL.ByAttendances(new[] { a.Id });
        Assert.Equal(new[] { MobilePunchAction.In, MobilePunchAction.BreakStart, MobilePunchAction.BreakEnd, MobilePunchAction.Out }, punches.Select(p => p.Action).ToArray());
        Assert.InRange(punches[0].DistanceMeters, 55, 65);
        Assert.Equal(25, punches[0].AccuracyMeters);
        Assert.Equal(_clock.Now, AttendanceKioskDAL.PhonesOf(b.Gate.Id).Single().LastSeenAt);
        // Trang chấm công của quản lý: nguồn Điện thoại kèm các lần bấm (UI A17-08)
        var line = att.Day(b.Cinema.Id, Day, b.Cinema.Id).Single(l => l.Attendance?.Id == a.Id);
        Assert.Equal(4, line.MobilePunches.Count);
        Assert.Equal(35, line.BreakCheck.TotalMinutes);
    }

    [Fact]
    public void FaceOnPhone_NeedsNewConsent_Identify_NoName()
    {
        var b = NewBranch();
        var kiosk = new KioskService(_clock).Register(b.Cinema.Id, "Máy phòng nhân viên", b.Manager.Id, b.Cinema.Id).Kiosk;
        var face = Face();
        var gate = FakeFaces.Base(7001);
        var cashier = FakeFaces.Base(7002);
        face.Enroll(kiosk, b.ShiftManager.Id, b.Gate.Id, true, FakeFaces.Samples(gate, 70010), FakeFaces.Photo);
        face.Enroll(kiosk, b.ShiftManager.Id, b.Cashier.Id, true, FakeFaces.Samples(cashier, 70020), FakeFaces.Photo);

        // Nhận ra không cần chọn tên: chấm như đã chọn tên
        var r = face.Identify(kiosk, FakeFaces.Json(FakeFaces.Shot(gate, 5)), 0.92m, 0.9m, FakeFaces.Photo);
        Assert.Equal((FacePunchDirection.In, b.Gate.FullName), (r.Direction, r.UserName));
        // Người lạ: không ghi lần thử của ai
        int before = FacePunchDAL.GetAll().Count;
        var miss = Assert.Throws<BusinessRuleException>(() => face.Identify(kiosk, FakeFaces.Json(FakeFaces.Base(7999)), 0.92m, 0.9m, FakeFaces.Photo));
        Assert.Equal((ErrorCodes.FaceNotMatched, FaceAttendanceService.NotIdentifiedMessage), (miss.Code, miss.Message));
        Assert.Equal(before, FacePunchDAL.GetAll().Count);

        // Đồng ý bản cũ: không nằm trong danh sách 1:N, không dùng khuôn mặt trên điện thoại; đồng ý lại thì được (không lấy mẫu lại)
        FaceEnrollmentDAL.UpdateConsent(b.Cashier.Id, "2026-12", Day.AddDays(-5));
        Assert.True(face.Mine(b.Cashier.Id).ConsentOutdated);
        _clock.Now = Day.AddHours(9).AddMinutes(10);
        Assert.Equal(ErrorCodes.FaceNotMatched, Code(() => face.Identify(kiosk, FakeFaces.Json(FakeFaces.Shot(cashier, 6)), 0.92m, 0.9m, FakeFaces.Photo)));
        var mobile = Mobile();
        mobile.SetEnabled(b.Cinema.Id, true, b.Manager.Id, b.Cinema.Id);
        var token = Phone(b, b.Cashier);
        var ctx = mobile.Require(token, b.Cashier.Id, b.Cinema.Id, Near());
        Assert.Equal(ErrorCodes.FaceNotAllowed, Code(() => face.Punch(ctx.Phone, b.Cashier.Id, FakeFaces.Json(FakeFaces.Shot(cashier, 7)), 0.92m, 0.9m, FakeFaces.Photo, ctx)));
        face.AcceptNewConsent(b.Cashier.Id);
        Assert.False(face.Mine(b.Cashier.Id).ConsentOutdated);
        Assert.Equal(ErrorCodes.InvalidTransition, Code(() => face.AcceptNewConsent(b.Cashier.Id)));
        Assert.Contains(AuditLogDAL.GetAll(), l => l.Action == AuditAction.FaceConsentUpdated && l.Detail!.Contains("2026-12-15"));

        // Khuôn mặt trên điện thoại: Source MOBILE, FacePunches ghi máy là điện thoại, MobilePunches có vị trí
        var p = face.Punch(ctx.Phone, b.Cashier.Id, FakeFaces.Json(FakeFaces.Shot(cashier, 8)), 0.92m, 0.9m, FakeFaces.Photo, ctx);
        Assert.Equal(FacePunchDirection.In, p.Direction);
        var open = AttendanceDAL.GetOpenByUser(b.Cashier.Id)!;
        Assert.Equal(AttendanceSource.Mobile, open.Source);
        Assert.Equal(ctx.Phone.Id, FacePunchDAL.GetAll().Last(x => x.UserId == b.Cashier.Id).KioskId);
        Assert.Single(MobilePunchDAL.ByAttendances(new[] { open.Id }));
        // Nhân viên đã đăng ký khuôn mặt không tự bấm Vào ca không qua khuôn mặt
        Assert.Equal(ErrorCodes.FaceNotAllowed, Code(() => Attendance().ClockOut(b.Cashier.Id, ctx)));
    }

    [Fact]
    public void OfflineSync_RecordsPendingDropsAndIsIdempotent()
    {
        var b = NewBranch();
        var kiosk = new KioskService(_clock).Register(b.Cinema.Id, "Máy phòng nhân viên", b.Manager.Id, b.Cinema.Id).Kiosk;
        var face = Face();
        var gate = FakeFaces.Base(8001);
        var cashier = FakeFaces.Base(8002);
        face.Enroll(kiosk, b.ShiftManager.Id, b.Gate.Id, true, FakeFaces.Samples(gate, 80010), FakeFaces.Photo);
        face.Enroll(kiosk, b.ShiftManager.Id, b.Cashier.Id, true, FakeFaces.Samples(cashier, 80020), FakeFaces.Photo);
        string D(double[] v) => FakeFaces.Json(v);

        // Máy chậm 2 phút: lúc gửi máy báo 09:58, máy chủ 10:00
        _clock.Now = Day.AddHours(10);
        var clientNow = Day.AddHours(9).AddMinutes(58);
        var items = new List<OfflinePunchInput>
        {
            new("off-gate-in-0001", null, D(FakeFaces.Shot(gate, 1)), 0.92m, 0.9m, FakeFaces.Photo, Day.AddHours(8).AddMinutes(1)),          // nhận ra, vào ca 08:03
            new("off-gate-rep-0002", b.Gate.Id, D(FakeFaces.Shot(gate, 2)), 0.92m, 0.9m, FakeFaces.Photo, Day.AddHours(8).AddMinutes(2)),     // lặp lại: bỏ
            new("off-cash-bad-0003", b.Cashier.Id, D(FakeFaces.Shot(gate, 3)), 0.92m, 0.9m, FakeFaces.Photo, Day.AddHours(8).AddMinutes(10)), // không khớp: chờ duyệt
            new("off-stranger-0004", null, D(FakeFaces.Base(8999)), 0.92m, 0.9m, FakeFaces.Photo, Day.AddHours(8).AddMinutes(20)),           // không nhận ra: bỏ
            new("off-future-00005", b.Gate.Id, D(FakeFaces.Shot(gate, 4)), 0.92m, 0.9m, FakeFaces.Photo, Day.AddHours(10).AddMinutes(30)),    // tương lai: bỏ
            new("off-gate-out-0006", b.Gate.Id, D(FakeFaces.Shot(gate, 5)), 0.92m, 0.9m, FakeFaces.Photo, Day.AddHours(9).AddMinutes(40)),    // ra ca 09:42
        };
        var r = face.Sync(kiosk, clientNow, items).ToDictionary(x => x.ClientPunchId);
        Assert.Equal("RECORDED", r["off-gate-in-0001"].Status);
        Assert.Equal("DROPPED", r["off-gate-rep-0002"].Status);
        Assert.Equal("PENDING", r["off-cash-bad-0003"].Status);
        Assert.Equal("DROPPED", r["off-stranger-0004"].Status);
        Assert.Contains("tương lai", r["off-future-00005"].Message);
        Assert.Equal("RECORDED", r["off-gate-out-0006"].Status);

        var a = AttendanceDAL.InBetween(b.Cinema.Id, b.Gate.Id, Day, Day.AddDays(1)).Single();
        Assert.Equal((Day.AddHours(8).AddMinutes(3), (DateTime?)Day.AddHours(9).AddMinutes(42), AttendanceSource.Face), (a.ClockInAt, a.ClockOutAt, a.Source));
        var rec = FacePunchDAL.GetAll().Single(p => p.ClientPunchId == "off-gate-in-0001");
        Assert.True(rec.Offline);
        Assert.Equal(Day.AddHours(8).AddMinutes(1), rec.ClientAt);
        var pending = FacePunchDAL.PendingByCinema(b.Cinema.Id).Single();
        Assert.Equal((b.Cashier.Id, FacePunchDirection.In, true), (pending.Punch.UserId, pending.Punch.Direction, pending.Punch.Offline));
        // Lượt gửi bù chờ duyệt không chặn chấm thường
        Assert.Null(FacePunchDAL.PendingOf(b.Cashier.Id));

        // Gửi lại: trả kết quả cũ, không ghi thêm
        int count = FacePunchDAL.GetAll().Count;
        var again = face.Sync(kiosk, clientNow, items.Take(3).ToList()).ToDictionary(x => x.ClientPunchId);
        Assert.Equal("RECORDED", again["off-gate-in-0001"].Status);
        Assert.Equal("PENDING", again["off-cash-bad-0003"].Status);
        Assert.Equal(count, FacePunchDAL.GetAll().Count);

        // Quản lý duyệt lượt gửi bù như lượt chờ duyệt thường
        var approved = face.Approve(pending.Punch.Id, b.ShiftManager.Id, b.Cinema.Id);
        Assert.Equal(Day.AddHours(8).AddMinutes(12), approved.ClockInAt);
        // Điện thoại không gửi bù được
        var mobile = Mobile();
        var phone = mobile.Register(b.Gate.Id, b.Cinema.Id, "Máy của tôi", null).Phone;
        Assert.Equal(ErrorCodes.KioskRequired, Code(() => face.Sync(phone, clientNow, items)));
    }
}
