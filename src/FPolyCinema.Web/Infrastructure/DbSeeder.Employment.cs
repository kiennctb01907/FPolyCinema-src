using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Services;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu cho hồ sơ lao động, lương tối thiểu vùng và nghỉ phép (SPEC 3.18-18). Không dùng số ngẫu nhiên.
/// Ngày nghỉ hằng tuần trong hồ sơ khớp ngày nghỉ của lịch mẫu (SeedPatterns.OffSeed). Hai ngày trong lịch mẫu dành cho nghỉ phép:
/// quản lý ca rạp 2 nghỉ ốm đã duyệt ở một ngày đã qua (ca còn trong lịch, không chấm công, hiện "Nghỉ có phép");
/// quản lý ca rạp 1 nghỉ phép năm đã duyệt ở một ngày tới (ca của ngày đó đã gỡ).
/// </summary>
public sealed partial class DbSeeder
{
    /// <summary>Ngày (so với hôm nay) quản lý ca rạp 2 nghỉ ốm đã duyệt; ngày làm việc trong lịch mẫu, không phải ngày vắng mẫu.</summary>
    private const int SeedSickOffset = -4;

    /// <summary>Ngày (so với hôm nay) quản lý ca rạp 1 nghỉ phép năm đã duyệt.</summary>
    private const int SeedAnnualOffset = 3;

    private static readonly (string Region, long Monthly2026, long Hourly2026, long Monthly2027, long Hourly2027)[] SeedMinimumWages =
    {
        (WageRegion.I, 5_310_000, 25_500, 5_700_000, 27_400),
        (WageRegion.II, 4_730_000, 22_700, 5_080_000, 24_400),
        (WageRegion.III, 4_140_000, 19_900, 4_450_000, 21_400),
        (WageRegion.IV, 3_700_000, 17_800, 4_040_000, 19_400),
    };

    /// <summary>Ngày nghỉ hằng tuần (ISO) khớp lịch mẫu: ngày d mà (d + OffSeed + c) chia hết cho 7.</summary>
    private int SeedRestDay(string role, int c)
    {
        var p = SeedPatterns.First(x => x.Role == role);
        int d = ((-(p.OffSeed + c)) % 7 + 7) % 7;
        return EmploymentRules.IsoDay(_today.AddDays(d));
    }

    private void SeedEmployment(SqlConnection conn, SqlTransaction tx)
    {
        var created = _today.AddDays(-HistoryDays - 30).AddHours(9);
        foreach (var w in SeedMinimumWages)
        {
            MinimumWageDAL.Insert(new MinimumWage { Region = w.Region, EffectiveDate = new DateTime(2026, 1, 1), MonthlyAmount = w.Monthly2026, HourlyAmount = w.Hourly2026, Note = "Nghị định 293/2025/NĐ-CP", CreatedAt = created }, conn, tx);
            MinimumWageDAL.Insert(new MinimumWage { Region = w.Region, EffectiveDate = new DateTime(2027, 1, 1), MonthlyAmount = w.Monthly2027, HourlyAmount = w.Hourly2027, Note = "Nghị định 399/2026/NĐ-CP", CreatedAt = created }, conn, tx);
        }

        var nextYearEnd = new DateTime(_today.Year + 1, 12, 31);
        EmploymentContract Contract(int userId, string type, bool partTime, string wage, long rate, int? restDay, DateTime start, DateTime? end, DateTime? effective = null, string? note = null)
        {
            var c = new EmploymentContract
            {
                UserId = userId, ContractType = type, PartTimeWork = partTime, WageType = wage, BaseRate = rate, NormalDailyHours = 8, WeeklyRestDay = restDay,
                StartDate = start, EndDate = end, EffectiveDate = effective ?? start, Note = note, CreatedBy = _managerId, CreatedAt = effective is DateTime e && e > created ? Min(e, _now) : created,
            };
            EmploymentContractDAL.Insert(c, conn, tx);
            return c;
        }

        // Quản lý toàn chuỗi (vào làm hơn 10 năm: cộng 2 ngày phép thâm niên)
        Contract(_managerId, ContractType.Indefinite, false, WageType.Monthly, 25_000_000, 7, new DateTime(2015, 3, 2), null);
        // Quản lý ca: hợp đồng không xác định thời hạn, lương tháng
        Contract(_shiftManagerOf[0], ContractType.Indefinite, false, WageType.Monthly, 12_000_000, SeedRestDay(Roles.ShiftManager, 0), new DateTime(2020, 6, 1), null);
        Contract(_shiftManagerOf[1], ContractType.Indefinite, false, WageType.Monthly, 11_500_000, SeedRestDay(Roles.ShiftManager, 1), new DateTime(2022, 2, 14), null);
        // Thu ngân rạp 1: làm không trọn thời gian, lương giờ; tăng lương khi mức tối thiểu 2027 có hiệu lực
        var cashierStart = new DateTime(2025, 3, 3);
        Contract(_cashierOf[0], ContractType.FixedTerm, true, WageType.Hourly, 27_000, SeedRestDay(Roles.POSCashier, 0), cashierStart, nextYearEnd);
        Contract(_cashierOf[0], ContractType.FixedTerm, true, WageType.Hourly, 29_000, SeedRestDay(Roles.POSCashier, 0), cashierStart, nextYearEnd, new DateTime(2027, 1, 1),
            "Tăng lương theo lương tối thiểu vùng I từ 01/01/2027");
        // Thu ngân rạp 2: hợp đồng sắp hết hạn (cảnh báo)
        Contract(_cashierOf[1], ContractType.FixedTerm, true, WageType.Hourly, 27_000, SeedRestDay(Roles.POSCashier, 1), new DateTime(2025, 12, 1), _today.AddDays(25));
        // Soát vé: soát vé rạp 2 có đơn giá thấp hơn mức 2027 (cảnh báo)
        Contract(_gateOf[0], ContractType.FixedTerm, true, WageType.Hourly, 28_000, SeedRestDay(Roles.TicketInspector, 0), new DateTime(2024, 4, 1), nextYearEnd);
        Contract(_gateOf[1], ContractType.FixedTerm, true, WageType.Hourly, 26_000, SeedRestDay(Roles.TicketInspector, 1), new DateTime(2025, 7, 1), nextYearEnd);

        SeedLeave(conn, tx);
    }

    private void SeedLeave(SqlConnection conn, SqlTransaction tx)
    {
        var holidays = _holidays.Select(h => h.Date).ToHashSet();
        var mgr = _managerId;

        // Ngày đầu tiên từ start (tính cả start) được tính vào đơn: không phải ngày lễ, không phải ngày nghỉ hằng tuần
        DateTime Counting(int userId, DateTime start)
        {
            var terms = EmploymentService.TermsOf(userId, conn, tx);
            var d = start.Date;
            while (!LeaveRules.Counts(d, holidays, terms)) d = d.AddDays(1);
            return d;
        }

        void Leave(int userId, int cinema, string type, DateTime from, DateTime to, string status, string? reason, int createdBy, DateTime createdAt,
            int? decidedBy, DateTime? decidedAt, string? note)
        {
            var days = LeaveRules.CountDays(from, to, false, holidays, EmploymentService.TermsOf(userId, conn, tx));
            if (days <= 0) return;
            LeaveRequestDAL.Insert(new LeaveRequest
            {
                UserId = userId, CinemaId = _cinemaIds[cinema], LeaveType = type, FromDate = from, ToDate = to, HalfDay = false, Days = days, Reason = reason, Status = status,
                CreatedBy = createdBy, CreatedAt = Trim(Min(createdAt, _now)), DecidedBy = decidedBy, DecidedAt = decidedAt is DateTime x ? Trim(Min(x, _now)) : null, DecisionNote = note,
            }, conn, tx);
        }

        // Đã duyệt và đã nghỉ: quản lý ghi thay nghỉ ốm báo qua điện thoại; ca của ngày đó hiện "Nghỉ có phép"
        var sick = _today.AddDays(SeedSickOffset);
        Leave(_shiftManagerOf[1], 1, LeaveType.Sick, sick, sick, LeaveStatus.Approved, "Sốt cao, báo qua điện thoại lúc 7 giờ", mgr, sick.AddHours(7).AddMinutes(20),
            mgr, sick.AddHours(7).AddMinutes(20), "Quản lý ghi thay, duyệt ngay.");
        // Đã duyệt, chưa tới ngày: ca của ngày đó đã gỡ khỏi lịch
        var annual = _today.AddDays(SeedAnnualOffset);
        Leave(_shiftManagerOf[0], 0, LeaveType.Annual, annual, annual, LeaveStatus.Approved, "Đưa con đi khám định kỳ", _shiftManagerOf[0], _today.AddDays(-3).AddHours(10),
            mgr, _today.AddDays(-2).AddHours(9), null);
        // Đang chờ duyệt
        var pending = Counting(_gateOf[0], _today.AddDays(10));
        Leave(_gateOf[0], 0, LeaveType.Annual, pending, pending, LeaveStatus.Pending, "Về quê dự giỗ ông", _gateOf[0], _today.AddDays(-1).AddHours(15), null, null, null);
        // Bị từ chối
        var rejected = Counting(_cashierOf[0], _today.AddDays(5));
        Leave(_cashierOf[0], 0, LeaveType.Unpaid, rejected, rejected, LeaveStatus.Rejected, "Đi du lịch cùng bạn", _cashierOf[0], _today.AddDays(-4).AddHours(11),
            mgr, _today.AddDays(-3).AddHours(9), "Ngày này có suất chiếu sớm phim mới, quầy vé thiếu người. Bạn chọn ngày khác giúp.");
        // Người xin tự hủy
        var cancelled = Counting(_gateOf[1], _today.AddDays(8));
        Leave(_gateOf[1], 1, LeaveType.Annual, cancelled, cancelled, LeaveStatus.Cancelled, "Việc riêng", _gateOf[1], _today.AddDays(-5).AddHours(16),
            _gateOf[1], _today.AddDays(-4).AddHours(8), "Người xin tự hủy.");
        // Theo BLLĐ Điều 115: kết hôn, duyệt ngay khi tạo
        var marriage = Counting(_cashierOf[1], _today.AddDays(14));
        var marriageTo = marriage;
        for (int i = 0; i < 6 && LeaveRules.CountDays(marriage, marriageTo.AddDays(1), false, holidays, EmploymentService.TermsOf(_cashierOf[1], conn, tx)) <= 3; i++)
            marriageTo = marriageTo.AddDays(1);
        Leave(_cashierOf[1], 1, LeaveType.Marriage, marriage, marriageTo, LeaveStatus.Approved, "Đám cưới của tôi", _cashierOf[1], _today.AddDays(-2).AddHours(14),
            null, _today.AddDays(-2).AddHours(14), LeaveService.Article115Note);

        // Chuyển phép năm trước chưa nghỉ
        LeaveAdjustmentDAL.Insert(new LeaveAdjustment
        {
            UserId = _gateOf[0], Year = _today.Year, Days = 2, Reason = "Chuyển 2 ngày phép năm trước chưa nghỉ, đã thỏa thuận với người lao động",
            CreatedBy = mgr, CreatedAt = Trim(Min(new DateTime(_today.Year, 1, 5, 9, 0, 0), _now)),
        }, conn, tx);
    }
}
