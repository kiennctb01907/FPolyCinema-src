namespace FPolyCinema.Web.Domain.Constants;

/// <summary>Tên policy phân quyền (CONTRACTS mục 2). Program.cs khai báo bằng AddPolicy với đúng tên này.</summary>
public static class Policies
{
    /// <summary>POSCashier, TicketInspector, ShiftManager, Manager – giữ đúng tên slide bài 4.</summary>
    public const string EmployeeOrManager = "EmployeeOrManager";

    /// <summary>Manager – giữ đúng tên slide bài 4.</summary>
    public const string ManagerOnly = "ManagerOnly";

    /// <summary>POSCashier, ShiftManager, Manager.</summary>
    public const string PosStaff = "PosStaff";

    /// <summary>TicketInspector, ShiftManager, Manager.</summary>
    public const string GateStaff = "GateStaff";

    /// <summary>ShiftManager, Manager.</summary>
    public const string SupervisorOrManager = "SupervisorOrManager";

    /// <summary>Customer.</summary>
    public const string CustomerOnly = "CustomerOnly";
}

/// <summary>Tên claim trong cookie đăng nhập (SPEC 2.5): ngoài NameIdentifier, Name, Email, Role của ClaimTypes.</summary>
public static class AppClaims
{
    /// <summary>Rạp của nhân viên; không có với khách và quản lý toàn chuỗi.</summary>
    public const string CinemaId = "CinemaId";

    /// <summary>"1" khi tài khoản đang dùng mật khẩu được cấp (Users.MustChangePassword = 1).</summary>
    public const string MustChangePassword = "MustChangePassword";

    /// <summary>Dấu của mật khẩu hiện tại; đổi mật khẩu thì các phiên mang dấu cũ bị đăng xuất.</summary>
    public const string PasswordStamp = "PasswordStamp";
}

/// <summary>Hành động ghi vào AuditLogs (CONTRACTS C3-39), mỗi phase thêm hành động của mình.</summary>
public static class AuditAction
{
    public const string UserLocked = "USER_LOCKED";
    public const string UserUnlocked = "USER_UNLOCKED";

    /// <summary>Sửa bảng giá: các dòng PricingRules của một rạp hoặc mức giảm AudienceDiscounts (SPEC 2.7).</summary>
    public const string PricingUpdated = "PRICING_UPDATED";

    /// <summary>Hủy hóa đơn đã thanh toán (VOIDED_BY_POS), quản lý duyệt (SPEC 2.7, 3.6).</summary>
    public const string VoidBill = "VOID_BILL";

    /// <summary>Nhân viên quầy bỏ qua luật ghế mồ côi kèm lý do (SPEC 2.7, 3.5).</summary>
    public const string OrphanSeatOverride = "ORPHAN_SEAT_OVERRIDE";

    /// <summary>Đổi hoặc nâng hạng ghế tại quầy (SPEC 2.7-07, 3.10).</summary>
    public const string SeatSwapped = "SEAT_SWAPPED";

    /// <summary>Giải phóng ghế nội bộ của một suất (SPEC 2.7-07, 3.2-07).</summary>
    public const string HouseSeatReleased = "HOUSE_SEAT_RELEASED";

    /// <summary>Hủy suất do sự cố (SPEC 2.7-07, 3.10).</summary>
    public const string ShowtimeCancelled = "SHOWTIME_CANCELLED";

    /// <summary>Duyệt phiếu hủy hàng hỏng (SPEC 2.7-07, 3.11-15).</summary>
    public const string WastageApproved = "WASTAGE_APPROVED";

    /// <summary>Từ chối phiếu hủy hàng hỏng.</summary>
    public const string WastageRejected = "WASTAGE_REJECTED";

    // ---------------------------------------------------------------- bổ sung 27/11/2026 (SPEC 3.15)
    /// <summary>Tạo voucher khuyến mãi (SPEC 3.15-01).</summary>
    public const string VoucherCreated = "VOUCHER_CREATED";

    /// <summary>Sửa hoặc bật tắt voucher (SPEC 3.15-02).</summary>
    public const string VoucherUpdated = "VOUCHER_UPDATED";

    /// <summary>Xóa voucher chưa dùng lần nào (SPEC 3.15-04).</summary>
    public const string VoucherDeleted = "VOUCHER_DELETED";

    /// <summary>Nhân viên mở trang chi tiết khách hàng có đầy đủ dữ liệu cá nhân (SPEC 3.15-05).</summary>
    public const string CustomerViewed = "CUSTOMER_VIEWED";

    /// <summary>Khóa tài khoản khách kèm lý do (SPEC 3.15-07).</summary>
    public const string CustomerLocked = "CUSTOMER_LOCKED";

    /// <summary>Mở lại tài khoản khách kèm lý do (SPEC 3.15-07).</summary>
    public const string CustomerUnlocked = "CUSTOMER_UNLOCKED";

    // ---------------------------------------------------------------- bổ sung 01/12/2026 (SPEC 3.16)
    /// <summary>Lập phiếu rút tiền, thu, chi trong ca (SPEC 3.16-02).</summary>
    public const string CashMovementCreated = "CASH_MOVEMENT_CREATED";

    /// <summary>Hủy phiếu thu chi trong ca (SPEC 3.16-03).</summary>
    public const string CashMovementVoided = "CASH_MOVEMENT_VOIDED";

    /// <summary>Quản lý đóng thay ca bị bỏ quên (SPEC 3.16-18).</summary>
    public const string PosShiftClosedForOther = "POS_SHIFT_CLOSED_FOR_OTHER";

    /// <summary>Chốt sổ ngày (SPEC 3.16-13).</summary>
    public const string DayClosed = "DAY_CLOSED";

    /// <summary>Điều chỉnh sau khi chốt ngày (SPEC 3.16-14).</summary>
    public const string DayCloseAdjusted = "DAY_CLOSE_ADJUSTED";

    /// <summary>Thêm, sửa, xóa ca trong lịch làm việc (SPEC 3.17-01).</summary>
    public const string WorkShiftCreated = "WORK_SHIFT_CREATED";
    public const string WorkShiftUpdated = "WORK_SHIFT_UPDATED";
    public const string WorkShiftDeleted = "WORK_SHIFT_DELETED";

    /// <summary>Quản lý sửa hoặc thêm lượt chấm công (SPEC 3.17-10).</summary>
    public const string AttendanceAdjusted = "ATTENDANCE_ADJUSTED";

    /// <summary>Duyệt làm thêm, duyệt hoặc từ chối đề nghị sửa giờ, chốt và mở lại bảng công (SPEC 3.21-02, 3.21-05, 3.21-07, 3.21-08).</summary>
    public const string AttendanceExtraApproved = "ATTENDANCE_EXTRA_APPROVED";
    public const string AttendanceCorrectionApproved = "ATTENDANCE_CORRECTION_APPROVED";
    public const string AttendanceCorrectionRejected = "ATTENDANCE_CORRECTION_REJECTED";
    public const string TimesheetClosed = "TIMESHEET_CLOSED";
    public const string TimesheetReopened = "TIMESHEET_REOPENED";

    /// <summary>Hoàn tất kiểm tra mở hoặc đóng rạp (SPEC 3.17-13).</summary>
    public const string ChecklistCompleted = "CHECKLIST_COMPLETED";

    /// <summary>Lưu hoặc xóa một bản hồ sơ lao động (SPEC 3.18-01, 3.18-02).</summary>
    public const string EmploymentSaved = "EMPLOYMENT_SAVED";
    public const string EmploymentDeleted = "EMPLOYMENT_DELETED";

    /// <summary>Thêm, xóa mức lương tối thiểu hoặc đổi vùng của rạp (SPEC 3.18-04).</summary>
    public const string MinimumWageSaved = "MINIMUM_WAGE_SAVED";

    /// <summary>Đơn nghỉ và điều chỉnh phép (SPEC 3.18-10..16).</summary>
    public const string LeaveRequested = "LEAVE_REQUESTED";
    public const string LeaveApproved = "LEAVE_APPROVED";
    public const string LeaveRejected = "LEAVE_REJECTED";
    public const string LeaveCancelled = "LEAVE_CANCELLED";
    public const string LeaveAdjusted = "LEAVE_ADJUSTED";

    /// <summary>Yêu cầu đổi ca (SPEC 3.19-01..08).</summary>
    public const string ShiftSwapRequested = "SHIFT_SWAP_REQUESTED";
    public const string ShiftSwapAccepted = "SHIFT_SWAP_ACCEPTED";
    public const string ShiftSwapDeclined = "SHIFT_SWAP_DECLINED";
    public const string ShiftSwapCancelled = "SHIFT_SWAP_CANCELLED";
    public const string ShiftSwapApproved = "SHIFT_SWAP_APPROVED";
    public const string ShiftSwapRejected = "SHIFT_SWAP_REJECTED";
    public const string KioskRegistered = "KIOSK_REGISTERED";
    public const string KioskRevoked = "KIOSK_REVOKED";
    public const string FaceEnrolled = "FACE_ENROLLED";
    public const string FaceEnrollmentDeleted = "FACE_ENROLLMENT_DELETED";
    public const string FaceConsentWithdrawn = "FACE_CONSENT_WITHDRAWN";
    public const string FacePunchApproved = "FACE_PUNCH_APPROVED";
    public const string FacePunchRejected = "FACE_PUNCH_REJECTED";
    public const string FacePhotoViewed = "FACE_PHOTO_VIEWED";

    /// <summary>Quản lý rạp ẩn hoặc hiện lại đánh giá phim của khách (SPEC 3.22-07).</summary>
    public const string ReviewHidden = "REVIEW_HIDDEN";
    public const string ReviewUnhidden = "REVIEW_UNHIDDEN";

    /// <summary>Nhân viên đồng ý hoặc không đồng ý làm thêm trên một ca (SPEC 3.24-02).</summary>
    public const string OvertimeConsentGiven = "OVERTIME_CONSENT_GIVEN";
    public const string OvertimeConsentDeclined = "OVERTIME_CONSENT_DECLINED";
    /// <summary>Quản lý thêm hoặc xóa lần nghỉ giữa giờ (SPEC 3.24-08).</summary>
    public const string AttendanceBreakAdjusted = "ATTENDANCE_BREAK_ADJUSTED";
    /// <summary>Chấm công trên điện thoại (SPEC 3.25-01..03, 3.25-06).</summary>
    public const string MobilePunchSettingsSaved = "MOBILE_PUNCH_SETTINGS_SAVED";
    public const string DeviceRegistered = "DEVICE_REGISTERED";
    public const string DeviceApproved = "DEVICE_APPROVED";
    public const string DeviceRevoked = "DEVICE_REVOKED";
    public const string FaceConsentUpdated = "FACE_CONSENT_UPDATED";
    /// <summary>Lương tạm tính (SPEC 3.26-01, 3.26-08, 3.26-11, 3.26-12, 3.26-14).</summary>
    public const string PayrollParameterSaved = "PAYROLL_PARAMETER_SAVED";
    public const string PayAdjustmentSaved = "PAY_ADJUSTMENT_SAVED";
    public const string PayAdjustmentDeleted = "PAY_ADJUSTMENT_DELETED";
    public const string PayrollCalculated = "PAYROLL_CALCULATED";
    public const string PayrollLocked = "PAYROLL_LOCKED";
    public const string PayrollExported = "PAYROLL_EXPORTED";

    /// <summary>Mọi hành động, theo thứ tự hiện ở bộ lọc nhật ký thao tác (UI A13).</summary>
    public static readonly string[] All =
    {
        UserLocked, UserUnlocked, PricingUpdated, VoidBill, OrphanSeatOverride, SeatSwapped, HouseSeatReleased, ShowtimeCancelled, WastageApproved, WastageRejected,
        VoucherCreated, VoucherUpdated, VoucherDeleted, CustomerViewed, CustomerLocked, CustomerUnlocked,
        CashMovementCreated, CashMovementVoided, PosShiftClosedForOther, DayClosed, DayCloseAdjusted,
        WorkShiftCreated, WorkShiftUpdated, WorkShiftDeleted, AttendanceAdjusted, ChecklistCompleted,
        EmploymentSaved, EmploymentDeleted, MinimumWageSaved, LeaveRequested, LeaveApproved, LeaveRejected, LeaveCancelled, LeaveAdjusted,
        ShiftSwapRequested, ShiftSwapAccepted, ShiftSwapDeclined, ShiftSwapCancelled, ShiftSwapApproved, ShiftSwapRejected,
        KioskRegistered, KioskRevoked, FaceEnrolled, FaceEnrollmentDeleted, FaceConsentWithdrawn, FacePunchApproved, FacePunchRejected, FacePhotoViewed,
        AttendanceExtraApproved, AttendanceCorrectionApproved, AttendanceCorrectionRejected, TimesheetClosed, TimesheetReopened,
        ReviewHidden, ReviewUnhidden,
        OvertimeConsentGiven, OvertimeConsentDeclined, AttendanceBreakAdjusted,
        MobilePunchSettingsSaved, DeviceRegistered, DeviceApproved, DeviceRevoked, FaceConsentUpdated,
        PayrollParameterSaved, PayAdjustmentSaved, PayAdjustmentDeleted, PayrollCalculated, PayrollLocked, PayrollExported,
    };
}
