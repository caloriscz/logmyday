using Serilog;
using Serilog.Events;

namespace LogMyDay.App.Extensions;

internal static class LoggingExtensions
{
    /// <summary>Where the default file log goes, under the content root, one file a day.</summary>
    internal static readonly string DefaultLogFile = Path.Combine("Logs", "logmyday.log");

    /// <summary>
    /// The Serilog settings of the configuration. A configuration that names no sink, such as a
    /// start without appsettings.json (the Docker image has none), would log nowhere. Then the app
    /// logs as appsettings.json.dist does: to the console and to Logs/logmyday.log, at Information,
    /// with ASP.NET Core, System and EF Core at Warning unless the configuration sets the levels.
    /// </summary>
    internal static LoggerConfiguration FromSettingsOrDefaults(this LoggerConfiguration logger, IConfiguration configuration, string contentRoot)
    {
        logger.ReadFrom.Configuration(configuration).Enrich.FromLogContext();

        if (HasSinks(configuration))
        {
            return logger;
        }

        if (!configuration.GetSection("Serilog:MinimumLevel").Exists())
        {
            logger.MinimumLevel.Information()
                .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
                .MinimumLevel.Override("System", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning);
        }

        // Shared, as in the template, only on Windows, where IIS can run two processes over a
        // recycle. In the Linux container (aspnet:9.0, non-root user) a shared file sink wrote
        // nothing at all.
        return logger
            .WriteTo.Console()
            .WriteTo.File(Path.Combine(contentRoot, DefaultLogFile), rollingInterval: RollingInterval.Day, shared: OperatingSystem.IsWindows());
    }

    /// <summary>Whether the configuration names Serilog sinks of its own.</summary>
    internal static bool HasSinks(IConfiguration configuration)
    {
        return configuration.GetSection("Serilog:WriteTo").Exists();
    }
}
