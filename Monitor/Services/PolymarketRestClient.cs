using Microsoft.Extensions.Logging;
using PolymarketMonitor.Models;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nethereum.Signer;
using Nethereum.Signer.EIP712;
using Nethereum.Util;
using Nethereum.Web3;
using Nethereum.Hex.HexConvertors.Extensions;
using Nethereum.Contracts;
using Nethereum.Contracts.Standards.ERC20;
using System.Numerics;

namespace PolymarketMonitor.Services;

public class PolymarketRestClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PolymarketRestClient> _logger;
    private readonly string _baseUrl = "https://clob.polymarket.com";
    private readonly string _privateKey;
    private readonly string _funderAddress;
    private readonly int _signatureType;
    private readonly uint _chainId = 137;
    private ApiCredentials? _apiCredentials;
    private string _signerAddress = string.Empty;
    private readonly object _lock = new();

    public PolymarketRestClient(
        HttpClient httpClient,
        ILogger<PolymarketRestClient> logger,
        string privateKey,
        string funderAddress,
        int signatureType = 1,
        string? l2ApiKey = null,
        string? l2ApiSecret = null,
        string? l2ApiPassphrase = null)
    {
        _httpClient = httpClient;
        _logger = logger;
        _privateKey = privateKey.Trim();
        _funderAddress = funderAddress.Trim();
        _signatureType = signatureType;

        _logger.LogInformation("PolymarketRestClient inicializado:");
        _logger.LogInformation("  PrivateKey ( primeros 10 chars): {PrivateKey}", _privateKey.Substring(0, Math.Min(10, _privateKey.Length)));
        _logger.LogInformation("  FunderAddress: {FunderAddress}", string.IsNullOrEmpty(_funderAddress) ? "[VACÍO]" : _funderAddress);
        _logger.LogInformation("  SignatureType: {SignatureType}", _signatureType);

        if (!_privateKey.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            _privateKey = "0x" + _privateKey;
        }

        _signerAddress = GetSignerAddress();

        _logger.LogInformation("  SignerAddress: {SignerAddress}", _signerAddress);

        if (string.IsNullOrEmpty(l2ApiKey) || string.IsNullOrEmpty(l2ApiSecret) || string.IsNullOrEmpty(l2ApiPassphrase))
        {
            _apiCredentials = null;
            _logger.LogInformation("Credenciales L2 no configuradas, se derivarán al usarse");
        }
        else
        {
            _apiCredentials = new ApiCredentials
            {
                ApiKey = l2ApiKey!,
                Secret = l2ApiSecret!,
                Passphrase = l2ApiPassphrase!
            };
            _logger.LogInformation("Credenciales L2 configuradas desde config");
        }
    }

    private string GetSignerAddress()
    {
        var account = new EthECKey(_privateKey);
        return account.GetPublicAddress();
    }

    public async Task<bool> EnsureApiCredentialsAsync()
    {
        lock (_lock)
        {
            if (_apiCredentials != null)
            {
                _logger.LogInformation("EnsureApiCredentialsAsync(): _apiCredentials ya existe, reutilizando");
                return true;
            }

            _logger.LogInformation("EnsureApiCredentialsAsync(): iniciando obtención de credenciales");
        }

        var success = await CreateApiKeyAsync();
        if (!success)
        {
            _logger.LogInformation("No se pudieron crear credenciales, intentando derivar...");
            success = await DeriveApiKeyAsync();
        }

        _logger.LogInformation("EnsureApiCredentialsAsync(): finalizado. _apiCredentials={NullCheck}", _apiCredentials == null ? "NULL" : "SET");
        return success;
    }

    private async Task<bool> DeriveApiKeyAsync()
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var random = new Random();
        var nonce = random.Next(1, 999999).ToString();
        var signature = CreateEip712SignatureForAuth(timestamp, nonce);
        var signatureHex = "0x" + BitConverter.ToString(signature).Replace("-", string.Empty).ToLowerInvariant();

        _logger.LogInformation("Intentando derivar API key existente con nonce={Nonce}", nonce);

        var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + "/auth/derive-api-key");
        request.Headers.Add("POLY_ADDRESS", _signerAddress);
        request.Headers.Add("POLY_SIGNATURE", signatureHex);
        request.Headers.Add("POLY_TIMESTAMP", timestamp);
        request.Headers.Add("POLY_NONCE", nonce);

        var response = await _httpClient.SendAsync(request);

        var responseContent = await response.Content.ReadAsStringAsync();
        _logger.LogInformation("Respuesta HTTP (Derive): {StatusCode}", response.StatusCode);
        _logger.LogInformation("Respuesta (Derive): {Content}", responseContent);

        if (response.IsSuccessStatusCode)
        {
            var credentials = JsonSerializer.Deserialize<ApiKeyResponse>(responseContent);

            _logger.LogInformation("Credenciales deserializadas: ApiKey={ApiKey}, SecretLength={SecretLength}, PassphraseLength={PassphraseLength}",
                credentials?.ApiKey, credentials?.Secret?.Length, credentials?.Passphrase?.Length);

            if (credentials != null && !string.IsNullOrEmpty(credentials.ApiKey))
            {
                _apiCredentials = new ApiCredentials
                {
                    ApiKey = credentials.ApiKey,
                    Secret = credentials.Secret,
                    Passphrase = credentials.Passphrase
                };
                _logger.LogInformation("Credenciales API derivadas exitosamente. _apiCredentials={NullCheck}, ApiKey={ApiKey}, SecretLength={SecretLength}, PassphraseLength={PassphraseLength}",
                    _apiCredentials == null ? "NULL" : "SET", credentials.ApiKey, credentials.Secret?.Length, credentials.Passphrase?.Length);
                return true;
            }

            _logger.LogWarning("No se pudieron derivar credenciales API. _apiCredentials={NullCheck}", _apiCredentials == null ? "NULL" : "SET");
            return false;
        }

        _logger.LogWarning("La respuesta no fue exitosa al derivar credenciales. StatusCode: {StatusCode}", response.StatusCode);
        return false;
    }

    private async Task<bool> CreateApiKeyAsync()
    {
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var random = new Random();
        var nonce = random.Next(1, 999999).ToString();
        var signature = CreateEip712SignatureForAuth(timestamp, nonce);
        var signatureHex = "0x" + BitConverter.ToString(signature).Replace("-", string.Empty).ToLowerInvariant();

        var payload = new
        {
            address = _signerAddress,
            timestamp = timestamp,
            nonce = nonce,
            signature = signatureHex,
            message = "This message attests that I control the given wallet"
        };

        var payloadJson = JsonSerializer.Serialize(payload);
        _logger.LogInformation("Enviando solicitud de API key a /auth/api-key");
        _logger.LogInformation("Payload: {Payload}", payloadJson);
        _logger.LogInformation("Signer Address: {SignerAddress}", _signerAddress);
        _logger.LogInformation("Timestamp: {Timestamp}, Nonce: {Nonce}", timestamp, nonce);
        _logger.LogInformation("Signature: {Signature}", signatureHex);

        var request = CreateL1Request("/auth/api-key", payloadJson, timestamp, nonce, signatureHex);
        var response = await _httpClient.SendAsync(request);

        var responseContent = await response.Content.ReadAsStringAsync();
        _logger.LogInformation("Respuesta HTTP (Create): {StatusCode}", response.StatusCode);
        _logger.LogInformation("Respuesta (Create): {Content}", responseContent);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogError("Error creando API key: {StatusCode} - {Error}", response.StatusCode, responseContent);
            return false;
        }

        var credentials = JsonSerializer.Deserialize<ApiKeyResponse>(responseContent);

        _logger.LogInformation("Credenciales deserializadas (Create): ApiKey={ApiKey}, SecretLength={SecretLength}, PassphraseLength={PassphraseLength}",
            credentials?.ApiKey, credentials?.Secret?.Length, credentials?.Passphrase?.Length);

        if (credentials != null && !string.IsNullOrEmpty(credentials.ApiKey))
        {
            _apiCredentials = new ApiCredentials
            {
                ApiKey = credentials.ApiKey,
                Secret = credentials.Secret,
                Passphrase = credentials.Passphrase
            };
            _logger.LogInformation("Credenciales API creadas exitosamente. _apiCredentials={NullCheck}", _apiCredentials == null ? "NULL" : "SET");
            return true;
        }
        else
        {
            _logger.LogError("La respuesta indica que no se pudieron crear las credenciales. ApiKey={ApiKey}",
                credentials?.ApiKey);
            return false;
        }
    }

    public async Task<ExecutionResult> PlaceOrderAsync(string tokenId, string side, decimal size, decimal price)
    {
        var result = new ExecutionResult();

        await EnsureApiCredentialsAsync();

        if (_apiCredentials == null)
        {
            result.Success = false;
            result.Message = "Credenciales API no disponibles";
            return result;
        }

        _logger.LogInformation($"Preparando orden: {side} {size} @ {price}");

        try
        {
            var orderResponse = await CreateAndPostOrderAsync(tokenId, side, size, price);

            if (orderResponse.Success)
            {
                result.Success = true;
                result.Message = "Orden enviada exitosamente";
                result.OrderId = orderResponse.OrderId;
                result.ExecutedSize = size;
                result.ExecutedPrice = price;
            }
            else
            {
                result.Success = false;
                result.Message = orderResponse.Error ?? "Error desconocido";
                result.ErrorDetails = $"API Error: {result.Message}";
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.Message = $"Excepción: {ex.Message}";
            result.ErrorDetails = ex.ToString();
            _logger.LogError(ex, "Error ejecutando trade");
        }

        return result;
    }

    private async Task<OrderResponse> CreateAndPostOrderAsync(string tokenId, string side, decimal size, decimal price)
    {
        var salt = GetRandomSalt();
        var isBuy = side.ToUpper() == "BUY";
        var sideValue = isBuy ? 0 : 1;

        var makerAmount = isBuy ? size * price : size;
        var takerAmount = isBuy ? size : size * price;
        var expiration = "0";
        var feeRateBps = "0";

        var signature = CreateEip712SignatureForOrder(salt, makerAmount, takerAmount, expiration, feeRateBps, sideValue, tokenId);
        var signatureHex = "0x" + BitConverter.ToString(signature).Replace("-", string.Empty).ToLowerInvariant();

        var orderPayload = new
        {
            salt = salt,
            maker = _funderAddress,
            signer = _signerAddress,
            taker = "0x0000000000000000000000000000000000",
            tokenId = tokenId,
            makerAmount = FormatTokenAmount(makerAmount),
            takerAmount = FormatTokenAmount(takerAmount),
            expiration = expiration,
            nonce = "0",
            feeRateBps = feeRateBps,
            side = sideValue,
            signatureType = _signatureType,
            signature = signatureHex
        };

        var payload = JsonSerializer.Serialize(new { order = orderPayload });
        var request = CreateL2Request("/order", payload);
        var response = await _httpClient.SendAsync(request);

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            return new OrderResponse
            {
                Success = false,
                Error = $"HTTP {response.StatusCode}: {error}"
            };
        }

        var resultContent = await response.Content.ReadAsStringAsync();
        var orderResult = JsonSerializer.Deserialize<PolymarketOrderResult>(resultContent);

        return new OrderResponse
        {
            Success = orderResult?.Success ?? false,
            OrderId = orderResult?.OrderId ?? string.Empty,
            Error = orderResult?.ErrorMsg ?? string.Empty
        };
    }

    private string GetExchangeContract()
    {
        return _chainId == 137
            ? "0x4bFb41d5B3570DeFd03C39a9A4D8dE6B8B8982E"
            : "0xd91E80cF2E7be162c6513ceD06f1dD0dA35296";
    }

    private string FormatTokenAmount(decimal amount)
    {
        var scaled = amount * 1000000m;
        return decimal.Truncate(scaled).ToString();
    }

    private ulong GetRandomSalt()
    {
        var random = new Random();
        var bytes = new byte[8];
        random.NextBytes(bytes);
        return BitConverter.ToUInt64(bytes, 0);
    }

    private byte[] CreateEip712SignatureForAuth(string timestamp, string nonce)
    {
        var typedData = $@"{{
            ""types"": {{
                ""EIP712Domain"": [
                    {{""name"": ""name"", ""type"": ""string""}},
                    {{""name"": ""version"", ""type"": ""string""}},
                    {{""name"": ""chainId"", ""type"": ""uint256""}}
                ],
                ""ClobAuth"": [
                    {{""name"": ""address"", ""type"": ""address""}},
                    {{""name"": ""timestamp"", ""type"": ""string""}},
                    {{""name"": ""nonce"", ""type"": ""uint256""}},
                    {{""name"": ""message"", ""type"": ""string""}}
                ]
            }},
            ""primaryType"": ""ClobAuth"",
            ""domain"": {{
                ""name"": ""ClobAuthDomain"",
                ""version"": ""1"",
                ""chainId"": {_chainId}
            }},
            ""message"": {{
                ""address"": ""{_signerAddress}"",
                ""timestamp"": ""{timestamp}"",
                ""nonce"": ""{nonce}"",
                ""message"": ""This message attests that I control the given wallet""
            }}
        }}";

        var eip712Signer = new Eip712TypedDataSigner();
        var signature = eip712Signer.SignTypedDataV4(typedData, new EthECKey(_privateKey));
        return signature.HexToByteArray();
    }

    private byte[] CreateEip712SignatureForOrder(ulong salt, decimal makerAmount, decimal takerAmount, string expiration, string feeRateBps, int sideValue, string tokenId)
    {
        var orderData = JsonSerializer.Serialize(new
        {
            maker = _funderAddress,
            taker = "0x0000000000000000000000000000000",
            token = tokenId,
            makerAmount = FormatTokenAmount(makerAmount),
            takerAmount = FormatTokenAmount(takerAmount),
            expiration = expiration,
            nonce = "0",
            salt = salt.ToString(),
            feeRateBps = feeRateBps,
            side = sideValue,
            signatureType = _signatureType
        });

        var hash = ComputeKeccak256(orderData);
        var account = new EthECKey(_privateKey);
        return account.SignAndCalculateV(hash).ToDER();
    }

    private byte[] ComputeKeccak256(string data)
    {
        var keccak = new Sha3Keccack();
        return keccak.CalculateHash(Encoding.UTF8.GetBytes(data));
    }

    private async Task<decimal> GetPolygonBalanceAsync()
    {
        try
        {
            var polygonRpcUrl = "https://polygon-bor.publicnode.com";
            var web3 = new Web3(polygonRpcUrl);
            var usdcContractAddress = "0x2791Bca1f2de4661ED88A30C99A7a9449Aa84174";

            var contract = web3.Eth.GetContract("function balanceOf(address owner) view returns (uint256)", usdcContractAddress);
            var balanceFunction = contract.GetFunction("balanceOf");
            var balanceWei = await balanceFunction.CallAsync<BigInteger>(_signerAddress);
            var balanceUsdc = (decimal)(double)balanceWei / 1000000m;
            return balanceUsdc;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error obteniendo balance de Polygon L1");
            return 0m;
        }
    }

    public async Task<BalanceInfoResult> GetDetailedBalanceAsync()
    {
        var result = new BalanceInfoResult();

        _logger.LogInformation("GetDetailedBalanceAsync(): iniciando. _apiCredentials={NullCheck}", _apiCredentials == null ? "NULL" : "SET");

        var balanceL1 = await GetPolygonBalanceAsync();
        result.BalanceL1 = balanceL1;
        _logger.LogInformation("Balance L1 (Polygon): {Balance} USDC", balanceL1);

        _logger.LogInformation("GetDetailedBalanceAsync(): iniciando EnsureApiCredentialsAsync()...");
        var credentialsObtained = await EnsureApiCredentialsAsync();
        _logger.LogInformation("GetDetailedBalanceAsync(): EnsureApiCredentialsAsync() retornó: {Result}", credentialsObtained);
        _logger.LogInformation("GetDetailedBalanceAsync(): _apiCredentials={NullCheck}", _apiCredentials == null ? "NULL" : "SET");

        if (_apiCredentials == null)
        {
            result.Success = false;
            result.Message = "Credenciales L2 no inicializadas. Ejecuta un trade primero para obtener credenciales API.";
            result.DebugInfo = "_apiCredentials == null después de EnsureApiCredentialsAsync()";
            result.BalanceL2 = 0m;
            return result;
        }

        try
        {
            var basePath = "/balance-allowance";
            var fullPath = $"{basePath}?asset_type=COLLATERAL&signature_type={_signatureType}";
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            var method = "GET";
            var signData = timestamp + method + basePath;

            _logger.LogInformation("Balance: Timestamp={Timestamp}, Method={Method}, BasePath={BasePath}, FullPath={FullPath}", timestamp, method, basePath, fullPath);
            _logger.LogInformation("Balance: SignData={SignData}", signData);

            var secretBytes = Convert.FromBase64String(_apiCredentials.Secret.Replace('-', '+').Replace('_', '/'));
            using var hmac = new HMACSHA256(secretBytes);
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signData));
            var signature = Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_');

            _logger.LogInformation("Balance: Signature={Signature}", signature);
            _logger.LogInformation("Balance: ApiKey={ApiKey}, Address={Address}", _apiCredentials.ApiKey, _signerAddress);

            var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + fullPath);
            request.Headers.Add("POLY_ADDRESS", _signerAddress);
            request.Headers.Add("POLY_SIGNATURE", signature);
            request.Headers.Add("POLY_TIMESTAMP", timestamp);
            request.Headers.Add("POLY_API_KEY", _apiCredentials.ApiKey);
            request.Headers.Add("POLY_PASSPHRASE", _apiCredentials.Passphrase);

            _logger.LogInformation("Request: Method=GET, FullUrl={FullUrl}", _baseUrl + fullPath);
            foreach (var header in request.Headers)
            {
                _logger.LogInformation("Header: {Key}={Value}", header.Key, string.Join(",", header.Value));
            }

            var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                _logger.LogError("Error HTTP al obtener balance: {StatusCode} - {ErrorContent}",
                    response.StatusCode, errorContent);

                result.Success = false;
                result.Message = $"Error HTTP {response.StatusCode}";
                result.DebugInfo = errorContent;
                result.BalanceL2 = 0m;
                return result;
            }

            var content = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            _logger.LogInformation("Respuesta API balance: {Content}", content);

            var balanceData = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(content);

            _logger.LogInformation("BalanceData: {NullCheck}, Keys: {Keys}",
                balanceData == null ? "NULL" : "SET",
                balanceData != null ? "[]" : string.Join(", ", balanceData.Keys));

            if (balanceData != null && balanceData.ContainsKey("balance"))
            {
                var balanceStr = balanceData["balance"].GetString();
                var balance = decimal.Parse(balanceStr!);
                result.BalanceL2 = balance / 1000000m;
                result.Success = true;
                result.Message = "Balances obtenidos exitosamente";
                _logger.LogInformation("Balance L2 (Polymarket): {Balance} USDC", result.BalanceL2);
            }
            else
            {
                _logger.LogWarning("Respuesta API no contiene clave 'balance'. Contenido: {Content}", content);
                result.Success = false;
                result.Message = "La respuesta API no contiene balance";
                result.DebugInfo = balanceData != null ? $"Keys en respuesta: {string.Join(", ", balanceData.Keys)}" : "balanceData es null";
                result.BalanceL2 = 0m;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error obteniendo balance L2");
            result.Success = false;
            result.Message = $"Excepción: {ex.Message}";
            result.DebugInfo = ex.ToString();
            result.BalanceL2 = 0m;
        }

        return result;
    }

    private HttpRequestMessage CreateL1Request(string path, string content, string timestamp, string nonce, string signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path);
        request.Content = new StringContent(content, Encoding.UTF8, "application/json");

        request.Headers.Add("POLY_ADDRESS", _signerAddress);
        request.Headers.Add("POLY_SIGNATURE", signature);
        request.Headers.Add("POLY_TIMESTAMP", timestamp);
        request.Headers.Add("POLY_NONCE", nonce);

        return request;
    }

    private HttpRequestMessage CreateL2Request(string path, string content)
    {
        if (_apiCredentials == null)
        {
            throw new InvalidOperationException("API credentials not initialized");
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var method = "POST";
        var signData = timestamp + method + path + content;

        var secretBytes = Convert.FromBase64String(_apiCredentials.Secret.Replace('-', '+').Replace('_', '/'));
        using var hmac = new HMACSHA256(secretBytes);
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signData));
        var signature = Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_');

        _logger.LogInformation("CreateL2Request: Method={Method}, Path={Path}, Content={Content}", method, path, content);
        _logger.LogInformation("  SignData={SignData}", signData);
        _logger.LogInformation("  HMAC Signature={Signature}", signature);
        _logger.LogInformation("  ApiKey={ApiKey}", _apiCredentials.ApiKey);
        _logger.LogInformation("  Address={Address}", _signerAddress);
        _logger.LogInformation("  Timestamp={Timestamp}", timestamp);

        var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + path);
        request.Content = new StringContent(content, Encoding.UTF8, "application/json");
        request.Headers.Add("POLY_ADDRESS", _signerAddress);
        request.Headers.Add("POLY_SIGNATURE", signature);
        request.Headers.Add("POLY_TIMESTAMP", timestamp);
        request.Headers.Add("POLY_API_KEY", _apiCredentials.ApiKey);
        request.Headers.Add("POLY_PASSPHRASE", _apiCredentials.Passphrase);

        return request;
    }

    private HttpRequestMessage CreateL2Request(string path)
    {
        if (_apiCredentials == null)
        {
            throw new InvalidOperationException("API credentials not initialized");
        }

        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var method = "GET";

        var queryIndex = path.IndexOf('?');
        var basePath = queryIndex >= 0 ? path.Substring(0, queryIndex) : path;
        var signData = timestamp + method + basePath;

        _logger.LogInformation("Firmando solicitud L2 con: Timestamp={Timestamp}, Method={Method}, BasePath={BasePath}, FullPath={FullPath}", timestamp, method, basePath, path);
        _logger.LogInformation("SignData={SignData}", signData);

        var secretBytes = Convert.FromBase64String(_apiCredentials.Secret.Replace('-', '+').Replace('_', '/'));
        using var hmac = new HMACSHA256(secretBytes);
        var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signData));
        var signature = Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_');

        _logger.LogInformation("HMAC Signature={Signature}", signature);

        var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + path);
        request.Headers.Add("POLY_ADDRESS", _signerAddress);
        request.Headers.Add("POLY_SIGNATURE", signature);
        request.Headers.Add("POLY_TIMESTAMP", timestamp);
        request.Headers.Add("POLY_API_KEY", _apiCredentials.ApiKey);
        request.Headers.Add("POLY_PASSPHRASE", _apiCredentials.Passphrase);

        _logger.LogInformation("Request: Method=GET, FullPath={FullPath}, Address={Address}, ApiKey={ApiKey}", path, _signerAddress, _apiCredentials.ApiKey);

        return request;
    }

    private string CreateL1Signature(string content)
    {
        var signature = CreateEip712SignatureForAuth(DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), "0");
        return "0x" + BitConverter.ToString(signature).Replace("-", string.Empty).ToLowerInvariant();
    }

    public async Task<decimal> GetBalanceAsync()
    {
        await EnsureApiCredentialsAsync();

        if (_apiCredentials == null)
        {
            _logger.LogInformation("Credenciales API no disponibles. _apiCredentials es null");
            return 0m;
        }

        try
        {
            var basePath = "/balance-allowance";
            var fullPath = $"{basePath}?asset_type=COLLATERAL&signature_type={_signatureType}";
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            var method = "GET";
            var signData = timestamp + method + basePath;

            var secretBytes = Convert.FromBase64String(_apiCredentials.Secret.Replace('-', '+').Replace('_', '/'));
            using var hmac = new HMACSHA256(secretBytes);
            var hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(signData));
            var signature = Convert.ToBase64String(hash).Replace('+', '-').Replace('/', '_');

            var request = new HttpRequestMessage(HttpMethod.Get, _baseUrl + fullPath);
            request.Headers.Add("POLY_ADDRESS", _signerAddress);
            request.Headers.Add("POLY_SIGNATURE", signature);
            request.Headers.Add("POLY_TIMESTAMP", timestamp);
            request.Headers.Add("POLY_API_KEY", _apiCredentials.ApiKey);
            request.Headers.Add("POLY_PASSPHRASE", _apiCredentials.Passphrase);

            var response = await _httpClient.SendAsync(request);

            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                _logger.LogError("Error HTTP al obtener balance: {StatusCode} - {ErrorContent}", response.StatusCode, errorContent);
                return 0m;
            }

            var content = await response.Content.ReadAsStringAsync();
            _logger.LogInformation("Respuesta API balance: {Content}", content);
            var balanceData = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(content);

            if (balanceData != null && balanceData.ContainsKey("balance"))
            {
                var balanceStr = balanceData["balance"].GetString();
                var balance = decimal.Parse(balanceStr!);
                _logger.LogInformation("Balance obtenido exitosamente: {Balance} USDC", balance / 1000000m);
                return balance / 1000000m;
            }

            _logger.LogWarning("Respuesta API no contiene clave 'balance'. Contenido: {Content}", content);
            return 0m;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error obteniendo balance");
            return 0m;
        }
    }

    private class ApiCredentials
    {
        public string ApiKey { get; set; } = string.Empty;
        public string Secret { get; set; } = string.Empty;
        public string Passphrase { get; set; } = string.Empty;
    }

    private class ApiKeyResponse
    {
        [JsonPropertyName("apiKey")]
        public string ApiKey { get; set; } = string.Empty;
        [JsonPropertyName("secret")]
        public string Secret { get; set; } = string.Empty;
        [JsonPropertyName("passphrase")]
        public string Passphrase { get; set; } = string.Empty;
    }

    private class PolymarketOrderResult
    {
        public bool Success { get; set; }
        public string OrderId { get; set; } = string.Empty;
        public string ErrorMsg { get; set; } = string.Empty;
    }

    private class OrderResponse
    {
        public bool Success { get; set; }
        public string OrderId { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
    }

    private class BalanceResponse
    {
        public List<BalanceInfo> Balances { get; set; } = new();
    }

    private class BalanceInfo
    {
        public string TokenId { get; set; } = string.Empty;
        public decimal Total { get; set; }
    }

    public class BalanceInfoResult
    {
        public bool Success { get; set; }
        public decimal BalanceL2 { get; set; }
        public decimal BalanceL1 { get; set; }
        public string Message { get; set; } = string.Empty;
        public string DebugInfo { get; set; } = string.Empty;
    }
}
