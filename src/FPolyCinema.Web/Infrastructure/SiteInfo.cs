namespace FPolyCinema.Web.Infrastructure;

/// <summary>
/// Thông tin chung của web khách dùng ở footer, trang liên hệ và các trang chính sách (SPEC 3.22-16..3.22-19).
/// Địa chỉ, hotline từng rạp đọc từ bảng Cinemas; ở đây chỉ có email hỗ trợ chung và ngày cập nhật nội dung chính sách.
/// </summary>
public static class SiteInfo
{
    public const string BrandName = "FPoly Cinema";
    public const string SupportEmail = "hotro@fpolycinema.vn";

    /// <summary>Ngày cập nhật nội dung các trang điều khoản, chính sách (dòng "Cập nhật lần cuối", UI C11-01).</summary>
    public static readonly DateTime PoliciesUpdated = new(2026, 12, 7);
}
