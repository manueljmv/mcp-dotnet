using PolymarketMonitor.Models;

namespace PolymarketMonitor.Risk;

public class RiskCheckResult
{
    public bool Allowed { get; set; }
    public string Reason { get; set; } = string.Empty;
    public decimal AllowedSize { get; set; }
}

public interface IRiskManager
{
    decimal MaxTradeSizeUsdc { get; }
    decimal MaxDailyLossUsdc { get; }
    bool EmergencyStopEnabled { get; }
    Task<RiskCheckResult> ValidateTradeAsync(ReplicaTrade trade);
    Task RecordLossAsync(decimal lossAmount);
    Task<bool> IsEmergencyStopActiveAsync();
    void ResetDailyLoss();
}
