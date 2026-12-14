-- L9 follow-up (2026-12-14): an index for the payslip deductions. Database: HRPack (connection BCSHRS1). NOT run yet - the owner reads it first.
--
-- Why: the legacy SP proc_sal_ded (the deductions of ONE employee in ONE month, called once per employee by every payslip) reads pr_emp_sal_log_sum 26 times
-- with  WHERE company_code=@companycode AND emp_code=@empcode AND abs_mon_sl=@absmonsl.  The only index of the table is the clustered primary key
-- (income_yr, mon_mm, payref, company_code, emp_code), which cannot find those rows, so each call scans the whole table (1.16 million rows, 1.6 GB locally).
-- Measured locally (PrintTimingBenchmark): ~1.2 s per payslip without this index, ~0.27 s with it (62 payslips: 78 s -> 19 s).
--
-- What it changes: ONE new nonclustered index. No table, column, row, SP or result changes - every query returns exactly the same data, only faster.
-- About 85 procedures read this table by abs_mon_sl; the salary-sheet ones may get faster too. Inserts into the table get one more index to keep up (small).
-- Size: roughly 50-100 MB for 1.16 million rows (the 3 keys + the clustered key).
--
-- Safe to run more than once: nothing happens when an index with these leading keys already exists (whatever its name).
-- Standard Edition cannot build an index ONLINE: while it is built, writes to pr_emp_sal_log_sum wait (reads still work). Run it outside salary processing.
-- Undo: sql/11b_hrpack_sal_log_sum_index_rollback.sql
--
-- Run:  sqlcmd -S <server> -d HRPack -E -C -I -i sql/11_hrpack_sal_log_sum_index.sql
SET NOCOUNT ON;

IF OBJECT_ID(N'dbo.pr_emp_sal_log_sum', N'U') IS NULL
BEGIN
    RAISERROR(N'dbo.pr_emp_sal_log_sum was not found: is this the HRPack database?', 16, 1);
    RETURN;
END;

IF EXISTS (
    SELECT 1
    FROM sys.indexes i
    WHERE i.object_id = OBJECT_ID(N'dbo.pr_emp_sal_log_sum')
      AND (SELECT COL_NAME(ic.object_id, ic.column_id) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 1) = N'company_code'
      AND (SELECT COL_NAME(ic.object_id, ic.column_id) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 2) = N'emp_code'
      AND (SELECT COL_NAME(ic.object_id, ic.column_id) FROM sys.index_columns ic WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.key_ordinal = 3) = N'abs_mon_SL'
)
BEGIN
    PRINT N'An index on (company_code, emp_code, abs_mon_SL) already exists: nothing to do.';
    RETURN;
END;

PRINT N'Creating IX_pr_emp_sal_log_sum_company_emp_absmon ...';
CREATE NONCLUSTERED INDEX IX_pr_emp_sal_log_sum_company_emp_absmon
    ON dbo.pr_emp_sal_log_sum (company_code, emp_code, abs_mon_SL)
    WITH (SORT_IN_TEMPDB = ON);
PRINT N'Done.';
