namespace Owlos.Server.Endpoints;

/// <summary>POST /admin/api/admins' answer: the new admin and its TOTP secret - shown this once.</summary>
public sealed record NewAdminAnswer(Guid UserId, string Email, string TotpSecret, string Otpauth, string Message);
