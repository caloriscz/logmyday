namespace LogMyDay.Shared.DTOs.Settings;

/// <summary>
/// AI configuration settings for display and updates. <paramref name="StoredApiKeyUnreadable"/>: the
/// key stored in the settings can't be decrypted (the Data Protection keys changed), so it is ignored
/// and has to be entered again; <paramref name="ApiKeyMasked"/> is then the configured key, if any.
/// </summary>
public sealed record AiSettingsDto(
    bool Enabled,
    string Provider,
    string Model,
    string ApiKeyMasked,
    int MaxTokens,
    float Temperature,
    int MaxConversationMessages,
    bool StoredApiKeyUnreadable = false
);

/// <summary>
/// Request to update AI settings.
/// </summary>
public sealed record UpdateAiSettingsRequest(
    bool Enabled,
    string Provider,
    string Model,
    string? ApiKey, // Null means keep existing
    int MaxTokens,
    float Temperature,
    int MaxConversationMessages
);
