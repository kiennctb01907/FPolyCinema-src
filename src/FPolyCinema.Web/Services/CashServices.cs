using FPolyCinema.Web.DAL;
using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using FPolyCinema.Web.Entities.ReadModels;
using FPolyCinema.Web.Infrastructure;
using FPolyCinema.Web.Utils;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Rút tiền về két, bổ sung tiền lẻ, chi tiền trong ca (SPEC 3.16-01..03). Phiếu cần quản lý khác người lập xác nhận (PIN đã kiểm ở controller),
/// không sửa, không xóa; nhập sai thì hủy phiếu khi ca còn mở. Không trả về hay so với số tiền hệ thống tính để giữ đóng ca mù.
/// </summary>
public class CashMovementService
{
    private readonly IClock _clock;

    public CashMovementService(IClock clock) => _clock = clock;

    public static string TypeLabel(string type) => StatusDisplay.Of(StatusDisplay.CashMovement, type).Label;

    /// <summary>Kiểm dữ liệu phiếu trước khi hỏi PIN.</summary>
    public static void Validate(CashMovementInput input)
    {
        var errors = CashMovementRules.Validate(input);
        if (errors.Count > 0) throw FieldErrors.Of(errors);
    }

    public static void ValidateVoidReason(string? reason)
    {
        var r = (reason ?? string.Empty).Trim();
        if (r.Length is < 5 or > 300) throw FieldErrors.Of("reason", "Bạn ghi lý do hủy phiếu (5–300 ký tự).");
    }

    /// <summary>Lập phiếu trong ca đang mở.</summary>
    public CashMovement Create(PosContext ctx, CashMovementInput input, User confirmer)
    {
        Validate(input);
        ApprovalRules.EnsureApprover(ctx.UserId, confirmer, ctx.CinemaId);
        return DBUtil.InTransaction((conn, tx) =>
        {
            ShiftService.LockOpen(ctx.Shift.Id, conn, tx);
            var m = new CashMovement
            {
                PosShiftId = ctx.Shift.Id, Type = input.Type!, Amount = input.Amount!.Value, Reason = input.Reason!.Trim(),
                SealCode = input.Type == CashMovementType.SafeDrop ? CashMovementRules.NormalizeSeal(input.SealCode) : null,
                CreatedBy = ctx.UserId, ConfirmedBy = confirmer.Id, CreatedAt = _clock.Now,
            };
            CashMovementDAL.Insert(m, conn, tx);
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = ctx.UserId, Action = AuditAction.CashMovementCreated, EntityType = "CashMovements", EntityId = m.Id.ToString(),
                Detail = $"{ctx.Shift.TerminalCode}, ca #{ctx.Shift.Id}: {TypeLabel(m.Type)} {Fmt.Money(m.Amount)}" +
                         $"{(m.SealCode != null ? $", niêm phong {m.SealCode}" : null)}; lý do: {m.Reason}; xác nhận: {confirmer.FullName}",
                CreatedAt = m.CreatedAt,
            }, conn, tx);
            return m;
        });
    }

    /// <summary>Hủy phiếu nhập sai của chính ca đang mở.</summary>
    public void Void(PosContext ctx, int movementId, string? reason, User confirmer)
    {
        ValidateVoidReason(reason);
        ApprovalRules.EnsureApprover(ctx.UserId, confirmer, ctx.CinemaId);
        DBUtil.InTransaction((conn, tx) =>
        {
            ShiftService.LockOpen(ctx.Shift.Id, conn, tx);
            var m = CashMovementDAL.GetById(movementId, conn, tx);
            if (m == null || m.PosShiftId != ctx.Shift.Id) throw CategoryService.NotFound("Không tìm thấy phiếu trong ca đang mở.");
            var now = _clock.Now;
            if (CashMovementDAL.Void(m.Id, ctx.UserId, confirmer.Id, reason!.Trim(), now, conn, tx) != 1)
                throw new BusinessRuleException(ErrorCodes.InvalidTransition, "Phiếu này đã được hủy trước đó.");
            AuditLogDAL.Insert(new AuditLog
            {
                UserId = ctx.UserId, Action = AuditAction.CashMovementVoided, EntityType = "CashMovements", EntityId = m.Id.ToString(),
                Detail = $"{ctx.Shift.TerminalCode}, ca #{ctx.Shift.Id}: hủy phiếu {TypeLabel(m.Type)} {Fmt.Money(m.Amount)}; lý do: {reason.Trim()}; xác nhận: {confirmer.FullName}",
                CreatedAt = now,
            }, conn, tx);
        });
    }
}
