using System.Security.Claims;
using FleetControl.Contracts.Identity;
using Microsoft.AspNetCore.Http;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary>
/// İsteği yapan kullanıcı, doğrulanmış JWT'nin claim'lerinden okunur (<c>sub</c>, <c>email</c>, <c>role</c>).
/// İstek dışı bağlamda (MQTT işleyicisi, arka plan servisi) kullanıcı yoktur ve değerler boştur.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public string? UserId => Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Principal?.FindFirstValue("sub");

    public string? Email => Principal?.FindFirstValue(ClaimTypes.Email) ?? Principal?.FindFirstValue("email");

    public string? Role => Principal?.FindFirstValue(ClaimTypes.Role) ?? Principal?.FindFirstValue("role");
}
