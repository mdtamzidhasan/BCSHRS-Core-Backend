using System.Data;
using System.Globalization;
using System.Net;
using BCSHRS.Data;
using BCSHRS.Security;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BCSHRS.Services.SalarySheetManager;

/// <summary>A row of TT_PAYROLL_HISTORY as the legacy <c>UserDB.FillDataRecordSalaryReview</c> reads it (null dates = DateTime.MinValue, null texts = null).</summary>
public class PayrollHistoryRow
{
    public int Id { get; set; }
    public string CompanyCode { get; set; } = "";
    public string CompRef { get; set; } = "";
    public int AbsMonth { get; set; }
    public int CalYear { get; set; }
    public int MonthNumber { get; set; }
    public string Month { get; set; } = "";
    public string TimeRef { get; set; } = "";
    public string PayrollStatus { get; set; } = "";
    public string Creator { get; set; } = "";
    public DateTime CreationDate { get; set; }
    public string? Remarks { get; set; }
    public string? ReviewerName { get; set; }
    public DateTime ReviewDate { get; set; }
    public string? RemarksByReviewer { get; set; }
    public string? ApproverName { get; set; }
    public DateTime ApprovedDate { get; set; }
    public string? RemarksByApprover { get; set; }
    public bool Status { get; set; }
}

/// <summary>One line of the "Salary Sheet Summary For Request" table.</summary>
public record CurrencySummary(string Currency, int EmployeeCount, decimal Amount);

public class PayrollRequestRefused(string message, int status) : Exception(message) { public int Status { get; } = status; }

/// <summary>
/// Step 6: the salary workflow of the member pages SalarySheetCreatorReview (creation: request a review), SalarySheetReview (reviewer) and SalarySheetApproverView (approver).
/// The payroll month is a row of TT_PAYROLL_HISTORY (written by the desktop payroll): Create → Requested → Reviewed → Approved (6.1 = the first step). All SPs are the legacy ones
/// (UserManager.GetPayrollHistory / UpdatePayrollHistory, SalarySheetManager.GetAllEmployeeDetailedCurrencyWise, RoleManager.GetRoleWebEventWithCompany).
/// </summary>
public class SalaryWorkflowService
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    /// <summary>A blank line between the paragraphs of a plain-text mail (e-mail uses CR LF).</summary>
    private const string NN = "\r\n\r\n";
    private readonly IConfiguration _config;
    private readonly IdpDbContext _idp;
    private readonly IDesktopDirectory _desktop;
    private readonly IMessageSender _sender;
    private readonly ReportFoundationService _foundation;

    public SalaryWorkflowService(IConfiguration config, IdpDbContext idp, IDesktopDirectory desktop, IMessageSender sender, ReportFoundationService foundation)
    { _config = config; _idp = idp; _desktop = desktop; _sender = sender; _foundation = foundation; }

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    // ---- UserManager.GetPayrollHistory ------------------------------------------------------------------------------------------------------------
    /// <summary>SP SelectPayrollHistory: the first row of (company, month, PayrollStatus, Status) — the legacy always passes CompRef "Salary". Null when none.</summary>
    public async Task<PayrollHistoryRow?> GetHistoryAsync(string domain, string companyCode, int absMonth, string payrollStatus, bool status, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SelectPayrollHistory", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        cmd.Parameters.AddWithValue("@AbsMonth", absMonth);
        cmd.Parameters.AddWithValue("@PayrollStatus", payrollStatus);
        cmd.Parameters.AddWithValue("@Status", status);
        cmd.Parameters.AddWithValue("@CompRef", "Salary");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static PayrollHistoryRow Read(SqlDataReader r)
    {
        string S(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }
        string? N(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? null : r.GetString(o); }
        DateTime D(string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? DateTime.MinValue : r.GetDateTime(o); }
        return new PayrollHistoryRow
        {
            Id = r.GetInt32(r.GetOrdinal("Id")), CompanyCode = S("CompanyCode"), CompRef = S("CompRef"), AbsMonth = r.GetInt32(r.GetOrdinal("AbsMonth")),
            CalYear = r.GetInt32(r.GetOrdinal("CalYear")), MonthNumber = r.GetInt32(r.GetOrdinal("MonthNumber")), Month = S("Month"), TimeRef = S("TimeRef"),
            PayrollStatus = S("PayrollStatus"), Creator = S("Creator"), CreationDate = D("CreationDate"), Remarks = N("Remarks"),
            ReviewerName = N("ReviewerName"), ReviewDate = D("ReviewDate"), RemarksByReviewer = N("RemarksByReviewer"),
            ApproverName = N("ApproverName"), ApprovedDate = D("ApprovedDate"), RemarksByApprover = N("RemarksByApprover"),
            Status = r.GetBoolean(r.GetOrdinal("Status")),
        };
    }

    /// <summary>
    /// UserDB.UpdatePayrollHistory (SP UpdatePayrollHistory) inside the caller's transaction. The SP updates EVERY row of the company and month whose PayrollStatus is not
    /// 'Reprocess'; it is not keyed by Id. A null text / MinValue date is written as NULL (the legacy sent no parameter and the SP default is null).
    /// Zero rows → the legacy DBConcurrencyException.
    /// </summary>
    public static async Task UpdateHistoryAsync(SqlConnection conn, SqlTransaction tx, PayrollHistoryRow h, CancellationToken ct)
    {
        await using var cmd = new SqlCommand("UpdatePayrollHistory", conn, tx) { CommandType = CommandType.StoredProcedure };
        static object Db(string? v) => (object?)v ?? DBNull.Value;
        static object Dt(DateTime v) => v == DateTime.MinValue ? DBNull.Value : v;
        cmd.Parameters.AddWithValue("@CompanyCode", h.CompanyCode);
        cmd.Parameters.AddWithValue("@AbsMonth", h.AbsMonth);
        cmd.Parameters.AddWithValue("@Status", h.Status);
        cmd.Parameters.AddWithValue("@PayrollStatus", h.PayrollStatus);
        cmd.Parameters.AddWithValue("@Remarks", Db(h.Remarks));
        cmd.Parameters.AddWithValue("@ReviewerName", Db(h.ReviewerName));
        cmd.Parameters.AddWithValue("@ReviewDate", Dt(h.ReviewDate));
        cmd.Parameters.AddWithValue("@RemarksByReviewer", Db(h.RemarksByReviewer));
        cmd.Parameters.AddWithValue("@ApproverName", Db(h.ApproverName));
        cmd.Parameters.AddWithValue("@ApprovedDate", Dt(h.ApprovedDate));
        cmd.Parameters.AddWithValue("@RemarksByApprover", Db(h.RemarksByApprover));
        if (await cmd.ExecuteNonQueryAsync(ct) == 0) throw new DBConcurrencyException("Can't update user details as it has been updated by someone else");
    }

    /// <summary>SP SelectAllPayrollHistory: every payroll row of the company, oldest month first (Member/PayrollHistory.aspx). Empty when none.</summary>
    public async Task<List<PayrollHistoryRow>> ListHistoryAsync(string domain, string companyCode, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SelectAllPayrollHistory", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<PayrollHistoryRow>();
        while (await r.ReadAsync(ct)) list.Add(Read(r));
        return list;
    }

    /// <summary>SP SelectSinglePayrollHistory(@Id) (Member/PayrollDetailHistory.aspx): the row of ANY company of the database - the SP, like the legacy page, has no company filter. Null when the id does not exist.</summary>
    public async Task<PayrollHistoryRow?> GetHistoryByIdAsync(string domain, int id, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("SelectSinglePayrollHistory", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@Id", id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    // ---- the summary table of the page ------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// Page_Load: per currency of the period (SalarySheetManager.GetCurrencyList) the number of distinct employees and "salary + deduction" of the SP rows of
    /// proc_sal_sheet_CC_all_emp (deductions are negative in the SP, so this is the net). Only the categories "1. Salary" and "2. Deduction" are added.
    /// </summary>
    public async Task<List<CurrencySummary>> SummaryAsync(string domain, string companyCode, int absStart, int absEnd, CancellationToken ct)
    {
        var list = new List<CurrencySummary>();
        foreach (var currency in await _foundation.CurrenciesAsync(domain, companyCode, absStart, absEnd, ct))
        {
            await using var conn = Open(domain);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("proc_sal_sheet_CC_all_emp", conn) { CommandType = CommandType.StoredProcedure };
            cmd.Parameters.AddWithValue("@companycode", companyCode);
            cmd.Parameters.AddWithValue("@absmonsl", absStart);
            cmd.Parameters.AddWithValue("@absmonsl_2", absEnd);
            cmd.Parameters.AddWithValue("@currency", currency);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            var employees = new HashSet<string>();
            decimal salary = 0, deduction = 0;
            while (await r.ReadAsync(ct))
            {
                var code = r.GetString(r.GetOrdinal("emp_code"));
                employees.Add(code);
                var cat = r.IsDBNull(r.GetOrdinal("cat")) ? "" : r.GetString(r.GetOrdinal("cat"));
                var amt = r.IsDBNull(r.GetOrdinal("amt")) ? 0m : r.GetDecimal(r.GetOrdinal("amt"));
                if (cat == "1. Salary") salary += amt; else if (cat == "2. Deduction") deduction += amt;
            }
            list.Add(new CurrencySummary(currency, employees.Count, salary + deduction));
        }
        return list;
    }

    // ---- who is told ------------------------------------------------------------------------------------------------------------------------------
    /// <summary>
    /// RoleManager.GetRoleWebEventWithCompany (SP SelectRoleWebEventWithCompany of the Membership database): the users of the company profile whose role has CanCreate on the
    /// event (not CanRead). Never null: an empty list when nobody has it.
    /// </summary>
    public async Task<List<string>> UsersWithCreateAsync(int companyProfileId, int webEventId, CancellationToken ct) =>
        await _idp.Database.SqlQueryRaw<string>(
            "SELECT UserName AS Value FROM dbo.UserInRoles WHERE CompanyProfileId = {0} AND RoleId IN (SELECT RoleId FROM dbo.RoleWebEvents WHERE WebEventId = {1} AND CanCreate = 1)",
            companyProfileId, webEventId).ToListAsync(ct);

    /// <summary>The ";"-joined e-mail addresses of those users (UserManager.GetUserInfo(...).Email, a user without an account adds nothing). The last ";" is trimmed.</summary>
    public async Task<string> AddressesAsync(IEnumerable<string> userNames, CancellationToken ct)
    {
        var to = "";
        foreach (var name in userNames)
        {
            var info = await _desktop.GetUserAsync(name, ct);
            if (info is not null) to += info.Email + ";";
        }
        return to.TrimEnd(';');
    }

    // ---- 6.1: SalarySheetCreatorReview.ApplyforReview ---------------------------------------------------------------------------------------------
    /// <summary>
    /// The creator asks for a review of the month of <paramref name="start"/>. The payroll row is found as Create/false, else Reprocess/false (none → 404). The reviewers are the users
    /// whose role has CanCreate on the SalaryReviewer event (25). The row becomes status true / "Requested" with the creator's remarks, the reviewers get the mail, all in one
    /// transaction: when the mail cannot be sent (no reviewer, an empty address, SMTP error) nothing is saved. Returns "Requested".
    /// </summary>
    public async Task<string> RequestReviewAsync(string domain, CompanyInformationModel company, DateTime start, string? remarks, CancellationToken ct)
    {
        var absMonth = start.Year * 100 + start.Month;
        var monthName = start.ToString("MMM", Us);
        var history = await GetHistoryAsync(domain, company.CompanyCode, absMonth, "Create", false, ct)
                      ?? await GetHistoryAsync(domain, company.CompanyCode, absMonth, "Reprocess", false, ct);
        if (history is null) throw new PayrollRequestRefused("No payroll is pending  for approval for this period.", 404);
        if (history.PayrollStatus != "Create" && history.PayrollStatus != "Reprocess") throw new PayrollRequestRefused("", 400);

        // the legacy asked the SP for a list that is never null, so its "no reviewer → straight to the approvers" branch can never run: with nobody it fails at the mail
        var reviewers = await UsersWithCreateAsync(company.CompanyProfileId, WebEventValue.SalaryReviewer, ct);
        var to = await AddressesAsync(reviewers, ct);
        remarks = string.IsNullOrEmpty(remarks) ? "Payroll review is requested on " + DateTime.Now.ToString(Us) : remarks;

        history.PayrollStatus = "Requested";
        history.Status = true;
        history.Remarks = remarks;

        var safe = WebUtility.HtmlEncode(remarks);        // the legacy put the text into the HTML mail as typed (HTML injection into the mail)
        var html = "Dear Concern , <br/>Payroll for the month " + monthName + " , " + start.Year + " of " + company.CompanyName + " has been processed. You are requested to review the salary report for this period. <br/> <br/>Requestor Comments: " + safe;
        var plain = "Dear Concern ,\r\n\r\nPayroll for the month " + monthName + " , " + start.Year + " of " + company.CompanyName + " has been processed. You are requested to review the salary report for this period.\r\n\r\nRequestor Comments: " + remarks;

        await UpdateAndMailAsync(domain, history, to, "Payroll review request.", html, plain, ct);
        return "Requested";
    }

    /// <summary>The legacy TransactionScope: UpdatePayrollHistory and the mail together; when the mail (or the update) fails nothing is saved and the error goes on.</summary>
    private Task UpdateAndMailAsync(string domain, PayrollHistoryRow history, string to, string subject, string html, string plain, CancellationToken ct) =>
        UpdateAndMailAsync(domain, history, [(to, subject, html, plain)], ct);

    private async Task UpdateAndMailAsync(string domain, PayrollHistoryRow history, IReadOnlyList<(string To, string Subject, string Html, string Plain)> mails, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var tx = (SqlTransaction)await conn.BeginTransactionAsync(ct);
        try
        {
            await UpdateHistoryAsync(conn, tx, history, ct);
            foreach (var m in mails) await _sender.SendHtmlEmailAsync(m.To, m.Subject, m.Html, m.Plain, ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    // ---- 6.2: SalarySheetReview.ApplyforApproval --------------------------------------------------------------------------------------------------
    /// <summary>
    /// The reviewer's decision on the month of <paramref name="start"/> (row = Requested / status true; none → 404 with the page's text, which has ONE space where the creator's has two).
    /// <b>Approve</b> (reprocess = false): the row becomes "Reviewed" (status stays true) and the approvers — users whose role has CanCreate on the SalaryApprover event (26) — get the mail.
    /// <b>Reject</b> (reprocess = true): the row becomes "Reprocess" / status false and the creators — CanCreate on SalaryCreation (24) — get the mail.
    /// Both write RemarksByReviewer, ReviewDate = now and ReviewerName = the user, in one transaction with the mail. Returns the new payroll status.
    /// </summary>
    public async Task<string> ReviewAsync(string domain, CompanyInformationModel company, string userName, DateTime start, string? remarks, bool reprocess, CancellationToken ct)
    {
        var absMonth = start.Year * 100 + start.Month;
        var monthName = start.ToString("MMM", Us);
        var history = await GetHistoryAsync(domain, company.CompanyCode, absMonth, "Requested", true, ct)
                      ?? throw new PayrollRequestRefused("No payroll is pending for approval within this period.", 404);

        string to = "", subject = "", html = "", plain = "";
        var comment = remarks ?? "";
        if (reprocess)
        {
            to = await AddressesAsync(await UsersWithCreateAsync(company.CompanyProfileId, WebEventValue.SalaryCreation, ct), ct);
            if (comment == "") comment = "Payroll reprocess is requested on " + DateTime.Now.ToString(Us);
            subject = "Payroll reprocess request.";
            var head = "Dear Concern, <br/>Payroll for the month <b>" + monthName + "," + start.Year + "</b> of " + company.CompanyName + " has not been accepted . You are requested to reprocess the payroll for this period. <br/> <br/>Reviewer Comments: ";
            html = head + WebUtility.HtmlEncode(comment);
            plain = "Dear Concern,\r\n\r\nPayroll for the month " + monthName + "," + start.Year + " of " + company.CompanyName + " has not been accepted . You are requested to reprocess the payroll for this period.\r\n\r\nReviewer Comments: " + comment;
            history.Status = false;
            history.PayrollStatus = "Reprocess";
        }
        if (history.PayrollStatus == "Requested" && !reprocess)
        {
            to = await AddressesAsync(await UsersWithCreateAsync(company.CompanyProfileId, WebEventValue.SalaryApprover, ct), ct);
            if (comment == "") comment = "Payroll approval is requested on " + DateTime.Now.ToString(Us);
            subject = "Payroll approval request.";
            var head = "Dear Concern , <br/>Payroll for the month " + monthName + " , " + start.Year + " of " + company.CompanyName + " has been processed. You are requested to approve the salary report for this period.<br/> <br/>Reviewer Comments: ";
            html = head + WebUtility.HtmlEncode(comment);
            plain = "Dear Concern ,\r\n\r\nPayroll for the month " + monthName + " , " + start.Year + " of " + company.CompanyName + " has been processed. You are requested to approve the salary report for this period.\r\n\r\nReviewer Comments: " + comment;
            history.PayrollStatus = "Reviewed";
        }
        history.RemarksByReviewer = comment;
        history.ReviewDate = DateTime.Now;
        history.ReviewerName = userName;

        await UpdateAndMailAsync(domain, history, to, subject, html, plain, ct);
        return history.PayrollStatus;
    }

    // ---- 6.3: SalarySheetApproverView.Approval -----------------------------------------------------------------------------------------------------
    /// <summary>
    /// The approver decision on the month of <paramref name="start"/> (row = Reviewed / status true; none: 404 "No payroll is pending to send for approval.").
    /// <b>Approve</b>: the row becomes "Approved" (status stays true), default text "Payroll has been approved on &lt;now&gt;"; the creators (CanCreate on event 24) get "Payroll Approved"
    /// and the reviewers (CanCreate on event 25) "Payroll Approved.".
    /// <b>Reject</b>: "Reprocess" with status false, default text "Payroll reprocess is requested on &lt;now&gt;"; the creators and the reviewers both get "Payroll reprocess request.".
    /// Writes RemarksByApprover, ApproverName and ApprovedDate = now. The mail to the creators is always sent (nobody / an empty address: it fails and nothing is saved); the mail to the
    /// reviewers only when there is an address, so a missing reviewer does not stop the decision. Everything in one transaction. Returns the new payroll status.
    /// </summary>
    public async Task<string> ApprovalAsync(string domain, CompanyInformationModel company, string userName, DateTime start, string? remarks, bool reprocess, CancellationToken ct)
    {
        var monthName = start.ToString("MMM", Us);
        var history = await GetHistoryAsync(domain, company.CompanyCode, start.Year * 100 + start.Month, "Reviewed", true, ct)
                      ?? throw new PayrollRequestRefused("No payroll is pending to send for approval.", 404);

        var comment = remarks ?? "";
        string toCreator = "", subCreator = "", htmlCreator = "", plainCreator = "", toReviewer = "", subReviewer = "", htmlReviewer = "", plainReviewer = "";
        async Task<string> Creators() => await AddressesAsync(await UsersWithCreateAsync(company.CompanyProfileId, WebEventValue.SalaryCreation, ct), ct);
        async Task<string> Reviewers() => await AddressesAsync(await UsersWithCreateAsync(company.CompanyProfileId, WebEventValue.SalaryReviewer, ct), ct);
        string name = company.CompanyName, year = start.Year.ToString(Us);

        if (reprocess)
        {
            if (comment == "") comment = "Payroll reprocess is requested on " + DateTime.Now.ToString(Us);
            var safe = WebUtility.HtmlEncode(comment);
            toCreator = await Creators();
            subCreator = "Payroll reprocess request.";
            htmlCreator = "Dear Concern, <br/>Payroll for the month " + monthName + "," + year + " of " + name + " has not been accepted . You are requested to reprocess the payroll for this period. <br/> <br/> Approver Comments: " + safe;
            plainCreator = "Dear Concern," + NN + "Payroll for the month " + monthName + "," + year + " of " + name + " has not been accepted . You are requested to reprocess the payroll for this period." + NN + "Approver Comments: " + comment;
            history.Status = false;
            history.PayrollStatus = "Reprocess";
            toReviewer = await Reviewers();
            subReviewer = "Payroll reprocess request.";
            htmlReviewer = "Dear Concern , <br/>Payroll for the month " + monthName + "," + year + " of " + name + " has not been accepted . You are requested to reprocess the payroll for this period. <br/> <br/> Approver Comments: " + safe;
            plainReviewer = "Dear Concern ," + NN + "Payroll for the month " + monthName + "," + year + " of " + name + " has not been accepted . You are requested to reprocess the payroll for this period." + NN + "Approver Comments: " + comment;
        }
        if (history.PayrollStatus == "Reviewed" && !reprocess)
        {
            if (comment == "") comment = "Payroll has been approved on " + DateTime.Now.ToString(Us);
            var safe = WebUtility.HtmlEncode(comment);
            toCreator = await Creators();
            subCreator = "Payroll Approved";
            htmlCreator = "Dear Concern, <br/>Payroll for the month " + monthName + " , " + year + " of " + name + " has been approved.<br/><br/>Approver Comments:" + safe;
            plainCreator = "Dear Concern," + NN + "Payroll for the month " + monthName + " , " + year + " of " + name + " has been approved." + NN + "Approver Comments:" + comment;
            history.PayrollStatus = "Approved";
            toReviewer = await Reviewers();
            subReviewer = "Payroll Approved.";
            htmlReviewer = "Dear Concern, <br/>Payroll for the month " + monthName + " , " + year + " of " + name + " has been approved. <br/> <br/> Approver Comments: " + safe;
            plainReviewer = "Dear Concern," + NN + "Payroll for the month " + monthName + " , " + year + " of " + name + " has been approved." + NN + "Approver Comments: " + comment;
        }
        history.RemarksByApprover = comment;
        history.ApproverName = userName;
        history.ApprovedDate = DateTime.Now;

        var mails = new List<(string, string, string, string)> { (toCreator, subCreator, htmlCreator, plainCreator) };
        if (subReviewer != "" && htmlReviewer != "" && toReviewer != "") mails.Add((toReviewer, subReviewer, htmlReviewer, plainReviewer));
        await UpdateAndMailAsync(domain, history, mails, ct);
        return history.PayrollStatus;
    }
}
