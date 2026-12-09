/* =====================================================================================
   BCSHRS_idp : STEP 4  -  copy data from the legacy Membership database
   Run with:  sqlcmd -S <server> -E -C -b -I -W -i 04_migrate_data_from_membership.sql
   Edit the two :setvar lines below if the source database / application name differ.

   SAFETY
   - The source (Membership) is only READ (SELECT). All writes go to BCSHRS_idp.
   - Scope = ONE legacy application (/BCSHRS). Users/roles of the other test applications are NOT copied.
   - Re-runnable BEFORE go-live (idempotent): users are inserted if missing; legacy credential/lock fields of
     users that have not got a new password hash yet are refreshed; assignment/permission tables are re-synced;
     log tables (PasswordLog, InvalidCredentialsLog, UserRemarks, aspnet_Users_Password_Reset(_Admin)) get the rows they are missing.
   - After go-live insert the CUTOVER marker (see docs) -> this script then refuses to run, so it can never
     overwrite data changed by the new application.
   DECISIONS (agreed): locked users stay locked (LockoutEnd = 9999-12-31); users without a password row are copied
   (no password -> cannot log in until register/reset); everything else copied as is.
   Tables keep their legacy names/columns (CompanyProfile, tbl_WebMenu, WebEvents, tbl_RoleWebMenu, RoleWebEvents,
   UserInRoles, PasswordLog, InvalidCredentialsLog, UserRemarks); integer ids are preserved (IDENTITY_INSERT).
   ===================================================================================== */
:setvar SRC     "Membership"
:setvar APPNAME "/BCSHRS"

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
USE [BCSHRS_idp];

IF EXISTS (SELECT 1 FROM dbo.MigrationLog WHERE Step = N'CUTOVER')
    THROW 50001, 'CUTOVER marker found: this database is live. Refusing to re-run the migration.', 1;

DECLARE @app uniqueidentifier =
    (SELECT ApplicationId FROM [$(SRC)].dbo.aspnet_Applications WHERE ApplicationName = N'$(APPNAME)');
IF @app IS NULL THROW 50002, 'Application $(APPNAME) not found in source aspnet_Applications.', 1;

DECLARE @n int, @locked datetimeoffset = CONVERT(datetimeoffset, '9999-12-31T23:59:59.9999999+00:00');

BEGIN TRAN;

/* ---------------------------------------------------------------- 1. Roles (aspnet_Roles -> AspNetRoles) */
INSERT dbo.AspNetRoles (Id, Name, NormalizedName, ConcurrencyStamp, Description, RoleOrder)
SELECT r.RoleId, r.RoleName, UPPER(r.RoleName), CONVERT(nvarchar(36), NEWID()), r.Description, r.RoleOrder
FROM [$(SRC)].dbo.aspnet_Roles r
WHERE r.ApplicationId = @app AND NOT EXISTS (SELECT 1 FROM dbo.AspNetRoles x WHERE x.Id = r.RoleId);
SET @n = @@ROWCOUNT; INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'AspNetRoles inserted', @n);

/* ------------------------------------------------ 2. Users (aspnet_Users + aspnet_Membership + UserDetails) */
INSERT dbo.AspNetUsers
    (Id, UserName, NormalizedUserName, Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp, ConcurrencyStamp,
     PhoneNumber, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnd, LockoutEnabled, AccessFailedCount,
     LegacyPasswordHash, LegacySalt, LegacyPasswordFormat, IsApproved, EmployeeId, CompanyId,
     CreateDate, LastLoginDate, LastPasswordChangedDate, LastLockoutDate, FailedPasswordAttemptWindowStart)
SELECT u.UserId, u.UserName, UPPER(u.UserName),
       NULLIF(m.Email, N''), UPPER(NULLIF(m.Email, N'')),
       0, NULL, CONVERT(nvarchar(36), NEWID()), CONVERT(nvarchar(36), NEWID()),
       NULL, 0, 0,
       CASE WHEN m.IsLockedOut = 1 THEN @locked END,          -- legacy lock has no auto-unlock -> keep locked
       1, ISNULL(m.FailedPasswordAttemptCount, 0),
       NULLIF(m.Password, N''), NULLIF(m.PasswordSalt, N''), m.PasswordFormat,
       ISNULL(m.IsApproved, 0),                                -- no membership row -> not approved
       d.EmployeeId, d.CompanyId,
       m.CreateDate, m.LastLoginDate, m.LastPasswordChangedDate,
       CASE WHEN m.LastLockoutDate > '1754-01-02' THEN m.LastLockoutDate END,
       CASE WHEN m.FailedPasswordAttemptWindowStart > '1754-01-02' THEN m.FailedPasswordAttemptWindowStart END
FROM [$(SRC)].dbo.aspnet_Users u
LEFT JOIN [$(SRC)].dbo.aspnet_Membership m ON m.UserId = u.UserId
LEFT JOIN [$(SRC)].dbo.UserDetails d       ON d.UserId = u.UserId
WHERE u.ApplicationId = @app AND NOT EXISTS (SELECT 1 FROM dbo.AspNetUsers x WHERE x.Id = u.UserId);
SET @n = @@ROWCOUNT; INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'AspNetUsers inserted', @n);

-- delta: refresh legacy-sourced fields, but ONLY for users that have not moved to a new password hash yet
UPDATE x SET
    x.Email = NULLIF(m.Email, N''), x.NormalizedEmail = UPPER(NULLIF(m.Email, N'')),
    x.LockoutEnd = CASE WHEN m.IsLockedOut = 1 THEN @locked END,
    x.AccessFailedCount = ISNULL(m.FailedPasswordAttemptCount, 0),
    x.LegacyPasswordHash = NULLIF(m.Password, N''), x.LegacySalt = NULLIF(m.PasswordSalt, N''),
    x.LegacyPasswordFormat = m.PasswordFormat, x.IsApproved = ISNULL(m.IsApproved, 0),
    x.EmployeeId = d.EmployeeId, x.CompanyId = d.CompanyId,
    x.LastLoginDate = m.LastLoginDate, x.LastPasswordChangedDate = m.LastPasswordChangedDate,
    x.LastLockoutDate = CASE WHEN m.LastLockoutDate > '1754-01-02' THEN m.LastLockoutDate END,
    x.FailedPasswordAttemptWindowStart = CASE WHEN m.FailedPasswordAttemptWindowStart > '1754-01-02' THEN m.FailedPasswordAttemptWindowStart END
FROM dbo.AspNetUsers x
JOIN [$(SRC)].dbo.aspnet_Users u ON u.UserId = x.Id AND u.ApplicationId = @app
LEFT JOIN [$(SRC)].dbo.aspnet_Membership m ON m.UserId = u.UserId
LEFT JOIN [$(SRC)].dbo.UserDetails d       ON d.UserId = u.UserId
WHERE x.PasswordHash IS NULL
  AND (   ISNULL(x.LegacyPasswordHash, N'') <> ISNULL(NULLIF(m.Password, N''), N'')
       OR ISNULL(x.LegacySalt, N'')         <> ISNULL(NULLIF(m.PasswordSalt, N''), N'')
       OR x.IsApproved <> ISNULL(m.IsApproved, 0)
       OR x.AccessFailedCount <> ISNULL(m.FailedPasswordAttemptCount, 0)
       OR (CASE WHEN x.LockoutEnd IS NULL THEN 0 ELSE 1 END) <> ISNULL(CAST(m.IsLockedOut AS int), 0)
       OR ISNULL(x.Email, N'') <> ISNULL(m.Email, N'')
       OR ISNULL(x.EmployeeId, '') <> ISNULL(d.EmployeeId, '')
       OR ISNULL(x.CompanyId, '')  <> ISNULL(d.CompanyId, ''));
SET @n = @@ROWCOUNT; INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'AspNetUsers refreshed (legacy delta)', @n);

/* ------------------------------------------------ 3. User <-> role (aspnet_UsersInRoles -> AspNetUserRoles) */
DELETE ur FROM dbo.AspNetUserRoles ur
WHERE NOT EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_UsersInRoles s WHERE s.UserId = ur.UserId AND s.RoleId = ur.RoleId);
INSERT dbo.AspNetUserRoles (UserId, RoleId)
SELECT s.UserId, s.RoleId
FROM [$(SRC)].dbo.aspnet_UsersInRoles s
WHERE EXISTS (SELECT 1 FROM dbo.AspNetUsers u WHERE u.Id = s.UserId)
  AND EXISTS (SELECT 1 FROM dbo.AspNetRoles r WHERE r.Id = s.RoleId)
  AND NOT EXISTS (SELECT 1 FROM dbo.AspNetUserRoles x WHERE x.UserId = s.UserId AND x.RoleId = s.RoleId);
SET @n = @@ROWCOUNT; INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'AspNetUserRoles inserted', @n);

/* ------------------------------------------------ 4. CompanyProfile / tbl_WebMenu / WebEvents (same names, ids preserved) */
SET IDENTITY_INSERT dbo.CompanyProfile ON;
INSERT dbo.CompanyProfile (id, company_code, cname, type, module)
SELECT c.id, c.company_code, c.cname, c.type, c.module
FROM [$(SRC)].dbo.CompanyProfile c WHERE NOT EXISTS (SELECT 1 FROM dbo.CompanyProfile x WHERE x.id = c.id);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.CompanyProfile OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'CompanyProfile inserted', @n);
UPDATE x SET x.company_code = c.company_code, x.cname = c.cname, x.type = c.type, x.module = c.module
FROM dbo.CompanyProfile x JOIN [$(SRC)].dbo.CompanyProfile c ON c.id = x.id
WHERE ISNULL(x.company_code,'') <> ISNULL(c.company_code,'') OR ISNULL(x.cname,'') <> ISNULL(c.cname,'')
   OR ISNULL(x.type,'') <> ISNULL(c.type,'') OR ISNULL(x.module,N'') <> ISNULL(c.module,N'');

SET IDENTITY_INSERT dbo.tbl_WebMenu ON;
INSERT dbo.tbl_WebMenu (MenuId, MenuName, MenuLocation, ParentId, Module)
SELECT m.MenuId, m.MenuName, m.MenuLocation, m.ParentId, m.Module
FROM [$(SRC)].dbo.tbl_WebMenu m WHERE NOT EXISTS (SELECT 1 FROM dbo.tbl_WebMenu x WHERE x.MenuId = m.MenuId);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.tbl_WebMenu OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'tbl_WebMenu inserted', @n);
UPDATE x SET x.MenuName = m.MenuName, x.MenuLocation = m.MenuLocation, x.ParentId = m.ParentId, x.Module = m.Module
FROM dbo.tbl_WebMenu x JOIN [$(SRC)].dbo.tbl_WebMenu m ON m.MenuId = x.MenuId
WHERE ISNULL(x.MenuName,N'') <> ISNULL(m.MenuName,N'') OR ISNULL(x.MenuLocation,N'') <> ISNULL(m.MenuLocation,N'')
   OR x.ParentId <> m.ParentId OR ISNULL(x.Module,N'') <> ISNULL(m.Module,N'');

SET IDENTITY_INSERT dbo.WebEvents ON;
INSERT dbo.WebEvents (WebEventId, FormName, ActionName, Description, Module)
SELECT e.WebEventId, e.FormName, e.ActionName, e.Description, e.Module
FROM [$(SRC)].dbo.WebEvents e WHERE NOT EXISTS (SELECT 1 FROM dbo.WebEvents x WHERE x.WebEventId = e.WebEventId);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.WebEvents OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'WebEvents inserted', @n);
UPDATE x SET x.FormName = e.FormName, x.ActionName = e.ActionName, x.Description = e.Description, x.Module = e.Module
FROM dbo.WebEvents x JOIN [$(SRC)].dbo.WebEvents e ON e.WebEventId = x.WebEventId
WHERE ISNULL(x.FormName,N'') <> ISNULL(e.FormName,N'') OR ISNULL(x.ActionName,N'') <> ISNULL(e.ActionName,N'')
   OR ISNULL(x.Description,N'') <> ISNULL(e.Description,N'') OR ISNULL(x.Module,N'') <> ISNULL(e.Module,N'');

/* ------------------------------------------------ 5. Permission / assignment tables: full re-sync (ids preserved)
   Rows whose role is not one of the copied roles (other applications) or whose parent row is missing are SKIPPED
   and counted in MigrationLog.                                                                                  */
DELETE FROM dbo.tbl_RoleWebMenu;
SET IDENTITY_INSERT dbo.tbl_RoleWebMenu ON;
INSERT dbo.tbl_RoleWebMenu (Id, RoleId, MenuId, Active, CanCreate, CanUpdate, CanDelete)
SELECT s.Id, s.RoleId, s.MenuId, s.Active, s.CanCreate, s.CanUpdate, s.CanDelete
FROM [$(SRC)].dbo.tbl_RoleWebMenu s
WHERE EXISTS (SELECT 1 FROM dbo.AspNetRoles r WHERE r.Id = s.RoleId) AND EXISTS (SELECT 1 FROM dbo.tbl_WebMenu m WHERE m.MenuId = s.MenuId);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.tbl_RoleWebMenu OFF;
INSERT dbo.MigrationLog (Step, RowsAffected, Note) VALUES (N'tbl_RoleWebMenu loaded', @n,
    CONCAT(N'source rows=', (SELECT COUNT(*) FROM [$(SRC)].dbo.tbl_RoleWebMenu), N'; skipped=', (SELECT COUNT(*) FROM [$(SRC)].dbo.tbl_RoleWebMenu) - @n));

DELETE FROM dbo.RoleWebEvents;
SET IDENTITY_INSERT dbo.RoleWebEvents ON;
INSERT dbo.RoleWebEvents (RoleWebEventId, RoleId, WebEventId, CanCreate, CanUpdate, CanRead, CanDelete, Module)
SELECT s.RoleWebEventId, s.RoleId, s.WebEventId, s.CanCreate, s.CanUpdate, s.CanRead, s.CanDelete, s.Module
FROM [$(SRC)].dbo.RoleWebEvents s
WHERE EXISTS (SELECT 1 FROM dbo.AspNetRoles r WHERE r.Id = s.RoleId) AND EXISTS (SELECT 1 FROM dbo.WebEvents e WHERE e.WebEventId = s.WebEventId);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.RoleWebEvents OFF;
INSERT dbo.MigrationLog (Step, RowsAffected, Note) VALUES (N'RoleWebEvents loaded', @n,
    CONCAT(N'source rows=', (SELECT COUNT(*) FROM [$(SRC)].dbo.RoleWebEvents), N'; skipped=', (SELECT COUNT(*) FROM [$(SRC)].dbo.RoleWebEvents) - @n));

DELETE FROM dbo.UserInRoles;
SET IDENTITY_INSERT dbo.UserInRoles ON;
INSERT dbo.UserInRoles (UserRoleId, RoleId, UserName, Domain, Module, CompanyProfileId)
SELECT s.UserRoleId, s.RoleId, s.UserName, s.Domain, s.Module, s.CompanyProfileId
FROM [$(SRC)].dbo.UserInRoles s
WHERE EXISTS (SELECT 1 FROM dbo.AspNetRoles r WHERE r.Id = s.RoleId)
  AND EXISTS (SELECT 1 FROM dbo.CompanyProfile c WHERE c.id = s.CompanyProfileId);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.UserInRoles OFF;
INSERT dbo.MigrationLog (Step, RowsAffected, Note) VALUES (N'UserInRoles loaded', @n,
    CONCAT(N'source rows=', (SELECT COUNT(*) FROM [$(SRC)].dbo.UserInRoles), N'; skipped=', (SELECT COUNT(*) FROM [$(SRC)].dbo.UserInRoles) - @n));

/* ------------------------------------------------ 6. Logs (same names): only the rows that are missing are added */
SET IDENTITY_INSERT dbo.PasswordLog ON;
INSERT dbo.PasswordLog (Id, UserId, Password, PasswordSalt, ChangeDate)
SELECT p.Id, p.UserId, p.Password, p.PasswordSalt, p.ChangeDate
FROM [$(SRC)].dbo.PasswordLog p
WHERE EXISTS (SELECT 1 FROM dbo.AspNetUsers u WHERE u.Id = p.UserId)
  AND NOT EXISTS (SELECT 1 FROM dbo.PasswordLog x WHERE x.Id = p.Id);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.PasswordLog OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'PasswordLog inserted', @n);

SET IDENTITY_INSERT dbo.InvalidCredentialsLog ON;
INSERT dbo.InvalidCredentialsLog (InvalidCredentialsLogID, UserName, Password, IsApproved, IsLockedOut, IPAddress, LoginAttemptDate)
SELECT l.InvalidCredentialsLogID, l.UserName, l.Password, l.IsApproved, l.IsLockedOut, l.IPAddress, l.LoginAttemptDate
FROM [$(SRC)].dbo.InvalidCredentialsLog l
WHERE NOT EXISTS (SELECT 1 FROM dbo.InvalidCredentialsLog x WHERE x.InvalidCredentialsLogID = l.InvalidCredentialsLogID);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.InvalidCredentialsLog OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'InvalidCredentialsLog inserted', @n);

SET IDENTITY_INSERT dbo.UserRemarks ON;
INSERT dbo.UserRemarks (id, employee_id, company_code, employee_name, email, phone_number, remarks)
SELECT r.id, r.employee_id, r.company_code, r.employee_name, r.email, r.phone_number, r.remarks
FROM [$(SRC)].dbo.UserRemarks r WHERE NOT EXISTS (SELECT 1 FROM dbo.UserRemarks x WHERE x.id = r.id);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.UserRemarks OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'UserRemarks inserted', @n);

SET IDENTITY_INSERT dbo.aspnet_Users_Password_Reset_Admin ON;
INSERT dbo.aspnet_Users_Password_Reset_Admin (id, ApplicationId, UserId, SessionId, ResetRequetDate, IsUsed)
SELECT r.id, r.ApplicationId, r.UserId, r.SessionId, r.ResetRequetDate, r.IsUsed
FROM [$(SRC)].dbo.aspnet_Users_Password_Reset_Admin r
WHERE r.ApplicationId = @app AND NOT EXISTS (SELECT 1 FROM dbo.aspnet_Users_Password_Reset_Admin x WHERE x.id = r.id);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.aspnet_Users_Password_Reset_Admin OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'aspnet_Users_Password_Reset_Admin inserted', @n);

SET IDENTITY_INSERT dbo.aspnet_Users_Password_Reset ON;
INSERT dbo.aspnet_Users_Password_Reset (id, ApplicationId, UserId, SessionId, ResetRequetDate, IsUsed)
SELECT r.id, r.ApplicationId, r.UserId, r.SessionId, r.ResetRequetDate, r.IsUsed
FROM [$(SRC)].dbo.aspnet_Users_Password_Reset r
WHERE r.ApplicationId = @app AND NOT EXISTS (SELECT 1 FROM dbo.aspnet_Users_Password_Reset x WHERE x.id = r.id);
SET @n = @@ROWCOUNT; SET IDENTITY_INSERT dbo.aspnet_Users_Password_Reset OFF;
INSERT dbo.MigrationLog (Step, RowsAffected) VALUES (N'aspnet_Users_Password_Reset inserted', @n);

COMMIT;

SELECT Step, RowsAffected, Note FROM dbo.MigrationLog WHERE Id > (SELECT ISNULL(MAX(Id),0) - 17 FROM dbo.MigrationLog) ORDER BY Id;
