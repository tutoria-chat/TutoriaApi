using Microsoft.Extensions.Configuration;
using TutoriaApi.Core.Constants;
using TutoriaApi.Core.Entities;
using TutoriaApi.Core.Interfaces;
using TutoriaApi.Core.Utilities;

namespace TutoriaApi.Infrastructure.Services;

/// <summary>
/// Provas "Avançado": the institution's REST endpoint for released grades. Super admins, or the
/// institution's own admins (AdminOrAbove at the controller); every change is audit-logged.
/// </summary>
public class GradePushSettingsService : IGradePushSettingsService
{
    private readonly IUniversityRepository _universities;
    private readonly IGradeDeliveryService _deliveries;
    private readonly IAuditLogService _audit;
    private readonly IConfiguration _config;

    public GradePushSettingsService(IUniversityRepository universities, IGradeDeliveryService deliveries,
        IAuditLogService audit, IConfiguration config)
    {
        _universities = universities;
        _deliveries = deliveries;
        _audit = audit;
        _config = config;
    }

    /// <summary>
    /// Server key the institutions' secrets are derived from: GradePush:SigningKey only (SSM
    /// /tutoria/{env}/GradePush/SigningKey, set by hand). Never the JWT key, so rotating that one can't
    /// silently break every institution's signature check. Changing THIS key changes every secret.
    /// </summary>
    public static string SigningKey(IConfiguration config)
        => config["GradePush:SigningKey"] is { Length: >= 32 } key ? key
            : throw new InvalidOperationException(
                "A integração de notas ainda não está disponível neste servidor (chave de assinatura não configurada).");

    public async Task<GradePushSettingsView> GetAsync(int universityId, User currentUser)
        => View(await LoadAsync(universityId, currentUser));

    public async Task<GradePushSettingsView> UpdateAsync(int universityId, string? url, bool enabled, User currentUser)
    {
        var u = await LoadAsync(universityId, currentUser);
        url = string.IsNullOrWhiteSpace(url) ? null : url.Trim();
        if (url != null && GradePush.ValidateUrl(url) is { } invalid) throw new ArgumentException(invalid);
        if (enabled && url == null) throw new ArgumentException("Informe a URL antes de ligar o envio.");
        if (enabled && u.GradePushSecretVersion <= 0) throw new ArgumentException("Gere o segredo antes de ligar o envio.");

        var old = (u.GradePushUrl, u.GradePushEnabled);
        u.GradePushUrl = url;
        u.GradePushEnabled = enabled;
        u.UpdatedAt = DateTime.UtcNow;
        await _universities.UpdateAsync(u);
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, u.Id, "UpdateGradePush", "University", u.Id, u.Name,
            new()
            {
                ["GradePushUrl"] = (old.GradePushUrl, url),
                ["GradePushEnabled"] = (old.GradePushEnabled, enabled),
            });
        return View(u);
    }

    public async Task<string> RotateSecretAsync(int universityId, User currentUser)
    {
        var u = await LoadAsync(universityId, currentUser);
        var serverKey = SigningKey(_config); // fail before bumping the version when not configured
        u.GradePushSecretVersion += 1;
        var secret = GradePush.DeriveSecret(serverKey, u.Id, u.GradePushSecretVersion);
        u.GradePushSecretHint = secret[^4..];
        u.UpdatedAt = DateTime.UtcNow;
        await _universities.UpdateAsync(u);
        await _audit.LogAsync(currentUser.UserId, currentUser.Username, u.Id, "RotateGradePushSecret", "University", u.Id, u.Name,
            new() { ["GradePushSecretVersion"] = (u.GradePushSecretVersion - 1, u.GradePushSecretVersion) });
        return secret;
    }

    public async Task<GradePushTestResult> SendTestAsync(int universityId, User currentUser)
        => await _deliveries.SendTestAsync(await LoadAsync(universityId, currentUser));

    private async Task<University> LoadAsync(int universityId, User currentUser)
    {
        if (currentUser.UserType != UserTypes.SuperAdmin && currentUser.UniversityId != universityId)
            throw new UnauthorizedAccessException("Você não pode alterar as integrações desta instituição.");
        return await _universities.GetByIdAsync(universityId)
            ?? throw new KeyNotFoundException("Instituição não encontrada");
    }

    private static GradePushSettingsView View(University u)
        => new(u.Id, u.GradePushUrl, u.GradePushEnabled, u.GradePushSecretVersion > 0, u.GradePushSecretHint);
}
