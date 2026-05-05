namespace MonRAG.Shared.Models;

public class IngestionRequest
{
    public string FileName { get; set; } = string.Empty;
    public string FileBase64 { get; set; } = string.Empty; // Plus simple pour le transfert entre microservices
    public string CollectionName { get; set; } = "default";
}