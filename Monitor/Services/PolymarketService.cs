using System.Text.Json;
using System.Text.Json.Serialization;
using PolymarketMonitor.Models;

namespace PolymarketMonitor.Services;

public class PolymarketService
{
    private readonly HttpClient _httpClient;
    private readonly string _baseUrl = "https://data-api.polymarket.com";
    private readonly JsonSerializerOptions _jsonOptions;

    public PolymarketService(HttpClient httpClient)
    {
        _httpClient = httpClient;
        _jsonOptions = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };
    }

    public async Task<List<Trade>> GetTradesAsync(string userAddress, int limit = 100, int offset = 0)
    {
        var url = $"{_baseUrl}/trades?user={userAddress}&limit={limit}&offset={offset}";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        
        var content = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<List<Trade>>(content, _jsonOptions) ?? new List<Trade>();
    }

    public async Task<List<Activity>> GetActivityAsync(string userAddress, int limit = 100, int offset = 0)
    {
        var url = $"{_baseUrl}/activity?user={userAddress}&limit={limit}&offset={offset}";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        
        var content = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<List<Activity>>(content, _jsonOptions) ?? new List<Activity>();
    }

    public async Task<List<Activity>> GetActivityByTypeAsync(string userAddress, string type, int limit = 100)
    {
        var url = $"{_baseUrl}/activity?user={userAddress}&type={type}&limit={limit}";
        var response = await _httpClient.GetAsync(url);
        response.EnsureSuccessStatusCode();
        
        var content = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<List<Activity>>(content, _jsonOptions) ?? new List<Activity>();
    }
}
