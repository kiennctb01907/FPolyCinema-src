using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>Máy chấm công vừa đăng ký và mã thiết bị gốc (chỉ trả về một lần để ghi cookie).</summary>
public sealed record KioskRegistration(AttendanceKiosk Kiosk, string Token);

/// <summary>
/// Máy chấm công (SPEC 3.20-01): trình duyệt đã đăng ký của một rạp, nhận ra bằng cookie fpc_kiosk chứa mã thiết bị ngẫu nhiên.
/// Cơ sở dữ liệu chỉ lưu SHA-256 của mã; máy đã thu hồi hoặc không có mã hợp lệ thì KIOSK_REQUIRED.
/// </summary>
public class KioskService
{
    public const string CookieName = "fpc_kiosk";
    public const int CookieDays = 400;
    public const string RequiredMessage = "Trình duyệt này chưa được đăng ký làm máy chấm công của rạp, hoặc máy đã bị thu hồi. Bạn nhờ quản lý rạp đăng ký lại ở trang Chấm công khuôn mặt.";

    private readonly IClock _clock;

    public KioskService(IClock clock) => _clock = clock;

    /// <summary>Đăng ký trình duyệt đang dùng làm máy chấm công của rạp (chỉ quản lý rạp trong phạm vi).</summary>
    public KioskRegistration Register(int cinemaId, string? name, int by, int? scopeCinemaId)
    {
        CinemaScopeRules.EnsureAccess(scopeCinemaId, cinemaId);
        if (FaceRules.KioskNameError(name) is { } err) throw FieldErrors.Of("name", err);
        if (CinemaDAL.GetById(cinemaId) == null) throw CategoryService.NotFound("Không tìm thấy rạp.");
        var now = _clock.Now;
        var token = FaceRules.NewToken();
        var k = new AttendanceKiosk { CinemaId = cinemaId, Name = name!.Trim(), TokenHash = FaceRules.HashToken(token), CreatedBy = by, CreatedAt = now, LastSeenAt = now };
        DBUtil.InTransaction((conn, tx) =>
        {
            AttendanceKioskDAL.Insert(k, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.KioskRegistered, EntityType = "AttendanceKiosks", EntityId = k.Id.ToString(),
                Detail = $"Đăng ký máy chấm công \"{k.Name}\" cho {CinemaDAL.GetById(cinemaId, conn, tx)?.Name}", CreatedAt = now,
            }, conn, tx);
            return 0;
        });
        return new KioskRegistration(k, token);
    }

    /// <summary>Thu hồi máy: mã thiết bị không còn dùng được nữa.</summary>
    public void Revoke(int id, int by, int? scopeCinemaId)
    {
        var now = _clock.Now;
        DBUtil.InTransaction((conn, tx) =>
        {
            var k = AttendanceKioskDAL.GetById(id, conn, tx);
            if (k == null || k.IsPhone || !CinemaScopeRules.CanAccess(scopeCinemaId, k.CinemaId)) throw CategoryService.NotFound("Không tìm thấy máy chấm công.");
            if (k.RevokedAt != null) throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Máy này đã bị thu hồi trước đó.");
            k.RevokedBy = by;
            k.RevokedAt = now;
            AttendanceKioskDAL.Update(k, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = by, Action = AuditAction.KioskRevoked, EntityType = "AttendanceKiosks", EntityId = k.Id.ToString(),
                Detail = $"Thu hồi máy chấm công \"{k.Name}\" của {CinemaDAL.GetById(k.CinemaId, conn, tx)?.Name}", CreatedAt = now,
            }, conn, tx);
            return 0;
        });
    }

    /// <summary>Máy còn hiệu lực ứng với mã trong cookie, hoặc null. Không ghi gì.</summary>
    public static AttendanceKiosk? Find(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 100) return null;
        var k = AttendanceKioskDAL.ByTokenHash(FaceRules.HashToken(token));
        // Điện thoại cá nhân (SPEC 3.25-03) không bao giờ là máy của rạp
        return k == null || k.RevokedAt != null || k.IsPhone ? null : k;
    }

    public const string SelfClockMessage = "Bạn chỉ tự bấm Vào ca, Ra ca trên máy của rạp: máy chấm công hoặc máy quầy đã được quản lý rạp đăng ký. " +
        "Trình duyệt này chưa được đăng ký cho rạp của bạn, nên không chấm công được từ điện thoại hay máy ở nhà.";

    /// <summary>Máy còn hiệu lực của đúng rạp cinemaId, hoặc null. Không ghi gì.</summary>
    public static AttendanceKiosk? FindAt(string? token, int cinemaId) => Find(token) is { } k && k.CinemaId == cinemaId ? k : null;

    /// <summary>
    /// Tự bấm vào ca, ra ca trên tài khoản chỉ được trên máy đã đăng ký của đúng rạp đó (SPEC 3.17-21), như các ứng dụng chấm công chỉ cho
    /// chấm ở mạng hoặc thiết bị của nơi làm việc. Ghi lần dùng gần nhất; không đạt thì KIOSK_REQUIRED.
    /// </summary>
    public AttendanceKiosk RequireAt(string? token, int cinemaId)
    {
        var k = FindAt(token, cinemaId) ?? throw new BusinessRuleException(ErrorCodes.KioskRequired, SelfClockMessage);
        k.LastSeenAt = _clock.Now;
        AttendanceKioskDAL.Touch(k.Id, k.LastSeenAt.Value);
        return k;
    }

    /// <summary>Máy còn hiệu lực, ghi lần dùng gần nhất; không có thì KIOSK_REQUIRED.</summary>
    public AttendanceKiosk Require(string? token)
    {
        var k = Find(token) ?? throw new BusinessRuleException(ErrorCodes.KioskRequired, RequiredMessage);
        k.LastSeenAt = _clock.Now;
        AttendanceKioskDAL.Touch(k.Id, k.LastSeenAt.Value);
        return k;
    }
}
