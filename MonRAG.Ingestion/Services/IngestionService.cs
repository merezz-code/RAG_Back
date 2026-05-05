using MonRAG.Shared.Models;

namespace MonRAG.Ingestion.Services
{
    public class IngestionService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _config;

        public IngestionService(HttpClient httpClient, IConfiguration config)
        {
            _httpClient = httpClient;
            _config = config;
        }

        public async Task<bool> ProcessDocumentAsync(IngestionRequest request)
        {
            // 1. Appel au DataPrep d'Intel (L'étape clé d'OPEA)
            // Le projet Intel a souvent un point d'entrée "dataprep" qui gère tout le flux
            var dataprepUrl = _config["IntelServices:DataPrepUrl"];

            var response = await _httpClient.PostAsJsonAsync($"{dataprepUrl}/v1/dataprep", request);

            return response.IsSuccessStatusCode;
        }
    }
}

