using MonRAG.Shared.Models;

namespace MonRAG.Chat.Services
{

    public class ChatService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _config;

        public ChatService(HttpClient httpClient, IConfiguration config)
        {
            _httpClient = httpClient;
            _config = config;
        }

        public async Task<ChatSessionResponse> SendMessageAsync(ChatRequest request)
        {
            // On appelle l'Orchestrateur .NET (qui lui-même appelle Intel)
            var orchestratorUrl = _config["Services:OrchestratorUrl"];

            var response = await _httpClient.PostAsJsonAsync($"{orchestratorUrl}/api/pipeline/process", request);
            response.EnsureSuccessStatusCode();

            var answer = await response.Content.ReadAsStringAsync();

            return new ChatSessionResponse
            {
                ConversationId = request.ConversationId,
                AssistantAnswer = answer,
                History = new List<ChatHistoryDto>
            {
                new() { Role = "user", Message = request.UserMessage },
                new() { Role = "assistant", Message = answer }
            }
            };
        }
    }
}
