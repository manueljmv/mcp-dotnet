using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PolymarketMonitor.Services;
using PolymarketMonitor.Trading;
using PolymarketMonitor.Risk;

var builder = Host.CreateApplicationBuilder(args);

builder.Configuration.Sources.Clear();
builder.Configuration.AddConfiguration(new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("config.json", optional: false, reloadOnChange: true)
    .AddEnvironmentVariables()
    .Build());

var logLevel = builder.Configuration.GetValue<string>("Log:LogLevel", "Warning");
var parsedLogLevel = Enum.TryParse<LogLevel>(logLevel, true, out var level) ? level : LogLevel.Warning;
builder.Logging.SetMinimumLevel(parsedLogLevel);
builder.Logging.AddConsole();

builder.Services.AddHttpClient();

var configService = new ConfigurationService(builder.Configuration);
var tradingConfig = configService.LoadConfiguration();

builder.Services.AddSingleton(tradingConfig);
builder.Services.AddSingleton<ConfigurationService>();
builder.Services.AddSingleton<PolymarketService>();

var userAddress = builder.Configuration["UserAddress"] ?? string.Empty;
var pollIntervalSeconds = builder.Configuration.GetValue<int>("PollIntervalSeconds", 30);
var executionMode = tradingConfig.ExecutionMode;

if (tradingConfig.ExecutionMode == "Real")
{
    if (string.IsNullOrEmpty(tradingConfig.Wallet.PrivateKey))
    {
        Console.WriteLine("❌ ERROR: PrivateKey no configurado. Configura la variable de entorno:");
        Console.WriteLine("   export TradingWallet__PrivateKey=<tu_clave_privada>");
        Console.WriteLine("   o");
        Console.WriteLine("   TradingWallet__PrivateKey=<tu_clave_privada> dotnet run");
        return;
    }

    var privateKey = tradingConfig.Wallet.PrivateKey.Trim();
    if (!privateKey.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
    {
        privateKey = "0x" + privateKey;
    }

    Console.WriteLine($"🔑 SignType: {(tradingConfig.Wallet.SignatureType == 1 ? "EOA (external wallet)" : "Email wallet")}");
    Console.WriteLine($"🔑 PrivateKey: {privateKey.Substring(0, 10)}...{privateKey.Substring(Math.Max(0, privateKey.Length - 6))}");
    if (!string.IsNullOrEmpty(tradingConfig.Wallet.FunderAddress))
    {
        Console.WriteLine($"🔑 FunderAddress: {tradingConfig.Wallet.FunderAddress}");
    }

    Console.WriteLine($"📡 Usando API REST directa para trading");

    builder.Services.AddSingleton<PolymarketRestClient>(sp =>
    {
        var httpClient = sp.GetRequiredService<HttpClient>();
        var logger = sp.GetRequiredService<ILogger<PolymarketRestClient>>();
        var config = sp.GetRequiredService<TradingConfiguration>();

        return new PolymarketRestClient(
            httpClient,
            logger,
            config.Wallet.PrivateKey,
            config.Wallet.FunderAddress,
            config.Wallet.SignatureType,
            config.Wallet.L2ApiKey,
            config.Wallet.L2ApiSecret,
            config.Wallet.L2ApiPassphrase);
    });

    builder.Services.AddSingleton<ITradeExecutor, RealTradeExecutor>();
}
else
{
    builder.Services.AddSingleton<ITradeExecutor, DryRunTradeExecutor>();
}

builder.Services.AddSingleton<IRiskManager>(sp =>
    new SimpleRiskManager(tradingConfig.Risk, sp.GetRequiredService<ILogger<SimpleRiskManager>>()));

builder.Services.AddSingleton<PolymarketTradingService>(sp =>
    new PolymarketTradingService(
        sp.GetRequiredService<ITradeExecutor>(),
        sp.GetRequiredService<IRiskManager>(),
        sp.GetRequiredService<ILogger<PolymarketTradingService>>(),
        tradingConfig,
        pollIntervalSeconds));

builder.Services.AddHostedService<PolymarketMonitor.Monitor>(sp =>
    new PolymarketMonitor.Monitor(
        sp.GetRequiredService<ILogger<PolymarketMonitor.Monitor>>(),
        sp.GetRequiredService<PolymarketService>(),
        sp.GetRequiredService<PolymarketTradingService>(),
        sp.GetRequiredService<ITradeExecutor>(),
        userAddress,
        pollIntervalSeconds,
        executionMode,
        sp.GetService<PolymarketRestClient>()));

var host = builder.Build();

await host.RunAsync();
