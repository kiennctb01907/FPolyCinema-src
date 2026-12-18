/*
  FPolyCinema – 07_employment_and_leave.sql (bổ sung 03/12/2026, SPEC 3.18, S6-47..50)
  Hồ sơ lao động theo bản có ngày hiệu lực, lương tối thiểu vùng, đơn nghỉ và điều chỉnh phép năm; cột Cinemas.WageRegion.
  File riêng để CSDL đã tạo từ trước cũng nhận bảng mới (DbInitializer chạy mỗi file một lần). Không nạp hồ sơ vào CSDL đang dùng:
  nhân viên chưa có hồ sơ vẫn được xếp ca, chỉ có cảnh báo (SPEC 3.18-06).
*/

IF COL_LENGTH(N'dbo.Cinemas', N'WageRegion') IS NULL
    ALTER TABLE Cinemas ADD WageRegion VARCHAR(3) NOT NULL CONSTRAINT DF_Cinemas_WageRegion DEFAULT 'I'
        CONSTRAINT CK_Cinemas_WageRegion CHECK (WageRegion IN ('I', 'II', 'III', 'IV'));
GO

IF OBJECT_ID(N'dbo.EmploymentContracts', N'U') IS NULL
BEGIN
    CREATE TABLE EmploymentContracts (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_EmploymentContracts PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_EmploymentContracts_Users REFERENCES Users(Id),
        ContractType VARCHAR(20) NOT NULL CONSTRAINT CK_EmploymentContracts_ContractType CHECK (ContractType IN ('INDEFINITE', 'FIXED_TERM', 'SHORT_TERM', 'PROBATION')),
        PartTimeWork BIT NOT NULL,
        WageType VARCHAR(10) NOT NULL CONSTRAINT CK_EmploymentContracts_WageType CHECK (WageType IN ('HOURLY', 'MONTHLY')),
        BaseRate BIGINT NOT NULL CONSTRAINT CK_EmploymentContracts_BaseRate CHECK (BaseRate > 0),
        NormalDailyHours DECIMAL(3,1) NOT NULL CONSTRAINT CK_EmploymentContracts_NormalDailyHours CHECK (NormalDailyHours >= 1 AND NormalDailyHours <= 8),
        WeeklyRestDay TINYINT NULL CONSTRAINT CK_EmploymentContracts_WeeklyRestDay CHECK (WeeklyRestDay BETWEEN 1 AND 7),
        StartDate DATE NOT NULL,
        EndDate DATE NULL,
        EffectiveDate DATE NOT NULL,
        Note NVARCHAR(300) NULL,
        CreatedBy INT NOT NULL CONSTRAINT FK_EmploymentContracts_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT UQ_EmploymentContracts_UserEffective UNIQUE (UserId, EffectiveDate),
        CONSTRAINT CK_EmploymentContracts_Dates CHECK (EndDate IS NULL OR EndDate > StartDate),
        CONSTRAINT CK_EmploymentContracts_PartTimeHourly CHECK (PartTimeWork = 0 OR WageType = 'HOURLY')
    );
END
GO

IF OBJECT_ID(N'dbo.MinimumWages', N'U') IS NULL
BEGIN
    CREATE TABLE MinimumWages (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MinimumWages PRIMARY KEY,
        Region VARCHAR(3) NOT NULL CONSTRAINT CK_MinimumWages_Region CHECK (Region IN ('I', 'II', 'III', 'IV')),
        EffectiveDate DATE NOT NULL,
        MonthlyAmount BIGINT NOT NULL CONSTRAINT CK_MinimumWages_Monthly CHECK (MonthlyAmount > 0),
        HourlyAmount BIGINT NOT NULL CONSTRAINT CK_MinimumWages_Hourly CHECK (HourlyAmount > 0),
        Note NVARCHAR(200) NULL,
        CreatedBy INT NULL CONSTRAINT FK_MinimumWages_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT UQ_MinimumWages_RegionEffective UNIQUE (Region, EffectiveDate)
    );
END
GO

IF OBJECT_ID(N'dbo.LeaveRequests', N'U') IS NULL
BEGIN
    CREATE TABLE LeaveRequests (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_LeaveRequests PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_LeaveRequests_Users REFERENCES Users(Id),
        CinemaId INT NOT NULL CONSTRAINT FK_LeaveRequests_Cinemas REFERENCES Cinemas(Id),
        LeaveType VARCHAR(20) NOT NULL CONSTRAINT CK_LeaveRequests_LeaveType CHECK (LeaveType IN ('ANNUAL', 'MARRIAGE', 'CHILD_MARRIAGE', 'BEREAVEMENT', 'FAMILY_UNPAID', 'SICK', 'UNPAID')),
        FromDate DATE NOT NULL,
        ToDate DATE NOT NULL,
        HalfDay BIT NOT NULL,
        Days DECIMAL(4,1) NOT NULL CONSTRAINT CK_LeaveRequests_Days CHECK (Days > 0),
        Reason NVARCHAR(300) NULL,
        Status VARCHAR(10) NOT NULL CONSTRAINT CK_LeaveRequests_Status CHECK (Status IN ('PENDING', 'APPROVED', 'REJECTED', 'CANCELLED')),
        CreatedBy INT NOT NULL CONSTRAINT FK_LeaveRequests_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        DecidedBy INT NULL CONSTRAINT FK_LeaveRequests_DecidedBy REFERENCES Users(Id),
        DecidedAt DATETIME2(0) NULL,
        DecisionNote NVARCHAR(300) NULL,
        CONSTRAINT CK_LeaveRequests_Range CHECK (ToDate >= FromDate),
        CONSTRAINT CK_LeaveRequests_HalfDay CHECK (HalfDay = 0 OR FromDate = ToDate)
    );
    CREATE INDEX IX_LeaveRequests_UserDates ON LeaveRequests (UserId, FromDate);
    CREATE INDEX IX_LeaveRequests_CinemaDates ON LeaveRequests (CinemaId, FromDate);
END
GO

IF OBJECT_ID(N'dbo.LeaveAdjustments', N'U') IS NULL
BEGIN
    CREATE TABLE LeaveAdjustments (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_LeaveAdjustments PRIMARY KEY,
        UserId INT NOT NULL CONSTRAINT FK_LeaveAdjustments_Users REFERENCES Users(Id),
        Year INT NOT NULL,
        Days DECIMAL(4,1) NOT NULL CONSTRAINT CK_LeaveAdjustments_Days CHECK (Days <> 0),
        Reason NVARCHAR(300) NOT NULL,
        CreatedBy INT NOT NULL CONSTRAINT FK_LeaveAdjustments_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL
    );
    CREATE INDEX IX_LeaveAdjustments_UserYear ON LeaveAdjustments (UserId, Year);
END
GO
