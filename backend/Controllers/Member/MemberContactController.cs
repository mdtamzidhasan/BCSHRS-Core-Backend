using System.Security.Claims;
using BCSHRS.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BCSHRS.Controllers.Member;

/// <summary>Step 10: Member/contact.aspx (Contact Us on the member dashboard). Members only; the legacy page needed a verified member session and had no menu or event check.</summary>
[ApiController]
[Route("api/member/contact")]
[Authorize]
public class MemberContactController : ControllerBase, IActionFilter
{
    private readonly MemberContactService _contact;
    public MemberContactController(MemberContactService contact) => _contact = contact;

    [NonAction]
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (User.FindFirstValue("userType") != TokenService.Member) context.Result = new ForbidResult();
    }
    [NonAction]
    public void OnActionExecuted(ActionExecutedContext context) { }

    public record SendBody(string? Message);

    /// <summary>EmployeeCommentPost: 200 { message: "Your comment has been successfuly sent." } or the status and { message } of <see cref="MemberContactService.SendAsync"/>.</summary>
    [HttpPost]
    public async Task<IActionResult> Send([FromBody] SendBody body, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue("sub"), out var userId)) return Forbid();
        var result = await _contact.SendAsync(userId, User.FindFirstValue("employeeId") ?? "", User.FindFirstValue("companyCode") ?? "", body.Message, ct);
        // L8: the comment itself is never logged; the mail is also an EmailSend row
        HttpContext.Audit(new ActivityEvent(ActivityCategory.Message, "ContactUs", ActivityLog.OutcomeOf(result.Status), TargetType: "Contact",
            Details: $"status={result.Status}; length={(body.Message ?? "").Length}" + (result.Status >= 400 ? "; message=" + result.Message : "")));
        return StatusCode(result.Status, new { message = result.Message });
    }
}
