using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

/// <summary>Ô chọn quản lý nhập PIN xác nhận (_ApproverSelect); danh sách đã bỏ người đang thao tác.</summary>
public sealed record ApproverSelectVm(string Id, string Label, List<SupervisorRow> Supervisors);

/// <summary>Bảng phiếu thu chi (_CashMovements); CanVoid hiện nút hủy phiếu.</summary>
public sealed record CashMovementsVm(List<CashMovementRow> Rows, bool CanVoid);

/// <summary>Thu chi tiền mặt trong ca (UI P8). Không chứa số tiền hệ thống tính để giữ đóng ca mù.</summary>
public sealed class CashVm
{
    public PosShift Shift { get; init; } = null!;
    public List<CashMovementRow> Rows { get; init; } = new();
    public List<SupervisorRow> Supervisors { get; init; } = new();
}

/// <summary>Danh sách ngày đã chốt của một rạp (UI A15).</summary>
public sealed class DayCloseIndexVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public List<DailyCloseRow> Rows { get; init; } = new();
    public DateTime NextDate { get; init; }

    /// <summary>Lý do chưa chốt được ngày kế tiếp (null khi mở được trang đối soát).</summary>
    public string? NotYetReason { get; init; }
}

/// <summary>Trang đối soát trước khi chốt (UI A15). Còn lý do chặn thì không hiện số liệu.</summary>
public sealed class DayCloseNewVm
{
    public Cinema Cinema { get; init; } = null!;
    public DayClosePreview Preview { get; init; } = null!;
    public List<SupervisorRow> Supervisors { get; init; } = new();
}

/// <summary>Chi tiết ngày đã chốt (UI A15).</summary>
public sealed class DayCloseDetailVm
{
    public DayCloseDetail Detail { get; init; } = null!;
    public bool CanAdjust { get; init; }
    public List<SupervisorRow> Supervisors { get; init; } = new();
}
