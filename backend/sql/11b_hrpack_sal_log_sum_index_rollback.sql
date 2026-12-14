-- Undo of sql/11_hrpack_sal_log_sum_index.sql (HRPack): drops ONLY the index that script made. Data is not touched; the payslips become slow again.
-- Run:  sqlcmd -S <server> -d HRPack -E -C -I -i sql/11b_hrpack_sal_log_sum_index_rollback.sql
SET NOCOUNT ON;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.pr_emp_sal_log_sum') AND name = N'IX_pr_emp_sal_log_sum_company_emp_absmon')
BEGIN
    DROP INDEX IX_pr_emp_sal_log_sum_company_emp_absmon ON dbo.pr_emp_sal_log_sum;
    PRINT N'Index dropped.';
END
ELSE PRINT N'The index is not there: nothing to do.';
