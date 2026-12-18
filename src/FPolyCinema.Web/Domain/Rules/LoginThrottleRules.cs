namespace FPolyCinema.Web.Domain.Rules;

/// <summary>Số lần đăng nhập sai liên tiếp của một email, lần sai gần nhất và thời điểm hết khóa (nếu đang khóa).</summary>
public sealed record LoginAttempts(int Failed, DateTime LastFailedAt, DateTime? LockedUntil);

/// <summary>
/// Khóa tạm đăng nhập chống dò mật khẩu (BUG-086, SPEC 2.5): sai mật khẩu Auth:LoginMaxAttempts lần liên tiếp thì email đó bị khóa đăng nhập
/// Auth:LoginLockMinutes phút, kể cả khi lần sau nhập đúng. Không sai thêm trong LoginLockMinutes phút, hoặc đã hết khóa, thì đếm lại từ đầu.
/// Đăng nhập đúng thì xóa đếm (service gọi Reset). Email lạ cũng được đếm như email có tài khoản để không lộ email nào đã đăng ký.
/// </summary>
public static class LoginThrottleRules
{
    /// <summary>Khóa tra cứu: email bỏ khoảng trắng, chữ thường.</summary>
    public static string Key(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>Email đang bị khóa đăng nhập.</summary>
    public static bool IsLocked(LoginAttempts? state, DateTime now) => state?.LockedUntil is DateTime until && until > now;

    /// <summary>Trạng thái sau một lần sai: đếm tiếp nếu lần sai trước còn trong cửa sổ, đủ maxAttempts lần thì khóa lockMinutes phút.</summary>
    public static LoginAttempts AfterFailure(LoginAttempts? state, DateTime now, int maxAttempts, int lockMinutes)
    {
        bool startOver = state == null
            || (state.LockedUntil is DateTime until ? until <= now : now - state.LastFailedAt >= TimeSpan.FromMinutes(lockMinutes));
        int failed = (startOver ? 0 : state!.Failed) + 1;
        return failed >= maxAttempts
            ? new LoginAttempts(failed, now, now.AddMinutes(lockMinutes))
            : new LoginAttempts(failed, now, null);
    }

    /// <summary>Số lần còn được nhập sai trước khi bị khóa.</summary>
    public static int RemainingAttempts(LoginAttempts? state, int maxAttempts) =>
        state?.LockedUntil != null ? 0 : Math.Max(0, maxAttempts - (state?.Failed ?? 0));

    /// <summary>Số phút (làm tròn lên, ít nhất 1) còn lại tới lúc hết khóa.</summary>
    public static int MinutesLeft(DateTime lockedUntil, DateTime now) => Math.Max(1, (int)Math.Ceiling((lockedUntil - now).TotalMinutes));
}
