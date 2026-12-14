using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace BCSHRS.Services.SMSManager;

/// <summary>The Robi SMS gateway of the legacy Instant Message page. Credentials: user-secrets / environment only (RobiSms:Username, RobiSms:Password, RobiSms:From) - the legacy hard-coded them in the page.</summary>
public class RobiSmsOptions
{
    public string Url { get; set; } = "https://bmpws.robi.com.bd/ApacheGearWS/SendTextMessage";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    /// <summary>The legacy waited 5 seconds after every message (Thread.Sleep(5000)).</summary>
    public int DelaySeconds { get; set; } = 5;
}

/// <summary>Sends ONE text message through the Robi gateway; throws when it cannot (the message of the exception is what the page shows).</summary>
public interface IRobiSmsSender
{
    Task SendAsync(string to, string message, CancellationToken ct = default);
}

/// <summary>Development only (Otp:UseLogSender = true): logs the message instead of sending it.</summary>
public class LogRobiSmsSender : IRobiSmsSender
{
    private readonly ILogger<LogRobiSmsSender> _log;
    public LogRobiSmsSender(ILogger<LogRobiSmsSender> log) => _log = log;
    public Task SendAsync(string to, string message, CancellationToken ct = default)
    { _log.LogWarning("[DEV robi sms] to={To} text={Text}", to, message); return Task.CompletedTask; }
}

/// <summary>
/// InstantMessage.aspx.cs: one HTTP GET per message to .../SendTextMessage?Username=&amp;Password=&amp;From=&amp;To=&amp;Message=, the answer body ignored; a failed request (error status, network problem) is an exception. The legacy
/// built the URL by string concatenation (the text could add parameters); here every value is URL-encoded.
/// </summary>
public class RobiSmsSender : IRobiSmsSender
{
    private readonly RobiSmsOptions _options;
    private readonly IHttpClientFactory _http;
    public RobiSmsSender(IOptions<RobiSmsOptions> options, IHttpClientFactory http) { _options = options.Value; _http = http; }

    public async Task SendAsync(string to, string message, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_options.Username) || string.IsNullOrEmpty(_options.Password) || string.IsNullOrEmpty(_options.From))
            throw new InvalidOperationException("The SMS gateway is not configured (RobiSms:Username, RobiSms:Password, RobiSms:From).");
        var url = $"{_options.Url}?Username={Uri.EscapeDataString(_options.Username)}&Password={Uri.EscapeDataString(_options.Password)}&From={Uri.EscapeDataString(_options.From)}&To={Uri.EscapeDataString(to)}&Message={Uri.EscapeDataString(message)}";
        using var client = _http.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(30);
        using var response = await client.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
    }
}

public record MessageEmployee(string Code, string Name, string Designation, string Department, string Mobile);

/// <summary>
/// Step 8.5: Member/InstantMessage.aspx (menu Instant Message, 41): choose employees (all / a department / a cost centre), write a text, send it by SMS to every chosen employee.
/// The list is Employer.aspx GetEmployeeList (SP User_SelectEmployeeList, with the mobile column); the send is InstantMessage.aspx/CreateMessage.
/// </summary>
public class InstantMessageService
{
    /// <summary>The mobile number pattern of CreateMessage.</summary>
    private static readonly Regex MobilePattern = new(@"^(?:\+88|01)?(?:\d{11}|\d{13})$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private readonly IConfiguration _config;
    private readonly IRobiSmsSender _sender;
    private readonly RobiSmsOptions _options;
    public InstantMessageService(IConfiguration config, IRobiSmsSender sender, IOptions<RobiSmsOptions> options) { _config = config; _sender = sender; _options = options.Value; }

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    private static string S(SqlDataReader r, string c) { var o = r.GetOrdinal(c); return r.IsDBNull(o) ? "" : r.GetString(o); }

    /// <summary>GetEmployeeList: the first 1000 employees by code; scope 3 = department name, 4 = cost centre code, anything else = all. Null when there is no row (the legacy answered null).</summary>
    public async Task<List<MessageEmployee>?> EmployeesAsync(string domain, string companyCode, int type, string? value, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("User_SelectEmployeeList", conn) { CommandType = System.Data.CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@WhereClause", AdminHomeReportService.Where(type, value, "dept", "costcenter_code", null));
        cmd.Parameters.AddWithValue("@SortExpression", "code asc");
        cmd.Parameters.AddWithValue("@RowIndex", 0);
        cmd.Parameters.AddWithValue("@NoOfRows", 1000);
        cmd.Parameters.AddWithValue("@CompanyCode", companyCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<MessageEmployee>();
        while (await r.ReadAsync(ct)) list.Add(new MessageEmployee(S(r, "code"), S(r, "ename"), S(r, "desig"), S(r, "dept"), S(r, "mobile")));
        return list.Count == 0 ? null : list;
    }

    /// <summary>The name and mobile number of the given employees of the company (the legacy page posted them back from the browser; the server now looks them up). Order = the order of <paramref name="codes"/>.</summary>
    public async Task<List<MessageEmployee>> LookupAsync(string domain, string companyCode, IEnumerable<string> codes, CancellationToken ct)
    {
        var wanted = codes.Where(c => !string.IsNullOrEmpty(c)).Distinct().ToList();
        var found = new Dictionary<string, MessageEmployee>();
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        foreach (var chunk in wanted.Chunk(1000))
        {
            await using var cmd = new SqlCommand($"SELECT code, ename, desig, dept, mobile FROM TT_EMP WHERE company_code = @company AND code IN ({string.Join(",", chunk.Select((_, i) => "@c" + i))})", conn);
            cmd.Parameters.AddWithValue("@company", companyCode);
            for (var i = 0; i < chunk.Length; i++) cmd.Parameters.AddWithValue("@c" + i, chunk[i]);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) found[S(r, "code")] = new MessageEmployee(S(r, "code"), S(r, "ename"), S(r, "desig"), S(r, "dept"), S(r, "mobile"));
        }
        return wanted.Where(found.ContainsKey).Select(c => found[c]).ToList();
    }

    /// <summary>
    /// CreateMessage: for every employee whose mobile number matches the pattern, in order, one message "Hello {name}, \n{text}", then a pause (RobiSms:DelaySeconds, 5 as the legacy). An employee without a valid
    /// number is skipped without a word. The first failure stops the loop (the ones before it were sent) and its message is the answer; otherwise "Message has been sent successfully.".
    /// </summary>
    public async Task<(bool Ok, string Message, int Sent, int Skipped)> SendAsync(IEnumerable<MessageEmployee> employees, string text, CancellationToken ct)
    {
        int sent = 0, skipped = 0;
        try
        {
            foreach (var e in employees)
            {
                if (!IsMobile(e.Mobile)) { skipped++; continue; }
                await _sender.SendAsync(e.Mobile, $"Hello {e.Name}, \n{text}", ct);
                sent++;
                if (_options.DelaySeconds > 0) await Task.Delay(TimeSpan.FromSeconds(_options.DelaySeconds), ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, ex.Message, sent, skipped);
        }
        return (true, "Message has been sent successfully.", sent, skipped);
    }

    public static bool IsMobile(string? mobile)
    {
        try { return !string.IsNullOrEmpty(mobile) && MobilePattern.IsMatch(mobile); }
        catch (RegexMatchTimeoutException) { return false; }
    }
}
