namespace PolymarketMonitor.Models;

public class ExecutionResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? OrderId { get; set; }
    public decimal ExecutedSize { get; set; }
    public decimal ExecutedPrice { get; set; }
    public decimal ExecutedValueUsdc => ExecutedSize * ExecutedPrice;
    public string? ErrorDetails { get; set; }
}
