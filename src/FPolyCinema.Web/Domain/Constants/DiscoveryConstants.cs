namespace FPolyCinema.Web.Domain.Constants;

/// <summary>Khu vực của nghệ sĩ (CONTRACTS C3-57, cột People.Region).</summary>
public static class PersonRegion
{
    public const string Vietnam = "VIETNAM";
    public const string International = "INTERNATIONAL";

    public static readonly string[] All = { Vietnam, International };

    public static bool IsValid(string? v) => v != null && Array.IndexOf(All, v) >= 0;

    public static string Display(string? v) => v == Vietnam ? "Việt Nam" : v == International ? "Quốc tế" : "";
}

/// <summary>Vai trò của nghệ sĩ trong một phim (CONTRACTS C3-58, cột MoviePeople.Role).</summary>
public static class PersonRole
{
    public const string Director = "DIRECTOR";
    public const string Actor = "ACTOR";

    public static readonly string[] All = { Director, Actor };

    public static bool IsValid(string? v) => v != null && Array.IndexOf(All, v) >= 0;

    public static string Display(string? v) => v == Director ? "Đạo diễn" : v == Actor ? "Diễn viên" : "";
}

/// <summary>Giới tính của nghệ sĩ (CONTRACTS C3-62, cột People.Gender).</summary>
public static class PersonGender
{
    public const string Male = "MALE";
    public const string Female = "FEMALE";
    public const string Other = "OTHER";

    public static readonly string[] All = { Male, Female, Other };

    public static bool IsValid(string? v) => v != null && Array.IndexOf(All, v) >= 0;

    public static string Display(string? v) => v == Male ? "Nam" : v == Female ? "Nữ" : v == Other ? "Khác" : "";
}

/// <summary>Kiểu khối trong phản hồi của trợ lý (CONTRACTS C3-59, SPEC 4.4-01).</summary>
public static class AgentBlockType
{
    public const string Text = "TEXT";
    public const string MovieList = "MOVIE_LIST";
    public const string CinemaList = "CINEMA_LIST";
    public const string ShowtimeList = "SHOWTIME_LIST";
    public const string BookingCard = "BOOKING_CARD";
    public const string LocationRequest = "LOCATION_REQUEST";

    public static readonly string[] All = { Text, MovieList, CinemaList, ShowtimeList, BookingCard, LocationRequest };
}

/// <summary>Người gửi một tin trong lịch sử trò chuyện (CONTRACTS C3-61, cột AgentMessages.Sender).</summary>
public static class AgentMessageSender
{
    public const string User = "USER";
    public const string Assistant = "ASSISTANT";
}
