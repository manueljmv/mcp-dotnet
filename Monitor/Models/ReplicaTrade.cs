namespace PolymarketMonitor.Models;

public class ReplicaTrade
{
    public string OriginalUserAddress { get; set; } = string.Empty;
    public string TokenId { get; set; } = string.Empty;
    public string Side { get; set; } = string.Empty;
    public decimal OriginalSize { get; set; }
    public decimal OriginalPrice { get; set; }
    public decimal OriginalValueUsdc { get; set; }
    public decimal SizeMultiplier { get; set; } = 0.5m;
    public decimal PriceAdjustmentPercent { get; set; } = 0.0m;
    public bool ReplicateBuys { get; set; } = true;
    public bool ReplicateSells { get; set; } = true;
    public decimal ReplicatedSize => OriginalSize * SizeMultiplier;
    public decimal ReplicatedPrice => OriginalPrice * (1 + PriceAdjustmentPercent / 100);
    public decimal ReplicatedValueUsdc => ReplicatedSize * ReplicatedPrice;
    public DateTime Timestamp { get; set; }
    public string MarketSlug { get; set; } = string.Empty;
    public string Outcome { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;

    public bool ShouldReplicate(decimal minTradeSizeUsdc, decimal maxTradeSizeUsdc)
    {
        if (Side == "BUY" && !ReplicateBuys) return false;
        if (Side == "SELL" && !ReplicateSells) return false;

        if (ReplicatedValueUsdc < minTradeSizeUsdc) return false;
        if (ReplicatedValueUsdc > maxTradeSizeUsdc) return false;

        return true;
    }

    public string GetDisplaySide() => Side.ToUpper();
}
