# AGENTS.md - Polymarket Trade Replica Monitor

Coding guidelines for agentic contributors working on this .NET 9.0 C# project.

## Build/Test Commands

```bash
dotnet build              # Build the project (warnings are expected from NU1608)
dotnet run                # Run the application (dry-run mode by default)
dotnet run -c Release     # Run in release mode
dotnet clean              # Clean build artifacts
```

**No test framework is configured.** If adding tests, use xUnit with `dotnet new xunit`.
There is no linter or formatter configured; follow the style conventions below.

## Project Structure

```
/
├── Program.cs                      # Entry point, DI registration, config loading
├── config.json                     # Runtime configuration (trading, risk, replication)
├── .env.example                    # Template for sensitive env vars
├── Models/
│   └── BuildResult.cs              # Build result DTOs (namespace: mcp_dotnet.Models)
├── Monitor/
│   ├── PolymarketMonitor.cs        # BackgroundService - polls for trades, drives replication
│   ├── Models/
│   │   ├── Trade.cs                # External API model (camelCase props)
│   │   ├── Activity.cs             # External API model (camelCase props)
│   │   ├── ExecutionResult.cs      # Internal result model (PascalCase props)
│   │   └── ReplicaTrade.cs         # Internal domain model (PascalCase props)
│   └── Services/
│       ├── ConfigurationService.cs # TradingConfiguration + supporting config classes
│       ├── PolymarketService.cs    # Data API client (read-only, public endpoints)
│       ├── PolymarketRestClient.cs # CLOB API client (order placement, balance, auth)
│       └── PolymarketTradingService.cs # Replication logic, rate limiting, summary
├── Trading/
│   ├── ITradeExecutor.cs           # Strategy interface
│   ├── DryRunTradeExecutor.cs      # Simulated execution (default)
│   └── RealTradeExecutor.cs        # Live execution via PolymarketRestClient
└── Risk/
    ├── IRiskManager.cs             # Risk interface + RiskCheckResult
    ├── SimpleRiskManager.cs        # Daily loss tracking, emergency stop
    └── RiskSettings.cs             # Risk config POCO
```

## Code Style Guidelines

### Namespaces and Imports

- **File-scoped namespaces**: `namespace PolymarketMonitor.Services;`
- Root namespace: `PolymarketMonitor` (set in .csproj `<RootNamespace>`)
- Sub-namespaces: `.Models`, `.Services`, `.Trading`, `.Risk`
- Import order: `System.*` → `Microsoft.*` → project namespaces
- Implicit usings are enabled; explicit `using` only when needed

### Formatting

- 4-space indentation
- **Allman brace style** throughout: opening brace on its own line for classes, methods, if/else, try/catch
- File-scoped namespaces (no braces for namespace)
- Keep lines under 120 characters
- No trailing whitespace

### Naming Conventions

| Element              | Convention         | Examples                                    |
|----------------------|--------------------|---------------------------------------------|
| Classes              | PascalCase         | `TradingConfiguration`, `SimpleRiskManager` |
| Interfaces           | `I` + PascalCase   | `ITradeExecutor`, `IRiskManager`            |
| Methods              | PascalCase         | `LoadConfiguration()`, `GetBalanceAsync()`  |
| Async methods        | `...Async` suffix  | `ExecuteReplicaAsync()`, `ValidateTradeAsync()` |
| Public properties    | PascalCase         | `TradingEnabled`, `MaxTradeSizeUsdc`        |
| Private fields       | `_camelCase`       | `_logger`, `_tradeExecutor`, `_lock`        |
| Local variables      | camelCase          | `userAddress`, `tradingConfig`, `balanceL1` |
| Private nested classes| PascalCase        | `ApiCredentials`, `OrderResponse`           |

### Types and Literals

- `decimal` with `m` suffix for all financial values: `100.0m`, `0.5m`, `0m`
- `double` for non-financial ratios: `0.01`, `0.95`
- `string?` for nullable reference types (nullability is enabled)
- `string.Empty` for default string values (not `""`)
- Interpolated strings for formatting: `$"Balance: ${value:F2} USDC"`
- `System.Text.Json` for serialization (not Newtonsoft.Json)
  - `JsonPropertyName` attribute for external API DTOs
  - `PropertyNameCaseInsensitive = true` for deserialization options
- Collection initialization: `new List<T>()`, `new Dictionary<K,V>()`

### Property Conventions for Models

- **External API models** (`Trade`, `Activity`): camelCase properties matching JSON directly  
  e.g., `public string proxyWallet { get; set; }`, `public decimal price { get; set; }`
- **Internal domain models** (`ReplicaTrade`, `ExecutionResult`): PascalCase properties  
  e.g., `public string TokenId { get; set; }`, `public bool Success { get; set; }`
- Computed properties via expression bodies: `public decimal Value => Size * Price;`
- Default values on properties: `public string Name { get; set; } = string.Empty;`

### Error Handling

- Try-catch around external calls (HTTP, crypto signing)
- Return result objects with `Success`/`Allowed` bool + `Message`/`Reason` + `ErrorDetails`
- Structured logging: `_logger.LogError(ex, "message {Param}", value)`
- Never log secrets (private keys, API secrets) — only log truncated prefixes
- Throw `InvalidOperationException` for invalid state (e.g., missing credentials)

### Dependency Injection

- Constructor injection for all services
- Registration in `Program.cs`:
  - `AddSingleton<T>()` for stateless/shared services
  - `AddSingleton<T>(sp => ...)` factory pattern for services needing config
  - `AddHttpClient()` for HttpClient (not `AddSingleton<HttpClient>()`)
  - `AddHostedService<T>()` for the Monitor background service
- Interfaces for strategy pattern: `ITradeExecutor`, `IRiskManager`

### Async/Await

- All async methods return `Task` or `Task<T>` with `Async` suffix
- Always `await` async calls; no `.Result` or `.Wait()` (except in some balance code)
- Use `Task.CompletedTask` and `Task.FromResult<T>()` for synchronous implementations
- Pass `CancellationToken` through from `ExecuteAsync` to child operations
- Use `Task.Delay()` with `CancellationToken` for polling intervals

### Thread Safety

- Use `private readonly object _lock = new();` for critical sections
- `lock (_lock) { ... }` around shared mutable state (rate-limit counters)
- Avoid shared mutable state where possible

### Configuration

- Loaded from `config.json` + environment variables (env vars override JSON)
- Nested keys use `__` separator: `TradingWallet__PrivateKey=...`
- Provide default values: `GetValue<int>("Key", defaultValue)`
- Sensitive values via env vars only — never commit to git
- Configuration classes: `TradingConfiguration`, `ReplicationSettings`, `RiskSettings`, `LogSettings`

### Console Output

- Emojis for visual status indicators in console output
- `Console.ForegroundColor` / `Console.ResetColor()` for colored output
- Box-drawing characters for summaries: `═════════`
- Console for user-facing info; `ILogger` for technical/debug details

### Cryptographic Operations

- `Nethereum.Signer.EthECKey` for Ethereum key operations
- EIP-712 typed data signing via `Eip712TypedDataSigner.SignTypedDataV4()`
- HMAC-SHA256 for L2 API request signing (base64-encoded secrets)
- Private keys must have `0x` prefix for EthECKey initialization

## Architecture Notes

- **BackgroundService**: `Monitor` polls Polymarket APIs on a configurable interval
- **Strategy Pattern**: `ITradeExecutor` → `DryRunTradeExecutor` (default) / `RealTradeExecutor`
- **Risk Management**: `IRiskManager` validates trades before execution; emergency stop on daily loss limit
- **Rate Limiting**: `PolymarketTradingService` enforces per-hour and per-interval trade limits
- **API Layers**: `PolymarketService` (data API, read-only) + `PolymarketRestClient` (CLOB API, authenticated)
- **Auth Flow**: L1 auth (EIP-712 signature) → derive/create API key → L2 auth (HMAC-SHA256)

## Important Safety Rules

- **DryRun is the default** — no real trades without explicit `"ExecutionMode": "Real"` in config
- Risk limits enforced before every trade execution
- Private keys, API secrets, and credentials NEVER committed to git
- `.env` is gitignored; use `.env.example` as template
- Emergency stop activates automatically when daily loss limit is reached
