using System.Security.Claims;
using FleetControl.Contracts.Identity;
using Microsoft.AspNetCore.Http;

namespace FleetControl.Modules.Identity.Infrastructure;

/// <summary>
/// İsteği yapan kullanıcı, isteğin kimlik bilgisinden (claims) okunur. Faz 4'te JWT doğrulaması
/// eklenince claims dolar; o zamana kadar istekler anonimdir ve <see cref="ICurrentUser.Email"/> boştur.
/// </summary>
internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public string? UserId => Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Principal?.FindFirstValue("sub");

    public string? Email => Principal?.FindFirstValue(ClaimTypes.Email) ?? Principal?.FindFirstValue("email");

    public string? Role => Principal?.FindFirstValue(ClaimTypes.Role) ?? Principal?.FindFirstValue("role");
}
