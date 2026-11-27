using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ControleGastos.Web.Services;

public sealed class PluggyOpenFinanceService
{
    public const string DefaultBaseUrl = "https://api.pluggy.ai";
    private readonly HttpClient _http;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public PluggyOpenFinanceService(HttpMessageHandler? handler = null, string? baseUrl = null)
    {
        _http = handler is not null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _http.BaseAddress = new Uri((baseUrl ?? DefaultBaseUrl).TrimEnd('/') + "/");
        _http.Timeout = TimeSpan.FromSeconds(30);
    }

    public async Task<string> AuthenticateAsync(string clientId, string clientSecret, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentException("Informe o Client ID e o Client Secret da Pluggy.");
        }

        using var resp = await _http.PostAsJsonAsync("auth", new { clientId, clientSecret }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Falha na autenticação Pluggy ({(int)resp.StatusCode}): {Truncate(body, 160)}");
        }

        PluggyAuthResponse? data = await resp.Content.ReadFromJsonAsync<PluggyAuthResponse>(JsonOpts, ct);
        if (string.IsNullOrWhiteSpace(data?.ApiKey))
        {
            throw new InvalidOperationException("A Pluggy não retornou uma apiKey válida.");
        }
        return data.ApiKey;
    }

    public async Task<(string AccessToken, string ConnectUrl)> CreateConnectTokenAsync(
        string clientId, string clientSecret, string? itemId = null, CancellationToken ct = default)
    {
        string apiKey = await AuthenticateAsync(clientId, clientSecret, ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, "connect_token");
        req.Headers.Add("X-API-KEY", apiKey);

        object payload = string.IsNullOrWhiteSpace(itemId)
            ? new { options = new { avoidDuplicates = true } }
            : new { itemId = itemId.Trim(), options = new { avoidDuplicates = true } };

        req.Content = JsonContent.Create(payload);

        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Erro ao gerar Connect Token ({(int)resp.StatusCode}): {Truncate(body, 160)}");
        }

        PluggyConnectTokenResponse? data = await resp.Content.ReadFromJsonAsync<PluggyConnectTokenResponse>(JsonOpts, ct);
        if (string.IsNullOrWhiteSpace(data?.AccessToken))
        {
            throw new InvalidOperationException("Connect Token não retornado pela Pluggy.");
        }

        string url = "https://connect.pluggy.ai/?connect_token=" + Uri.EscapeDataString(data.AccessToken);
        return (data.AccessToken, url);
    }

    public async Task<List<RawImportedTransaction>> FetchItemTransactionsAsync(
        string clientId, string clientSecret, string itemId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(itemId))
        {
            throw new ArgumentException("Item ID da conexão bancária inválido.");
        }

        string apiKey = await AuthenticateAsync(clientId, clientSecret, ct);
        List<PluggyAccountDto> accounts = await GetAccountsAsync(apiKey, itemId.Trim(), ct);

        var allRaw = new List<RawImportedTransaction>();
        string fromStr = fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string toStr = toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        foreach (PluggyAccountDto account in accounts)
        {
            if (string.IsNullOrWhiteSpace(account.Id)) continue;
            bool isCredit = string.Equals(account.Type, "CREDIT", StringComparison.OrdinalIgnoreCase);

            string? cursor = null;
            for (int page = 0; page < 20; page++)
            {
                string url = $"v2/transactions?accountId={Uri.EscapeDataString(account.Id)}&from={fromStr}&to={toStr}&pageSize=100";
                if (!string.IsNullOrEmpty(cursor))
                {
                    url += "&after=" + Uri.EscapeDataString(cursor);
                }

                using var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.Add("X-API-KEY", apiKey);

                using var resp = await _http.SendAsync(req, ct);
                if (!resp.IsSuccessStatusCode)
                {
                    string body = await resp.Content.ReadAsStringAsync(ct);
                    throw new InvalidOperationException($"Erro ao buscar transações na Pluggy ({(int)resp.StatusCode}): {Truncate(body, 160)}");
                }

                PluggyTransactionsPageDto? pageDto = await resp.Content.ReadFromJsonAsync<PluggyTransactionsPageDto>(JsonOpts, ct);
                if (pageDto?.Results is null || pageDto.Results.Count == 0) break;

                foreach (PluggyTxDto tx in pageDto.Results)
                {
                    if (string.IsNullOrWhiteSpace(tx.Id) || tx.Amount == 0m) continue;
                    if (!TryParsePluggyDate(tx.Date, out DateOnly d)) continue;

                    // Na Pluggy, valores de DEBIT ou negativos representam saída; em cartão CREDIT, despesas também vêm positivas em alguns conectores ou como DEBIT
                    decimal signed = tx.Amount;
                    if (string.Equals(tx.Type, "DEBIT", StringComparison.OrdinalIgnoreCase) && signed > 0m)
                    {
                        signed = -signed;
                    }
                    else if (string.Equals(tx.Type, "CREDIT", StringComparison.OrdinalIgnoreCase) && signed < 0m)
                    {
                        signed = Math.Abs(signed);
                    }

                    string desc = string.IsNullOrWhiteSpace(tx.Description) ? "Transação Open Finance" : tx.Description.Trim();
                    allRaw.Add(new RawImportedTransaction("pluggy_" + tx.Id, d, desc, signed, isCredit));
                }

                cursor = pageDto.Next;
                if (string.IsNullOrWhiteSpace(cursor)) break;
            }
        }

        return allRaw;
    }

    private async Task<List<PluggyAccountDto>> GetAccountsAsync(string apiKey, string itemId, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"accounts?itemId={Uri.EscapeDataString(itemId)}");
        req.Headers.Add("X-API-KEY", apiKey);

        using var resp = await _http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException($"Erro ao consultar contas na Pluggy ({(int)resp.StatusCode}): {Truncate(body, 160)}");
        }

        PluggyAccountsResponse? data = await resp.Content.ReadFromJsonAsync<PluggyAccountsResponse>(JsonOpts, ct);
        return data?.Results ?? [];
    }

    private static bool TryParsePluggyDate(string? raw, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 10) return false;
        return DateOnly.TryParseExact(raw[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private sealed class PluggyAuthResponse
    {
        [JsonPropertyName("apiKey")]
        public string? ApiKey { get; set; }
    }

    private sealed class PluggyConnectTokenResponse
    {
        [JsonPropertyName("accessToken")]
        public string? AccessToken { get; set; }
    }

    private sealed class PluggyAccountsResponse
    {
        [JsonPropertyName("results")]
        public List<PluggyAccountDto>? Results { get; set; }
    }

    private sealed class PluggyAccountDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }

    private sealed class PluggyTransactionsPageDto
    {
        [JsonPropertyName("results")]
        public List<PluggyTxDto>? Results { get; set; }

        [JsonPropertyName("next")]
        public string? Next { get; set; }
    }

    private sealed class PluggyTxDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("amount")]
        public decimal Amount { get; set; }

        [JsonPropertyName("date")]
        public string? Date { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }
}
