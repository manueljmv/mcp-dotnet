using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;

namespace PolymarketMonitor.Risk;

public class RiskSettings
{
    public decimal MaxTradeSizeUsdc { get; set; } = 100m;
    public decimal MaxDailyLossUsdc { get; set; } = 500m;
    public bool EmergencyStopEnabled { get; set; } = true;
}
