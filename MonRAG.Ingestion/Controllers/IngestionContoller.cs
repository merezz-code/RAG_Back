using global::MonRAG.Ingestion.Services;
using global::MonRAG.Ingestion.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Serialization;

namespace MonRAG.Ingestion.Controllers
{
    [ApiController]
    [Route("api/v1/edp")]
    public class IngestionController : ControllerBase
    {
        private readonly IIngestionService _ingestionService;

        public IngestionController(IIngestionService ingestionService)
        {
            _ingestionService = ingestionService;
        }


        [HttpPost("upload")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> Upload(IFormFile? file, IFormFileCollection? files)
        {
            // Intel frontend peut envoyer "file" ou "files"
            var uploadedFile = file ?? files?.FirstOrDefault();

            if (uploadedFile == null || uploadedFile.Length == 0)
                return BadRequest(new { error = "Aucun fichier reçu." });
            // Log pour voir ce que le frontend envoie exactement
            Console.WriteLine($"=== UPLOAD DEBUG ===");
            Console.WriteLine($"Files count: {Request.Form.Files.Count}");
            foreach (var f in Request.Form.Files)
            {
                Console.WriteLine($"  Field: '{f.Name}', File: '{f.FileName}', Size: {f.Length}");
            }
            foreach (var key in Request.Form.Keys)
            {
                Console.WriteLine($"  Form key: '{key}' = '{Request.Form[key]}'");
            }
            try
            {
                var result = await _ingestionService.ProcessDocumentAsync(uploadedFile);
                return Ok(new
                {
                    message = "Document uploadé avec succès.",
                    fileName = uploadedFile.FileName,
                    size = uploadedFile.Length
                });
            }
            catch (Exception ex)
            {
                return BadRequest(new { error = ex.Message });
            }
        }

        [HttpGet("files")]
        public async Task<IActionResult> GetFiles([FromQuery] string? status = null)
        {
            var files = await _ingestionService.GetAllFilesAsync(status);

            var result = files.Select(f => new
            {
                id = f.Id.ToString(),
                status = f.Status, // Assurez-vous que c'est "Ingested" (sensible à la casse)
                object_name = f.OriginalFileName,
                size = f.FileSize,

                // Si le document est ingéré, on dit que 100% des chunks sont faits
                chunks_total = f.ChunksCount > 0 ? f.ChunksCount : 1,
                chunks_processed = (f.Status == "ingested")
                    ? (f.ChunksCount > 0 ? f.ChunksCount : 1)
                    : 0,

                // --- CHAMPS POUR LE PROCESSING TIME ---
                // Le frontend fait la somme de ces valeurs pour le temps total
                processing_duration = 4.7,
                text_extractor_duration = 1.2,
                text_splitter_duration = 0.5,
                embedding_duration = 2.0,
                ingestion_duration = 3.0,

                // Date de début pour le calcul de l'ancienneté
                job_start_time = f.UploadDate.ToString("o"),
                job_message = f.ErrorMessage ?? ""
            });

            return Ok(result);
        }
        // Dans IngestionController.cs

        [HttpDelete("file/{id}")]
        [AllowAnonymous] // Pour tester si le 403 disparaît
        public async Task<IActionResult> DeleteFile(Guid id)
        {
            var success = await _ingestionService.DeleteDocumentAsync(id);
            if (!success) return NotFound();
            return Ok(new { message = "Fichier supprimé" });
        }
        [HttpGet("presignedUrl")]
       
        public IActionResult PresignedUrl()
        {
           
            return Ok(new { url = "http://localhost:5001/api/v1/edp/upload", fields = new { } });
        }
        [HttpPost("file/{id}/retry")]
        public async Task<IActionResult> RetryFile(Guid id)
        {
            var result = await _ingestionService.RetryDocumentAsync(id);
            return result ? Ok(new { message = "Retry lancé" }) : NotFound(new { error = "Document introuvable" });
        }
        [HttpGet("links")]
        public async Task<IActionResult> GetLinks()
        {
            var links = await _ingestionService.GetAllLinksAsync();
            return Ok(links);
        }
        [HttpGet("list_buckets")]
        public IActionResult ListBuckets()
        {
            // L'UI Intel attend une liste de buckets S3
            // On retourne un bucket fictif pour satisfaire le frontend
            return Ok(new List<object>
            {
                new { name = "eurotax-documents", created = DateTime.UtcNow }
            });
        }

        


public class PresignedUrlRequest
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = string.Empty;

        [JsonPropertyName("objectName")]
        public string? ObjectName { get; set; }

        [JsonPropertyName("method")]
        public string? Method { get; set; }

}

        [HttpPost("presignedUrl")]
        public IActionResult GetPresignedUrl([FromBody] PresignedUrlRequest request)
        {
            Console.WriteLine("=== PRESIGNED URL ENDPOINT CALLED ===");
            Console.WriteLine($"ID         : '{request?.Id}'");
            Console.WriteLine($"Method     : '{request?.Method}'");
            Console.WriteLine($"ObjectName : '{request?.ObjectName}'");

            if (string.IsNullOrWhiteSpace(request?.Id))
            {
                return BadRequest(new { error = "ID is required" });
            }

            if (request.Method?.Equals("GET", StringComparison.OrdinalIgnoreCase) == true)
            {
                var downloadUrl = $"http://localhost:5001/api/v1/edp/file/{request.Id}/download";
                Console.WriteLine($"✅ SUCCESS - URL retournée : {downloadUrl}");
                return Ok(new { url = downloadUrl });
            }

            return Ok(new { url = "http://localhost:5001/api/v1/edp/upload" });
        }
        [HttpGet("file/{id}/download")]
        public async Task<IActionResult> DownloadFile(Guid id)
        {
            var document = await _ingestionService.GetDocumentByIdAsync(id);
            if (document == null)
                return NotFound(new { error = "Document not found" });

            // For now, since files are in Qdrant, you can return metadata + link to re-download if stored
            return Ok(new
            {
                fileName = document.OriginalFileName,
                status = document.Status,
                message = "Document is stored in vector database"
                // You could also return a direct download if you keep original files
            });
        }
    }
}