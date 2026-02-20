namespace PolymarketMonitor.Models;

public class Trade
{
    public string proxyWallet { get; set; } = string.Empty;
    public string side { get; set; } = string.Empty;
    public string asset { get; set; } = string.Empty;
    public string conditionId { get; set; } = string.Empty;
    public decimal size { get; set; }
    public decimal price { get; set; }
    public long timestamp { get; set; }
    public string title { get; set; } = string.Empty;
    public string slug { get; set; } = string.Empty;
    public string icon { get; set; } = string.Empty;
    public string eventSlug { get; set; } = string.Empty;
    public string outcome { get; set; } = string.Empty;
    public int outcomeIndex { get; set; }
    public string name { get; set; } = string.Empty;
    public string pseudonym { get; set; } = string.Empty;
    public string bio { get; set; } = string.Empty;
    public string profileImage { get; set; } = string.Empty;
    public string profileImageOptimized { get; set; } = string.Empty;
    public string transactionHash { get; set; } = string.Empty;
}
