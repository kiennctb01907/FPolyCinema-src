/*
  FPolyCinema – 11_timesheet.sql (bổ sung 07/12/2026, SPEC 3.21, S6-43, S6-55..57)
  Giờ tính công và làm thêm đã duyệt (Attendances.ExtraApproved*), đề nghị sửa giờ của nhân viên (AttendanceCorrections),
  nhân viên xác nhận bảng công (TimesheetConfirmations), chốt và mở lại bảng công tháng (TimesheetCloses).
  AttendanceId, WorkShiftId của đề nghị không có khóa ngoại: quản lý vẫn xóa được ca (SPEC 3.17-05), đề nghị giữ giờ đã đề nghị.
*/

IF COL_LENGTH(N'dbo.Attendances', N'ExtraApprovedMinutes') IS NULL
    ALTER TABLE Attendances ADD ExtraApprovedMinutes INT NULL CONSTRAINT CK_Attendances_ExtraApprovedMinutes CHECK (ExtraApprovedMinutes BETWEEN 0 AND 1440);
GO
IF COL_LENGTH(N'dbo.Attendances', N'ExtraApprovedBy') IS NULL
    ALTER TABLE Attendances ADD ExtraApprovedBy INT NULL CONSTRAINT FK_Attendances_ExtraApprovedBy REFERENCES Users(Id);
GO
IF COL_LENGTH(N'dbo.Attendances', N'ExtraApprovedAt') IS NULL
    ALTER TABLE Attendances ADD ExtraApprovedAt DATETIME2(0) NULL;
GO

IF OBJECT_ID(N'dbo.AttendanceCorrections', N'U') IS NULL
BEGIN
    CREATE TABLE AttendanceCorrections (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AttendanceCorrections PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_AttendanceCorrections_Users REFERENCES Users(Id),
        CinemaId INT NOT NULL CONSTRAINT FK_AttendanceCorrections_Cinemas REFERENCES Cinemas(Id),
        AttendanceId INT NULL,
        WorkShiftId INT NULL,
        ClockInAt DATETIME2(0) NOT NULL,
        ClockOutAt DATETIME2(0) NOT NULL,
        Reason NVARCHAR(300) NOT NULL,
        Status VARCHAR(20) NOT NULL CONSTRAINT CK_AttendanceCorrections_Status CHECK (Status IN ('PENDING', 'APPROVED', 'REJECTED', 'CANCELLED')),
        CreatedAt DATETIME2(0) NOT NULL,
        DecidedBy INT NULL CONSTRAINT FK_AttendanceCorrections_DecidedBy REFERENCES Users(Id),
        DecidedAt DATETIME2(0) NULL,
        DecisionNote NVARCHAR(300) NULL,
        CONSTRAINT CK_AttendanceCorrections_Times CHECK (ClockOutAt > ClockInAt),
        CONSTRAINT CK_AttendanceCorrections_Target CHECK (AttendanceId IS NOT NULL OR WorkShiftId IS NOT NULL)
    );
    CREATE INDEX IX_AttendanceCorrections_User ON AttendanceCorrections (UserId, CreatedAt);
    CREATE INDEX IX_AttendanceCorrections_Cinema ON AttendanceCorrections (CinemaId, Status);
END
GO

-- Mỗi lượt, mỗi ca chỉ một đề nghị đang chờ (SPEC 3.21-04)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_AttendanceCorrections_PendingAttendance' AND object_id = OBJECT_ID(N'dbo.AttendanceCorrections'))
    CREATE UNIQUE INDEX UX_AttendanceCorrections_PendingAttendance ON AttendanceCorrections (AttendanceId) WHERE Status = 'PENDING' AND AttendanceId IS NOT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_AttendanceCorrections_PendingShift' AND object_id = OBJECT_ID(N'dbo.AttendanceCorrections'))
    CREATE UNIQUE INDEX UX_AttendanceCorrections_PendingShift ON AttendanceCorrections (WorkShiftId) WHERE Status = 'PENDING' AND AttendanceId IS NULL;
GO

IF OBJECT_ID(N'dbo.TimesheetConfirmations', N'U') IS NULL
BEGIN
    CREATE TABLE TimesheetConfirmations (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_TimesheetConfirmations PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_TimesheetConfirmations_Users REFERENCES Users(Id),
        CinemaId INT NOT NULL CONSTRAINT FK_TimesheetConfirmations_Cinemas REFERENCES Cinemas(Id),
        Month DATE NOT NULL CONSTRAINT CK_TimesheetConfirmations_Month CHECK (DAY(Month) = 1),
        PaidMinutes INT NOT NULL CONSTRAINT CK_TimesheetConfirmations_PaidMinutes CHECK (PaidMinutes >= 0),
        NightMinutes INT NOT NULL CONSTRAINT CK_TimesheetConfirmations_NightMinutes CHECK (NightMinutes >= 0),
        ConfirmedAt DATETIME2(0) NOT NULL,
        CONSTRAINT UQ_TimesheetConfirmations UNIQUE (UserId, CinemaId, Month)
    );
END
GO

IF OBJECT_ID(N'dbo.TimesheetCloses', N'U') IS NULL
BEGIN
    CREATE TABLE TimesheetCloses (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_TimesheetCloses PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_TimesheetCloses_Cinemas REFERENCES Cinemas(Id),
        Month DATE NOT NULL CONSTRAINT CK_TimesheetCloses_Month CHECK (DAY(Month) = 1),
        ClosedBy INT NOT NULL CONSTRAINT FK_TimesheetCloses_ClosedBy REFERENCES Users(Id),
        ClosedAt DATETIME2(0) NOT NULL,
        ReopenedBy INT NULL CONSTRAINT FK_TimesheetCloses_ReopenedBy REFERENCES Users(Id),
        ReopenedAt DATETIME2(0) NULL,
        ReopenReason NVARCHAR(300) NULL,
        CONSTRAINT CK_TimesheetCloses_Reopen CHECK ((ReopenedAt IS NULL AND ReopenedBy IS NULL AND ReopenReason IS NULL)
            OR (ReopenedAt IS NOT NULL AND ReopenedBy IS NOT NULL AND ReopenReason IS NOT NULL))
    );
END
GO

-- Tháng đang chốt: tối đa một dòng chưa mở lại mỗi rạp và tháng (SPEC 3.21-08)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_TimesheetCloses_Active' AND object_id = OBJECT_ID(N'dbo.TimesheetCloses'))
    CREATE UNIQUE INDEX UX_TimesheetCloses_Active ON TimesheetCloses (CinemaId, Month) WHERE ReopenedAt IS NULL;
GO
