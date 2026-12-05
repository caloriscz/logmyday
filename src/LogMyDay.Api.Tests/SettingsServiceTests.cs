using LogMyDay.Api.Application.Options;
using LogMyDay.Api.Application.Services;
using LogMyDay.Api.Infrastructure.Data;
using LogMyDay.Domain.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace LogMyDay.Api.Tests;

/// <summary>
/// The stored AI key is encrypted with the installation's Data Protection keys. When those keys are
/// gone (a container recreated or an installation moved without them), the key can't be decrypted:
/// it must never be sent as the key, nor hide the configured one.
/// </summary>
public class SettingsServiceTests
{
    private const string StoredKey = "sk-stored-key-1234";
    private const string ConfiguredKey = "sk-configured-key-9999";

    private readonly PlatformDbContext _context = new(new DbContextOptionsBuilder<PlatformDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    private readonly ListLogger _log = new();

    [Fact]
    public async Task AKeyEncryptedWithTheseKeys_IsDecrypted()
    {
        var keys = new EphemeralDataProtectionProvider();
        await StoreKey(new SettingProtector(keys).Protect(StoredKey));

        var options = await Service(keys, ConfiguredKey).GetAiOptionsAsync();

        Assert.Equal(StoredKey, options.ApiKey);
        Assert.False(options.StoredApiKeyUnreadable);
        Assert.Empty(_log.Warnings);
    }

    [Fact]
    public async Task AKeyEncryptedWithOtherKeys_IsIgnored_AndTheConfiguredKeyApplies()
    {
        var blob = new SettingProtector(new EphemeralDataProtectionProvider()).Protect(StoredKey);
        await StoreKey(blob);

        var options = await Service(new EphemeralDataProtectionProvider(), ConfiguredKey).GetAiOptionsAsync();

        Assert.Equal(ConfiguredKey, options.ApiKey);
        Assert.True(options.StoredApiKeyUnreadable);
        Assert.Contains(_log.Warnings, w => w.Contains("can't be decrypted") && w.Contains("the configured key is used"));
        Assert.DoesNotContain(_log.Warnings, w => w.Contains(blob));
    }

    [Fact]
    public async Task AKeyEncryptedWithOtherKeys_WithoutAConfiguredKey_LeavesNoKey()
    {
        await StoreKey(new SettingProtector(new EphemeralDataProtectionProvider()).Protect(StoredKey));

        var options = await Service(new EphemeralDataProtectionProvider(), configuredKey: "").GetAiOptionsAsync();

        Assert.Equal("", options.ApiKey);
        Assert.True(options.StoredApiKeyUnreadable);
        Assert.Contains(_log.Warnings, w => w.Contains("can't be decrypted"));
    }

    // The key has always been stored encrypted, so a value that isn't is no key either.
    [Fact]
    public async Task APlainTextValue_IsNotUsedAsAKey()
    {
        await StoreKey("sk-plain-text-5678");

        var options = await Service(new EphemeralDataProtectionProvider(), ConfiguredKey).GetAiOptionsAsync();

        Assert.Equal(ConfiguredKey, options.ApiKey);
        Assert.True(options.StoredApiKeyUnreadable);
    }

    [Fact]
    public async Task SavingWithoutAKey_KeepsAnUnreadableKeyUnreadable()
    {
        var blob = new SettingProtector(new EphemeralDataProtectionProvider()).Protect(StoredKey);
        await StoreKey(blob);
        var service = Service(new EphemeralDataProtectionProvider(), ConfiguredKey);

        var options = await service.GetAiOptionsAsync();
        options.Model = "gpt-4o";
        options.ApiKey = "";
        await service.UpdateAiOptionsAsync(options);

        Assert.Equal(blob, await service.GetSettingAsync("AI:ApiKey"));
        var after = await service.GetAiOptionsAsync();
        Assert.True(after.StoredApiKeyUnreadable);
        Assert.Equal(ConfiguredKey, after.ApiKey);
        Assert.Equal("gpt-4o", after.Model);
    }

    [Fact]
    public async Task SavingWithoutAKey_DoesNotCopyTheConfiguredKeyIntoTheSettings()
    {
        var service = Service(new EphemeralDataProtectionProvider(), ConfiguredKey);

        var options = await service.GetAiOptionsAsync();
        options.ApiKey = "";
        await service.UpdateAiOptionsAsync(options);

        Assert.Null(await service.GetSettingAsync("AI:ApiKey"));
        Assert.Equal(ConfiguredKey, (await service.GetAiOptionsAsync()).ApiKey);
    }

    [Fact]
    public async Task SavingANewKey_StoresItEncrypted_AndReplacesAnUnreadableOne()
    {
        await StoreKey(new SettingProtector(new EphemeralDataProtectionProvider()).Protect(StoredKey));
        var service = Service(new EphemeralDataProtectionProvider(), ConfiguredKey);

        var options = await service.GetAiOptionsAsync();
        options.ApiKey = "sk-new-key-4321";
        await service.UpdateAiOptionsAsync(options);

        Assert.NotEqual("sk-new-key-4321", await service.GetSettingAsync("AI:ApiKey"));
        var after = await service.GetAiOptionsAsync();
        Assert.Equal("sk-new-key-4321", after.ApiKey);
        Assert.False(after.StoredApiKeyUnreadable);
    }

    [Fact]
    public async Task NoStoredKey_TheConfiguredKeyApplies()
    {
        var options = await Service(new EphemeralDataProtectionProvider(), ConfiguredKey).GetAiOptionsAsync();

        Assert.Equal(ConfiguredKey, options.ApiKey);
        Assert.False(options.StoredApiKeyUnreadable);
    }

    private async Task StoreKey(string value)
    {
        _context.Settings.Add(new Setting { Key = "AI:ApiKey", Value = value });
        await _context.SaveChangesAsync();
    }

    private SettingsService Service(IDataProtectionProvider keys, string configuredKey)
    {
        var defaults = new Mock<IOptionsMonitor<AiOptions>>();
        defaults.Setup(m => m.CurrentValue).Returns(new AiOptions { ApiKey = configuredKey });

        return new SettingsService(_context, defaults.Object, _log, new SettingProtector(keys));
    }

    private sealed class ListLogger : ILogger<SettingsService>
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Warnings.Add(formatter(state, exception));
            }
        }
    }
}
