using System.Data;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Services.PFManager;

/// <summary>One row of the preview grid (the legacy ItemObj): the employee code and amount of the sheet, the name / designation when the employee exists, and "YES" / "NO" (Valid?).</summary>
public record PfUploadRow(string Code, string Name, string Designation, decimal Amount, string Valid);

/// <summary>
/// Step 9.2: PFReport/UploadPFBalanceUI.aspx (menus "Upload PF Data" 50 and "PF Balance Upload" 52). Legacy: the page reads the Excel file through OLEDB ("ReadStart" = the preview grid) and "Save" writes
/// the values with PFManager.UploadPFBalance -> PFDB.inserUpdatePFBalance.
/// </summary>
public class PfBalanceUploadService
{
    /// <summary>The "Item Name" list: the decimal properties of the legacy PFBalance class sorted by name - also the names of the PF_BALANCE columns they are written to.</summary>
    public static readonly string[] Items = ["CompanyPrincipal", "CompanyProfit", "EmployeePrincipal", "EmployeeProfit"];

    public const long MaxFileBytes = 10 * 1024 * 1024;
    private const string ColumnSuffix = " for emp. code or value column";

    private readonly IConfiguration _config;
    static PfBalanceUploadService() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);       // the old .xls format needs the Windows code pages
    public PfBalanceUploadService(IConfiguration config) => _config = config;

    private SqlConnection Open(string domain)
    {
        var cs = _config.GetConnectionString(domain);
        if (string.IsNullOrEmpty(cs)) throw new InvalidOperationException($"No connection string named '{domain}' for the company database.");
        return new SqlConnection(cs);
    }

    /// <summary>The "PFYear" list: GetPfYearList = SP GetPFYears, the company's PF years, greatest first.</summary>
    public async Task<List<string>> PfYearsAsync(string domain, string company, CancellationToken ct)
    {
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        await using var cmd = new SqlCommand("GetPFYears", conn) { CommandType = CommandType.StoredProcedure };
        cmd.Parameters.AddWithValue("@companyCode", company);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var list = new List<string>();
        while (await r.ReadAsync(ct)) list.Add(r.GetString(r.GetOrdinal("PFYear")));
        return list;
    }

    /// <summary>A cell as the legacy OLEDB reader's GetValue(..).ToString(): a whole number without a decimal point, any other number in its shortest form, empty = "".</summary>
    public static string CellText(object? v) => v switch
    {
        null or DBNull => "",
        double d when d == Math.Floor(d) && Math.Abs(d) < 1e15 => ((long)d).ToString(CultureInfo.InvariantCulture),
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("G", CultureInfo.InvariantCulture),
        bool b => b ? "True" : "False",
        _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>
    /// "ReadStart". Like the legacy: only .xlsx / .xls files are read (the .csv branch read the file and showed nothing, every other extension nothing); an .xlsx is read from its first row on (OLEDB HDR=NO) but
    /// an .xls skips its first row as a header (HDR=Yes). The worksheet is found by name (a missing one answers the Jet text of the legacy). The two column numbers are 1-based; a text that is not a number, or a
    /// column the sheet does not have, answers the legacy alert text ("... for emp. code or value column"). A cell that is not a number is an amount of 0. The employee must be an employee of the company: found =
    /// name and designation and "YES", else "NO" (the amount stays). Returns the rows, or the alert text.
    /// </summary>
    public async Task<(List<PfUploadRow> Rows, string? Message)> ReadAsync(string domain, string company, Stream file, string fileName, string worksheet, string empColText, string valueColText, CancellationToken ct)
    {
        var rows = new List<PfUploadRow>();
        var extension = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        if (extension is not (".xlsx" or ".xls")) return (rows, string.IsNullOrEmpty(fileName) ? "Select a excel file to read." : null);

        DataTable? table;
        try
        {
            using var reader = ExcelReaderFactory.CreateReader(file);
            var set = reader.AsDataSet(new ExcelDataSetConfiguration { UseColumnDataType = false, ConfigureDataTable = _ => new ExcelDataTableConfiguration { UseHeaderRow = false } });
            table = set.Tables.Cast<DataTable>().FirstOrDefault(t => string.Equals(t.TableName, worksheet, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception) { return (rows, "The file could not be read as an Excel workbook. Please choose an .xls or .xlsx file."); }
        if (table is null) return (rows, Clean($"The Microsoft Office Access database engine could not find the object '{worksheet}$'. Make sure the object exists and that you spell its name and the path name correctly."));

        int empCol, valueCol;
        try { empCol = int.Parse(empColText ?? "", CultureInfo.CurrentCulture) - 1; valueCol = int.Parse(valueColText ?? "", CultureInfo.CurrentCulture) - 1; }
        // the texts of the .NET Framework the legacy ran on (this runtime words them differently)
        catch (FormatException) { return (rows, "Input string was not in a correct format." + ColumnSuffix); }
        catch (OverflowException) { return (rows, "Value was either too large or too small for an Int32." + ColumnSuffix); }

        var lookup = new Dictionary<string, (string Name, string Designation)?>();
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        for (var i = extension == ".xls" ? 1 : 0; i < table.Rows.Count; i++)
        {
            if (empCol < 0 || empCol >= table.Columns.Count || valueCol < 0 || valueCol >= table.Columns.Count) return (rows, Clean("Index was outside the bounds of the array.") + ColumnSuffix);
            var code = CellText(table.Rows[i][empCol]);
            var amount = decimal.TryParse(CellText(table.Rows[i][valueCol]), NumberStyles.Number, CultureInfo.InvariantCulture, out var a) ? a : 0m;
            if (!lookup.TryGetValue(code, out var found))
            {
                await using var cmd = new SqlCommand("Select ename, desig from tt_emp where code=@code and company_code=@company", conn);
                cmd.Parameters.AddWithValue("@code", code);
                cmd.Parameters.AddWithValue("@company", company);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                found = await r.ReadAsync(ct) ? (r.IsDBNull(0) ? "" : r.GetString(0), r.IsDBNull(1) ? "" : r.GetString(1)) : null;
                lookup[code] = found;
            }
            rows.Add(found is { } f ? new PfUploadRow(code, f.Name, f.Designation, amount, "YES") : new PfUploadRow(code, "", "", amount, "NO"));
        }
        return (rows, null);
    }

    /// <summary>The legacy alert text: quotes removed (they would break the script of the alert) and line breaks removed.</summary>
    public static string Clean(string message) => Regex.Replace(message.Replace("'", ""), @"\r\n?|\n", "");

    /// <summary>
    /// "Save": for every row of the preview whose employee exists in the company, set the chosen PF_BALANCE column of (company, employee, PF year): an UPDATE when a row exists, else an INSERT of a new row with
    /// that column only (inserUpdatePFBalance). Every row is its own statement: one that fails does not stop the others, its message (quotes and line breaks removed) is returned. The legacy built the SQL by
    /// string concatenation with the item and the value of the browser; here the item must be one of <see cref="Items"/> and the value is a decimal parameter. The employee is looked up again (the "Valid?" the
    /// browser sent is not trusted). Returns how many rows were written and the failures.
    /// </summary>
    public async Task<(int Saved, List<string> Errors)> SaveAsync(string domain, string company, string item, string pfYear, IEnumerable<(string Code, decimal Amount)> rows, CancellationToken ct)
    {
        if (!Items.Contains(item)) throw new ArgumentException("Unknown item.", nameof(item));
        var saved = 0;
        var errors = new List<string>();
        await using var conn = Open(domain);
        await conn.OpenAsync(ct);
        foreach (var (code, amount) in rows)
        {
            try
            {
                await using (var who = new SqlCommand("Select count(*) from tt_emp where code=@code and company_code=@company", conn))
                {
                    who.Parameters.AddWithValue("@code", code);
                    who.Parameters.AddWithValue("@company", company);
                    if ((int)(await who.ExecuteScalarAsync(ct))! == 0) continue;                      // "NO": not saved
                }
                int existing;
                await using (var exists = new SqlCommand("SELECT count(Id) FROM PF_BALANCE WHERE EmployeeCode=@code AND CompanyCode=@company and PFYear=@year", conn))
                {
                    exists.Parameters.AddWithValue("@code", code);
                    exists.Parameters.AddWithValue("@company", company);
                    exists.Parameters.AddWithValue("@year", pfYear);
                    existing = (int)(await exists.ExecuteScalarAsync(ct))!;
                }
                var sql = existing > 0
                    ? $"UPDATE [PF_BALANCE] SET {item} = @value WHERE EmployeeCode=@code AND CompanyCode=@company and PFYear=@year"
                    : $"INSERT INTO [PF_BALANCE] ([CompanyCode], [PFYear], [EmployeeCode],{item}) VALUES (@company, @year, @code, @value)";
                await using var write = new SqlCommand(sql, conn);
                write.Parameters.AddWithValue("@code", code);
                write.Parameters.AddWithValue("@company", company);
                write.Parameters.AddWithValue("@year", pfYear);
                write.Parameters.AddWithValue("@value", amount);
                await write.ExecuteNonQueryAsync(ct);
                saved++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add(Clean(ex.Message)); }
        }
        return (saved, errors);
    }
}
