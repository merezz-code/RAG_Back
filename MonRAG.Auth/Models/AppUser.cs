namespace MonRAG.Auth.Models
{
    public class AppUser
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Username { get; set; } = "";
        public string Email { get; set; } = "";
        public string PasswordHash { get; set; } = "";  // vide pour comptes OAuth
        public bool IsAdmin { get; set; } = false;
        public bool MustChangePassword { get; set; } = true;
        public List<string> PreviousPasswordHashes { get; set; } = [];
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        // ── OAuth ──────────────────────────────────────────────────────────
        public string? OAuthProvider { get; set; }   // "google" | "microsoft" | null
        public string? OAuthSub { get; set; }   // identifiant unique chez le provider
        public bool EmailVerified { get; set; } = false;
        public string? EmailVerificationToken { get; set; }
        public DateTime? EmailVerificationExpiry { get; set; }
    }
}