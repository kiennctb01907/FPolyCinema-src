using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Services;

/// <summary>Một lần chấm trên điện thoại đã đạt điều kiện: điện thoại và kết quả xét vị trí (SPEC 3.25-04).</summary>
public sealed record MobileContext(AttendanceKiosk Phone, PhoneCheck Check);

/// <summary>Điện thoại vừa đăng ký và mã thiết bị gốc (chỉ trả về một lần để ghi cookie).</summary>
public sealed record PhoneRegistration(AttendanceKiosk Phone, string Token);

/// <summary>Khối "Điện thoại chấm công" trên trang chấm công của nhân viên (UI P9-11).</summary>
/// <param name="ThisBrowser">Điện thoại của chính người này ứng với cookie fpc_device của trình duyệt đang xem (chưa thu hồi).</param>
/// <param name="Active">Điện thoại đang dùng của người này (đã duyệt).</param>
/// <param name="Pending">Yêu cầu đang chờ duyệt của người này.</param>
/// <param name="IsKiosk">Trình duyệt này là máy của rạp nên không đăng ký làm điện thoại được.</param>
public sealed record MyPhone(bool CinemaEnabled, bool CinemaHasCoordinates, AttendanceKiosk? ThisBrowser, AttendanceKiosk? Active, AttendanceKiosk? Pending, bool IsKiosk)
{
    /// <summary>Trình duyệt này chấm được trên điện thoại (còn phải xét vị trí lúc bấm).</summary>
    public bool CanPunch => CinemaEnabled && ThisBrowser is { ApprovedAt: not null };
}

/// <summary>Khối điện thoại ở trang quản lý chấm công khuôn mặt (UI A23-04).</summary>
public sealed record PhoneManage(Cinema Cinema, List<AttendanceKiosk> Pending, List<AttendanceKiosk> Active);

/// <summary>
/// Chấm công trên điện thoại (SPEC 3.25-01..04, 3.25-10). Điện thoại là một dòng AttendanceKiosks có OwnerUserId, nhận ra bằng cookie HttpOnly
/// fpc_device chứa mã ngẫu nhiên 32 byte (CSDL chỉ lưu SHA-256). Điện thoại cá nhân không bao giờ được coi là máy của rạp.
/// </summary>
public class MobilePunchService
{
    public const string CookieName = "fpc_device";
    public const int CookieDays = 400;

    private readonly IClock _clock;
    private readonly CinemaRules _rules;

    public MobilePunchService(IClock clock, CinemaRules rules)
    {
        _clock = clock;
        _rules = rules;
    }

    /// <summary>Điện thoại chưa thu hồi ứng với mã trong cookie (đã duyệt hay chưa), hoặc null. Không ghi gì.</summary>
    public static AttendanceKiosk? Find(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var k = AttendanceKioskDAL.ByTokenHash(FaceRules.HashToken(token));
        return k == null || !k.IsPhone || k.RevokedAt != null ? null : k;
    }

    private static PhoneState? State(AttendanceKiosk? k) =>
        k is { OwnerUserId: int owner } ? new PhoneState(owner, k.CinemaId, k.ApprovedAt != null, k.RevokedAt != null, k.Name) : null;

    public MyPhone Mine(int userId, int cinemaId, string? phoneToken, string? kioskToken)
    {
        var cinema = CinemaDAL.GetById(cinemaId);
        var phones = AttendanceKioskDAL.PhonesOf(userId);
        var mine = Find(phoneToken) is { } t && t.OwnerUserId == userId ? t : null;
        return new MyPhone(cinema?.MobilePunchEnabled == true, cinema?.HasCoordinates == true, mine,
            phones.FirstOrDefault(p => p.ApprovedAt != null), phones.FirstOrDefault(p => p.ApprovedAt == null), KioskService.Find(kioskToken) != null);
    }

    /// <summary>
    /// Nhân viên đăng ký trình duyệt đang dùng làm điện thoại chấm công (SPEC 3.25-02): chờ quản lý rạp duyệt; yêu cầu chờ duyệt cũ bị thu hồi.
    /// Trình duyệt đang là máy của rạp thì không đăng ký được.
    /// </summary>
    public PhoneRegistration Register(int userId, int cinemaId, string? name, string? kioskToken)
    {
        if (KioskService.Find(kioskToken) != null)
            throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Trình duyệt này đang là máy chấm công của rạp nên không đăng ký làm điện thoại cá nhân được.");
        if (MobilePunchRules.NameError(name) is { } err) throw FieldErrors.Of("name", err);
        var u = UserDAL.GetById(userId) ?? throw CategoryService.NotFound();
        if (!RoleRouting.IsStaff(u.Role) || u.CinemaId != cinemaId)
            throw new BusinessRuleException(ErrorCodes.AccessDenied, "Chỉ nhân viên của rạp đăng ký điện thoại chấm công cho rạp mình.");
        var now = _clock.Now;
        var token = FaceRules.NewToken();
        var k = new AttendanceKiosk
        {
            CinemaId = cinemaId, Name = name!.Trim(), TokenHash = FaceRules.HashToken(token), CreatedBy = userId, CreatedAt = now, OwnerUserId = userId,
        };
        DBUtil.InTransaction((conn, tx) =>
        {
            foreach (var old in AttendanceKioskDAL.PhonesOf(userId, conn, tx).Where(p => p.ApprovedAt == null))
                RevokeCore(old, userId, "Thay bằng yêu cầu đăng ký mới", now, conn, tx);
            AttendanceKioskDAL.Insert(k, conn, tx);
            Audit(userId, AuditAction.DeviceRegistered, k.Id, $"{u.FullName} đăng ký điện thoại chấm công \"{k.Name}\" cho {CinemaDAL.GetById(cinemaId, conn, tx)?.Name}, chờ duyệt", now, conn, tx);
            return 0;
        });
        return new PhoneRegistration(k, token);
    }

    private static AttendanceKiosk LoadPhone(int id, int? scopeCinemaId, SqlConnection conn, SqlTransaction tx)
    {
        var k = AttendanceKioskDAL.GetById(id, conn, tx);
        if (k == null || !k.IsPhone || !CinemaScopeRules.CanAccess(scopeCinemaId, k.CinemaId)) throw CategoryService.NotFound("Không tìm thấy điện thoại này.");
        if (k.RevokedAt != null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Điện thoại này đã bị thu hồi.");
        return k;
    }

    private static string Owner(AttendanceKiosk k, SqlConnection conn, SqlTransaction tx) => UserDAL.GetById(k.OwnerUserId!.Value, conn, tx)?.FullName ?? string.Empty;

    /// <summary>Quản lý rạp duyệt điện thoại chờ duyệt (SPEC 3.25-03): không duyệt của chính mình; điện thoại đang dùng trước đó của người đó bị thu hồi.</summary>
    public void Approve(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var k = LoadPhone(id, scopeCinemaId, conn, tx);
            ApprovalRules.EnsureDifferentApprover(k.OwnerUserId!.Value, by);
            if (k.ApprovedAt != null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Điện thoại này đã được duyệt.");
            foreach (var old in AttendanceKioskDAL.PhonesOf(k.OwnerUserId.Value, conn, tx).Where(p => p.Id != k.Id && p.ApprovedAt != null))
                RevokeCore(old, by, "Thay bằng điện thoại mới được duyệt", now, conn, tx);
            k.ApprovedBy = by;
            k.ApprovedAt = now;
            AttendanceKioskDAL.Update(k, conn, tx);
            Audit(by, AuditAction.DeviceApproved, k.Id, $"Duyệt điện thoại chấm công \"{k.Name}\" của {Owner(k, conn, tx)}", now, conn, tx);
            return 0;
        });
    }

    /// <summary>Quản lý rạp từ chối yêu cầu chờ duyệt hoặc thu hồi điện thoại đang dùng (SPEC 3.25-03).</summary>
    public void Revoke(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var k = LoadPhone(id, scopeCinemaId, conn, tx);
            RevokeCore(k, by, k.ApprovedAt == null ? "Từ chối yêu cầu đăng ký" : "Quản lý thu hồi", now, conn, tx);
            return 0;
        });
    }

    /// <summary>Nhân viên tự gỡ điện thoại của mình (đang dùng và chờ duyệt).</summary>
    public void Remove(int userId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var phones = AttendanceKioskDAL.PhonesOf(userId, conn, tx);
            if (phones.Count == 0) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Bạn chưa đăng ký điện thoại chấm công nào.");
            foreach (var k in phones) RevokeCore(k, userId, "Nhân viên tự gỡ", now, conn, tx);
            return 0;
        });
    }

    private static void RevokeCore(AttendanceKiosk k, int by, string why, DateTime now, SqlConnection conn, SqlTransaction tx)
    {
        k.RevokedBy = by;
        k.RevokedAt = now;
        AttendanceKioskDAL.Update(k, conn, tx);
        Audit(by, AuditAction.DeviceRevoked, k.Id, $"{why}: điện thoại chấm công \"{k.Name}\" của {Owner(k, conn, tx)}", now, conn, tx);
    }

    /// <summary>Quản lý rạp bật hoặc tắt chấm công trên điện thoại cho rạp mình (SPEC 3.25-01); rạp chưa có tọa độ thì không bật được.</summary>
    public void SetEnabled(int cinemaId, bool enabled, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var c = CinemaDAL.GetById(cinemaId, conn, tx) ?? throw CategoryService.NotFound("Không tìm thấy rạp.");
            if (enabled && !c.HasCoordinates)
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Rạp chưa có tọa độ nên chưa bật chấm công trên điện thoại được. Bạn nhập tọa độ ở trang Rạp trước.");
            if (c.MobilePunchEnabled == enabled) return 0;
            c.MobilePunchEnabled = enabled;
            CinemaDAL.Update(c, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.MobilePunchSettingsSaved, EntityType = "Cinemas", EntityId = c.Id.ToString(),
                Detail = $"{(enabled ? "Bật" : "Tắt")} chấm công trên điện thoại ở {c.Name} (bán kính {_rules.MobilePunchRadiusMeters} m)", CreatedAt = now,
            }, conn, tx);
            return 0;
        });
    }

    /// <summary>
    /// Xét một lần chấm trên điện thoại (SPEC 3.25-04): đạt thì trả về điện thoại và vị trí, ghi lần dùng gần nhất; không đạt thì
    /// PUNCH_LOCATION_INVALID kèm đủ lý do, khoảng cách và sai số.
    /// </summary>
    public MobileContext Require(string? token, int userId, int cinemaId, PhoneLocation location)
    {
        var cinema = CinemaDAL.GetById(cinemaId) ?? throw CategoryService.NotFound("Không tìm thấy rạp.");
        var phone = Find(token);
        var check = MobilePunchRules.Check(userId, cinemaId, cinema.MobilePunchEnabled, GeoDistance.Of(cinema.Latitude, cinema.Longitude), State(phone), location, _rules);
        if (!check.Ok)
            throw new BusinessRuleException(ErrorCodes.PunchLocationInvalid, "Chưa chấm được trên điện thoại: " + string.Join(" ", check.Reasons),
                new { reasons = check.Reasons, distance = check.DistanceMeters, accuracy = check.AccuracyMeters });
        phone!.LastSeenAt = _clock.Now;
        AttendanceKioskDAL.Touch(phone.Id, phone.LastSeenAt.Value);
        return new MobileContext(phone, check);
    }

    /// <summary>Ghi một lần bấm thành công trên điện thoại kèm vị trí (MobilePunches).</summary>
    public static void Record(MobileContext m, Attendance a, string action, DateTime at, SqlConnection conn, SqlTransaction tx) =>
        MobilePunchDAL.Insert(new MobilePunch
        {
            AttendanceId = a.Id, UserId = a.UserId, CinemaId = a.CinemaId, KioskId = m.Phone.Id, Action = action, PunchAt = at,
            Latitude = Math.Round((decimal)m.Check.Point!.Value.Lat, 6), Longitude = Math.Round((decimal)m.Check.Point.Value.Lng, 6),
            AccuracyMeters = m.Check.AccuracyMeters ?? 0, DistanceMeters = m.Check.DistanceMeters ?? 0,
        }, conn, tx);

    /// <summary>Điện thoại chờ duyệt và đang dùng của một rạp (UI A23-04).</summary>
    public static PhoneManage Manage(int cinemaId)
    {
        var c = CinemaDAL.GetById(cinemaId) ?? throw CategoryService.NotFound("Không tìm thấy rạp.");
        var phones = AttendanceKioskDAL.PhonesByCinema(cinemaId);
        return new PhoneManage(c, phones.Where(p => p.ApprovedAt == null).ToList(), phones.Where(p => p.ApprovedAt != null).ToList());
    }

    private static void Audit(int by, string action, int kioskId, string detail, DateTime now, SqlConnection conn, SqlTransaction tx) =>
        AuditLogDAL.Insert(new AuditLog { UserId = by, Action = action, EntityType = "AttendanceKiosks", EntityId = kioskId.ToString(), Detail = detail, CreatedAt = now }, conn, tx);
}
