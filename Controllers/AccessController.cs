using ElearningAPI.Services;
using Microsoft.AspNetCore.Mvc;

namespace ElearningAPI.Controllers
{
    /// <summary>PHASE 2 : droits d'accès et compteurs du visiteur courant.</summary>
    [ApiController]
    [Route("api/[controller]")]
    public class AccessController : ControllerBase
    {
        private readonly AccessService _access;

        public AccessController(AccessService access) => _access = access;

        // GET /api/Access/me
        [HttpGet("me")]
        public async Task<IActionResult> Me()
        {
            var viewer = await _access.GetViewerAsync(HttpContext);
            return Ok(await _access.SummaryAsync(viewer));
        }
    }
}
