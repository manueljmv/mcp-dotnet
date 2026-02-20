using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;
using PolymarketMonitor.Services;
using PolymarketMonitor.Risk;

namespace PolymarketMonitor.Trading;

public class RealTradeExecutor : ITradeExecutor
{
    private readonly PolymarketRestClient _client;
    private readonly IRiskManager _riskManager;
    private readonly ILogger<RealTradeExecutor> _logger;

    public RealTradeExecutor(
        PolymarketRestClient client,
        IRiskManager riskManager,
        ILogger<RealTradeExecutor> logger)
    {
        _client = client;
        _riskManager = riskManager;
        _logger = logger;
    }

    public string GetExecutionMode() => "REAL (EJECUCIÓN REAL - API REST DIRECTA)";

    public async Task<ExecutionResult> ExecuteReplicaAsync(ReplicaTrade trade)
    {
        var result = new ExecutionResult();

        var riskCheck = await _riskManager.ValidateTradeAsync(trade);
        if (!riskCheck.Allowed)
        {
            result.Success = false;
            result.Message = riskCheck.Reason;
            result.ErrorDetails = $"Risk check failed: {riskCheck.Reason}";
            return result;
        }

        if (await _riskManager.IsEmergencyStopActiveAsync())
        {
            result.Success = false;
            result.Message = "EMERGENCY STOP ACTIVADO - Ejecución detenida";
            result.ErrorDetails = "Emergency stop is active";
            return result;
        }

        try
        {
            _logger.LogInformation($"Preparando orden para token {trade.TokenId}");
            _logger.LogInformation($"  Size: {trade.ReplicatedSize}, Price: {trade.ReplicatedPrice}, Side: {trade.Side}");

            if (string.IsNullOrEmpty(trade.TokenId))
            {
                _logger.LogError("TokenId está vacío");
                return new ExecutionResult
                {
                    Success = false,
                    Message = "TokenId vacío",
                    ErrorDetails = "TokenId no puede ser vacío"
                };
            }

            if (trade.ReplicatedSize <= 0 || trade.ReplicatedPrice <= 0)
            {
                _logger.LogError($"Valores inválidos: Size={trade.ReplicatedSize}, Price={trade.ReplicatedPrice}");
                return new ExecutionResult
                {
                    Success = false,
                    Message = "Valores inválidos",
                    ErrorDetails = $"Size y Price deben ser mayores a 0. Size={trade.ReplicatedSize}, Price={trade.ReplicatedPrice}"
                };
            }

            result = await _client.PlaceOrderAsync(
                trade.TokenId,
                trade.Side,
                trade.ReplicatedSize,
                trade.ReplicatedPrice);

            if (result.Success && trade.Side.ToUpper() == "SELL")
            {
                await _riskManager.RecordLossAsync(trade.ReplicatedValueUsdc);
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Message = $"Excepción: {ex.Message}";
            result.ErrorDetails = ex.ToString();
            _logger.LogError(ex, "Error ejecutando trade. TokenId={Token}, Size={Size}, Price={Price}", 
                trade.TokenId, trade.ReplicatedSize, trade.ReplicatedPrice);
        }

        return result;
    }
}
