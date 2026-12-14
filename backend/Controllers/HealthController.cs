using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace BCSHRS.Controllers;

/// <summary>Database connectivity check for BCSHRS_idp (plain ADO.NET, read-only). Returns the database name and a count only.</summary>
[ApiController]
[Route("api/[controller]")]
public class HealthController : ControllerBase
{
    private readonly IConfiguration _config;

    public HealthController(IConfiguration config) => _config = config;

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var cs = _config.GetConnectionString("Idp");
        if (string.IsNullOrEmpty(cs))
            return StatusCode(500, new { status = "ConnectionStrings:Idp is not configured" });

        try
        {
            await using var conn = new SqlConnection(cs);
            await conn.OpenAsync(ct);
            await using var cmd = new SqlCommand("SELECT DB_NAME(), (SELECT COUNT(*) FROM dbo.AspNetUsers)", conn);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            return Ok(new { status = "Healthy", database = r.GetString(0), users = r.GetInt32(1) });
        }
        catch (SqlException ex)
        {
            return StatusCode(503, new { status = "Unhealthy", error = ex.Message });
        }
    }
}
