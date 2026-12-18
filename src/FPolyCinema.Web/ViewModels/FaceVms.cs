using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

/// <summary>Máy chấm công (UI P12). Home null: trình duyệt chưa đăng ký làm máy chấm công.</summary>
public sealed class KioskVm
{
    public KioskHome? Home { get; init; }
    public DateTime Now { get; init; }
    public CinemaRules Rules { get; init; } = null!;
}

/// <summary>Đăng ký khuôn mặt trên máy (UI P13). Page null: trình duyệt chưa đăng ký làm máy chấm công.</summary>
public sealed class EnrollVm
{
    public EnrollPage? Page { get; init; }
    public CinemaRules Rules { get; init; } = null!;
}

/// <summary>Quản lý chấm công khuôn mặt của một rạp (UI A23).</summary>
public sealed class FaceManageVm
{
    public List<Cinema> Cinemas { get; init; } = new();
    public Cinema Cinema { get; init; } = null!;
    public FaceManage Data { get; init; } = null!;

    /// <summary>Quản lý rạp: đăng ký, thu hồi máy, xóa mẫu. Quản lý ca chỉ xem và duyệt.</summary>
    public bool CanManage { get; init; }
    public int SelfId { get; init; }
    public CinemaRules Rules { get; init; } = null!;
    public DateTime Now { get; init; }
}

/// <summary>Máy của một lần chấm ở trang quản lý (UI A23-05): điện thoại hay máy chấm công, tên máy.</summary>
public sealed record PunchDeviceVm(FPolyCinema.Web.Entities.FacePunch Punch, string Name, bool Phone);
