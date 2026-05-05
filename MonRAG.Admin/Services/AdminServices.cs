using MonRAG.Shared.Models;

namespace MonRAG.Admin.Services
{

    public class AdminService
    {
        private readonly HttpClient _httpClient;

        public AdminService(HttpClient httpClient)
        {
            _httpClient = httpClient;
        }

        public async Task<List<SystemStatusDto>> CheckIntelServicesAsync()
        {
            var services = new List<string> {
            "http://localhost:6002/v1/health", 
            "http://localhost:6005/v1/health"  
        };

            var results = new List<SystemStatusDto>();

            foreach (var url in services)
            {
                var status = new SystemStatusDto { ServiceName = url };
                try
                {
                    var response = await _httpClient.GetAsync(url);
                    status.IsOnline = response.IsSuccessStatusCode;
                }
                catch { status.IsOnline = false; }
                results.Add(status);
            }

            return results;
        }
    }
}
