using global::MonRAG.Ingestion.Services;
using global::MonRAG.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace MonRAG.Ingestion.Controllers
{
    

    [ApiController]
    [Route("api/[controller]")]
    public class IngestionController : ControllerBase
    {
        private readonly IngestionService _ingestionService;

        public IngestionController(IngestionService ingestionService)
        {
            _ingestionService = ingestionService;
        }

        [HttpPost("upload")]
        public async Task<IActionResult> Upload([FromBody] IngestionRequest request)
        {
            var result = await _ingestionService.ProcessDocumentAsync(request);
            if (result) return Ok(new { message = "Document indexé avec succès" });
            return BadRequest("Erreur lors de l'indexation");
        }
    }
}
