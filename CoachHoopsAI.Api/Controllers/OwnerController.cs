using System.Security.Claims;
using CoachHoopsAI.Api.Authorization;
using CoachHoopsAI.Api.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace CoachHoopsAI.Api.Controllers
{
    // Who the presented owner key belongs to. Lets a back-office client check a key before
    // showing owner pages: 200 with the owner's configured name, or 401.
    [ApiController]
    [Route("api/owner")]
    [Authorize(Policy = OwnerAccess.Policy)]
    public class OwnerController : ControllerBase
    {
        [HttpGet("me")]
        public ActionResult<OwnerResponse> Me() =>
            Ok(new OwnerResponse { Name = User.FindFirstValue(ClaimTypes.Name) ?? "" });
    }
}
