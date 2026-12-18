using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure.Seed;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu chấm công khuôn mặt (SPEC 3.20-15). Mỗi rạp một máy chấm công đã thu hồi, để demo đăng ký trình duyệt mới làm máy.
/// Rạp 2: Đặng Quốc Việt (face2@) đã đăng ký bằng 3 mẫu giả lập (vector ngẫu nhiên cố định, không phải khuôn mặt thật), hôm qua vào ca, ra ca bằng khuôn mặt,
/// hôm nay thử 3 lần không khớp rồi gửi quản lý duyệt. Ảnh là hình bóng người vẽ sẵn, không phải ảnh người thật.
/// Mẫu mã hóa bằng khóa Data Protection của máy đang nạp; máy khác (hoặc test không truyền protector) không giải mã được thì người đó đăng ký lại.
/// </summary>
public sealed partial class DbSeeder
{
    private readonly FaceTemplateProtector? _faces;

    /// <summary>Ảnh JPEG 96×96 hình bóng người, dùng cho ảnh đối chiếu và ảnh lượt chấm mẫu.</summary>
    private const string SampleFacePhoto = "/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDABALDA4MChAODQ4SERATGCgaGBYWGDEjJR0oOjM9PDkzODdASFxOQERXRTc4UG1RV19iZ2hnPk1xeXBkeFxlZ2P/2wBDARESEhgVGC8aGi9jQjhCY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2NjY2P/wAARCABgAGADASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDnqKKKsQUUUUAFFFFABRRRQAUUUUAFFFFABRRRQAUUUAZOB1oAs2Vk95JgfKg+83pW7Dp9tCuBErH1YZNPtIBbWyRgcgfMfU1NTEV5LK2lXDQp9QMH9KxdQ09rQ70JaI9+4+tdFTZY1ljaNxlWGDQByVFPmjMMzxt1U4plIYUUUUAFFFFABU9koa9hB6bxUFSW7iK4jc9FYE0AdXRRRTEFFFFAHO6woXUHI7gH9KpVb1RxJfykdAdv5VUpDCiiigAooooAKKKKAOg0q7E8AjY/vEGPqPWr9clG7RuGRirDoRWzbajdFQJLR3/2lUimI1KrX12tpAWyN54UepqtNqFyq/u7KQH1YEj9Kxp5ZZpS0zEt79qAGEkkknJNJRRSGFFFFABRRRQAVpWWlPMA85KJ2Hc/4U7SLESnz5RlQflB7n1rbpiIYLWG3AEUaj37/nU1FFABUcsEUwxLGrD3FSUUAY15o5UF7YlvVD1/CskggkEYI7V19Zer2IdDcRj5x98DuPWgDEooopDClRS7qi9WOBSVPYgG9gz/AHxQB0sUYiiWNeijFPoopiCiiigAooooAKCMjB6UUUActdw+RdSRdlPH07VDV7WMf2g+PQZ/KqNIZ//Z";

    private void SeedFaceAttendance(SqlConnection conn, SqlTransaction tx)
    {
        var photo = Convert.FromBase64String(SampleFacePhoto);
        var kiosks = new List<int>();
        for (int c = 0; c < _cinemaIds.Count; c++)
        {
            var k = new AttendanceKiosk
            {
                CinemaId = _cinemaIds[c], Name = "Máy tính bảng quầy vé cũ", TokenHash = FaceRules.HashToken(FaceRules.NewToken()), CreatedBy = _managerId,
                CreatedAt = Trim(_today.AddDays(-20).AddHours(9)), RevokedBy = _managerId, RevokedAt = Trim(_now.AddMinutes(-20)), LastSeenAt = Trim(_now.AddMinutes(-25)),
            };
            AttendanceKioskDAL.Insert(k, conn, tx);
            kiosks.Add(k.Id);
        }

        const int c2 = 1;
        int userId = _userIds[SeedCatalog.FaceEmail], cinemaId = _cinemaIds[c2], kioskId = kiosks[c2];
        var faces = _faces ?? new FaceTemplateProtector(new EphemeralDataProtectionProvider());
        var rnd = new Random(20261205);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
        var baseVector = Enumerable.Range(0, FaceRules.DescriptorLength).Select(_ => 0.3 * Gauss()).ToArray();
        var templates = Enumerable.Range(0, _rules.FaceSamplesPerEnrollment).Select(_ => baseVector.Select(v => v + 0.08 * Gauss()).ToArray()).ToList();
        var consentedAt = Trim(_today.AddDays(-10).AddHours(13).AddMinutes(20));
        FaceEnrollmentDAL.Insert(new FaceEnrollment
        {
            UserId = userId, CinemaId = cinemaId, KioskId = kioskId, WitnessedBy = _shiftManagerOf[c2], ConsentVersion = FaceConsent.Version, ConsentedAt = consentedAt,
            Templates = faces.Protect(templates), TemplateCount = templates.Count, Model = FaceRules.Model, ReferencePhoto = photo, CreatedAt = consentedAt,
        }, conn, tx);
        EmploymentContractDAL.Insert(new EmploymentContract
        {
            UserId = userId, ContractType = ContractType.FixedTerm, PartTimeWork = true, WageType = WageType.Hourly, BaseRate = 26_000, NormalDailyHours = 8, WeeklyRestDay = 1,
            StartDate = new DateTime(2026, 3, 1), EndDate = new DateTime(_today.Year + 1, 12, 31), EffectiveDate = new DateTime(2026, 3, 1), CreatedBy = _managerId,
            CreatedAt = Trim(_today.AddDays(-HistoryDays - 30).AddHours(9)),
        }, conn, tx);

        void Punch(DateTime at, string result, string? direction, decimal? score, int? attendanceId)
        {
            FacePunchDAL.Insert(new FacePunch
            {
                KioskId = kioskId, CinemaId = cinemaId, UserId = userId, AttemptAt = Trim(at), Direction = direction, Result = result, Score = score,
                AntiSpoof = result == FacePunchResult.Pending ? null : 0.93m, Liveness = result == FacePunchResult.Pending ? null : 0.88m, AttendanceId = attendanceId, Photo = photo,
            }, conn, tx);
        }

        // Hôm qua: lần đầu chưa khớp (đeo khẩu trang), lần sau vào ca; chiều ra ca
        var y = _today.AddDays(-1);
        var a = new Attendance { UserId = userId, CinemaId = cinemaId, ClockInAt = Trim(y.AddHours(9).AddMinutes(2)), ClockOutAt = Trim(y.AddHours(17).AddMinutes(4)), Source = AttendanceSource.Face };
        AttendanceDAL.Insert(a, conn, tx);
        Punch(y.AddHours(9).AddMinutes(1), FacePunchResult.NotMatched, FacePunchDirection.In, 0.41m, null);
        Punch(a.ClockInAt, FacePunchResult.Matched, FacePunchDirection.In, 0.86m, a.Id);
        Punch(a.ClockOutAt!.Value, FacePunchResult.Matched, FacePunchDirection.Out, 0.84m, a.Id);

        // Hôm nay: 3 lần không khớp liên tiếp rồi gửi quản lý duyệt chiều vào ca
        var t = Max(_now.AddMinutes(-50), BusinessDayRules.DayStart(_today).AddMinutes(10));
        Punch(t, FacePunchResult.NotMatched, FacePunchDirection.In, 0.48m, null);
        Punch(t.AddMinutes(1), FacePunchResult.NotMatched, FacePunchDirection.In, 0.52m, null);
        Punch(t.AddMinutes(2), FacePunchResult.NotMatched, FacePunchDirection.In, 0.50m, null);
        Punch(t.AddMinutes(3), FacePunchResult.Pending, FacePunchDirection.In, null, null);
    }
}
