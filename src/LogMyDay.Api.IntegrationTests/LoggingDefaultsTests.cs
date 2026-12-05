using LogMyDay.App.Extensions;
using Microsoft.Extensions.Configuration;
using Serilog;

namespace LogMyDay.Api.IntegrationTests;

/// <summary>
/// Without sinks in the configuration (no appsettings.json, as in the Docker image) the app logs as
/// appsettings.json.dist does; a configuration with sinks of its own decides alone.
/// </summary>
public sealed class LoggingDefaultsTests : IDisposable
{
    private readonly string _contentRoot = Path.Combine(Path.GetTempPath(), "lmd-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_contentRoot))
        {
            Directory.Delete(_contentRoot, recursive: true);
        }
    }

    [Fact]
    public void WithoutSinks_TheAppLogsToTheDefaultFile_AtTheTemplatesLevels()
    {
        WriteTheLines(Configuration());

        var log = ReadTheLog();
        Assert.Contains("information-line", log);
        Assert.DoesNotContain("debug-line", log);
        Assert.DoesNotContain("ef-command-line", log);
    }

    [Fact]
    public void LevelsOfTheConfiguration_AreKept_WithTheDefaultSinks()
    {
        WriteTheLines(Configuration(("Serilog:MinimumLevel:Default", "Debug")));

        Assert.Contains("debug-line", ReadTheLog());
    }

    [Fact]
    public void SinksOfTheConfiguration_ReplaceTheDefaults()
    {
        WriteTheLines(Configuration(("Serilog:Using:0", "Serilog.Sinks.Console"), ("Serilog:WriteTo:0:Name", "Console")));

        Assert.False(Directory.Exists(Path.Combine(_contentRoot, "Logs")));
    }

    private void WriteTheLines(IConfiguration configuration)
    {
        using var logger = new LoggerConfiguration().FromSettingsOrDefaults(configuration, _contentRoot).CreateLogger();
        logger.Information("Marker {Marker}", "information-line");
        logger.Debug("Marker {Marker}", "debug-line");
        logger.ForContext("SourceContext", "Microsoft.EntityFrameworkCore.Database.Command").Information("Marker {Marker}", "ef-command-line");
    }

    private string ReadTheLog()
    {
        var folder = Path.Combine(_contentRoot, "Logs");

        return string.Concat(Directory.GetFiles(folder, "logmyday*.log").Select(File.ReadAllText));
    }

    private static IConfiguration Configuration(params (string Key, string Value)[] settings)
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
            .Build();
    }
}
