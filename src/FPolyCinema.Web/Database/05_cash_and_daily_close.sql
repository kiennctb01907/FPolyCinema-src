/*
  FPolyCinema – 05_cash_and_daily_close.sql (bổ sung 01/12/2026, SPEC 3.16, S6-26, S6-38..41)
  Rút tiền và thu chi tiền mặt trong ca, đối soát theo phương thức thanh toán, chốt sổ ngày, điều chỉnh sau khi chốt.
  File riêng để CSDL đã tạo từ trước cũng nhận bảng và cột mới (DbInitializer chạy mỗi file một lần).
*/

-- Thời điểm tiền thực sự về: yêu cầu online được tạo (CreatedAt) trước khi khách trả xong, nên không dùng CreatedAt để xếp vào kỳ chốt sổ
IF COL_LENGTH(N'dbo.Payments', N'SettledAt') IS NULL
    ALTER TABLE Payments ADD SettledAt DATETIME2(0) NULL;
GO

UPDATE p
SET SettledAt = CASE WHEN p.Direction = 'IN' AND b.PaidAt > p.CreatedAt THEN b.PaidAt ELSE p.CreatedAt END
FROM Payments p
JOIN Bills b ON b.Id = p.BillId
WHERE p.Status = 'SUCCEEDED' AND p.SettledAt IS NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Payments_SettledAt' AND object_id = OBJECT_ID(N'dbo.Payments'))
    CREATE INDEX IX_Payments_SettledAt ON Payments (SettledAt);
GO

IF OBJECT_ID(N'dbo.CashMovements', N'U') IS NULL
BEGIN
    CREATE TABLE CashMovements (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CashMovements PRIMARY KEY,
        PosShiftId INT NOT NULL CONSTRAINT FK_CashMovements_PosShifts REFERENCES PosShifts(Id),
        Type VARCHAR(20) NOT NULL CONSTRAINT CK_CashMovements_Type CHECK (Type IN ('SAFE_DROP', 'PAID_IN', 'PAID_OUT')),
        Amount BIGINT NOT NULL CONSTRAINT CK_CashMovements_Amount CHECK (Amount > 0),
        Reason NVARCHAR(300) NOT NULL,
        SealCode VARCHAR(30) NULL,
        CreatedBy INT NOT NULL CONSTRAINT FK_CashMovements_CreatedBy REFERENCES Users(Id),
        ConfirmedBy INT NOT NULL CONSTRAINT FK_CashMovements_ConfirmedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        VoidedAt DATETIME2(0) NULL,
        VoidedBy INT NULL CONSTRAINT FK_CashMovements_VoidedBy REFERENCES Users(Id),
        VoidConfirmedBy INT NULL CONSTRAINT FK_CashMovements_VoidConfirmedBy REFERENCES Users(Id),
        VoidReason NVARCHAR(300) NULL
    );
    CREATE INDEX IX_CashMovements_PosShiftId ON CashMovements (PosShiftId);
END
GO

IF OBJECT_ID(N'dbo.DailyCloses', N'U') IS NULL
BEGIN
    CREATE TABLE DailyCloses (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DailyCloses PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_DailyCloses_Cinemas REFERENCES Cinemas(Id),
        BusinessDate DATE NOT NULL,
        PeriodFrom DATETIME2(0) NOT NULL,
        PeriodUntil DATETIME2(0) NOT NULL,
        ShiftCount INT NOT NULL,
        OpeningFloatTotal BIGINT NOT NULL,
        PaidInTotal BIGINT NOT NULL,
        PaidOutTotal BIGINT NOT NULL,
        SafeDropTotal BIGINT NOT NULL,
        CountedTotal BIGINT NOT NULL,
        DiscrepancyTotal BIGINT NOT NULL,
        CashWithoutShift BIGINT NOT NULL,
        Note NVARCHAR(500) NULL,
        ClosedBy INT NOT NULL CONSTRAINT FK_DailyCloses_ClosedBy REFERENCES Users(Id),
        ApprovedBy INT NOT NULL CONSTRAINT FK_DailyCloses_ApprovedBy REFERENCES Users(Id),
        ClosedAt DATETIME2(0) NOT NULL,
        CONSTRAINT UQ_DailyCloses_CinemaDate UNIQUE (CinemaId, BusinessDate)
    );
END
GO

IF OBJECT_ID(N'dbo.DailyCloseLines', N'U') IS NULL
BEGIN
    CREATE TABLE DailyCloseLines (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DailyCloseLines PRIMARY KEY,
        DailyCloseId INT NOT NULL CONSTRAINT FK_DailyCloseLines_DailyCloses REFERENCES DailyCloses(Id),
        Method VARCHAR(20) NOT NULL CONSTRAINT CK_DailyCloseLines_Method CHECK (Method IN ('CASH', 'VIETQR_SIM', 'WALLET')),
        InCount INT NOT NULL,
        InAmount BIGINT NOT NULL,
        RefundCount INT NOT NULL,
        RefundAmount BIGINT NOT NULL,
        ExpectedAmount BIGINT NOT NULL,
        ActualAmount BIGINT NOT NULL,
        CONSTRAINT UQ_DailyCloseLines_Method UNIQUE (DailyCloseId, Method)
    );
END
GO

IF OBJECT_ID(N'dbo.DailyCloseAdjustments', N'U') IS NULL
BEGIN
    CREATE TABLE DailyCloseAdjustments (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_DailyCloseAdjustments PRIMARY KEY,
        DailyCloseId INT NOT NULL CONSTRAINT FK_DailyCloseAdjustments_DailyCloses REFERENCES DailyCloses(Id),
        Method VARCHAR(20) NOT NULL CONSTRAINT CK_DailyCloseAdjustments_Method CHECK (Method IN ('CASH', 'VIETQR_SIM', 'WALLET')),
        Target VARCHAR(10) NOT NULL CONSTRAINT CK_DailyCloseAdjustments_Target CHECK (Target IN ('EXPECTED', 'ACTUAL')),
        Amount BIGINT NOT NULL CONSTRAINT CK_DailyCloseAdjustments_Amount CHECK (Amount <> 0),
        Reason NVARCHAR(300) NOT NULL,
        CreatedBy INT NOT NULL CONSTRAINT FK_DailyCloseAdjustments_CreatedBy REFERENCES Users(Id),
        ApprovedBy INT NOT NULL CONSTRAINT FK_DailyCloseAdjustments_ApprovedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL
    );
    CREATE INDEX IX_DailyCloseAdjustments_DailyCloseId ON DailyCloseAdjustments (DailyCloseId);
END
GO
