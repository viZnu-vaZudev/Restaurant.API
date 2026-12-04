using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Restaurant.Modules.Saas.Application;

namespace Restaurant.Api.Saas;

[Route("api/v1/saas/signup")]
[EnableRateLimiting("identity")]
public sealed class SaasSignupController(SaasRegistrationService registration) : SaasController
{
    [HttpPost]
    public async Task<IActionResult> Signup(SignupInput input, CancellationToken cancellation)
    {
        await registration.Signup(input, cancellation);
        return NoContent();
    }

    [HttpPost("verify")]
    public async Task<IActionResult> Verify(SignupVerifyInput input, CancellationToken cancellation)
    {
        await registration.Verify(User, input, cancellation);
        return NoContent();
    }
}
