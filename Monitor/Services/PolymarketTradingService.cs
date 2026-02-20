using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;
using PolymarketMonitor.Risk;
using PolymarketMonitor.Trading;

namespace PolymarketMonitor.Services;

public class PolymarketTradingService
{
    private readonly ITradeExecutor _tradeExecutor;
    private readonly IRiskManager _riskManager;
    private readonly ILogger<PolymarketTradingService> _logger;
    private readonly TradingConfiguration _config;
    private readonly int _pollIntervalSeconds;
    private int _totalTradesReplicated = 0;
    private int _successfulReplications = 0;
    private decimal _totalVolumeReplicated = 0m;
    private readonly List<DateTime> _hourlyTradeTimestamps = new();
    private readonly List<DateTime> _intervalTradeTimestamps = new();
    private readonly object _lock = new();

    public PolymarketTradingService(
        ITradeExecutor tradeExecutor,
        IRiskManager riskManager,
        ILogger<PolymarketTradingService> logger,
        TradingConfiguration config,
        int pollIntervalSeconds)
    {
        _tradeExecutor = tradeExecutor;
        _riskManager = riskManager;
        _logger = logger;
        _config = config;
        _pollIntervalSeconds = pollIntervalSeconds;
    }

    public async Task<ExecutionResult> ReplicateTradeAsync(Trade originalTrade)
    {
        if (!_config.TradingEnabled)
        {
            _logger.LogWarning("Trading está deshabilitado en configuración");
            return new ExecutionResult
            {
                Success = false,
                Message = "Trading deshabilitado"
            };
        }

        lock (_lock)
        {
            var oneHourAgo = DateTime.UtcNow.AddHours(-1);
            var oneIntervalAgo = DateTime.UtcNow.AddSeconds(-_pollIntervalSeconds);
            _hourlyTradeTimestamps.RemoveAll(t => t < oneHourAgo);
            _intervalTradeTimestamps.RemoveAll(t => t < oneIntervalAgo);

            if (_hourlyTradeTimestamps.Count >= _config.Replication.MaxTradesPerHour)
            {
                return new ExecutionResult
                {
                    Success = false,
                    Message = $"Límite de trades por hora alcanzado ({_config.Replication.MaxTradesPerHour})"
                };
            }

            if (_intervalTradeTimestamps.Count >= _config.Replication.MaxTradesPerInterval)
            {
                return new ExecutionResult
                {
                    Success = false,
                    Message = $"Límite de trades por intervalo alcanzado ({_config.Replication.MaxTradesPerInterval})"
                };
            }
        }

        var replicaTrade = new ReplicaTrade
        {
            OriginalUserAddress = originalTrade.proxyWallet,
            TokenId = originalTrade.asset,
            Side = originalTrade.side,
            OriginalSize = originalTrade.size,
            OriginalPrice = originalTrade.price,
            OriginalValueUsdc = originalTrade.size * originalTrade.price,
            SizeMultiplier = _config.Replication.SizeMultiplier,
            PriceAdjustmentPercent = _config.Replication.PriceAdjustmentPercent,
            ReplicateBuys = _config.Replication.ReplicateBuys,
            ReplicateSells = _config.Replication.ReplicateSells,
            Timestamp = DateTimeOffset.FromUnixTimeSeconds(originalTrade.timestamp).DateTime,
            MarketSlug = originalTrade.slug,
            Outcome = originalTrade.outcome,
            Title = originalTrade.title
        };

        if (!replicaTrade.ShouldReplicate(_config.Replication.MinTradeSizeUsdc, _config.Replication.MaxTradeSizeUsdc))
        {
            _logger.LogInformation($"Trade filtrado: {replicaTrade.Title} ({replicaTrade.Side}) - Valor: ${replicaTrade.ReplicatedValueUsdc:F2} USDC (Min: ${_config.Replication.MinTradeSizeUsdc:F2}, Max: ${_config.Replication.MaxTradeSizeUsdc:F2})");
            return new ExecutionResult
            {
                Success = false,
                Message = "Trade filtrado por configuración"
            };
        }

        _totalTradesReplicated++;
        _logger.LogInformation($"Ejecutando réplica {_totalTradesReplicated}: {replicaTrade.Title} @ {replicaTrade.ReplicatedPrice}");

        lock (_lock)
        {
            _hourlyTradeTimestamps.Add(DateTime.UtcNow);
            _intervalTradeTimestamps.Add(DateTime.UtcNow);
        }

        var result = await _tradeExecutor.ExecuteReplicaAsync(replicaTrade);

        if (result.Success)
        {
            _successfulReplications++;
            _totalVolumeReplicated += result.ExecutedValueUsdc;
            _logger.LogInformation($"✅ Réplica exitosa: {result.Message}");
            _logger.LogInformation($"   OrderID: {result.OrderId}");
            _logger.LogInformation($"   Valor: ${result.ExecutedValueUsdc:F2} USDC");
        }
        else
        {
            _logger.LogWarning($"❌ Réplica fallida: {result.Message}");
            if (!string.IsNullOrEmpty(result.ErrorDetails))
            {
                _logger.LogError($"   Detalles: {result.ErrorDetails}");
            }
        }

        return result;
    }

    public bool ShouldDisplayTrade(Trade trade)
    {
        var replicaTrade = new ReplicaTrade
        {
            OriginalUserAddress = trade.proxyWallet,
            TokenId = trade.asset,
            Side = trade.side,
            OriginalSize = trade.size,
            OriginalPrice = trade.price,
            OriginalValueUsdc = trade.size * trade.price,
            SizeMultiplier = _config.Replication.SizeMultiplier,
            PriceAdjustmentPercent = _config.Replication.PriceAdjustmentPercent,
            ReplicateBuys = _config.Replication.ReplicateBuys,
            ReplicateSells = _config.Replication.ReplicateSells
        };

        return replicaTrade.ShouldReplicate(_config.Replication.MinTradeSizeUsdc, _config.Replication.MaxTradeSizeUsdc);
    }

    public bool CanTradeMore()
    {
        lock (_lock)
        {
            var oneHourAgo = DateTime.UtcNow.AddHours(-1);
            var oneIntervalAgo = DateTime.UtcNow.AddSeconds(-_pollIntervalSeconds);
            _hourlyTradeTimestamps.RemoveAll(t => t < oneHourAgo);
            _intervalTradeTimestamps.RemoveAll(t => t < oneIntervalAgo);
            return _hourlyTradeTimestamps.Count < _config.Replication.MaxTradesPerHour &&
                   _intervalTradeTimestamps.Count < _config.Replication.MaxTradesPerInterval;
        }
    }

    public int GetRemainingHourlyTrades()
    {
        lock (_lock)
        {
            var oneHourAgo = DateTime.UtcNow.AddHours(-1);
            _hourlyTradeTimestamps.RemoveAll(t => t < oneHourAgo);
            return Math.Max(0, _config.Replication.MaxTradesPerHour - _hourlyTradeTimestamps.Count);
        }
    }

    public int GetRemainingIntervalTrades()
    {
        lock (_lock)
        {
            var oneIntervalAgo = DateTime.UtcNow.AddSeconds(-_pollIntervalSeconds);
            _intervalTradeTimestamps.RemoveAll(t => t < oneIntervalAgo);
            return Math.Max(0, _config.Replication.MaxTradesPerInterval - _intervalTradeTimestamps.Count);
        }
    }

    public int RemainingTradesThisHour()
    {
        lock (_lock)
        {
            var oneHourAgo = DateTime.UtcNow.AddHours(-1);
            var oneIntervalAgo = DateTime.UtcNow.AddSeconds(-_pollIntervalSeconds);
            _hourlyTradeTimestamps.RemoveAll(t => t < oneHourAgo);
            _intervalTradeTimestamps.RemoveAll(t => t < oneIntervalAgo);
            var remainingHourly = Math.Max(0, _config.Replication.MaxTradesPerHour - _hourlyTradeTimestamps.Count);
            var remainingInterval = Math.Max(0, _config.Replication.MaxTradesPerInterval - _intervalTradeTimestamps.Count);
            return Math.Min(remainingHourly, remainingInterval);
        }
    }

    public void PrintSummary()
    {
        Console.WriteLine($"\n📊 RESUMEN DE RÉPLICA");
        Console.WriteLine($"═════════════════════════════════════════════════════");
        Console.WriteLine($"   Total trades procesados: {_totalTradesReplicated}");
        Console.WriteLine($"   Réplicas exitosas: {_successfulReplications}");
        Console.WriteLine($"   Tasa de éxito: {(_totalTradesReplicated > 0 ? (decimal)_successfulReplications / _totalTradesReplicated * 100 : 0):F1}%");
        Console.WriteLine($"   Volumen total replicado: ${_totalVolumeReplicated:F2} USDC");
        Console.WriteLine($"═══════════════════════════════════════════════════════\n");
    }

    public int TotalTradesReplicated => _totalTradesReplicated;
    public int SuccessfulReplications => _successfulReplications;
    public decimal TotalVolumeReplicated => _totalVolumeReplicated;
}
