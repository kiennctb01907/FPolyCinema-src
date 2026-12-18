using System.Globalization;
using System.Text;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Một sự kiện lịch: giờ địa phương Việt Nam (UTC+7, không đổi giờ mùa hè).</summary>
public sealed record CalendarEvent(string Uid, DateTime Start, DateTime End, string Summary, string Location, string Description, string? Url, DateTime Stamp);

/// <summary>
/// Tạo tệp iCalendar (RFC 5545) cho nút "Thêm vào lịch" ở vé điện tử (SPEC 3.15-10): khối VTIMEZONE Asia/Ho_Chi_Minh, DTSTART/DTEND theo TZID,
/// thoát ký tự đặc biệt (\ ; , xuống dòng), gấp dòng dài quá 75 byte, xuống dòng CRLF. Có nhắc trước 60 phút.
/// </summary>
public static class ICalendarBuilder
{
    public const string TimeZoneId = "Asia/Ho_Chi_Minh";

    public static string Escape(string text) =>
        text.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");

    private static string Local(DateTime t) => t.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

    /// <summary>Gấp dòng: mỗi dòng tối đa 75 byte UTF-8, dòng tiếp theo bắt đầu bằng một dấu cách (không cắt giữa một ký tự).</summary>
    public static IEnumerable<string> Fold(string line)
    {
        var sb = new StringBuilder();
        int bytes = 0, limit = 75;
        foreach (var ch in line)
        {
            int n = Encoding.UTF8.GetByteCount(ch.ToString());
            if (bytes + n > limit)
            {
                yield return sb.ToString();
                sb.Clear().Append(' ');
                bytes = 1;
                limit = 75;
            }
            sb.Append(ch);
            bytes += n;
        }
        yield return sb.ToString();
    }

    public static string Build(CalendarEvent e)
    {
        var lines = new List<string>
        {
            "BEGIN:VCALENDAR", "VERSION:2.0", "PRODID:-//FPoly Cinema//Ve dien tu//VI", "CALSCALE:GREGORIAN", "METHOD:PUBLISH",
            "BEGIN:VTIMEZONE", $"TZID:{TimeZoneId}", "BEGIN:STANDARD", "DTSTART:19700101T000000", "TZOFFSETFROM:+0700", "TZOFFSETTO:+0700", "TZNAME:ICT", "END:STANDARD", "END:VTIMEZONE",
            "BEGIN:VEVENT",
            $"UID:{e.Uid}",
            $"DTSTAMP:{Local(e.Stamp.AddHours(-7))}Z",
            $"DTSTART;TZID={TimeZoneId}:{Local(e.Start)}",
            $"DTEND;TZID={TimeZoneId}:{Local(e.End)}",
            $"SUMMARY:{Escape(e.Summary)}",
            $"LOCATION:{Escape(e.Location)}",
            $"DESCRIPTION:{Escape(e.Description)}",
        };
        if (!string.IsNullOrEmpty(e.Url)) lines.Add($"URL:{e.Url}");
        lines.AddRange(new[] { "BEGIN:VALARM", "TRIGGER:-PT60M", "ACTION:DISPLAY", $"DESCRIPTION:{Escape(e.Summary)}", "END:VALARM", "END:VEVENT", "END:VCALENDAR" });
        return string.Join("\r\n", lines.SelectMany(Fold)) + "\r\n";
    }
}
