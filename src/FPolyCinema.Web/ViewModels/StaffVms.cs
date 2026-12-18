using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

/// <summary>Chấm công của chính mình (UI P9).</summary>
public sealed class MyAttendanceVm
{
    public MyAttendance Data { get; init; } = null!;

    /// <summary>Khối chấm công bằng khuôn mặt (UI P9-04).</summary>
    public MyFace Face { get; init; } = null!;
    public DateTime Now { get; init; }

    /// <summary>Máy của rạp mà trình duyệt này đã được đăng ký; null thì không tự bấm vào ca, ra ca được ở đây (UI P9-05).</summary>
    public AttendanceKiosk? Device { get; init; }

    /// <summary>Ca có giờ làm thêm chưa kết thúc (UI P9-09, SPEC 3.24-02).</summary>
    public List<MyOvertimeShift> Overtime { get; init; } = new();

    /// <summary>Khối "Điện thoại chấm công" (UI P9-11, SPEC 3.25-02..05).</summary>
    public MyPhone Phone { get; init; } = null!;
    public Infrastructure.CinemaRules Rules { get; init; } = null!;
}

/// <summary>
/// Bảng chấm công dùng chung (_AttendanceTable). SelfId: dòng của người này không có nút sửa, duyệt làm thêm. CanRequest: nhân viên có nút
/// "Đề nghị sửa", "Báo thiếu lượt" (UI P9-06); Pending là Id lượt (dương) hoặc Id ca (âm) đã có đề nghị đang chờ.
/// </summary>
public sealed record AttendanceTableVm(List<AttendanceLine> Lines, bool CanAdjust, bool ShowDate, int SelfId = 0, bool CanRequest = false, ISet<int>? Pending = null);

/// <summary>Lịch làm việc một tuần (UI A16).</summary>
public sealed class WorkShiftWeekVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public WeekView Data { get; init; } = null!;
    public List<StaffInfo> Users { get; init; } = new();
    public DateTime Now { get; init; }
    public bool CanEdit { get; init; }
}

/// <summary>Chấm công trong ngày của rạp (UI A17).</summary>
public sealed class AttendanceDayVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public DateTime Date { get; init; }
    public List<AttendanceLine> Lines { get; init; } = new();

    /// <summary>Nhân viên thêm lượt được (đã bỏ chính người xem).</summary>
    public List<User> Staff { get; init; } = new();
    public DateTime Now { get; init; }

    /// <summary>Số lượt chấm khuôn mặt chờ duyệt của rạp (UI A17-04).</summary>
    public int FacePending { get; init; }

    /// <summary>Đề nghị sửa giờ chờ duyệt của rạp (UI A17-06).</summary>
    public List<AttendanceCorrectionView> Corrections { get; init; } = new();

    /// <summary>Lần chốt đang hiệu lực của tháng chứa ngày đang xem; có thì không sửa, thêm, duyệt làm thêm (UI A17-05).</summary>
    public TimesheetCloseInfo? MonthClose { get; init; }
}

/// <summary>Bảng công tháng (UI A17-02).</summary>
public sealed class AttendanceSummaryVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public DateTime Month { get; init; }
    public List<AttendanceSummaryRow> Rows { get; init; } = new();

    /// <summary>Khối chốt bảng công (UI A17-07); CanClose: quản lý rạp, quản lý toàn chuỗi (quản lý ca chỉ xem).</summary>
    public TimesheetCloseView Close { get; init; } = null!;
    public bool CanClose { get; init; }
}

/// <summary>Kiểm tra mở và đóng rạp (UI A18).</summary>
public sealed class ChecklistVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public ChecklistView Data { get; init; } = null!;
    public bool IsManager { get; init; }
}

/// <summary>Một kết quả gửi từ form kiểm tra: results[i].itemId, results[i].auditoriumId, results[i].passed, results[i].value, results[i].note.</summary>
public sealed class ChecklistResultForm
{
    public int ItemId { get; set; }
    public int? AuditoriumId { get; set; }
    public bool? Passed { get; set; }
    public decimal? Value { get; set; }
    public string? Note { get; set; }
}

/// <summary>Danh mục kiểm tra (UI A19).</summary>
public sealed class ChecklistItemsVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public string? Kind { get; init; }
    public List<ChecklistItem> Items { get; init; } = new();
    public bool HasAny { get; init; }
}

/// <summary>Form thêm, sửa mục kiểm tra (UI A19).</summary>
public sealed class ChecklistItemFormVm
{
    public int? Id { get; set; }
    public int CinemaId { get; set; }
    public string CinemaName { get; set; } = string.Empty;
    public string? Kind { get; set; }
    public string? Area { get; set; }
    public string? Name { get; set; }
    public string? Scope { get; set; }
    public bool Required { get; set; }
    public decimal? MinValue { get; set; }
    public decimal? MaxValue { get; set; }
    public string? Unit { get; set; }
    public int SortOrder { get; set; }

    /// <summary>Mục đã có kết quả: không đổi loại hay phạm vi.</summary>
    public bool Used { get; set; }
}

/// <summary>Nghỉ phép của chính mình (UI P10).</summary>
public sealed class MyLeaveVm
{
    public MyLeave Data { get; init; } = null!;
}

/// <summary>Duyệt nghỉ phép của rạp (UI A21). CanEdit: quản lý rạp; SelfId: đơn của chính người xem không có nút duyệt, hủy.</summary>
public sealed class LeaveReviewVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public LeaveReview Data { get; init; } = null!;
    public bool CanEdit { get; init; }
    public int SelfId { get; init; }
}

/// <summary>Danh sách hồ sơ lao động (UI A20). IsChain: quản lý toàn chuỗi (sửa được lương tối thiểu và vùng của rạp).</summary>
public sealed class EmploymentListVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public EmploymentList Data { get; init; } = null!;
    public bool IsChain { get; init; }
}

/// <summary>Hồ sơ một nhân viên (UI A20-02). IsSelf: người xem là chính nhân viên đó (không tự lập hồ sơ).</summary>
public sealed class EmploymentDetailVm
{
    public EmploymentDetail Data { get; init; } = null!;
    public bool IsSelf { get; init; }
}

/// <summary>Bảng đơn nghỉ dùng chung (_LeaveTable). ForManager: có cột người xin và nút hủy của quản lý; CanEdit: hiện nút; SelfId: đơn của người xem không có nút của quản lý.</summary>
public sealed record LeaveTableVm(List<LeaveRow> Rows, bool ForManager, bool CanEdit, int SelfId = 0);

/// <summary>Trang Đổi ca của nhân viên (UI P11).</summary>
public sealed class MySwapsVm
{
    public MySwaps Data { get; init; } = null!;
    public int SelfId { get; init; }
}

/// <summary>Duyệt đổi ca của rạp (UI A22). CanEdit: quản lý rạp; SelfId: yêu cầu có mình là một bên thì không có nút duyệt.</summary>
public sealed class SwapReviewVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public SwapReview Data { get; init; } = null!;
    public bool CanEdit { get; init; }
    public int SelfId { get; init; }
}

/// <summary>Một yêu cầu gửi tới mình hoặc ca đăng cho người nhận (UI P11-02). IsOpen: ca đăng (nút "Nhận ca", không có nút từ chối).</summary>
public sealed record SwapOfferVm(SwapChecked Item, bool IsOpen);

/// <summary>Bảng yêu cầu đổi ca (UI P11-03, A22-02). ForManager: thêm liên kết sang lịch tuần; SelfId: người xem (nút hủy cho yêu cầu mình tạo).</summary>
public sealed record SwapTableVm(List<SwapRow> Rows, bool ForManager, bool CanCancel, int SelfId = 0);

/// <summary>Kết quả tạm ứng kỳ 1 hiện sau khi tạo (UI A26-04).</summary>
public sealed record AdvanceLineVm(string Name, string Text);
public sealed record AdvanceResultVm(List<AdvanceLineVm> Created, List<AdvanceLineVm> Skipped);

/// <summary>Bảng lương (UI A26).</summary>
public sealed class PayrollVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public PayrollPage Data { get; init; } = null!;
    public AdvanceResultVm? Advance { get; init; }
}

/// <summary>Tham số lương (UI A27).</summary>
public sealed class PayrollParametersVm
{
    public List<PayrollParamGroup> Groups { get; init; } = new();
    public bool CanEdit { get; init; }
    public DateTime Today { get; init; }
}

/// <summary>Phiếu lương của tôi (UI P14).</summary>
public sealed class PayslipListVm
{
    public List<(PayrollRun Run, string CinemaName, long Net)> Slips { get; init; } = new();
    public Payslip? Current { get; init; }
}
