/*
  FPolyCinema – 08_shift_swaps.sql (bổ sung 04/12/2026, SPEC 3.19, S6-51)
  Yêu cầu đổi ca do nhân viên tạo. ShiftId, TargetShiftId không có khóa ngoại: quản lý vẫn xóa được ca (SPEC 3.17-05),
  yêu cầu giữ bản chụp ca (người giữ, giờ bắt đầu, giờ kết thúc) và chuyển sang VOIDED trong cùng transaction (SPEC 3.19-09).
*/

IF OBJECT_ID(N'dbo.ShiftSwapRequests', N'U') IS NULL
BEGIN
    CREATE TABLE ShiftSwapRequests (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ShiftSwapRequests PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_ShiftSwapRequests_Cinemas REFERENCES Cinemas(Id),
        Kind VARCHAR(10) NOT NULL CONSTRAINT CK_ShiftSwapRequests_Kind CHECK (Kind IN ('GIVE', 'SWAP', 'OPEN')),
        ShiftId INT NOT NULL,
        ShiftUserId INT NOT NULL CONSTRAINT FK_ShiftSwapRequests_ShiftUser REFERENCES Users(Id),
        ShiftStartAt DATETIME2(0) NOT NULL,
        ShiftEndAt DATETIME2(0) NOT NULL,
        TargetUserId INT NULL CONSTRAINT FK_ShiftSwapRequests_TargetUser REFERENCES Users(Id),
        TargetShiftId INT NULL,
        TargetShiftStartAt DATETIME2(0) NULL,
        TargetShiftEndAt DATETIME2(0) NULL,
        Reason NVARCHAR(300) NULL,
        Status VARCHAR(20) NOT NULL CONSTRAINT CK_ShiftSwapRequests_Status CHECK (Status IN ('PENDING_PEER', 'PENDING_APPROVAL', 'APPROVED', 'DECLINED', 'REJECTED', 'CANCELLED', 'EXPIRED', 'VOIDED')),
        RequesterConsent BIT NOT NULL,
        TargetConsent BIT NOT NULL,
        CreatedAt DATETIME2(0) NOT NULL,
        ExpiresAt DATETIME2(0) NOT NULL,
        RespondedAt DATETIME2(0) NULL,
        DecidedBy INT NULL CONSTRAINT FK_ShiftSwapRequests_DecidedBy REFERENCES Users(Id),
        DecidedAt DATETIME2(0) NULL,
        DecisionNote NVARCHAR(300) NULL,
        CONSTRAINT CK_ShiftSwapRequests_Target CHECK (Kind = 'OPEN' OR TargetUserId IS NOT NULL),
        CONSTRAINT CK_ShiftSwapRequests_TargetShift CHECK ((Kind = 'SWAP' AND TargetShiftId IS NOT NULL AND TargetShiftStartAt IS NOT NULL AND TargetShiftEndAt IS NOT NULL)
            OR (Kind <> 'SWAP' AND TargetShiftId IS NULL AND TargetShiftStartAt IS NULL AND TargetShiftEndAt IS NULL)),
        CONSTRAINT CK_ShiftSwapRequests_NotSelf CHECK (TargetUserId IS NULL OR TargetUserId <> ShiftUserId)
    );
    CREATE INDEX IX_ShiftSwapRequests_Shift ON ShiftSwapRequests (ShiftId, Status);
    CREATE INDEX IX_ShiftSwapRequests_CinemaStatus ON ShiftSwapRequests (CinemaId, Status);
END
GO
