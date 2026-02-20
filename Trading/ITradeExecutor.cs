using PolymarketMonitor.Models;

namespace PolymarketMonitor.Trading;

public interface ITradeExecutor
{
    string GetExecutionMode();
    Task<ExecutionResult> ExecuteReplicaAsync(ReplicaTrade trade);
}
