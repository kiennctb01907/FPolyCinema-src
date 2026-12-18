using FPolyCinema.Web.Domain.Constants;

namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Quy tắc vận hành dùng chung cho mọi service (CONTRACTS mục 7, khóa CinemaRules).
/// Giá trị mặc định ở đây trùng với appsettings.json; mọi khóa ghi đè được bằng biến môi trường
/// dạng CinemaRules__TênKhóa (ví dụ CinemaRules__SeatHoldMinutes=12).
/// </summary>
public class CinemaRules
{
    public const string SectionName = "CinemaRules";

    /// <summary>Múi giờ Việt Nam. Trên Windows cũ không có tên IANA thì dùng "SE Asia Standard Time".</summary>
    public string TimeZoneId { get; set; } = "Asia/Ho_Chi_Minh";

    public int SeatHoldMinutes { get; set; } = 10;
    public int SeatHoldExtendMinutes { get; set; } = 5;
    public int HoldSweepSeconds { get; set; } = 20;

    /// <summary>Số ghế tối đa của một đơn online (SPEC 3.5-14); quầy không giới hạn vì có nhân viên bán cho đoàn.</summary>
    public int MaxSeatsPerOnlineBill { get; set; } = 10;
    public int OnlineSalesCutoffMinutes { get; set; } = 0;
    public int PosSalesCutoffMinutes { get; set; } = 15;

    public int AdsMinutes { get; set; } = 15;
    public int CreditsMinutes { get; set; } = 5;
    public int CleaningMinutes { get; set; } = 15;
    public int ScheduleRoundMinutes { get; set; } = 5;
    public int BoardingLeadMinutes { get; set; } = 10;

    /// <summary>Giờ mở cửa của ngày vận hành. Suất bắt đầu trước 06:00 thuộc ngày vận hành hôm trước.</summary>
    public TimeSpan OperatingDayStart { get; set; } = new(8, 0, 0);
    public TimeSpan LastShowStartLatest { get; set; } = new(23, 30, 0);
    public TimeSpan ChildU13LatestEnd { get; set; } = new(22, 0, 0);
    public TimeSpan ChildU16LatestEnd { get; set; } = new(23, 0, 0);

    public decimal VietnameseFilmMinShare { get; set; } = 0.20m;
    public decimal VietnameseFilmTargetShare { get; set; } = 0.22m;
    public TimeSpan VietnameseFilmPriorityStart { get; set; } = new(18, 0, 0);
    public TimeSpan VietnameseFilmPriorityEnd { get; set; } = new(22, 0, 0);

    public TimeSpan PriceSlotAfternoonStart { get; set; } = new(12, 0, 0);
    public TimeSpan PriceSlotGoldenStart { get; set; } = new(17, 0, 0);
    public TimeSpan PriceSlotLateStart { get; set; } = new(22, 0, 0);
    public int PriceRoundTo { get; set; } = 1000;

    public int MaxSameMinuteStarts { get; set; } = 2;
    public int MinStartStaggerMinutes { get; set; } = 10;
    public int HouseSeatsPerAuditorium { get; set; } = 4;
    public int HouseSeatReminderMinutes { get; set; } = 30;

    public int SelfCancelMinMinutesBeforeStart { get; set; } = 120;
    public int SelfCancelMaxPerMonth { get; set; } = 2;
    public int ImHereWindowMinutesBeforeStart { get; set; } = 60;
    public int CrossShowtimeWindowMinutes { get; set; } = 60;
    public int GoodClusterScore { get; set; } = 75;

    /// <summary>VAT vé (%). 5% từ 01/07/2026: Điều 5 khoản 1 Nghị quyết 28/2026/QH16 (phổ biến phim, gồm chiếu phim trong rạp).</summary>
    public decimal TicketVatPercent { get; set; } = 5;

    /// <summary>VAT bắp nước (%). 10% giảm còn 8% theo Nghị quyết 204/2025/QH15 đến hết 31/12/2026; từ 01/01/2027 phải xem lại.</summary>
    public decimal FnbVatPercent { get; set; } = 8;

    /// <summary>Phần trăm tích điểm theo hạng thành viên (MEMBER, VIP, VVIP).</summary>
    public Dictionary<string, int> PointEarnPercent { get; set; } = new()
    {
        [LoyaltyTier.Member] = 5,
        [LoyaltyTier.Vip] = 7,
        [LoyaltyTier.Vvip] = 10,
    };
    public long PointValueVnd { get; set; } = 1000;
    public int MaxPointsRedeemPercent { get; set; } = 50;
    public long TierVipSpend12Months { get; set; } = 4_000_000;
    public long TierVvipSpend12Months { get; set; } = 8_000_000;

    /// <summary>Giá trị voucher sinh nhật theo hạng thành viên (SPEC 3.22-09).</summary>
    public Dictionary<string, long> BirthdayVoucherAmount { get; set; } = new()
    {
        [LoyaltyTier.Member] = 50_000,
        [LoyaltyTier.Vip] = 80_000,
        [LoyaltyTier.Vvip] = 120_000,
    };

    /// <summary>Voucher sinh nhật còn hạn ít nhất số ngày này kể từ lúc tặng (SPEC 3.22-09).</summary>
    public int BirthdayVoucherMinValidDays { get; set; } = 7;

    public long CompensationVoucherAmount { get; set; } = 50_000;
    public int CompensationVoucherValidDays { get; set; } = 60;
    public int ApprovalRequestExpireMinutes { get; set; } = 10;

    /// <summary>Tiền mặt trong ngăn kéo vượt mức này thì báo quản lý rút bớt (SPEC 3.16-05).</summary>
    public long CashDrawerLimit { get; set; } = 10_000_000;

    /// <summary>Chấm công (SPEC 3.17-06..09): vào sớm tối đa để gắn với ca, số phút trước khi tính đi muộn hoặc về sớm, lượt mở quá số giờ này coi như quên ra ca.</summary>
    public int AttendanceEarlyMinutes { get; set; } = 60;
    public int AttendanceGraceMinutes { get; set; } = 5;
    public int AttendanceStaleHours { get; set; } = 16;
    /// <summary>Lần chấm tại máy chấm công cách lần chấm trước dưới số phút này thì coi là bấm nhầm, không ghi (SPEC 3.20-16).</summary>
    public int AttendanceRepeatPunchMinutes { get; set; } = 10;

    /// <summary>Xếp lịch theo BLLĐ 2019 (SPEC 3.17-02, 3.17-04): tối đa giờ trong ngày, nghỉ giữa hai ngày, giờ bình thường mỗi tuần, làm thêm mỗi tháng.</summary>
    public int MaxDailyWorkHours { get; set; } = 12;
    public int MinRestHoursBetweenDays { get; set; } = 12;
    public int NormalWeeklyHours { get; set; } = 48;
    public int MaxMonthlyOvertimeHours { get; set; } = 40;

    /// <summary>Yêu cầu đổi ca hết hạn khi còn dưới số giờ này trước ca sớm nhất (SPEC 3.19-01, 3.19-09).</summary>
    public int ShiftSwapCutoffHours { get; set; } = 12;

    /// <summary>Chấm công bằng khuôn mặt (SPEC 3.20): ngưỡng độ giống (0–1, hàm similarity của Human), điểm chống giả mạo và sự sống tối thiểu.</summary>
    public decimal FaceMatchThreshold { get; set; } = 0.6m;
    public decimal FaceAntiSpoofMin { get; set; } = 0.5m;
    public decimal FaceLivenessMin { get; set; } = 0.5m;
    /// <summary>Số lần không khớp liên tiếp trong FaceAttemptWindowMinutes phút thì phải gửi quản lý duyệt (SPEC 3.20-07).</summary>
    public int FaceMaxAttempts { get; set; } = 3;
    public int FaceAttemptWindowMinutes { get; set; } = 10;
    public int FaceSamplesPerEnrollment { get; set; } = 3;
    /// <summary>Số ngày giữ ảnh lượt chấm; dung lượng tối đa một ảnh JPEG (SPEC 3.20-05, 3.20-11).</summary>
    public int FacePhotoRetentionDays { get; set; } = 30;
    public int FacePhotoMaxKb { get; set; } = 60;
    /// <summary>Nghỉ giữa giờ (BLLĐ 2019 Điều 109; SPEC 3.24-07): lượt từ số giờ này cần một lần nghỉ liên tục BreakMinutes phút, ban đêm NightBreakMinutes; tổng nghỉ trên BreakMaxMinutes là "Nghỉ dài".</summary>
    public int BreakRequiredAfterHours { get; set; } = 6;
    public int BreakMinutes { get; set; } = 30;
    public int NightBreakMinutes { get; set; } = 45;
    public int BreakMaxMinutes { get; set; } = 60;
    /// <summary>Chấm công trên điện thoại (SPEC 3.25-04): khoảng cách tối đa tới rạp và sai số vị trí tối đa.</summary>
    public int MobilePunchRadiusMeters { get; set; } = 200;
    public int MobilePunchMaxAccuracyMeters { get; set; } = 100;
    /// <summary>Nhận diện không cần chọn tên (SPEC 3.25-07): người giống nhất phải hơn người thứ hai ít nhất mức này.</summary>
    public decimal FaceIdentifyMargin { get; set; } = 0.05m;
    /// <summary>Chấm khi mất mạng ở máy chấm công (SPEC 3.25-08, 3.25-09): tuổi tối đa của lần chấm và số lần chấm máy giữ.</summary>
    public int OfflinePunchMaxHours { get; set; } = 24;
    public int OfflinePunchMaxQueue { get; set; } = 100;
    public int ManagerPinMaxAttempts { get; set; } = 5;
    public int ManagerPinLockMinutes { get; set; } = 5;
}
