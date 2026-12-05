namespace LogMyDay.Api.Application.Options;

public class AiOptions
{
    public const string SectionName = "AI";

    public string Provider { get; set; } = "openai";
    public string Model { get; set; } = "gpt-4o-mini";
    public string ApiKey { get; set; } = string.Empty;
    public int MaxTokens { get; set; } = 1024;
    public float Temperature { get; set; } = 0.7f;
    public int MaxConversationMessages { get; set; } = 20;
    public bool Enabled { get; set; } = false;

    /// <summary>Set by the settings service, not by configuration: the key stored in the settings can't
    /// be decrypted, because the Data Protection keys it was encrypted with are gone. It is ignored, so
    /// <see cref="ApiKey"/> is the configured one, and it has to be entered again.</summary>
    public bool StoredApiKeyUnreadable { get; set; }
}

