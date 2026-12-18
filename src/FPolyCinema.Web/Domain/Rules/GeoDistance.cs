using System.Globalization;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một điểm trên Trái Đất (vĩ độ, kinh độ theo độ thập phân).</summary>
public readonly record struct GeoPoint(double Lat, double Lng);

/// <summary>
/// Khoảng cách đường chim bay giữa hai tọa độ (SPEC 3.23-02, công thức Haversine, bán kính 6371 km), kiểm tra tọa độ khách gửi lên
/// (SPEC 3.23-05) và định dạng khoảng cách cho khách (SPEC 3.23-03). Logic thuần, có unit test.
/// </summary>
public static class GeoDistance
{
    public const double EarthRadiusKm = 6371.0;
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");

    /// <summary>Khoảng cách (km) giữa hai điểm.</summary>
    public static double Km(GeoPoint a, GeoPoint b)
    {
        static double Rad(double d) => d * Math.PI / 180.0;
        double dLat = Rad(b.Lat - a.Lat), dLng = Rad(b.Lng - a.Lng);
        double h = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(a.Lat)) * Math.Cos(Rad(b.Lat)) * Math.Sin(dLng / 2) * Math.Sin(dLng / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1.0, Math.Sqrt(h)));
    }

    /// <summary>Tọa độ hợp lệ khi cả hai cùng có, vĩ độ trong [−90, 90], kinh độ trong [−180, 180]; sai thì null (coi như không có vị trí).</summary>
    public static GeoPoint? Parse(double? lat, double? lng)
    {
        if (lat is not double la || lng is not double ln) return null;
        if (double.IsNaN(la) || double.IsNaN(ln) || la < -90 || la > 90 || ln < -180 || ln > 180) return null;
        return new GeoPoint(la, ln);
    }

    /// <summary>Tọa độ của một rạp hoặc tỉnh/thành lưu ở DB (DECIMAL), null khi thiếu một trong hai.</summary>
    public static GeoPoint? Of(decimal? lat, decimal? lng) => lat.HasValue && lng.HasValue ? new GeoPoint((double)lat.Value, (double)lng.Value) : null;

    /// <summary>
    /// "850 m" (dưới 1 km, làm tròn tới 10 m), "2,3 km" (1 km tới dưới 100 km, một chữ số thập phân), "1.140 km" (từ 100 km, số nguyên).
    /// </summary>
    public static string Format(double km)
    {
        if (km < 0) km = 0;
        if (km < 1)
        {
            var m = (int)(Math.Round(km * 100, MidpointRounding.AwayFromZero) * 10);
            if (m >= 1000) return "1,0 km";
            return m.ToString(CultureInfo.InvariantCulture) + " m";
        }
        if (km < 100)
        {
            var r = Math.Round(km, 1, MidpointRounding.AwayFromZero);
            return r >= 100 ? "100 km" : r.ToString("0.0", Vi) + " km";
        }
        return Math.Round(km, MidpointRounding.AwayFromZero).ToString("#,##0", Vi) + " km";
    }
}

/// <summary>Một rạp đưa vào sắp xếp: Id, tên, tọa độ (null nếu chưa có).</summary>
public sealed record CinemaPlace(int Id, string Name, GeoPoint? Point);

/// <summary>Kết quả sắp xếp: khoảng cách (km) tới khách, null khi không hiện số km.</summary>
public sealed record CinemaRank(int Id, double? DistanceKm);

/// <summary>
/// Thứ tự rạp (SPEC 3.23-08): có vị trí của khách thì theo khoảng cách tăng dần và có số km; chưa có vị trí mà đã chọn tỉnh/thành thì
/// theo khoảng cách tới tâm tỉnh/thành và không có số km; còn lại theo tên. Rạp chưa có tọa độ luôn cuối và không có số km. Logic thuần, có unit test.
/// </summary>
public static class CinemaProximity
{
    private static readonly StringComparer ByName = StringComparer.Create(CultureInfo.GetCultureInfo("vi-VN"), true);

    public static List<CinemaRank> Order(IEnumerable<CinemaPlace> cinemas, GeoPoint? user, GeoPoint? cityCenter)
    {
        var origin = user ?? cityCenter;
        var list = cinemas.ToList();
        if (origin is not GeoPoint o)
            return list.OrderBy(c => c.Point.HasValue ? 0 : 1).ThenBy(c => c.Name, ByName).Select(c => new CinemaRank(c.Id, null)).ToList();
        return list
            .Select(c => (c, km: c.Point is GeoPoint p ? GeoDistance.Km(o, p) : (double?)null))
            .OrderBy(x => x.km.HasValue ? 0 : 1).ThenBy(x => x.km ?? 0).ThenBy(x => x.c.Name, ByName)
            .Select(x => new CinemaRank(x.c.Id, user.HasValue ? x.km : null)).ToList();
    }
}
