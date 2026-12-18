using System.Globalization;
using FPolyCinema.Web.Entities;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Liên kết bản đồ của rạp (SPEC 3.23-09, 3.23-10). Chỉ chứa tọa độ và địa chỉ công khai của rạp, không có dữ liệu của khách.</summary>
public static class CinemaLinks
{
    /// <summary>"Chỉ đường": rạp có tọa độ thì chỉ đường tới tọa độ; chưa có thì tìm theo tên và địa chỉ (SPEC 3.22-01).</summary>
    public static string MapUrl(Cinema c) => c.HasCoordinates
        ? $"https://www.google.com/maps/dir/?api=1&destination={Coord(c.Latitude)},{Coord(c.Longitude)}"
        : "https://www.google.com/maps/search/?api=1&query=" + Uri.EscapeDataString(c.Name + ", " + c.Address);

    /// <summary>Địa chỉ iframe bản đồ; rạp chưa có tọa độ thì null (không hiện nút "Bản đồ").</summary>
    public static string? MapEmbedUrl(Cinema c) => c.HasCoordinates ? $"https://maps.google.com/maps?q={Coord(c.Latitude)},{Coord(c.Longitude)}&z=16&output=embed" : null;

    private static string Coord(decimal? v) => (v ?? 0).ToString("0.######", CultureInfo.InvariantCulture);
}
