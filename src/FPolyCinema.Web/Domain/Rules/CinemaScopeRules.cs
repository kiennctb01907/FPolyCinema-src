using FPolyCinema.Web.Domain.Constants;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Phạm vi rạp của tài khoản quản trị (SPEC 2.5-14). Logic thuần, có unit test.
/// scopeCinemaId là rạp gắn với tài khoản đang đăng nhập (claim CinemaId); null là quản lý toàn chuỗi.
/// Service nhận scopeCinemaId ở mọi thao tác ghi và tự kiểm, không tin rạp hay mã đối tượng do trình duyệt gửi.
/// </summary>
public static class CinemaScopeRules
{
    public const string OtherCinemaMessage = "Dữ liệu này thuộc rạp khác. Bạn chỉ quản lý được rạp của mình.";
    public const string ChainOnlyMessage = "Mục này dùng chung cho mọi rạp nên chỉ quản lý toàn chuỗi được sửa. Bạn liên hệ quản lý toàn chuỗi nếu cần thay đổi.";
    public const string StaffCinemaMessage = "Bạn chỉ phân công được nhân viên vào rạp của mình. Bạn chọn rạp của mình.";

    /// <summary>Tài khoản có được thao tác dữ liệu của rạp này không.</summary>
    public static bool CanAccess(int? scopeCinemaId, int cinemaId) => scopeCinemaId == null || scopeCinemaId == cinemaId;

    /// <summary>
    /// Nhân viên có thuộc phạm vi quản lý không. Tài khoản toàn chuỗi (CinemaId trống) không thuộc phạm vi của quản lý một rạp.
    /// </summary>
    public static bool CanManageStaff(int? scopeCinemaId, int? staffCinemaId) => scopeCinemaId == null || scopeCinemaId == staffCinemaId;

    /// <summary>Chặn (ACCESS_DENIED) khi dữ liệu thuộc rạp khác.</summary>
    public static void EnsureAccess(int? scopeCinemaId, int cinemaId)
    {
        if (!CanAccess(scopeCinemaId, cinemaId)) throw new BusinessRuleException(ErrorCodes.AccessDenied, OtherCinemaMessage);
    }

    /// <summary>Chặn (ACCESS_DENIED) khi sửa dữ liệu dùng chung toàn chuỗi mà tài khoản chỉ quản lý một rạp.</summary>
    public static void EnsureChain(int? scopeCinemaId)
    {
        if (scopeCinemaId != null) throw new BusinessRuleException(ErrorCodes.AccessDenied, ChainOnlyMessage);
    }
}
