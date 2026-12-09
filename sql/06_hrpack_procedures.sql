/* =====================================================================================
   HRPack: stored procedures pointed at BCSHRS_idp instead of Membership (legacy style)
   Only the Membership references change: [Membership].dbo.aspnet_Users_Password_Reset_Admin -> [BCSHRS_idp].dbo.aspnet_Users_Password_Reset_Admin ; Membership.dbo.UserDetails -> [BCSHRS_idp].dbo.AspNetUsers
   Run with:  sqlcmd -S <server> -d HRPack -E -C -b -I -i <this file>      (once per HRPack that contains these procedures)
   - ALTER PROCEDURE keeps the existing permissions (GRANT EXECUTE) of the procedures.
   - Needs BCSHRS_idp on the SAME SQL Server instance as that HRPack (same limitation as the old [Membership] reference).
   - NOT run by the migration scripts, never run automatically. This changes HRPack: run it yourself, on the right instance, at the right time.
   ===================================================================================== */
SET QUOTED_IDENTIFIER ON;
GO

-- =============================================
-- Author:		Md.Moazzem Hossen
-- Create date: 1-4-2012
-- Description:	Insert Update Leave Category
-- =============================================
ALTER PROCEDURE [dbo].[User_UpdateNewPassword] 
	-- Add the parameters for the stored procedure here
   
    @usr nvarchar(100),
    @passw nvarchar(100),
    @s nvarchar(100),
	@SessionId uniqueidentifier
      
	AS
    BEGIN
  
		UPDATE [dbo].[TT_USERS]
		
			
   SET 
       passw = @passw
      
      ,passw_change_date=GETDATE()
     
        WHERE usr=@usr
			

		UPDATE [BCSHRS_idp].dbo.[aspnet_Users_Password_Reset_Admin]
		   SET IsUsed = 1 where SessionId=@SessionId
	
	END

GO

ALTER PROCEDURE [dbo].[sp_ChangeId] 
	-- Add the parameters for the stored procedure here
	@CompanyCode varchar(50),
	@OldId varchar(50),
	@NewId varchar(50)
AS


BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
 Update TT_EMP set code=@NewId where code=@OldId and company_code=@CompanyCode

 --1
 update PR_EMP_SAL_LOG set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
  --2
  update PR_EMP_SAL_LOG_SUM set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
  --3
  update PR_LOANS_ADV set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
  --4
update PR_OH_ALLOC_RATIO set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--5
update PR_OH_ALLOC_RATIO_CC set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--6

update PR_PHOTO set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--7
update PR_SALARY_CERT set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--8
update PR_TS_DET set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--9
update PR_TS_SUM set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--10
update TT_CHALLAN_DET set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--11

update TT_EMP_INCOME set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--12
update TT_EMP_INVST set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--13
update TT_EMP_INVST_DET set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--14
update TT_EMP_INVST_PARTICULARS set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--15
update TT_EMP_LIFESTYLE set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--16
update TT_EMP_PROP_INCOME set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--17
update TT_EMP_PROPERTIES set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--18
update TT_EMP_SAL set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--19
update TT_EMP_WEALTH set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--20
update TT_RETURNS set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode

--21
update TT_USERS set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--22
update TT_USR_EMP_PRIVS set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--23

update TT_WEALTH_FLOW set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--24
update TT_WS set emp_code=@NewId where emp_code=@OldId and company_code=@CompanyCode
--25
Update PF_BALANCE set EmployeeCode=@NewId where EmployeeCode=@OldId and CompanyCode=@CompanyCode
 --26
  Update [PF_PROFIT_ALLOCATION] set EmployeeCode=@NewId where CompanyCode=@CompanyCode and EmployeeCode=@OldId

UPDATE [BCSHRS_idp].[dbo].[AspNetUsers]   SET [EmployeeId] = @NewId WHERE EmployeeId=@OldId AND CompanyId=@CompanyCode

END

GO

SELECT 'HRPack procedures updated' AS Result;
GO
