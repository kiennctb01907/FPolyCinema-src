using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Services;

namespace FPolyCinema.Web.ViewModels;

// ViewModel của các trang web khách bổ sung 07/12/2026 (SPEC 3.22, UI C2-11, C2-12, C10, C11, A24).

/// <summary>Một trang nhận xét của phim (nút "Xem thêm" tải thêm 10 mục, UI C2-11).</summary>
public sealed record ReviewItemsVm(int MovieId, List<MovieReviewRow> Items, int NextOffset, bool HasMore);

/// <summary>Một cột hạng trong bảng so sánh quyền lợi (UI C10-01): mức chi tiêu 12 tháng, phần trăm tích điểm, giá trị quà sinh nhật.</summary>
public sealed record MembershipTierVm(string Tier, string Label, long MinSpend, int EarnPercent, long BirthdayAmount);

/// <summary>Trang quyền lợi thành viên C10 (SPEC 3.22-14, 3.22-15). Mọi con số đọc từ cấu hình; User khác null khi khách hàng đã đăng nhập.</summary>
public class MembershipVm
{
    public List<MembershipTierVm> Tiers { get; set; } = new();
    public CinemaRules Rules { get; set; } = new();
    public bool LoggedIn { get; set; }
    public User? User { get; set; }
    public TierProgress? Progress { get; set; }
    public BirthdayStatus? Birthday { get; set; }
    public DateTime Now { get; set; }
}

/// <summary>Trang thông tin C11 (điều khoản, chính sách, câu hỏi thường gặp, liên hệ): cấu hình và các rạp đang hoạt động.</summary>
public class InfoPageVm
{
    public CinemaRules Rules { get; set; } = new();
    public List<CinemaCardVm> Cinemas { get; set; } = new();
}

/// <summary>Mục lục của trang chính sách (UI C11-01): id của mục và tiêu đề.</summary>
public sealed record PolicyTocVm(List<(string Id, string Title)> Items);

/// <summary>Danh sách đánh giá cho quản lý (UI A24-01, A24-02).</summary>
public class ReviewListVm
{
    public PagedResult<MovieReviewRow> Result { get; set; } = new(Array.Empty<MovieReviewRow>(), 1, Paging.DefaultPageSize, 0);
    public string? Query { get; set; }
    public int? MovieId { get; set; }
    public int? Rating { get; set; }
    public string? State { get; set; }
    /// <summary>Phim có đánh giá (cho ô lọc phim).</summary>
    public List<(int Id, string Title)> Movies { get; set; } = new();
    public int Total { get; set; }
    public decimal Average { get; set; }
    public int Hidden { get; set; }
    public bool HasFilter => !string.IsNullOrWhiteSpace(Query) || MovieId != null || Rating != null || !string.IsNullOrEmpty(State);
}

/// <summary>Form đánh giá (UI C2-12): Key phân biệt id các ô khi trang có hai form (gửi mới, sửa); Hidden là form đang ẩn chờ bấm "Sửa".</summary>
public sealed record ReviewFormVm(int MovieId, string Key, int? Rating, string? Content, bool Editing, bool Hidden);
