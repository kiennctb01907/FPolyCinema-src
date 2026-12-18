namespace FPolyCinema.Web.Domain.Constants;

/// <summary>Trạng thái ca bán hàng (cột PosShifts.Status).</summary>
public static class ShiftStatus
{
    public const string Open = "OPEN";
    public const string Closed = "CLOSED";

    public static readonly string[] All = { Open, Closed };
}

/// <summary>Loại phiếu thu chi tiền mặt trong ca (cột CashMovements.Type, SPEC 3.16-01).</summary>
public static class CashMovementType
{
    /// <summary>Rút tiền từ ngăn kéo về két trung tâm.</summary>
    public const string SafeDrop = "SAFE_DROP";

    /// <summary>Bổ sung tiền lẻ từ két trung tâm vào ngăn kéo.</summary>
    public const string PaidIn = "PAID_IN";

    /// <summary>Chi tiền mặt từ ngăn kéo.</summary>
    public const string PaidOut = "PAID_OUT";

    public static readonly string[] All = { SafeDrop, PaidIn, PaidOut };
}

/// <summary>Số được điều chỉnh sau khi chốt ngày (cột DailyCloseAdjustments.Target, SPEC 3.16-14).</summary>
public static class AdjustmentTarget
{
    /// <summary>Số phải có.</summary>
    public const string Expected = "EXPECTED";

    /// <summary>Số thực nhận.</summary>
    public const string Actual = "ACTUAL";

    public static readonly string[] All = { Expected, Actual };
}

/// <summary>Loại yêu cầu phê duyệt (cột SupervisorApprovals.Type).</summary>
public static class ApprovalType
{
    public const string VoidBill = "VOID_BILL";

    public static readonly string[] All = { VoidBill };
}

/// <summary>Trạng thái yêu cầu phê duyệt (cột SupervisorApprovals.Status).</summary>
public static class ApprovalStatus
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Expired = "EXPIRED";

    public static readonly string[] All = { Pending, Approved, Rejected, Expired };
}

/// <summary>Cách duyệt (cột SupervisorApprovals.Method).</summary>
public static class ApprovalMethod
{
    public const string Pin = "PIN";
    public const string Remote = "REMOTE";

    public static readonly string[] All = { Pin, Remote };
}

/// <summary>Trạng thái phiếu hủy hàng (cột WastageLogs.Status).</summary>
public static class WastageStatus
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";

    public static readonly string[] All = { Pending, Approved, Rejected };
}

/// <summary>Loại giao dịch kho (cột InventoryTransactions.Type).</summary>
public static class InventoryTxnType
{
    public const string Import = "IMPORT";
    public const string Reserve = "RESERVE";
    public const string Release = "RELEASE";
    public const string Consume = "CONSUME";
    public const string Wastage = "WASTAGE";
    public const string Adjust = "ADJUST";

    public static readonly string[] All = { Import, Reserve, Release, Consume, Wastage, Adjust };
}

/// <summary>Loại hợp đồng doanh nghiệp (cột CorporateBookings.Type).</summary>
public static class CorporateType
{
    public const string PrivateScreening = "PRIVATE_SCREENING";
    public const string VoucherBatch = "VOUCHER_BATCH";

    public static readonly string[] All = { PrivateScreening, VoucherBatch };
}

/// <summary>Vị trí làm việc trong lịch (CONTRACTS C3-42, SPEC 3.17-01).</summary>
public static class WorkPosition
{
    public const string BoxOffice = "BOX_OFFICE";
    public const string Concession = "CONCESSION";
    public const string Gate = "GATE";
    public const string Supervisor = "SUPERVISOR";

    public static readonly string[] All = { BoxOffice, Concession, Gate, Supervisor };
}

/// <summary>Nguồn của lượt chấm công (CONTRACTS C3-43): nhân viên tự bấm hoặc quản lý thêm cho người quên.</summary>
public static class AttendanceSource
{
    public const string Self = "SELF";
    public const string Manual = "MANUAL";
    /// <summary>Chấm tại máy chấm công bằng khuôn mặt (SPEC 3.20-06, 3.20-08).</summary>
    public const string Face = "FACE";
    /// <summary>Tự bấm trên điện thoại đã được duyệt, có vị trí (SPEC 3.25-04).</summary>
    public const string Mobile = "MOBILE";

    public static readonly string[] All = { Self, Manual, Face, Mobile };
}

/// <summary>Loại kiểm tra (CONTRACTS C3-44).</summary>
public static class ChecklistKind
{
    public const string Opening = "OPENING";
    public const string Closing = "CLOSING";

    public static readonly string[] All = { Opening, Closing };
}

/// <summary>Khu vực của mục kiểm tra (CONTRACTS C3-45).</summary>
public static class ChecklistArea
{
    public const string Safety = "SAFETY";
    public const string Auditorium = "AUDITORIUM";
    public const string Concession = "CONCESSION";
    public const string BoxOffice = "BOX_OFFICE";
    public const string Hygiene = "HYGIENE";

    public static readonly string[] All = { Safety, Auditorium, Concession, BoxOffice, Hygiene };
}

/// <summary>Phạm vi của mục kiểm tra (CONTRACTS C3-46): cả rạp hoặc từng phòng chiếu đang hoạt động.</summary>
public static class ChecklistScope
{
    public const string Cinema = "CINEMA";
    public const string Auditorium = "AUDITORIUM";

    public static readonly string[] All = { Cinema, Auditorium };
}

/// <summary>Loại hợp đồng trong hồ sơ lao động (CONTRACTS C3-47, SPEC 3.18-01).</summary>
public static class ContractType
{
    public const string Indefinite = "INDEFINITE";
    public const string FixedTerm = "FIXED_TERM";
    public const string ShortTerm = "SHORT_TERM";
    public const string Probation = "PROBATION";

    public static readonly string[] All = { Indefinite, FixedTerm, ShortTerm, Probation };
}

/// <summary>Hình thức trả lương (CONTRACTS C3-48).</summary>
public static class WageType
{
    public const string Hourly = "HOURLY";
    public const string Monthly = "MONTHLY";

    public static readonly string[] All = { Hourly, Monthly };
}

/// <summary>Vùng lương tối thiểu (CONTRACTS C3-49, NĐ 293/2025/NĐ-CP).</summary>
public static class WageRegion
{
    public const string I = "I";
    public const string II = "II";
    public const string III = "III";
    public const string IV = "IV";

    public static readonly string[] All = { I, II, III, IV };
}

/// <summary>Loại nghỉ (CONTRACTS C3-50, SPEC 3.18-07).</summary>
public static class LeaveType
{
    public const string Annual = "ANNUAL";
    public const string Marriage = "MARRIAGE";
    public const string ChildMarriage = "CHILD_MARRIAGE";
    public const string Bereavement = "BEREAVEMENT";
    public const string FamilyUnpaid = "FAMILY_UNPAID";
    public const string Sick = "SICK";
    public const string Unpaid = "UNPAID";

    public static readonly string[] All = { Annual, Marriage, ChildMarriage, Bereavement, FamilyUnpaid, Sick, Unpaid };
}

/// <summary>Trạng thái đơn nghỉ (CONTRACTS C3-51).</summary>
public static class LeaveStatus
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";

    public static readonly string[] All = { Pending, Approved, Rejected, Cancelled };
}

/// <summary>Kiểu yêu cầu đổi ca (CONTRACTS C3-52, SPEC 3.19-01).</summary>
public static class ShiftSwapKind
{
    public const string Give = "GIVE";
    public const string Swap = "SWAP";
    public const string Open = "OPEN";

    public static readonly string[] All = { Give, Swap, Open };
}

/// <summary>Trạng thái yêu cầu đổi ca (CONTRACTS C3-53, SPEC 3.19).</summary>
public static class ShiftSwapStatus
{
    public const string PendingPeer = "PENDING_PEER";
    public const string PendingApproval = "PENDING_APPROVAL";
    public const string Approved = "APPROVED";
    public const string Declined = "DECLINED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";
    public const string Expired = "EXPIRED";
    public const string Voided = "VOIDED";

    public static readonly string[] All = { PendingPeer, PendingApproval, Approved, Declined, Rejected, Cancelled, Expired, Voided };

    /// <summary>Còn đang chờ: chờ người nhận hoặc chờ quản lý duyệt.</summary>
    public static bool IsPending(string status) => status is PendingPeer or PendingApproval;
}

/// <summary>Kết quả một lần chấm công bằng khuôn mặt (CONTRACTS C3-54, SPEC 3.20).</summary>
public static class FacePunchResult
{
    public const string Matched = "MATCHED";
    public const string NotMatched = "NOT_MATCHED";
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";

    public static readonly string[] All = { Matched, NotMatched, Pending, Approved, Rejected };
}

/// <summary>Chiều của lượt chấm khuôn mặt (CONTRACTS C3-55).</summary>
public static class FacePunchDirection
{
    public const string In = "IN";
    public const string Out = "OUT";

    public static readonly string[] All = { In, Out };
}

/// <summary>Trạng thái đề nghị sửa giờ chấm công (CONTRACTS C3-56, SPEC 3.21-04, 3.21-05).</summary>
public static class AttendanceCorrectionStatus
{
    public const string Pending = "PENDING";
    public const string Approved = "APPROVED";
    public const string Rejected = "REJECTED";
    public const string Cancelled = "CANCELLED";

    public static readonly string[] All = { Pending, Approved, Rejected, Cancelled };
}

/// <summary>Đồng ý làm thêm của một ca (CONTRACTS C3-63, SPEC 3.24-01).</summary>
public static class OvertimeConsentStatus
{
    public const string Pending = "PENDING";
    public const string Accepted = "ACCEPTED";
    public const string Declined = "DECLINED";

    public static readonly string[] All = { Pending, Accepted, Declined };
}

/// <summary>Nguồn của lần nghỉ giữa giờ (CONTRACTS C3-64, SPEC 3.24-05, 3.24-08).</summary>
public static class BreakSource
{
    public const string Self = "SELF";
    public const string Manual = "MANUAL";

    public static readonly string[] All = { Self, Manual };
}

/// <summary>Hành động của một lần chấm trên điện thoại (CONTRACTS C3-65, SPEC 3.25-04).</summary>
public static class MobilePunchAction
{
    public const string In = "IN";
    public const string Out = "OUT";
    public const string BreakStart = "BREAK_START";
    public const string BreakEnd = "BREAK_END";

    public static readonly string[] All = { In, Out, BreakStart, BreakEnd };
}

/// <summary>Khóa tham số lương (CONTRACTS C3-66, SPEC 3.26-01).</summary>
public static class PayrollParameterKey
{
    public const string SiRate = "SI_RATE";
    public const string HiRate = "HI_RATE";
    public const string UiRate = "UI_RATE";
    public const string BaseSalary = "BASE_SALARY";
    public const string PartTimeInsuranceMin = "PART_TIME_INSURANCE_MIN";
    public const string PersonalDeduction = "PERSONAL_DEDUCTION";
    public const string DependentDeduction = "DEPENDENT_DEDUCTION";
    public const string PitBrackets = "PIT_BRACKETS";
    public const string FlatTaxRate = "FLAT_TAX_RATE";
    public const string FlatTaxThreshold = "FLAT_TAX_THRESHOLD";

    public static readonly string[] All = { SiRate, HiRate, UiRate, BaseSalary, PartTimeInsuranceMin, PersonalDeduction, DependentDeduction, PitBrackets, FlatTaxRate, FlatTaxThreshold };
}

/// <summary>Trạng thái bảng lương (CONTRACTS C3-67, SPEC 3.26-11, 3.26-12).</summary>
public static class PayrollRunStatus
{
    public const string Draft = "DRAFT";
    public const string Locked = "LOCKED";

    public static readonly string[] All = { Draft, Locked };
}

/// <summary>Loại khoản điều chỉnh lương (CONTRACTS C3-68, SPEC 3.26-08).</summary>
public static class PayAdjustmentKind
{
    public const string Advance = "ADVANCE";
    public const string Damage = "DAMAGE";
    public const string Arrears = "ARREARS";
    public const string Recovery = "RECOVERY";

    public static readonly string[] All = { Advance, Damage, Arrears, Recovery };
}

/// <summary>Tám loại giờ khi tính lương (CONTRACTS C3-69, SPEC 3.26-03).</summary>
public static class PayCategory
{
    public const string NormalDay = "NORMAL_DAY";
    public const string NormalNight = "NORMAL_NIGHT";
    public const string OtDay = "OT_DAY";
    public const string OtNight = "OT_NIGHT";
    public const string RestDay = "REST_DAY";
    public const string RestNight = "REST_NIGHT";
    public const string HolidayDay = "HOLIDAY_DAY";
    public const string HolidayNight = "HOLIDAY_NIGHT";

    public static readonly string[] All = { NormalDay, NormalNight, OtDay, OtNight, RestDay, RestNight, HolidayDay, HolidayNight };
}
