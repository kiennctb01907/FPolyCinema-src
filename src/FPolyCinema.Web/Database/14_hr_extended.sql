/*
  FPolyCinema – 14_hr_extended.sql (bổ sung 15/12/2026, Phase 9, SPEC 3.24–3.26, S6-68..74)
  Nhân sự mở rộng: đồng ý làm thêm trên ca (WorkShifts.Overtime*), nghỉ giữa giờ (AttendanceBreaks), chấm công trên điện thoại
  (Cinemas.MobilePunchEnabled, AttendanceKiosks.OwnerUserId/ApprovedBy/ApprovedAt, MobilePunches, Attendances.Source thêm MOBILE),
  chấm khi mất mạng ở máy chấm công (FacePunches.Offline/ClientPunchId/ClientAt), lương tạm tính (PayrollParameters, PayrollRuns,
  PayrollLines, PayAdjustments, EmploymentContracts.Dependents/TaxCommitment).
*/

-- Đồng ý làm thêm của ca (SPEC 3.24-01, 3.24-02)
IF COL_LENGTH(N'dbo.WorkShifts', N'OvertimeConsent') IS NULL
    ALTER TABLE WorkShifts ADD
        OvertimeConsent VARCHAR(10) NULL CONSTRAINT CK_WorkShifts_OvertimeConsent CHECK (OvertimeConsent IN ('PENDING', 'ACCEPTED', 'DECLINED')),
        OvertimeMinutes INT NULL CONSTRAINT CK_WorkShifts_OvertimeMinutes CHECK (OvertimeMinutes BETWEEN 1 AND 1440),
        OvertimeReasons NVARCHAR(200) NULL,
        OvertimeConsentAt DATETIME2(0) NULL,
        OvertimeConsentNote NVARCHAR(300) NULL;
GO

-- Nguồn chấm công thêm MOBILE (SPEC 3.25-04)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Attendances_Source' AND definition NOT LIKE N'%MOBILE%')
BEGIN
    ALTER TABLE Attendances DROP CONSTRAINT CK_Attendances_Source;
    ALTER TABLE Attendances ADD CONSTRAINT CK_Attendances_Source CHECK (Source IN ('SELF', 'MANUAL', 'FACE', 'MOBILE'));
END
GO

-- Nghỉ giữa giờ (SPEC 3.24-05..08)
IF OBJECT_ID(N'dbo.AttendanceBreaks', N'U') IS NULL
BEGIN
    CREATE TABLE AttendanceBreaks (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AttendanceBreaks PRIMARY KEY,
        AttendanceId INT NOT NULL CONSTRAINT FK_AttendanceBreaks_Attendances REFERENCES Attendances(Id),
        StartAt DATETIME2(0) NOT NULL,
        EndAt DATETIME2(0) NULL,
        Source VARCHAR(10) NOT NULL CONSTRAINT CK_AttendanceBreaks_Source CHECK (Source IN ('SELF', 'MANUAL')),
        Reason NVARCHAR(300) NULL,
        CreatedBy INT NOT NULL CONSTRAINT FK_AttendanceBreaks_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT CK_AttendanceBreaks_Times CHECK (EndAt IS NULL OR EndAt > StartAt)
    );
    CREATE INDEX IX_AttendanceBreaks_Attendance ON AttendanceBreaks (AttendanceId);
    -- Mỗi lượt tối đa một lần đang nghỉ
    CREATE UNIQUE INDEX UX_AttendanceBreaks_Open ON AttendanceBreaks (AttendanceId) WHERE EndAt IS NULL;
END
GO

-- Chấm công trên điện thoại (SPEC 3.25-01..05)
IF COL_LENGTH(N'dbo.Cinemas', N'MobilePunchEnabled') IS NULL
    ALTER TABLE Cinemas ADD MobilePunchEnabled BIT NOT NULL CONSTRAINT DF_Cinemas_MobilePunchEnabled DEFAULT 0;
GO

IF COL_LENGTH(N'dbo.AttendanceKiosks', N'OwnerUserId') IS NULL
    ALTER TABLE AttendanceKiosks ADD
        OwnerUserId INT NULL CONSTRAINT FK_AttendanceKiosks_Owner REFERENCES Users(Id),
        ApprovedBy INT NULL CONSTRAINT FK_AttendanceKiosks_ApprovedBy REFERENCES Users(Id),
        ApprovedAt DATETIME2(0) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AttendanceKiosks_Owner')
    CREATE INDEX IX_AttendanceKiosks_Owner ON AttendanceKiosks (OwnerUserId) WHERE OwnerUserId IS NOT NULL;
GO

IF OBJECT_ID(N'dbo.MobilePunches', N'U') IS NULL
BEGIN
    CREATE TABLE MobilePunches (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MobilePunches PRIMARY KEY,
        AttendanceId INT NOT NULL CONSTRAINT FK_MobilePunches_Attendances REFERENCES Attendances(Id),
        UserId INT NOT NULL CONSTRAINT FK_MobilePunches_Users REFERENCES Users(Id),
        CinemaId INT NOT NULL CONSTRAINT FK_MobilePunches_Cinemas REFERENCES Cinemas(Id),
        KioskId INT NOT NULL CONSTRAINT FK_MobilePunches_Kiosks REFERENCES AttendanceKiosks(Id),
        Action VARCHAR(12) NOT NULL CONSTRAINT CK_MobilePunches_Action CHECK (Action IN ('IN', 'OUT', 'BREAK_START', 'BREAK_END')),
        PunchAt DATETIME2(0) NOT NULL,
        Latitude DECIMAL(9,6) NOT NULL,
        Longitude DECIMAL(9,6) NOT NULL,
        AccuracyMeters INT NOT NULL,
        DistanceMeters INT NOT NULL
    );
    CREATE INDEX IX_MobilePunches_UserPunch ON MobilePunches (UserId, PunchAt);
    CREATE INDEX IX_MobilePunches_Attendance ON MobilePunches (AttendanceId);
END
GO

-- Chấm khi mất mạng ở máy chấm công (SPEC 3.25-08, 3.25-09)
IF COL_LENGTH(N'dbo.FacePunches', N'Offline') IS NULL
    ALTER TABLE FacePunches ADD
        Offline BIT NOT NULL CONSTRAINT DF_FacePunches_Offline DEFAULT 0,
        ClientPunchId VARCHAR(40) NULL,
        ClientAt DATETIME2(0) NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_FacePunches_Client')
    CREATE UNIQUE INDEX UX_FacePunches_Client ON FacePunches (KioskId, ClientPunchId) WHERE ClientPunchId IS NOT NULL;
GO

-- Lượt gửi bù chờ duyệt không bị giới hạn một lượt mỗi người (SPEC 3.25-09)
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_FacePunches_PendingUser' AND filter_definition NOT LIKE N'%Offline%')
    DROP INDEX UX_FacePunches_PendingUser ON FacePunches;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_FacePunches_PendingUser')
    CREATE UNIQUE INDEX UX_FacePunches_PendingUser ON FacePunches (UserId) WHERE Result = 'PENDING' AND Offline = 0;
GO

-- Hồ sơ lao động: người phụ thuộc, cam kết thu nhập (SPEC 3.26-02)
IF COL_LENGTH(N'dbo.EmploymentContracts', N'Dependents') IS NULL
    ALTER TABLE EmploymentContracts ADD
        Dependents TINYINT NOT NULL CONSTRAINT DF_EmploymentContracts_Dependents DEFAULT 0
            CONSTRAINT CK_EmploymentContracts_Dependents CHECK (Dependents BETWEEN 0 AND 10),
        TaxCommitment BIT NOT NULL CONSTRAINT DF_EmploymentContracts_TaxCommitment DEFAULT 0;
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_EmploymentContracts_TaxCommitment')
    ALTER TABLE EmploymentContracts ADD CONSTRAINT CK_EmploymentContracts_TaxCommitment
        CHECK (TaxCommitment = 0 OR ContractType IN ('SHORT_TERM', 'PROBATION'));
GO

-- Tham số lương có ngày hiệu lực (SPEC 3.26-01)
IF OBJECT_ID(N'dbo.PayrollParameters', N'U') IS NULL
BEGIN
    CREATE TABLE PayrollParameters (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PayrollParameters PRIMARY KEY,
        ParamKey VARCHAR(30) NOT NULL CONSTRAINT CK_PayrollParameters_ParamKey CHECK (ParamKey IN ('SI_RATE', 'HI_RATE', 'UI_RATE', 'BASE_SALARY',
            'PART_TIME_INSURANCE_MIN', 'PERSONAL_DEDUCTION', 'DEPENDENT_DEDUCTION', 'PIT_BRACKETS', 'FLAT_TAX_RATE', 'FLAT_TAX_THRESHOLD')),
        Value NVARCHAR(400) NOT NULL,
        EffectiveDate DATE NOT NULL,
        Note NVARCHAR(300) NULL,
        CreatedBy INT NULL CONSTRAINT FK_PayrollParameters_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT UQ_PayrollParameters_KeyDate UNIQUE (ParamKey, EffectiveDate)
    );
END
GO

-- Bảng lương tháng của một rạp (SPEC 3.26-11, 3.26-12)
IF OBJECT_ID(N'dbo.PayrollRuns', N'U') IS NULL
BEGIN
    CREATE TABLE PayrollRuns (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PayrollRuns PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_PayrollRuns_Cinemas REFERENCES Cinemas(Id),
        Month DATE NOT NULL CONSTRAINT CK_PayrollRuns_Month CHECK (DAY(Month) = 1),
        Status VARCHAR(10) NOT NULL CONSTRAINT CK_PayrollRuns_Status CHECK (Status IN ('DRAFT', 'LOCKED')),
        ParametersJson NVARCHAR(MAX) NULL,
        CalculatedBy INT NOT NULL CONSTRAINT FK_PayrollRuns_CalculatedBy REFERENCES Users(Id),
        CalculatedAt DATETIME2(0) NOT NULL,
        LockedBy INT NULL CONSTRAINT FK_PayrollRuns_LockedBy REFERENCES Users(Id),
        LockedAt DATETIME2(0) NULL,
        CONSTRAINT UQ_PayrollRuns_CinemaMonth UNIQUE (CinemaId, Month)
    );
END
GO

IF OBJECT_ID(N'dbo.PayrollLines', N'U') IS NULL
BEGIN
    CREATE TABLE PayrollLines (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PayrollLines PRIMARY KEY,
        RunId INT NOT NULL CONSTRAINT FK_PayrollLines_Runs REFERENCES PayrollRuns(Id) ON DELETE CASCADE,
        UserId INT NOT NULL CONSTRAINT FK_PayrollLines_Users REFERENCES Users(Id),
        GrossIncome BIGINT NOT NULL,
        ExemptIncome BIGINT NOT NULL,
        SocialInsurance BIGINT NOT NULL,
        HealthInsurance BIGINT NOT NULL,
        UnemploymentInsurance BIGINT NOT NULL,
        TaxableIncome BIGINT NOT NULL,
        IncomeTax BIGINT NOT NULL,
        Advance BIGINT NOT NULL,
        Damage BIGINT NOT NULL,
        Arrears BIGINT NOT NULL,
        Recovery BIGINT NOT NULL,
        NetPay BIGINT NOT NULL,
        DetailJson NVARCHAR(MAX) NOT NULL,
        CONSTRAINT UQ_PayrollLines_RunUser UNIQUE (RunId, UserId)
    );
END
GO

-- Tạm ứng, bồi thường, truy lĩnh, truy thu (SPEC 3.26-08..10)
IF OBJECT_ID(N'dbo.PayAdjustments', N'U') IS NULL
BEGIN
    CREATE TABLE PayAdjustments (
        Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_PayAdjustments PRIMARY KEY,
        CinemaId INT NOT NULL CONSTRAINT FK_PayAdjustments_Cinemas REFERENCES Cinemas(Id),
        UserId INT NOT NULL CONSTRAINT FK_PayAdjustments_Users REFERENCES Users(Id),
        Month DATE NOT NULL CONSTRAINT CK_PayAdjustments_Month CHECK (DAY(Month) = 1),
        Kind VARCHAR(10) NOT NULL CONSTRAINT CK_PayAdjustments_Kind CHECK (Kind IN ('ADVANCE', 'DAMAGE', 'ARREARS', 'RECOVERY')),
        Amount BIGINT NOT NULL CONSTRAINT CK_PayAdjustments_Amount CHECK (Amount > 0),
        Reason NVARCHAR(300) NOT NULL,
        DecisionNo NVARCHAR(50) NULL,
        AppliedAmount BIGINT NOT NULL CONSTRAINT DF_PayAdjustments_AppliedAmount DEFAULT 0,
        AppliedRunId INT NULL CONSTRAINT FK_PayAdjustments_Runs REFERENCES PayrollRuns(Id),
        CreatedBy INT NOT NULL CONSTRAINT FK_PayAdjustments_CreatedBy REFERENCES Users(Id),
        CreatedAt DATETIME2(0) NOT NULL,
        CONSTRAINT CK_PayAdjustments_Applied CHECK (AppliedAmount BETWEEN 0 AND Amount),
        CONSTRAINT CK_PayAdjustments_Decision CHECK (Kind <> 'DAMAGE' OR DecisionNo IS NOT NULL)
    );
    CREATE INDEX IX_PayAdjustments_CinemaMonth ON PayAdjustments (CinemaId, Month);
    CREATE INDEX IX_PayAdjustments_User ON PayAdjustments (UserId, Month);
END
GO
