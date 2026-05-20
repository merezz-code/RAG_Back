namespace MonRAG.Auth.Services
{
    public class PasswordPolicyService
    {
        public (bool Valid, string? Error) Validate(string password, List<string> previousHashes)
        {
            if (password.Length < 12)
                return (false, "Le mot de passe doit contenir au moins 12 caractères.");
            if (!password.Any(char.IsDigit))
                return (false, "Au moins un chiffre requis.");
            if (!password.Any(char.IsUpper))
                return (false, "Au moins une majuscule requise.");
            if (!password.Any(char.IsLower))
                return (false, "Au moins une minuscule requise.");
            if (!password.Any(c => "!@#$%^&*()_+-=[]{}|;':\",./<>?".Contains(c)))
                return (false, "Au moins un caractère spécial requis.");

            // Vérifier les 5 derniers mots de passe
            foreach (var hash in previousHashes.TakeLast(5))
                if (BCrypt.Net.BCrypt.Verify(password, hash))
                    return (false, "Ce mot de passe a déjà été utilisé récemment.");

            return (true, null);
        }
    }
}
