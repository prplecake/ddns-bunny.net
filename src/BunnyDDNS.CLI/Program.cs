using Bunny.API.NET.Client;
using BunnyDDNS.Core.Configuration;
using BunnyDDNS.Core.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace BunnyDDNS.CLI;

public static class Program
{
    private static bool _debug;
    private static ILogger? _logger;
    public static async Task<int> Main(string[] args)
    {
        _debug = args.Contains("--debug");
        // Setup logging
        string logOutputTemplate =
            "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level}] [{SourceContext}] {Message}{NewLine}{Exception}";
        var logConfig = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("System.Net.Http.HttpClient", _debug ? LogEventLevel.Debug : LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(
                outputTemplate: logOutputTemplate
            );
        if (_debug) logConfig.MinimumLevel.Debug();
        Log.Logger = logConfig.CreateLogger();

        _logger = Log.ForContext(typeof(Program));

        // Read config
        _logger.Debug("Getting configuration");
        var config = SetupConfiguration();

        using var host = Host.CreateDefaultBuilder()
            .UseSerilog()
            .ConfigureServices(services =>
            {
                services.AddBunnyClient(options => { options.ApiKey = config.Bunny.AccessToken!; });
                services.AddHttpClient<IpUtils>();
            })
            .Build();

        // Get current IP address
        var _ipUtils = host.Services.GetRequiredService<IpUtils>();
        string currentIp = _ipUtils.GetCurrentIp();
        _logger.Information("Current IP: {Ip}", currentIp);

        // Find record in Bunny DNS
        var dnsClient = host.Services.GetRequiredService<BunnyClient>();

        var zone = await dnsClient.GetZoneByNameAsync(config.ZoneName);

        // Update record in Bunny DNS
        var record = zone.Records.First(r => r.Name.ToLower() == config.RecordName);
        if (record.Value.Equals(currentIp))
        {
            _logger.Information("Current IP matches DNS Record value. Not updating");
            return 0;
        }
        _logger.Information("Updating record: {Record}", $"{record}.{zone}");
        record.Value = currentIp;
        _ = await dnsClient.UpdateRecordAsync(zone.Id, record);
        return 0;
    }
    private static Config SetupConfiguration()
    {
        var deserializer = new DeserializerBuilder()
            .WithNamingConvention(PascalCaseNamingConvention.Instance)
            .Build();
        var config = deserializer.Deserialize<Config>(File.ReadAllText("bunny-ddns.yml"));
        return config;
    }
}
