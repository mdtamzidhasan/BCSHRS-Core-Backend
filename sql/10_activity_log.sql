-- Audit logging step L2: the activity log (NEW, the legacy had none). Who did what, when, from where: sign-ins, security events, admin data changes,
-- personal-data access, messages. Only super admins read it (step L5). Rows older than ActivityLog:RetainDays (365) are deleted by the API.
-- Never holds passwords, OTP codes, tokens or salary amounts. Lives in BCSHRS_idp (never in HRPack: that database belongs to the desktop software).
-- Idempotent. Run:  sqlcmd -S localhost -d BCSHRS_idp -E -C -I -i sql/10_activity_log.sql
SET NOCOUNT ON;
IF OBJECT_ID(N'dbo.ActivityLog', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ActivityLog
    (
        Id            bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_ActivityLog PRIMARY KEY,
        OccurredAt    datetime2(3)   NOT NULL CONSTRAINT DF_ActivityLog_OccurredAt DEFAULT SYSUTCDATETIME(),   -- UTC
        Category      varchar(20)    NOT NULL,      -- Auth, Security, DataChange, DataAccess, Message, System
        Action        varchar(80)    NOT NULL,      -- e.g. Login, OtpVerify, EmployeeSave, PayslipView
        Outcome       varchar(10)    NOT NULL,      -- Success, Failure, Denied
        UserName      nvarchar(256)  NULL,          -- member user name or desktop admin (TT_USERS.usr); for a failed sign-in the name that was typed
        UserType      varchar(10)    NULL,          -- member, desktop, or NULL (not signed in)
        CompanyCode   nvarchar(50)   NULL,
        TargetType    varchar(40)    NULL,          -- what was touched: Employee, User, Role, Report, ...
        TargetId      nvarchar(100)  NULL,          -- its key: employee code, user name, role id, ...
        Details       nvarchar(2000) NULL,          -- short readable text, never a secret
        IpAddress     varchar(45)    NULL,
        UserAgent     nvarchar(300)  NULL,
        CorrelationId varchar(32)    NULL           -- the X-Correlation-Id of the request: the same id is in the technical log file
    );
    CREATE INDEX IX_ActivityLog_OccurredAt ON dbo.ActivityLog (OccurredAt DESC);
    CREATE INDEX IX_ActivityLog_Company    ON dbo.ActivityLog (CompanyCode, OccurredAt DESC);
    CREATE INDEX IX_ActivityLog_User       ON dbo.ActivityLog (UserName, OccurredAt DESC);
    CREATE INDEX IX_ActivityLog_Category   ON dbo.ActivityLog (Category, Action, OccurredAt DESC);
    PRINT 'ActivityLog created';
END
ELSE PRINT 'ActivityLog already exists';
