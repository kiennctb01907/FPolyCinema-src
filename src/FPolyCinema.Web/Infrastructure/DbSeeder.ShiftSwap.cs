using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using Microsoft.Data.SqlClient;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Dữ liệu mẫu cho nhân viên tự đổi ca (SPEC 3.19-12), dựa trên lịch mẫu của SeedStaffSchedules (ngày nghỉ của từng người theo OffSeed).
/// Rạp 1: soát vé nhường ca ngày +2 cho quản lý ca đúng ngày nghỉ hằng tuần của quản lý ca (chờ người nhận, cần đồng ý làm thêm);
/// thu ngân đăng ca ngày +6 (quản lý ca là người duy nhất phù hợp nhưng chỉ nghỉ 9 giờ sau ca đóng rạp ngày +5 nên bị chặn);
/// một yêu cầu bị quản lý từ chối, một yêu cầu đã hủy. Rạp 2: soát vé nhường ca ngày +1 cho quản lý ca (đã đồng ý kèm đồng ý làm thêm,
/// chờ duyệt), một yêu cầu bị người nhận từ chối, một yêu cầu đã hết hạn trên ca hôm nay.
/// </summary>
public sealed partial class DbSeeder
{
    private void SeedShiftSwaps(SqlConnection conn, SqlTransaction tx)
    {
        var rules = new CinemaRules();
        WorkShift ShiftOf(int userId, int d) =>
            WorkShiftDAL.ByUserBetween(userId, BusinessDayRules.DayStart(_today.AddDays(d)), BusinessDayRules.DayStart(_today.AddDays(d + 1)), conn, tx).First();

        void Add(int c, string kind, int userId, int d, int? targetUserId, string status, string? reason, DateTime createdAt,
            DateTime? respondedAt = null, bool targetConsent = false, int? decidedBy = null, DateTime? decidedAt = null, string? note = null)
        {
            var s = ShiftOf(userId, d);
            var r = new ShiftSwapRequest
            {
                CinemaId = _cinemaIds[c], Kind = kind, ShiftId = s.Id, ShiftUserId = userId, ShiftStartAt = s.StartAt, ShiftEndAt = s.EndAt,
                TargetUserId = targetUserId, Reason = reason, Status = status, RequesterConsent = false, TargetConsent = targetConsent,
                CreatedAt = Trim(createdAt), ExpiresAt = ShiftSwapRules.ExpiresAt(s.StartAt, null, rules),
                RespondedAt = respondedAt is DateTime ra ? Trim(ra) : null, DecidedBy = decidedBy, DecidedAt = decidedAt is DateTime da ? Trim(da) : null, DecisionNote = note,
            };
            // Yêu cầu còn chờ mà đã qua hạn lúc nạp dữ liệu thì lưu là hết hạn (SPEC 3.19-09)
            if (ShiftSwapRules.IsExpired(r.Status, r.ExpiresAt, _now)) r.Status = ShiftSwapStatus.Expired;
            ShiftSwapRequestDAL.Insert(r, conn, tx);
        }

        // Rạp 1
        Add(0, ShiftSwapKind.Give, _gateOf[0], 2, _shiftManagerOf[0], ShiftSwapStatus.PendingPeer, "Có lịch thi học kỳ buổi chiều", _now.AddHours(-3));
        Add(0, ShiftSwapKind.Open, _cashierOf[0], 6, null, ShiftSwapStatus.PendingPeer, "Đưa mẹ đi khám bệnh buổi sáng", _now.AddHours(-5));
        Add(0, ShiftSwapKind.Give, _cashierOf[0], 4, _shiftManagerOf[0], ShiftSwapStatus.Rejected, "Về quê dự đám giỗ", _now.AddDays(-2),
            respondedAt: _now.AddDays(-2).AddHours(2), targetConsent: false, decidedBy: _managerId, decidedAt: _now.AddDays(-1),
            note: "Ngày đó có suất chiếu sớm, cần thu ngân quen quầy; bạn xin nghỉ phép thay vì đổi ca");
        Add(0, ShiftSwapKind.Give, _gateOf[0], 5, _shiftManagerOf[0], ShiftSwapStatus.Cancelled, "Có việc gia đình", _now.AddDays(-1), decidedAt: _now.AddHours(-20));

        // Rạp 2
        Add(1, ShiftSwapKind.Give, _gateOf[1], 1, _shiftManagerOf[1], ShiftSwapStatus.PendingApproval, "Đi đám cưới bạn thân", _now.AddHours(-8),
            respondedAt: _now.AddHours(-6), targetConsent: true);
        Add(1, ShiftSwapKind.Give, _cashierOf[1], 3, _shiftManagerOf[1], ShiftSwapStatus.Declined, "Muốn nghỉ để ôn thi", _now.AddDays(-1), respondedAt: _now.AddHours(-18));
        Add(1, ShiftSwapKind.Give, _cashierOf[1], 0, _shiftManagerOf[1], ShiftSwapStatus.Expired, "Bận việc buổi sáng", _today.AddDays(-1).AddHours(10));
    }
}
