using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;

namespace PolymarketMonitor.Trading;

public class DryRunTradeExecutor : ITradeExecutor
{
    private readonly ILogger<DryRunTradeExecutor> _logger;
    private readonly Random _random = new();

    public DryRunTradeExecutor(ILogger<DryRunTradeExecutor> logger)
    {
        _logger = logger;
    }

    public string GetExecutionMode() => "DRY-RUN (SIMULACIÓN)";

    public async Task<ExecutionResult> ExecuteReplicaAsync(ReplicaTrade trade)
    {
        var result = new ExecutionResult();

        await Task.Delay(_random.Next(100, 500));

        if (!trade.ShouldReplicate(0, 100000))
        {
            result.Success = false;
            result.Message = "Trade filtrado por configuración";
            result.ErrorDetails = $"Side={trade.Side}, ReplicateBuys={trade.ReplicateBuys}, ReplicateSells={trade.ReplicateSells}";
            return result;
        }

        var successRate = 0.95;
        if (_random.NextDouble() < successRate)
        {
            result.Success = true;
            result.Message = "Simulación exitosa - ORDEN NO EJECUTADA";
            result.ExecutedSize = trade.ReplicatedSize;
            result.ExecutedPrice = trade.ReplicatedPrice;
            result.OrderId = "SIMULATED-" + Guid.NewGuid().ToString().AsSpan(0, 8).ToString();
        }
        else
        {
            result.Success = false;
            result.Message = "Simulación fallida - Error de red simulado";
            result.ErrorDetails = "Random simulation failure";
        }

        return result;
    }
}
