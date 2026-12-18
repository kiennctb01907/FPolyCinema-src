namespace FPolyCinema.Web.Domain.Constants;

/// <summary>
/// Nội dung đồng ý xử lý dữ liệu khuôn mặt để chấm công (SPEC 3.20-02, 3.20-10; Luật 91/2025/QH15 Điều 9, 10, 25).
/// Đổi nội dung thì tăng Version; người đã đồng ý bản cũ vẫn giữ bản cũ đã lưu ở FaceEnrollments.ConsentVersion.
/// Đây là bản dự án soạn để demo, doanh nghiệp cần luật sư duyệt trước khi dùng thật.
/// </summary>
public static class FaceConsent
{
    public const string Version = "2026-12-15";

    /// <summary>Phần mới so với bản "2026-12" (UI P9-12, SPEC 3.25-06).</summary>
    public static readonly string[] Changes =
    {
        "Máy chấm công so khuôn mặt của bạn với mọi người đã đăng ký của rạp để nhận ra bạn mà không cần chọn tên.",
        "Bạn có thể chấm Vào ca, Ra ca trên điện thoại đã được quản lý duyệt, có so khuôn mặt và xét vị trí tại rạp.",
        "Máy chấm công mất mạng thì lưu lần chấm (mẫu số và ảnh nhỏ) trên máy tối đa 24 giờ rồi gửi khi có mạng.",
    };

    /// <summary>Các mục của nội dung đồng ý; photoRetentionDays là CinemaRules.FacePhotoRetentionDays.</summary>
    public static (string Title, string Body)[] Sections(int photoRetentionDays) => new[]
    {
        ("Mục đích", "Chỉ dùng để xác nhận đúng bạn khi bạn chấm công vào ca, ra ca tại máy chấm công của rạp hoặc trên điện thoại đã được quản lý duyệt, nhằm tránh chấm công hộ. Không dùng cho việc khác, không theo dõi bạn ngoài lúc chấm công."),
        ("Nhận ra không cần chọn tên", "Khi bạn bấm \"Chấm bằng khuôn mặt\" ở máy chấm công, máy so khuôn mặt của bạn với mẫu của mọi người đã đăng ký ở rạp để biết là ai. Máy chỉ nhận ra khi đủ chắc chắn; không chắc thì bạn chọn tên như trước."),
        ("Trên điện thoại và khi mất mạng", "Chấm trên điện thoại cần điện thoại được quản lý duyệt và vị trí trong bán kính rạp; vị trí lúc chấm được lưu để quản lý xem. Máy chấm công mất mạng thì giữ lần chấm trên máy tối đa 24 giờ rồi gửi khi có mạng, sau đó xóa khỏi máy."),
        ("Dữ liệu lưu", "Ba mẫu đặc trưng khuôn mặt dạng số (không phải ảnh), đã mã hóa, chỉ máy chủ giải mã để so; một ảnh nhỏ lúc đăng ký để quản lý đối chiếu khi cần; ảnh nhỏ mỗi lần chấm công."),
        ("Thời hạn", $"Mẫu và ảnh đối chiếu giữ đến khi bạn rút lại đồng ý, tài khoản bị khóa hoặc hợp đồng lao động kết thúc thì xóa ngay. Ảnh mỗi lần chấm công tự xóa sau {photoRetentionDays} ngày."),
        ("Ai được xem", "Chỉ quản lý ca và quản lý rạp của rạp bạn xem được ảnh, mỗi lần xem đều ghi nhật ký. Không ai xem hay tải được mẫu đặc trưng."),
        ("Quyền của bạn", "Bạn có thể rút lại đồng ý bất cứ lúc nào ở trang Chấm công của mình; mẫu bị xóa ngay. Việc rút lại không ảnh hưởng các lượt chấm công trước đó."),
        ("Nếu bạn không đồng ý", "Bạn vẫn chấm công bằng nút Vào ca, Ra ca trên tài khoản như hiện nay, không bị bất lợi gì."),
    };
}
