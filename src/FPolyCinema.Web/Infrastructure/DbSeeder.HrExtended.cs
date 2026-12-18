using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu cho nhân sự mở rộng (SPEC 3.24-10), dựa trên lịch mẫu của SeedStaffSchedules (ngày nghỉ theo OffSeed).
/// Đồng ý làm thêm: thu ngân rạp 1 có ca ở ngày nghỉ hằng tuần (ngày +5) đang chờ đồng ý; soát vé rạp 2 có ca thêm buổi sáng ngày +3
/// (vượt giờ thỏa thuận) và đã báo không đồng ý. Nghỉ giữa giờ: các lượt đã ra ca từ 6 giờ có một lần nghỉ giữa ca, trừ một lượt thiếu nghỉ và
/// một lượt nghỉ dài; lượt ngắn hơn thì cứ ba lượt có một lần nghỉ ngắn.
/// </summary>
public sealed partial class DbSeeder
{
    private void SeedHrExtended(SqlConnection conn, SqlTransaction tx)
    {
        SeedOvertimeConsent(conn, tx);
        SeedPayroll(conn, tx);
        SeedBreaks(conn, tx);
        SeedMobilePunch(conn, tx);
    }

    /// <summary>
    /// Chấm công trên điện thoại và khi mất mạng (SPEC 3.25-11): rạp 1 bật chấm trên điện thoại; soát vé rạp 1 có điện thoại đang dùng và ba lượt
    /// tuần qua chấm trên điện thoại (vị trí cách rạp vài chục mét); thu ngân rạp 1 có điện thoại chờ duyệt; rạp 2 có một lượt gửi bù khi mất mạng
    /// chờ quản lý duyệt (khuôn mặt chưa khớp, đồng hồ máy lệch 2 phút).
    /// </summary>
    private void SeedMobilePunch(SqlConnection conn, SqlTransaction tx)
    {
        var cinema = CinemaDAL.GetById(_cinemaIds[0], conn, tx)!;
        if (!cinema.HasCoordinates) return;
        cinema.MobilePunchEnabled = true;
        CinemaDAL.Update(cinema, conn, tx);
        var center = GeoDistance.Of(cinema.Latitude, cinema.Longitude)!.Value;

        int gate = _gateOf[0];
        var approvedAt = Trim(_today.AddDays(-12).AddHours(10));
        var phone = new AttendanceKiosk
        {
            CinemaId = cinema.Id, Name = "Samsung A55 của tôi", TokenHash = FaceRules.HashToken(FaceRules.NewToken()), CreatedBy = gate, CreatedAt = approvedAt.AddMinutes(-40),
            OwnerUserId = gate, ApprovedBy = _managerId, ApprovedAt = approvedAt,
        };
        AttendanceKioskDAL.Insert(phone, conn, tx);
        AttendanceKioskDAL.Insert(new AttendanceKiosk
        {
            CinemaId = cinema.Id, Name = "iPhone 13", TokenHash = FaceRules.HashToken(FaceRules.NewToken()), CreatedBy = _cashierOf[0], CreatedAt = Trim(_now.AddHours(-3)),
            OwnerUserId = _cashierOf[0],
        }, conn, tx);

        // Ba lượt đã ra ca gần nhất của soát vé rạp 1 trong tuần qua (không sửa giờ): chấm trên điện thoại
        var rnd = new Random(20261215);
        DateTime? last = null;
        foreach (var a in AttendanceDAL.InBetween(cinema.Id, gate, _today.AddDays(-7), _today, conn, tx)
                     .Where(a => a.ClockOutAt != null && a.AdjustedBy == null && a.Source == AttendanceSource.Self).OrderByDescending(a => a.ClockInAt).Take(3))
        {
            a.Source = AttendanceSource.Mobile;
            AttendanceDAL.Update(a, conn, tx);
            foreach (var (action, at) in new[] { (MobilePunchAction.In, a.ClockInAt), (MobilePunchAction.Out, a.ClockOutAt!.Value) })
            {
                var p = new GeoPoint(center.Lat + (rnd.NextDouble() - 0.5) * 0.0012, center.Lng + (rnd.NextDouble() - 0.5) * 0.0012);
                MobilePunchDAL.Insert(new MobilePunch
                {
                    AttendanceId = a.Id, UserId = gate, CinemaId = cinema.Id, KioskId = phone.Id, Action = action, PunchAt = at,
                    Latitude = Math.Round((decimal)p.Lat, 6), Longitude = Math.Round((decimal)p.Lng, 6), AccuracyMeters = 12 + rnd.Next(30),
                    DistanceMeters = (int)Math.Round(GeoDistance.Km(p, center) * 1000),
                }, conn, tx);
                if (last == null || at > last) last = at;
            }
        }
        if (last != null)
        {
            phone.LastSeenAt = last;
            AttendanceKioskDAL.Update(phone, conn, tx);
        }

        // Rạp 2: máy chấm công mất mạng tối qua, sáng nay gửi bù một lần chấm không khớp mặt nên chờ duyệt
        int face = _userIds[FPolyCinema.Web.Infrastructure.Seed.SeedCatalog.FaceEmail];
        var kiosk = AttendanceKioskDAL.ByCinema(_cinemaIds[1], conn, tx).First(k => !k.IsPhone);
        var at2 = Trim(_today.AddDays(-1).AddHours(18).AddMinutes(10));
        FacePunchDAL.Insert(new FacePunch
        {
            KioskId = kiosk.Id, CinemaId = _cinemaIds[1], UserId = face, AttemptAt = at2, Direction = FacePunchDirection.In, Result = FacePunchResult.Pending,
            Score = 0.55m, AntiSpoof = 0.9m, Liveness = 0.86m, Photo = Convert.FromBase64String(SampleFacePhoto),
            Offline = true, ClientPunchId = "seed-offline-0001", ClientAt = at2.AddMinutes(2),
        }, conn, tx);
    }

    /// <summary>
    /// Lương tạm tính (SPEC 3.26-16): tham số năm 2026; người phụ thuộc của quản lý ca; rạp 1 có lịch và chấm công đủ cả tháng trước (đúng giờ, không làm thêm
    /// chờ duyệt) để demo chốt bảng công, tính và chốt lương; thu ngân rạp 1 có một khoản tạm ứng và một khoản bồi thường lớn hơn 30% lương tháng trước.
    /// </summary>
    private void SeedPayroll(SqlConnection conn, SqlTransaction tx)
    {
        var created = new DateTime(2025, 12, 20, 9, 0, 0);
        const string Ref = "Số liệu tham khảo, cần kế toán xác nhận";
        void P(string key, string value, DateTime from, string note) =>
            PayrollParameterDAL.Insert(new PayrollParameter { ParamKey = key, Value = value, EffectiveDate = from, Note = note, CreatedBy = _managerId, CreatedAt = created }, conn, tx);
        var y26 = new DateTime(2026, 1, 1);
        var jul26 = new DateTime(2026, 7, 1);
        P(PayrollParameterKey.SiRate, "8", y26, "Luật BHXH 2024 Điều 33; " + Ref);
        P(PayrollParameterKey.HiRate, "1.5", y26, "Luật BHYT, NĐ 188/2025; " + Ref);
        P(PayrollParameterKey.UiRate, "1", y26, "Luật Việc làm 2025; " + Ref);
        P(PayrollParameterKey.BaseSalary, "2340000", y26, "Lương cơ sở theo NĐ 73/2024/NĐ-CP; " + Ref);
        P(PayrollParameterKey.PartTimeInsuranceMin, "2340000", y26, "Mức thấp nhất làm căn cứ đóng BHXH bắt buộc (bằng mức tham chiếu); " + Ref);
        P(PayrollParameterKey.PersonalDeduction, "15500000", y26, "NQ 110/2025/UBTVQH15; " + Ref);
        P(PayrollParameterKey.DependentDeduction, "6200000", y26, "NQ 110/2025/UBTVQH15; " + Ref);
        P(PayrollParameterKey.PitBrackets, "5000000:5;10000000:10;18000000:15;32000000:20;52000000:25;80000000:30;*:35", y26, "Biểu 7 bậc, Luật Thuế TNCN 2007 sửa đổi; " + Ref);
        P(PayrollParameterKey.PitBrackets, "10000000:5;30000000:10;60000000:20;100000000:30;*:35", jul26, "Biểu 5 bậc, Luật Thuế TNCN 2025; " + Ref);
        P(PayrollParameterKey.FlatTaxRate, "10", y26, "Khấu trừ 10% với hợp đồng dưới 3 tháng; " + Ref);
        P(PayrollParameterKey.FlatTaxThreshold, "2000000", y26, "Ngưỡng 2.000.000 đ/lần chi trả; " + Ref);
        P(PayrollParameterKey.FlatTaxThreshold, "5000000", jul26, "Ngưỡng mới từ 01/07/2026; " + Ref);

        // Người phụ thuộc của quản lý ca
        foreach (var (uid, n) in new[] { (_shiftManagerOf[0], 1), (_shiftManagerOf[1], 2) })
            foreach (var c in EmploymentContractDAL.ByUser(uid, conn, tx))
            {
                c.Dependents = n;
                EmploymentContractDAL.Update(c, conn, tx);
            }

        // Rạp 1: lịch và chấm công đủ cả tháng trước (những ngày lịch mẫu 7 ngày gần đây chưa phủ)
        var first = new DateTime(_today.Year, _today.Month, 1).AddMonths(-1);
        var leave = LeaveRequestDAL.Overlapping(_cinemaIds[0], null, first, first.AddMonths(1).AddDays(-1), LeaveStatus.Approved, conn, tx);
        foreach (var p in SeedPatterns)
        {
            int userId = p.Role == Roles.POSCashier ? _cashierOf[0] : p.Role == Roles.TicketInspector ? _gateOf[0] : _shiftManagerOf[0];
            var coveredFrom = p.Role == Roles.POSCashier ? _today : _today.AddDays(-7);
            for (var day = first; day < first.AddMonths(1) && day < coveredFrom; day = day.AddDays(1))
            {
                int d = (day - _today).Days;
                if (((d + p.OffSeed) % 7 + 7) % 7 == 0) continue;
                if (leave.Any(l => l.UserId == userId && l.FromDate <= day && l.ToDate >= day)) continue;
                var start = day.AddHours(p.StartHour);
                var shift = new WorkShift
                {
                    CinemaId = _cinemaIds[0], UserId = userId, Position = p.Position, StartAt = start, EndAt = start.AddHours(p.Hours),
                    CreatedBy = _managerId, CreatedAt = first.AddDays(-5).AddHours(9),
                };
                WorkShiftDAL.Insert(shift, conn, tx);
                SeedAttendance(0, userId, shift, shift.StartAt.AddMinutes(-5), shift.EndAt.AddMinutes(3), conn, tx);
            }
        }

        // Thu ngân rạp 1: tạm ứng giữa tháng và bồi thường làm hỏng máy in vé (trừ tối đa 30%/tháng, phần còn lại sang tháng sau)
        PayAdjustmentDAL.Insert(new PayAdjustment
        {
            CinemaId = _cinemaIds[0], UserId = _cashierOf[0], Month = first, Kind = PayAdjustmentKind.Advance, Amount = 1_500_000, Reason = PayrollRules.AdvanceReason,
            CreatedBy = _managerId, CreatedAt = first.AddDays(15).AddHours(10),
        }, conn, tx);
        PayAdjustmentDAL.Insert(new PayAdjustment
        {
            CinemaId = _cinemaIds[0], UserId = _cashierOf[0], Month = first, Kind = PayAdjustmentKind.Damage, Amount = 2_500_000,
            Reason = "Làm rơi vỡ máy in vé POS-01, lỗi do sơ suất (biên bản ngày " + first.AddDays(9).ToString("dd/MM/yyyy") + ")", DecisionNo = "07/QĐ-BT",
            CreatedBy = _managerId, CreatedAt = first.AddDays(20).AddHours(15),
        }, conn, tx);
    }

    private void SeedBreaks(SqlConnection conn, SqlTransaction tx)
    {
        var closed = AttendanceDAL.GetAll(conn, tx)
            .Select(a => (A: a, T: Services.AttendanceService.Effective(a)))
            .Where(x => x.T.Out != null && x.A.ClockInAt < _now.AddHours(-12))
            .OrderBy(x => x.T.In).ThenBy(x => x.A.Id).ToList();
        bool missingDone = false, longDone = false;
        int i = 0;
        foreach (var (a, t) in closed)
        {
            var o = t.Out!.Value;
            int presence = (int)(o - t.In).TotalMinutes;
            if (presence < 90) continue;
            var mid = Trim(t.In.AddMinutes(presence / 2 - 15));
            var breaks = new List<(DateTime Start, DateTime End)>();
            if (presence >= _rules.BreakRequiredAfterHours * 60)
            {
                if (!missingDone) { missingDone = true; breaks.Add((mid, mid.AddMinutes(15))); }
                else if (!longDone) { longDone = true; breaks.Add((mid.AddMinutes(-60), mid.AddMinutes(-20))); breaks.Add((mid, mid.AddMinutes(35))); }
                else breaks.Add((mid, mid.AddMinutes(BreakRules.IsNight(t.In, o) ? _rules.NightBreakMinutes : _rules.BreakMinutes)));
            }
            else if (i++ % 3 == 0) breaks.Add((mid, mid.AddMinutes(15)));
            foreach (var (st, en) in breaks.Where(b => b.Start > t.In && b.End < o))
                AttendanceBreakDAL.Insert(new AttendanceBreak { AttendanceId = a.Id, StartAt = st, EndAt = en, Source = BreakSource.Self, CreatedBy = a.UserId, CreatedAt = st }, conn, tx);
        }
    }

    /// <summary>Ngày d (1..7) là ngày nghỉ của vai trò ở rạp c theo lịch mẫu.</summary>
    private static int OffDay(string role, int c)
    {
        var p = SeedPatterns.First(x => x.Role == role);
        return Enumerable.Range(1, 7).First(d => ((d + p.OffSeed + c) % 7 + 7) % 7 == 0);
    }

    private void SeedOvertimeConsent(SqlConnection conn, SqlTransaction tx)
    {
        var created = _now.AddDays(-1).AddHours(-2);
        // Thu ngân rạp 1 làm ngày nghỉ hằng tuần: chờ đồng ý
        var rest = _today.AddDays(OffDay(Roles.POSCashier, 0));
        WorkShiftDAL.Insert(new WorkShift
        {
            CinemaId = _cinemaIds[0], UserId = _cashierOf[0], Position = WorkPosition.Concession, StartAt = rest.AddHours(9), EndAt = rest.AddHours(15),
            Note = "Hỗ trợ quầy bắp ngày cuối tuần đông khách", CreatedBy = _managerId, CreatedAt = created,
            OvertimeConsent = OvertimeConsentStatus.Pending, OvertimeMinutes = 360, OvertimeReasons = "ngày nghỉ hằng tuần",
        }, conn, tx);

        // Soát vé rạp 2: thêm ca sáng trước ca chiều (tổng 11 giờ, vượt 8 giờ thỏa thuận 3 giờ), đã báo không đồng ý
        int d = Enumerable.Range(2, 5).First(x => x != OffDay(Roles.TicketInspector, 1));
        var day = _today.AddDays(d);
        WorkShiftDAL.Insert(new WorkShift
        {
            CinemaId = _cinemaIds[1], UserId = _gateOf[1], Position = WorkPosition.Gate, StartAt = day.AddHours(10), EndAt = day.AddHours(13),
            Note = "Suất chiếu sớm cho trường học", CreatedBy = _managerId, CreatedAt = created,
            OvertimeConsent = OvertimeConsentStatus.Declined, OvertimeMinutes = 180, OvertimeReasons = "vượt giờ thỏa thuận",
            OvertimeConsentAt = Trim(_now.AddHours(-3)), OvertimeConsentNote = "Sáng hôm đó em có lịch học.",
        }, conn, tx);
    }
}
