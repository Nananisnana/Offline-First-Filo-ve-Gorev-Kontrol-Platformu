using FleetControl.Contracts.Identity;
using FleetControl.Modules.Identity.Application;
using FleetControl.SharedKernel.Hosting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FleetControl.Modules.Identity.Controllers;

/// <summary>MVC Controller: giriş (herkes) ve oturumdaki kullanıcı (giriş yapmış herkes).</summary>
[ApiController]
[Route("api")]
public sealed class AuthController(IAuthService auth, ICurrentUser user) : ControllerBase
{
    [HttpPost("auth/login")]
    [AllowAnonymous]
    [AllowOnCloud]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrEmpty(request.Password))
            return Problem(statusCode: 400, title: "E-posta ve parola gerekli");

        return await auth.LoginAsync(request.Email, request.Password, ct) is { } response
            ? Ok(response)
            : Problem(statusCode: 401, title: "E-posta ya da parola hatalı");
    }

    [HttpGet("me")]
    public MeDto Me() => new(user.UserId, user.Email, user.Role);
}
