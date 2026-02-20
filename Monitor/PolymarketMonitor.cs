using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;
using PolymarketMonitor.Services;
using PolymarketMonitor.Trading;
using PolymarketMonitor.Risk;

namespace PolymarketMonitor;

public class Monitor : BackgroundService
{
    private readonly ILogger<Monitor> _logger;
    private readonly PolymarketService _polymarketService;
    private readonly PolymarketTradingService _tradingService;
    private readonly ITradeExecutor _tradeExecutor;
    private readonly string _userAddress;
    private readonly int _pollIntervalSeconds;
    private readonly string _executionMode;
    private readonly List<long> _knownTimestamps;
    private bool _shouldShowSummary;
    private readonly PolymarketRestClient? _polymarketRestClient;

    public Monitor(
        ILogger<Monitor> logger,
        PolymarketService polymarketService,
        PolymarketTradingService tradingService,
        ITradeExecutor tradeExecutor,
        string userAddress,
        int pollIntervalSeconds,
        string executionMode = "DryRun",
        PolymarketRestClient? polymarketRestClient = null)
    {
        _logger = logger;
        _polymarketService = polymarketService;
        _tradingService = tradingService;
        _tradeExecutor = tradeExecutor;
        _userAddress = userAddress;
        _pollIntervalSeconds = pollIntervalSeconds;
        _executionMode = executionMode;
        _knownTimestamps = new List<long>();
        _shouldShowSummary = true;
        _polymarketRestClient = polymarketRestClient;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Iniciando monitoreo de operaciones para usuario: {UserAddress}", _userAddress);

        Console.WriteLine($"\n📊 Usuario a monitorear: {_userAddress}");
        Console.WriteLine($"🔄 Intervalo de consulta: {_pollIntervalSeconds} segundos");
        Console.WriteLine($"⚡ Ejecutor: {_tradeExecutor.GetExecutionMode()}");

        if (_polymarketRestClient != null)
        {
            try
            {
                var balanceResult = await _polymarketRestClient.GetDetailedBalanceAsync();

                Console.WriteLine($"💰 Balance L1 (Polygon Wallet): ${balanceResult.BalanceL1:F2} USDC");
                Console.WriteLine($"💰 Balance L2 (Polymarket CLOB): ${balanceResult.BalanceL2:F2} USDC");

                if (!balanceResult.Success)
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine($"⚠️  {balanceResult.Message}");
                    Console.ResetColor();

                    if (!string.IsNullOrEmpty(balanceResult.DebugInfo))
                    {
                        Console.WriteLine($"🔍 Debug: {balanceResult.DebugInfo}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"❌ Error obteniendo balances: {ex.Message}");
                Console.ResetColor();
            }
        }

        Console.WriteLine($"📈 Trades disponibles (hora/intervalo): {_tradingService.GetRemainingHourlyTrades()}/{_tradingService.GetRemainingIntervalTrades()}");
        Console.WriteLine($"⏳ Iniciando monitoreo...\n");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckForNewTradesAsync(stoppingToken);
                await CheckForNewActivityAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error al verificar nuevas operaciones");
                Console.WriteLine($"❌ Error: {ex.Message}");
            }

            await Task.Delay(TimeSpan.FromSeconds(_pollIntervalSeconds), stoppingToken);
        }

        if (_shouldShowSummary)
        {
            _tradingService.PrintSummary();
        }
    }

    private async Task CheckForNewTradesAsync(CancellationToken cancellationToken)
    {
        var trades = await _polymarketService.GetTradesAsync(_userAddress, limit: 50);
        var cutoffTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _pollIntervalSeconds;

        var newTrades = trades
            .Where(t => t.timestamp >= cutoffTimestamp && !_knownTimestamps.Contains(t.timestamp))
            .OrderByDescending(t => t.timestamp)
            .ToList();

        var validTrades = newTrades.Where(t => _tradingService.ShouldDisplayTrade(t)).ToList();

        if (newTrades.Count > validTrades.Count)
        {
            Console.WriteLine($"\n🚫 {newTrades.Count - validTrades.Count} operaciones filtradas por tamaño");
        }

        var remainingIntervalTrades = _tradingService.GetRemainingIntervalTrades();
        var tradesToProcess = validTrades.Take(remainingIntervalTrades).ToList();

        if (validTrades.Count > tradesToProcess.Count)
        {
            Console.WriteLine($"\n⏸️  Límite de trades por intervalo alcanzado ({validTrades.Count - tradesToProcess.Count} operaciones no mostradas)");
        }

        foreach (var trade in tradesToProcess)
        {
            _knownTimestamps.Add(trade.timestamp);
            DisplayTrade(trade);

            await Task.Run(async () =>
            {
                try
                {
                    var result = await _tradingService.ReplicateTradeAsync(trade);
                    DisplayReplicationResult(result, trade);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error replicando trade");
                    Console.WriteLine($"❌ Error en réplica: {ex.Message}");
                }
            }, cancellationToken);
        }
    }

    private async Task CheckForNewActivityAsync(CancellationToken cancellationToken)
    {
        var activities = await _polymarketService.GetActivityByTypeAsync(_userAddress, "TRADE", limit: 50);
        var cutoffTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - _pollIntervalSeconds;

        var newActivities = activities
            .Where(a => a.timestamp >= cutoffTimestamp && !_knownTimestamps.Contains(a.timestamp))
            .OrderByDescending(a => a.timestamp)
            .ToList();

        var validActivities = newActivities.Where(a => _tradingService.ShouldDisplayTrade(new Trade
        {
            proxyWallet = a.proxyWallet,
            side = a.side,
            asset = a.asset,
            conditionId = a.conditionId,
            size = a.size,
            price = a.price,
            timestamp = a.timestamp
        })).ToList();

        if (newActivities.Count > validActivities.Count)
        {
            Console.WriteLine($"\n🚫 {newActivities.Count - validActivities.Count} actividades filtradas por tamaño");
        }

        var remainingIntervalTrades = _tradingService.GetRemainingIntervalTrades();
        var activitiesToProcess = validActivities.Take(remainingIntervalTrades).ToList();

        if (validActivities.Count > activitiesToProcess.Count)
        {
            Console.WriteLine($"\n⏸️  Límite de trades por intervalo alcanzado ({validActivities.Count - activitiesToProcess.Count} actividades no mostradas)");
        }

        foreach (var activity in activitiesToProcess)
        {
            _knownTimestamps.Add(activity.timestamp);
            DisplayActivity(activity);

            await Task.Run(async () =>
            {
                try
                {
                    var result = await _tradingService.ReplicateTradeAsync(new Trade
                    {
                        proxyWallet = activity.proxyWallet,
                        side = activity.side,
                        asset = activity.asset,
                        conditionId = activity.conditionId,
                        size = activity.size,
                        price = activity.price,
                        timestamp = activity.timestamp,
                        title = activity.title,
                        slug = activity.slug,
                        icon = activity.icon,
                        eventSlug = activity.eventSlug,
                        outcome = activity.outcome,
                        outcomeIndex = activity.outcomeIndex,
                        name = activity.name,
                        pseudonym = activity.pseudonym,
                        bio = activity.bio,
                        profileImage = activity.profileImage,
                        profileImageOptimized = activity.profileImageOptimized,
                        transactionHash = activity.transactionHash
                    });
                    DisplayReplicationResult(result, activity);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error replicando activity");
                    Console.WriteLine($"❌ Error en réplica: {ex.Message}");
                }
            }, cancellationToken);
        }
    }

    private void DisplayTrade(Trade trade)
    {
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(trade.timestamp).ToLocalTime();
        var side = trade.side.ToUpper();
        var color = side == "BUY" ? ConsoleColor.Green : ConsoleColor.Red;
        var totalValue = trade.size * trade.price;

        Console.WriteLine($"─────────────────────────────────────────────────────────────────");
        Console.ForegroundColor = color;
        Console.WriteLine($"🔔 NUEVA OPERACIÓN DETECTADA: {side} - {trade.title}");
        Console.ResetColor();
        Console.WriteLine($"📅 Fecha: {timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"💰 Tamaño original: {trade.size} tokens");
        Console.WriteLine($"💵 Precio: ${trade.price} por token");
        Console.WriteLine($"📊 Valor total: ${totalValue:F2} USDC");
        Console.WriteLine($"🎯 Resultado: {trade.outcome}");
        Console.WriteLine($"📦 Mercado: {trade.slug}");
        Console.WriteLine($"🔗 Tx Hash: {trade.transactionHash}");
        Console.WriteLine($"─────────────────────────────────────────────────────────────────\n");
    }

    private void DisplayActivity(Activity activity)
    {
        var timestamp = DateTimeOffset.FromUnixTimeSeconds(activity.timestamp).ToLocalTime();
        var side = !string.IsNullOrEmpty(activity.side) ? activity.side.ToUpper() : "N/A";
        var type = activity.type.ToUpper();
        var color = side == "BUY" ? ConsoleColor.Green : side == "SELL" ? ConsoleColor.Red : ConsoleColor.Cyan;

        Console.WriteLine($"─────────────────────────────────────────────────────────────────");
        Console.ForegroundColor = color;
        Console.WriteLine($"📡 ACTIVIDAD DETECTADA: {type} - {activity.title}");
        Console.ResetColor();
        Console.WriteLine($"📅 Fecha: {timestamp:yyyy-MM-dd HH:mm:ss}");
        Console.WriteLine($"💰 Tamaño original: {activity.size} tokens");
        Console.WriteLine($"💵 Valor: ${activity.usdcSize:F2} USDC");
        if (activity.price > 0)
        {
            Console.WriteLine($"💲 Precio: ${activity.price} por token");
        }
        Console.WriteLine($"🎯 Resultado: {activity.outcome}");
        Console.WriteLine($"📦 Mercado: {activity.slug}");
        if (!string.IsNullOrEmpty(activity.side))
        {
            Console.WriteLine($"⬅️➡️ Lado: {side}");
        }
        Console.WriteLine($"🔗 Tx Hash: {activity.transactionHash}");
        Console.WriteLine($"─────────────────────────────────────────────────────────────────\n");
    }

    private void DisplayReplicationResult(ExecutionResult result, dynamic originalTrade)
    {
        var title = originalTrade.title ?? "Unknown Market";
        var color = result.Success ? ConsoleColor.Green : ConsoleColor.Red;

        Console.WriteLine($"⚡ [{_executionMode.ToUpper()}] Ejecutando réplica...");
        Console.ForegroundColor = color;

        if (result.Success)
        {
            Console.WriteLine($"✅ {result.Message}");
            if (!string.IsNullOrEmpty(result.OrderId))
            {
                Console.WriteLine($"💾 Order ID: {result.OrderId}");
            }
            Console.WriteLine($"💰 Tamaño ejecutado: {result.ExecutedSize} tokens");
            Console.WriteLine($"💵 Precio: ${result.ExecutedPrice}");
            Console.WriteLine($"💵 Valor: ${result.ExecutedValueUsdc:F2} USDC");
        }
        else
        {
            Console.WriteLine($"❌ {result.Message}");
            if (!string.IsNullOrEmpty(result.ErrorDetails))
            {
                Console.WriteLine($"📋 Detalles: {result.ErrorDetails}");
            }
        }

        Console.ResetColor();
        Console.WriteLine($"─────────────────────────────────────────────────────────────────\n");
    }

    public void SuppressSummary()
    {
        _shouldShowSummary = false;
    }
}
