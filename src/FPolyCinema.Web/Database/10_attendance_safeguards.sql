/*
  FPolyCinema – bổ sung 06/12/2026: chấm công không ghi sai giờ khi quên ra ca (SPEC 3.17-20).
  Attendances.MissedOutAt: lúc hệ thống đánh dấu lượt quên ra ca (mở quá AttendanceStaleHours giờ và người đó chấm tiếp).
  Lượt đã đánh dấu không còn là lượt đang mở, không tính công cho tới khi quản lý điền giờ ra (AdjustedOutAt).
*/

IF COL_LENGTH(N'dbo.Attendances', N'MissedOutAt') IS NULL
    ALTER TABLE Attendances ADD MissedOutAt DATETIME2(0) NULL;
GO

-- Mỗi người tối đa một lượt đang mở: chưa ra ca, chưa được quản lý điền giờ ra, chưa bị đánh dấu quên ra ca
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_Attendances_OpenUser' AND object_id = OBJECT_ID(N'dbo.Attendances'))
    DROP INDEX UX_Attendances_OpenUser ON Attendances;
GO
CREATE UNIQUE INDEX UX_Attendances_OpenUser ON Attendances (UserId) WHERE ClockOutAt IS NULL AND AdjustedOutAt IS NULL AND MissedOutAt IS NULL;
GO
