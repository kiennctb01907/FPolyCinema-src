using FPolyCinema.Web.Infrastructure;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Điện thoại trình duyệt đang dùng, như máy chủ thấy từ cookie fpc_device (null là chưa đăng ký hoặc mã không hợp lệ).</summary>
public sealed record PhoneState(int OwnerUserId, int CinemaId, bool Approved, bool Revoked, string Name);

/// <summary>Vị trí trình duyệt gửi lên: tọa độ và sai số (mét); thiếu là null.</summary>
public sealed record PhoneLocation(double? Lat, double? Lng, double? AccuracyMeters);

/// <summary>Kết quả xét một lần chấm trên điện thoại: đạt hay không, đủ lý do, khoảng cách tới rạp và sai số đã làm tròn.</summary>
public sealed record PhoneCheck(bool Ok, List<string> Reasons, int? DistanceMeters, int? AccuracyMeters, GeoPoint? Point);

/// <summary>
/// Chấm công trên điện thoại (SPEC 3.25-04): rạp đã bật; trình duyệt là điện thoại đã duyệt, còn hiệu lực, của chính người đó và đăng ký cho
/// rạp đó; tọa độ có sai số không quá MobilePunchMaxAccuracyMeters mét và cách rạp không quá MobilePunchRadiusMeters mét. Logic thuần, có unit test.
/// </summary>
public static class MobilePunchRules
{
    public const int NameMin = 2, NameMax = 60;

    public static string? NameError(string? name)
    {
        var n = name?.Trim() ?? string.Empty;
        return n.Length < NameMin || n.Length > NameMax ? $"Tên điện thoại dài {NameMin}–{NameMax} ký tự, ví dụ \"iPhone của Lan\"." : null;
    }

    public static PhoneCheck Check(int userId, int cinemaId, bool cinemaEnabled, GeoPoint? cinemaPoint, PhoneState? phone, PhoneLocation location, CinemaRules rules)
    {
        var reasons = new List<string>();
        if (!cinemaEnabled) reasons.Add("Rạp chưa bật chấm công trên điện thoại.");
        if (phone == null || phone.Revoked) reasons.Add("Trình duyệt này chưa được đăng ký làm điện thoại chấm công của bạn, hoặc đã bị thu hồi.");
        else if (phone.OwnerUserId != userId) reasons.Add("Điện thoại này đã đăng ký cho người khác.");
        else if (!phone.Approved) reasons.Add("Điện thoại này đang chờ quản lý rạp duyệt.");
        else if (phone.CinemaId != cinemaId) reasons.Add("Điện thoại này đăng ký cho rạp khác.");

        var point = GeoDistance.Parse(location.Lat, location.Lng);
        int? accuracy = location.AccuracyMeters is double a && !double.IsNaN(a) && a >= 0 ? (int)Math.Ceiling(a) : null;
        int? distance = null;
        if (point == null || accuracy == null) reasons.Add("Chưa lấy được vị trí của điện thoại. Bạn bật định vị và cho phép trang này dùng vị trí.");
        else
        {
            if (accuracy > rules.MobilePunchMaxAccuracyMeters)
                reasons.Add($"Vị trí chưa đủ chính xác (sai số {accuracy} m, cần không quá {rules.MobilePunchMaxAccuracyMeters} m). Bạn ra chỗ thoáng hoặc bật Wi-Fi rồi thử lại.");
            if (cinemaPoint == null) reasons.Add("Rạp chưa có tọa độ nên chưa xét được vị trí.");
            else
            {
                distance = (int)Math.Round(GeoDistance.Km(point.Value, cinemaPoint.Value) * 1000);
                if (distance > rules.MobilePunchRadiusMeters)
                    reasons.Add($"Bạn đang cách rạp {Meters(distance.Value)}, cần ở trong bán kính {rules.MobilePunchRadiusMeters} m.");
            }
        }
        return new PhoneCheck(reasons.Count == 0, reasons, distance, accuracy, point);
    }

    /// <summary>"150 m" hoặc "1,2 km".</summary>
    public static string Meters(int m) => m < 1000 ? $"{m} m" : GeoDistance.Format(m / 1000.0);
}
