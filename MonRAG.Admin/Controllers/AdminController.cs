using Microsoft.AspNetCore.Mvc;
using MonRAG.Admin.Services;

namespace MonRAG.Admin.Controllers
{

    [ApiController]
    [Route("api/[controller]")]
    public class AdminController : ControllerBase
    {
        private readonly AdminService _adminService;

        public AdminController(AdminService adminService)
        {
            _adminService = adminService;
        }

        [HttpGet("status")]
        public async Task<IActionResult> GetStatus()
        {
            var status = await _adminService.CheckIntelServicesAsync();
            return Ok(status);
        }
    }
}
