namespace MonRAG.Auth.DTOs;

public record RegisterRequest(
    string Username,
    string Email,
    string Password
);

public record LoginRequest(
    string Email,
    string Password
);

public record ChangePasswordRequest(
    string OldPassword,
    string NewPassword
);

public record AuthResponse(
    string Token,
    bool MustChangePassword,
    string Username,
    string Email,
    bool IsAdmin       // ← AJOUT
);


public record ResendVerificationRequest(string Email);   // ← nouveau
