using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;

namespace PolymarketMonitor.Risk;

public class SimpleRiskManager : IRiskManager
{
    private readonly RiskSettings _settings;
    private readonly ILogger<SimpleRiskManager> _logger;
    private decimal _dailyLoss = 0m;
    private DateTime _lastResetDate = DateTime.Today;
    private bool _emergencyStopActive = false;

    public decimal MaxTradeSizeUsdc => _settings.MaxTradeSizeUsdc;
    public decimal MaxDailyLossUsdc => _settings.MaxDailyLossUsdc;
    public bool EmergencyStopEnabled => _settings.EmergencyStopEnabled;

    public SimpleRiskManager(RiskSettings settings, ILogger<SimpleRiskManager> logger)
    {
        _settings = settings;
        _logger = logger;
    }

    public Task<RiskCheckResult> ValidateTradeAsync(ReplicaTrade trade)
    {
        var result = new RiskCheckResult();

        if (_emergencyStopActive)
        {
            result.Allowed = false;
            result.Reason = "Emergency stop está activo";
            return Task.FromResult(result);
        }

        ResetDailyLossIfNeeded();

        var tradeValue = trade.ReplicatedValueUsdc;

        if (tradeValue > MaxTradeSizeUsdc)
        {
            result.Allowed = false;
            result.Reason = $"Trade excede máximo: ${tradeValue:F2} > ${MaxTradeSizeUsdc:F2}";
            result.AllowedSize = MaxTradeSizeUsdc;
            return Task.FromResult(result);
        }

        if (trade.Side.ToUpper() == "SELL")
        {
            if (_dailyLoss + tradeValue > MaxDailyLossUsdc)
            {
                result.Allowed = false;
                result.Reason = $"Excedería pérdida diaria: ${_dailyLoss + tradeValue:F2} > ${MaxDailyLossUsdc:F2}";
                return Task.FromResult(result);
            }
        }

        result.Allowed = true;
        result.AllowedSize = trade.ReplicatedSize;
        return Task.FromResult(result);
    }

    public Task RecordLossAsync(decimal lossAmount)
    {
        ResetDailyLossIfNeeded();
        _dailyLoss += lossAmount;
        _logger.LogWarning($"Pérdida registrada: ${lossAmount:F2} | Total diario: ${_dailyLoss:F2} / ${MaxDailyLossUsdc:F2}");

        if (_dailyLoss >= MaxDailyLossUsdc)
        {
            ActivateEmergencyStop();
        }

        return Task.CompletedTask;
    }

    public Task<bool> IsEmergencyStopActiveAsync()
    {
        return Task.FromResult(_emergencyStopActive);
    }

    public void ResetDailyLoss()
    {
        _dailyLoss = 0m;
        _logger.LogInformation("Pérdida diaria reseteada a medianoche");
    }

    private void ResetDailyLossIfNeeded()
    {
        if (DateTime.Today != _lastResetDate)
        {
            ResetDailyLoss();
            _lastResetDate = DateTime.Today;
        }
    }

    private void ActivateEmergencyStop()
    {
        _emergencyStopActive = true;
        _logger.LogError("🚨 EMERGENCY STOP ACTIVADO - Deteniendo todas las operaciones");
    }
}
