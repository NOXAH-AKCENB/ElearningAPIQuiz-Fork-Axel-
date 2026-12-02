using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;

namespace ElearningAPI.Helpers
{
    public static class ClaimsHelper
    {
        /// <summary>
        /// Lit l'identifiant de l'utilisateur dans le jeton. Le gestionnaire JWT
        /// d'ASP.NET renomme "sub" en ClaimTypes.NameIdentifier : on lit les deux.
        /// </summary>
        public static Guid? GetUserId(this ClaimsPrincipal principal)
        {
            var value = principal.FindFirstValue(ClaimTypes.NameIdentifier)
                        ?? principal.FindFirstValue(JwtRegisteredClaimNames.Sub);

            return Guid.TryParse(value, out var id) ? id : null;
        }
    }
}
