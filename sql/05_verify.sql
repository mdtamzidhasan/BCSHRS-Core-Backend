/* =====================================================================================
   BCSHRS_idp : STEP 5  -  verify the copy (read-only). Every row should say OK.
   Run with:  sqlcmd -S <server> -E -C -b -I -W -s " | " -i 05_verify.sql
   ===================================================================================== */
:setvar SRC     "Membership"
:setvar APPNAME "/BCSHRS"

SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
USE [BCSHRS_idp];

DECLARE @app uniqueidentifier =
    (SELECT ApplicationId FROM [$(SRC)].dbo.aspnet_Applications WHERE ApplicationName = N'$(APPNAME)');

DECLARE @r TABLE (Check_ nvarchar(90), Source_ bigint, Target_ bigint);

INSERT @r SELECT 'Users (in scope)',            (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Users WHERE ApplicationId=@app), (SELECT COUNT(*) FROM dbo.AspNetUsers);
INSERT @r SELECT 'Roles (in scope)',            (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Roles WHERE ApplicationId=@app), (SELECT COUNT(*) FROM dbo.AspNetRoles);
INSERT @r SELECT 'User-role rows (in scope)',   (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_UsersInRoles s JOIN [$(SRC)].dbo.aspnet_Users u ON u.UserId=s.UserId AND u.ApplicationId=@app JOIN [$(SRC)].dbo.aspnet_Roles r ON r.RoleId=s.RoleId AND r.ApplicationId=@app), (SELECT COUNT(*) FROM dbo.AspNetUserRoles);
INSERT @r SELECT 'CompanyProfile',              (SELECT COUNT(*) FROM [$(SRC)].dbo.CompanyProfile), (SELECT COUNT(*) FROM dbo.CompanyProfile);
INSERT @r SELECT 'tbl_WebMenu',                 (SELECT COUNT(*) FROM [$(SRC)].dbo.tbl_WebMenu),    (SELECT COUNT(*) FROM dbo.tbl_WebMenu);
INSERT @r SELECT 'WebEvents',                   (SELECT COUNT(*) FROM [$(SRC)].dbo.WebEvents),      (SELECT COUNT(*) FROM dbo.WebEvents);
INSERT @r SELECT 'tbl_RoleWebMenu (in-scope roles)',  (SELECT COUNT(*) FROM [$(SRC)].dbo.tbl_RoleWebMenu s WHERE EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Roles r WHERE r.RoleId=s.RoleId AND r.ApplicationId=@app)), (SELECT COUNT(*) FROM dbo.tbl_RoleWebMenu);
INSERT @r SELECT 'RoleWebEvents (in-scope roles)',    (SELECT COUNT(*) FROM [$(SRC)].dbo.RoleWebEvents s WHERE EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Roles r WHERE r.RoleId=s.RoleId AND r.ApplicationId=@app)), (SELECT COUNT(*) FROM dbo.RoleWebEvents);
INSERT @r SELECT 'UserInRoles (in-scope roles)',      (SELECT COUNT(*) FROM [$(SRC)].dbo.UserInRoles s WHERE EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Roles r WHERE r.RoleId=s.RoleId AND r.ApplicationId=@app)), (SELECT COUNT(*) FROM dbo.UserInRoles);
INSERT @r SELECT 'PasswordLog (in-scope users)',      (SELECT COUNT(*) FROM [$(SRC)].dbo.PasswordLog p WHERE EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Users u WHERE u.UserId=p.UserId AND u.ApplicationId=@app)), (SELECT COUNT(*) FROM dbo.PasswordLog);
INSERT @r SELECT 'InvalidCredentialsLog',             (SELECT COUNT(*) FROM [$(SRC)].dbo.InvalidCredentialsLog), (SELECT COUNT(*) FROM dbo.InvalidCredentialsLog);
INSERT @r SELECT 'UserRemarks',                       (SELECT COUNT(*) FROM [$(SRC)].dbo.UserRemarks), (SELECT COUNT(*) FROM dbo.UserRemarks);
INSERT @r SELECT 'aspnet_Users_Password_Reset_Admin (in scope)', (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Users_Password_Reset_Admin WHERE ApplicationId=@app), (SELECT COUNT(*) FROM dbo.aspnet_Users_Password_Reset_Admin);
INSERT @r SELECT 'aspnet_Users_Password_Reset (in scope)', (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Users_Password_Reset WHERE ApplicationId=@app), (SELECT COUNT(*) FROM dbo.aspnet_Users_Password_Reset);
-- state fidelity
INSERT @r SELECT 'Locked users (legacy IsLockedOut=1) = LockoutEnd set',
    (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Membership m WHERE m.ApplicationId=@app AND m.IsLockedOut=1), (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE LockoutEnd IS NOT NULL);
INSERT @r SELECT 'Approved users (IsApproved=1)',
    (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Membership m WHERE m.ApplicationId=@app AND m.IsApproved=1), (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE IsApproved=1);
INSERT @r SELECT 'Users WITH legacy password (SHA1) copied',
    (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Membership m WHERE m.ApplicationId=@app AND ISNULL(m.Password,N'')<>N''), (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE LegacyPasswordHash IS NOT NULL);
INSERT @r SELECT 'Users WITHOUT password row (copied, cannot log in)',
    (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Users u WHERE u.ApplicationId=@app AND NOT EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Membership m WHERE m.UserId=u.UserId)),
    (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE LegacyPasswordHash IS NULL AND PasswordHash IS NULL);
INSERT @r SELECT 'Users with UserDetails (EmployeeId/CompanyId)',
    (SELECT COUNT(*) FROM [$(SRC)].dbo.UserDetails d WHERE EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Users u WHERE u.UserId=d.UserId AND u.ApplicationId=@app)), (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE EmployeeId IS NOT NULL OR CompanyId IS NOT NULL);
INSERT @r SELECT 'Users with a lock-window start copied', (SELECT COUNT(*) FROM [$(SRC)].dbo.aspnet_Membership m WHERE m.ApplicationId=@app AND m.FailedPasswordAttemptWindowStart > '1754-01-02'), (SELECT COUNT(*) FROM dbo.AspNetUsers WHERE FailedPasswordAttemptWindowStart IS NOT NULL);
-- exact value comparisons (0 differences expected)
INSERT @r SELECT 'UserName text identical (differences)', 0,
    (SELECT COUNT(*) FROM dbo.AspNetUsers x JOIN [$(SRC)].dbo.aspnet_Users u ON u.UserId=x.Id WHERE x.UserName COLLATE Latin1_General_BIN <> u.UserName COLLATE Latin1_General_BIN);
INSERT @r SELECT 'Legacy hash+salt identical (differences)', 0,
    (SELECT COUNT(*) FROM dbo.AspNetUsers x JOIN [$(SRC)].dbo.aspnet_Membership m ON m.UserId=x.Id WHERE ISNULL(NULLIF(m.Password,N''),N'') COLLATE Latin1_General_BIN <> ISNULL(x.LegacyPasswordHash,N'') COLLATE Latin1_General_BIN OR ISNULL(NULLIF(m.PasswordSalt,N''),N'') COLLATE Latin1_General_BIN <> ISNULL(x.LegacySalt,N'') COLLATE Latin1_General_BIN);
INSERT @r SELECT 'Duplicate NormalizedUserName', 0, (SELECT COUNT(*) FROM (SELECT NormalizedUserName FROM dbo.AspNetUsers GROUP BY NormalizedUserName HAVING COUNT(*)>1) d);
INSERT @r SELECT 'RoleWebEvents.Module identical incl. padding (differences)', 0,
    (SELECT COUNT(*) FROM dbo.RoleWebEvents x JOIN [$(SRC)].dbo.RoleWebEvents s ON s.RoleWebEventId=x.RoleWebEventId WHERE x.Module COLLATE Latin1_General_BIN <> s.Module COLLATE Latin1_General_BIN OR x.CanCreate<>s.CanCreate OR x.CanUpdate<>s.CanUpdate OR x.CanRead<>s.CanRead OR x.CanDelete<>s.CanDelete);
INSERT @r SELECT 'tbl_RoleWebMenu flags identical (differences)', 0,
    (SELECT COUNT(*) FROM dbo.tbl_RoleWebMenu x JOIN [$(SRC)].dbo.tbl_RoleWebMenu s ON s.Id=x.Id WHERE x.RoleId<>s.RoleId OR x.MenuId<>s.MenuId OR ISNULL(x.Active,0)<>ISNULL(s.Active,0) OR ISNULL(x.CanCreate,0)<>ISNULL(s.CanCreate,0) OR ISNULL(x.CanUpdate,0)<>ISNULL(s.CanUpdate,0) OR ISNULL(x.CanDelete,0)<>ISNULL(s.CanDelete,0));
-- legacy UserInRoles rows for names that have no account (deleted users) are copied as is; same count as in the source
INSERT @r SELECT 'UserInRoles rows whose UserName has no account (legacy orphans, same in source)',
    (SELECT COUNT(*) FROM [$(SRC)].dbo.UserInRoles s
      WHERE EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Roles r WHERE r.RoleId=s.RoleId AND r.ApplicationId=@app)
        AND NOT EXISTS (SELECT 1 FROM [$(SRC)].dbo.aspnet_Users u WHERE u.ApplicationId=@app AND u.UserName COLLATE DATABASE_DEFAULT = s.UserName COLLATE DATABASE_DEFAULT)),
    (SELECT COUNT(*) FROM dbo.UserInRoles c WHERE NOT EXISTS (SELECT 1 FROM dbo.AspNetUsers u WHERE u.UserName = c.UserName));
-- stored procedures of step 3
INSERT @r SELECT 'Stored procedures present (31 from Membership)', 31,
    (SELECT COUNT(*) FROM sys.procedures WHERE name IN (
      'SelectUserRoles','SelectAllUserRoleWithCompany','User_InsertUpdateUserInRole','DeleteUserInRoles',
      'SelectCompanyProfileSingleItem','User_InsertUpdateCompanyProfile','DeleteCompanyProfile',
      'SelectWebMenus','User_InsertUpdateWebMenu','DeleteWebMenu','SelectRoleWebMenus','User_InsertUpdateRoleWebMenu','DeleteRoleWebMenu',
      'SelectWebEvents','User_InsertUpdateWebEvent','DeleteWebEvent','SelectRoleWebEvents','SelectRoleWebEvent','SelectRoleWiseWebEvents','SelectRoleWebEventWithCompany','User_InsertUpdateRoleWebEvent','DeleteRoleWebEvent',
      'GetPasswordChangeLogs','User_InsertUpdatePasswordLog','GetInvalidCredentialLogs','InvalidCredentialsLog_Insert','User_InsertUpdateUserComment',
      'SelectPasswordResetRequest','User_InsertUpdatePasswordResetRequest','SelectPasswordResetRequestAdmin','User_InsertUpdatePasswordResetRequest_Admin'));

SELECT CASE WHEN Source_ = Target_ THEN 'OK' ELSE 'MISMATCH' END AS Status, Check_ AS [Check], Source_ AS Source, Target_ AS Target FROM @r;
