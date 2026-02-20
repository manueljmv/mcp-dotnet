using Microsoft.Extensions.Configuration;
using PolymarketMonitor.Risk;

namespace PolymarketMonitor.Services;

public class TradingConfiguration
{
    public bool TradingEnabled { get; set; } = true;
    public string ExecutionMode { get; set; } = "DryRun";
    public TradingWallet Wallet { get; set; } = new();
    public ReplicationSettings Replication { get; set; } = new();
    public RiskSettings Risk { get; set; } = new();
    public LogSettings Log { get; set; } = new();
}

public class TradingWallet
{
    public string PrivateKey { get; set; } = string.Empty;
    public string FunderAddress { get; set; } = string.Empty;
    public int SignatureType { get; set; } = 1;
    public string? L2ApiKey { get; set; }
    public string? L2ApiSecret { get; set; }
    public string? L2ApiPassphrase { get; set; }
}

public class ReplicationSettings
{
    public decimal SizeMultiplier { get; set; } = 0.5m;
    public decimal PriceAdjustmentPercent { get; set; } = 0.0m;
    public decimal MinTradeSizeUsdc { get; set; } = 5.0m;
    public decimal MaxTradeSizeUsdc { get; set; } = 100.0m;
    public bool ReplicateBuys { get; set; } = true;
    public bool ReplicateSells { get; set; } = true;
    public double SlippageTolerance { get; set; } = 0.01;
    public int MaxTradesPerHour { get; set; } = 10;
    public int MaxTradesPerInterval { get; set; } = 2;
}

public class LogSettings
{
    public bool LogToFile { get; set; } = true;
    public string LogFilePath { get; set; } = "trading_replica.log";
    public bool LogAllTrades { get; set; } = true;
}

public class ConfigurationService
{
    private readonly IConfiguration _configuration;

    public ConfigurationService(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public TradingConfiguration LoadConfiguration()
    {
        var config = new TradingConfiguration();

        var tradingConfig = _configuration.GetSection("Trading");
        if (tradingConfig.Exists())
        {
            config.TradingEnabled = tradingConfig.GetValue<bool>("Enabled", true);
            config.ExecutionMode = tradingConfig.GetValue<string>("ExecutionMode", "DryRun");
        }

        var walletSection = _configuration.GetSection("TradingWallet");
        if (walletSection.Exists())
        {
            config.Wallet.PrivateKey = walletSection.GetValue<string>("PrivateKey", string.Empty) ?? string.Empty;
            config.Wallet.FunderAddress = walletSection.GetValue<string>("FunderAddress", string.Empty) ?? string.Empty;
            config.Wallet.SignatureType = walletSection.GetValue<int>("SignatureType", 1);
            config.Wallet.L2ApiKey = walletSection.GetValue<string>("L2ApiKey");
            config.Wallet.L2ApiSecret = walletSection.GetValue<string>("L2ApiSecret");
            config.Wallet.L2ApiPassphrase = walletSection.GetValue<string>("L2ApiPassphrase");
        }

        var replicationSection = _configuration.GetSection("Replication");
        if (replicationSection.Exists())
        {
            config.Replication.SizeMultiplier = replicationSection.GetValue<decimal>("SizeMultiplier", 0.5m);
            config.Replication.PriceAdjustmentPercent = replicationSection.GetValue<decimal>("PriceAdjustmentPercent", 0.0m);
            config.Replication.MinTradeSizeUsdc = replicationSection.GetValue<decimal>("MinTradeSizeUsdc", 5.0m);
            config.Replication.MaxTradeSizeUsdc = replicationSection.GetValue<decimal>("MaxTradeSizeUsdc", 100.0m);
            config.Replication.ReplicateBuys = replicationSection.GetValue<bool>("ReplicateBuys", true);
            config.Replication.ReplicateSells = replicationSection.GetValue<bool>("ReplicateSells", true);
            config.Replication.SlippageTolerance = replicationSection.GetValue<double>("SlippageTolerance", 0.01);
            config.Replication.MaxTradesPerHour = replicationSection.GetValue<int>("MaxTradesPerHour", 10);
            config.Replication.MaxTradesPerInterval = replicationSection.GetValue<int>("MaxTradesPerInterval", 2);
        }

        var riskSection = _configuration.GetSection("Risk");
        if (riskSection.Exists())
        {
            config.Risk.MaxTradeSizeUsdc = riskSection.GetValue<decimal>("MaxTradeSizeUsdc", 100m);
            config.Risk.MaxDailyLossUsdc = riskSection.GetValue<decimal>("MaxDailyLossUsdc", 500m);
            config.Risk.EmergencyStopEnabled = riskSection.GetValue<bool>("EmergencyStopEnabled", true);
        }

        var logSection = _configuration.GetSection("Log");
        if (logSection.Exists())
        {
            config.Log.LogToFile = logSection.GetValue<bool>("LogToFile", true);
            config.Log.LogFilePath = logSection.GetValue<string>("LogFilePath", "trading_replica.log");
            config.Log.LogAllTrades = logSection.GetValue<bool>("LogAllTrades", true);
        }

        return config;
    }
}
