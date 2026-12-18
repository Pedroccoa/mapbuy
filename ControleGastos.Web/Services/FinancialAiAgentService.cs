using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

public sealed class FinancialAiAgentService
{
    public const string ProviderOffline = "offline";
    public const string ProviderGemini = "gemini";
    public const string ProviderOpenAi = "openai";
    public const string ProviderOllama = "ollama";

    public const string DefaultGeminiBaseUrl = "https://generativelanguage.googleapis.com/v1beta";
    public const string DefaultOpenAiBaseUrl = "https://api.openai.com/v1";
    public const string DefaultOllamaBaseUrl = "http://127.0.0.1:11434";

    public const string DefaultGeminiModel = "gemini-3.5-flash-lite";
    public const string DefaultOpenAiModel = "gpt-4o-mini";
    public const string DefaultOllamaModel = "llama3.2";

    private const int MaxHistoryItems = 24;
    private const int MaxHistoryTurnsSent = 10;
    private const int MaxPendingActions = 40;
    private const int MaxQuestionLength = 1000;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] DefaultSuggestedFollowUps =
    [
        "Analise meus gastos deste mês",
        "Onde posso cortar custos sem sofrer?",
        "Quanto preciso guardar por mês?",
        "Lançar R$ 45 de almoço no Pix"
    ];

    private readonly HttpClient _http;
    private readonly object _sync = new();
    private readonly List<AgentHistoryMessageDto> _history = [];
    private readonly Dictionary<string, PendingActionRecord> _pendingActions = new(StringComparer.Ordinal);

    public FinancialAiAgentService(HttpMessageHandler? handler = null)
    {
        _http = handler is not null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(45);
    }

    public static AiAgentStatusDto BuildStatus(AiAgentConfigModel? cfg)
    {
        string provider = NormalizeProvider(cfg?.Provider);
        string apiKey = (cfg?.ApiKey ?? "").Trim();
        bool hasKey = !string.IsNullOrEmpty(apiKey);
        string model = string.IsNullOrWhiteSpace(cfg?.Model) ? GetDefaultModel(provider) : cfg!.Model.Trim();
        string baseUrl = string.IsNullOrWhiteSpace(cfg?.BaseUrl) ? GetDefaultBaseUrl(provider) : cfg!.BaseUrl.Trim();
        string instructions = (cfg?.SystemInstructions ?? "").Trim();

        bool isConfigured = provider switch
        {
            ProviderGemini => hasKey,
            ProviderOpenAi => hasKey,
            ProviderOllama => !string.IsNullOrWhiteSpace(baseUrl) && !string.IsNullOrWhiteSpace(model),
            _ => false
        };

        return new AiAgentStatusDto(
            provider,
            GetProviderLabel(provider),
            isConfigured,
            hasKey,
            MaskSecret(apiKey),
            model,
            baseUrl,
            instructions,
            cfg?.PersistHistory ?? true);
    }

    public static AiAgentConfigModel NormalizeAndValidateConfig(AiAgentConfigModel? existing, AiAgentConfigInput input)
    {
        string rawProvider = (input.Provider ?? "").Trim().ToLowerInvariant();
        if (rawProvider is not (ProviderOffline or ProviderGemini or ProviderOpenAi or ProviderOllama))
        {
            throw new ArgumentException("Provedor inválido. Escolha: offline, gemini, openai ou ollama.");
        }

        string apiKey = (input.ApiKey ?? "").Trim();
        if (string.IsNullOrEmpty(apiKey) && input.KeepExistingApiKey && existing is not null
            && string.Equals(NormalizeProvider(existing.Provider), rawProvider, StringComparison.Ordinal))
        {
            apiKey = (existing.ApiKey ?? "").Trim();
        }

        string model = (input.Model ?? "").Trim();
        if (string.IsNullOrEmpty(model))
        {
            model = GetDefaultModel(rawProvider);
        }
        if (model.Length > 100) model = model[..100];

        string baseUrl = (input.BaseUrl ?? "").Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl))
        {
            baseUrl = GetDefaultBaseUrl(rawProvider);
        }
        if (!string.IsNullOrEmpty(baseUrl))
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? parsed)
                || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                throw new ArgumentException("A URL base deve começar com http:// ou https://.");
            }
        }

        string instructions = (input.SystemInstructions ?? "").Trim();
        if (instructions.Length > 600) instructions = instructions[..600];

        if (rawProvider == ProviderOffline)
        {
            return new AiAgentConfigModel
            {
                Provider = ProviderOffline,
                ApiKey = "",
                Model = "",
                BaseUrl = "",
                SystemInstructions = instructions,
                PersistHistory = input.PersistHistory,
                SavedHistory = input.PersistHistory ? (existing?.SavedHistory ?? []) : []
            };
        }

        if (rawProvider is ProviderGemini or ProviderOpenAi && string.IsNullOrEmpty(apiKey))
        {
            throw new ArgumentException($"Informe a API Key para usar o provedor {GetProviderLabel(rawProvider)}.");
        }

        return new AiAgentConfigModel
        {
            Provider = rawProvider,
            ApiKey = rawProvider == ProviderOllama ? "" : apiKey,
            Model = model,
            BaseUrl = baseUrl,
            SystemInstructions = instructions,
            PersistHistory = input.PersistHistory,
            SavedHistory = input.PersistHistory ? (existing?.SavedHistory ?? []) : []
        };
    }

    public async Task TestConnectionAsync(AiAgentConfigModel cfg, CancellationToken ct = default)
    {
        AiAgentStatusDto status = BuildStatus(cfg);
        if (status.Provider == ProviderOffline) return;
        if (!status.IsConfigured)
        {
            throw new ArgumentException($"Configuração incompleta para {status.ProviderLabel}.");
        }

        const string sys = "Você é um assistente de teste. Responda apenas com JSON: {\"ok\": true}.";
        var turns = new List<(string Role, string Content)> { ("user", "Responda OK.") };
        string raw = await CallProviderAsync(cfg, sys, turns, ct);
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new InvalidOperationException($"{status.ProviderLabel} retornou uma resposta vazia.");
        }
    }

    public void ClearSessionState()
    {
        lock (_sync)
        {
            _history.Clear();
            _pendingActions.Clear();
        }
    }

    public void HydrateHistoryFromVault(VaultState state)
    {
        if (state.AiAgent?.PersistHistory != true || state.AiAgent.SavedHistory is not { Count: > 0 }) return;
        lock (_sync)
        {
            if (_history.Count > 0) return;
            foreach (AgentHistoryMessageDto msg in state.AiAgent.SavedHistory.TakeLast(MaxHistoryItems))
            {
                _history.Add(msg);
            }
        }
    }

    public List<AgentHistoryMessageDto> ExportHistoryForVault()
    {
        lock (_sync)
        {
            return _history
                .TakeLast(20)
                .Select(m => m with { ProposedActions = null })
                .ToList();
        }
    }

    public async Task<List<string>> ListModelsAsync(AiAgentConfigModel cfg, CancellationToken ct = default)
    {
        AiAgentStatusDto status = BuildStatus(cfg);
        if (status.Provider == ProviderOffline) return [];

        if (status.Provider == ProviderGemini)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                throw new ArgumentException("Informe a API Key do Gemini para listar os modelos.");
            string url = $"{status.BaseUrl.TrimEnd('/')}/models?pageSize=100";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Add("x-goog-api-key", cfg.ApiKey.Trim());
            using HttpResponseMessage resp = await _http.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Gemini retornou HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(body)}");

            var list = new List<string>();
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out JsonElement modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement m in modelsEl.EnumerateArray())
                {
                    string name = GetString(m, "name", "");
                    if (name.StartsWith("models/", StringComparison.OrdinalIgnoreCase)) name = name["models/".Length..];
                    bool supportsGen = false;
                    if (m.TryGetProperty("supportedGenerationMethods", out JsonElement meth) && meth.ValueKind == JsonValueKind.Array)
                    {
                        supportsGen = meth.EnumerateArray().Any(x => string.Equals(x.GetString(), "generateContent", StringComparison.OrdinalIgnoreCase));
                    }
                    if (!string.IsNullOrEmpty(name) && supportsGen && name.Contains("gemini", StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(name);
                    }
                }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (status.Provider == ProviderOpenAi)
        {
            if (string.IsNullOrWhiteSpace(cfg.ApiKey))
                throw new ArgumentException("Informe a API Key da OpenAI para listar os modelos.");
            string url = $"{status.BaseUrl.TrimEnd('/')}/models";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", cfg.ApiKey.Trim());
            using HttpResponseMessage resp = await _http.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"OpenAI retornou HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(body)}");

            var list = new List<string>();
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("data", out JsonElement dataEl) && dataEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement m in dataEl.EnumerateArray())
                {
                    string id = GetString(m, "id", "");
                    if (id.StartsWith("gpt-", StringComparison.OrdinalIgnoreCase)
                        || id.StartsWith("o1", StringComparison.OrdinalIgnoreCase)
                        || id.StartsWith("o3", StringComparison.OrdinalIgnoreCase)
                        || id.StartsWith("o4", StringComparison.OrdinalIgnoreCase)
                        || id.StartsWith("chatgpt-", StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(id);
                    }
                }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        if (status.Provider == ProviderOllama)
        {
            string url = $"{status.BaseUrl.TrimEnd('/')}/api/tags";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using HttpResponseMessage resp = await _http.SendAsync(req, ct);
            string body = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException($"Ollama retornou HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(body)}");

            var list = new List<string>();
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out JsonElement modelsEl) && modelsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement m in modelsEl.EnumerateArray())
                {
                    string name = GetString(m, "name", "");
                    if (!string.IsNullOrEmpty(name)) list.Add(name);
                }
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        return [];
    }

    public async Task<ImportPreviewResponseDto> ParseStatementPdfAsync(
        VaultState state,
        byte[] fileBytes,
        string fileName,
        string sourceMode,
        CancellationToken ct = default)
    {
        AiAgentConfigModel cfg = state.AiAgent ?? new AiAgentConfigModel();
        AiAgentStatusDto status = BuildStatus(cfg);
        if (!status.IsConfigured || status.Provider != ProviderGemini)
        {
            throw new InvalidOperationException("A importação automática de PDF usa a leitura nativa do Google Gemini. Configure o Gemini em 'Configurar IA' ou exporte o arquivo em OFX/CSV pelo app do banco.");
        }

        string cleanModel = status.Model.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
            ? status.Model["models/".Length..]
            : status.Model;
        string url = $"{status.BaseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(cleanModel)}:generateContent";

        string prompt = """
            Extraia todas as transações financeiras deste extrato ou fatura bancária brasileira em PDF.
            Responda APENAS com JSON válido neste formato:
            {
              "bank": "Nome do banco/emissor (ex: Nubank, Itaú)",
              "isCreditCard": true,
              "invoiceMonth": "YYYY-MM ou null (mês de fechamento/vencimento da fatura, se constar no PDF)",
              "transactions": [
                {
                  "date": "YYYY-MM-DD",
                  "description": "Descrição limpa da compra ou lançamento",
                  "amount": 123.45,
                  "type": "expense | income"
                }
              ]
            }
            Regras:
            - Ignore saldos anteriores, totais, cabeçalhos, limites e juros futuros informativos.
            - Use amount sempre positivo; diferencie saída ('expense') e entrada/estorno/crédito ('income') no campo type.
            - Preserve sufixos de parcela como '2/10' ou 'Parcela 2/10' na descrição quando existirem.
            """;

        var payload = new
        {
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new object[]
                    {
                        new { text = prompt },
                        new { inlineData = new { mimeType = "application/pdf", data = Convert.ToBase64String(fileBytes) } }
                    }
                }
            },
            generationConfig = new { temperature = 0.1, responseMimeType = "application/json" }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(payload) };
        req.Headers.Add("x-goog-api-key", cfg.ApiKey.Trim());
        using HttpResponseMessage resp = await _http.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Gemini retornou HTTP {(int)resp.StatusCode} ao ler PDF: {ExtractErrorMessage(body)}");
        }

        string text = "";
        using (JsonDocument outer = JsonDocument.Parse(body))
        {
            if (outer.RootElement.TryGetProperty("candidates", out JsonElement cands) && cands.GetArrayLength() > 0)
            {
                text = cands[0].GetProperty("content").GetProperty("parts")[0].GetProperty("text").GetString() ?? "";
            }
        }

        string bank = "PDF via IA";
        bool isCard = sourceMode == "card";
        var rawItems = new List<RawImportedTransaction>();

        int start = text.IndexOf('{');
        int end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            using JsonDocument parsed = JsonDocument.Parse(text[start..(end + 1)]);
            JsonElement root = parsed.RootElement;
            string b = GetString(root, "bank", "").Trim();
            if (!string.IsNullOrEmpty(b)) bank = $"{b} (PDF IA)";
            if (sourceMode == "auto") isCard = GetBool(root, "isCreditCard", false);
            string rawInvMonth = GetString(root, "invoiceMonth", "").Trim();
            string? invoiceMonth = isCard && FinanceEngine.TryParseMonthKey(rawInvMonth, out _, out _) ? rawInvMonth : null;

            if (root.TryGetProperty("transactions", out JsonElement txsEl) && txsEl.ValueKind == JsonValueKind.Array)
            {
                int idx = 0;
                foreach (JsonElement t in txsEl.EnumerateArray())
                {
                    idx++;
                    string dStr = GetString(t, "date", "");
                    string desc = GetString(t, "description", "").Trim();
                    decimal amt = Math.Abs(FinanceEngine.RoundCents(GetDecimal(t, "amount")));
                    string tType = GetString(t, "type", "expense").ToLowerInvariant();
                    if (amt <= 0m || string.IsNullOrEmpty(desc)) continue;
                    if (!DateOnly.TryParseExact(dStr, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsedDate)) continue;

                    decimal signed = tType == "income" ? amt : -amt;
                    string extId = $"pdf_{fileName.GetHashCode(StringComparison.OrdinalIgnoreCase):X8}_{dStr}_{idx}_{amt.ToString(CultureInfo.InvariantCulture)}";
                    rawItems.Add(new RawImportedTransaction(extId, parsedDate, desc, signed, isCard, invoiceMonth));
                }
            }
        }

        string effectiveMode = sourceMode == "auto" ? (isCard ? "card" : "account") : sourceMode;
        List<ImportPreviewItemDto> items = BankStatementImporter.BuildPreviewItems(rawItems, state, effectiveMode);

        // Enriquecer itens sem regra explícita com o classificador local ML
        for (int i = 0; i < items.Count; i++)
        {
            ImportPreviewItemDto it = items[i];
            if (string.IsNullOrEmpty(it.MatchedRule))
            {
                CategorySuggestionDto sug = SmartCategorizerService.Suggest(state, it.Description, it.Type);
                if (!string.IsNullOrEmpty(sug.CategoryId) && sug.Confidence >= 0.55)
                {
                    items[i] = it with { CategoryId = sug.CategoryId!, Nature = sug.Nature ?? it.Nature, MatchedRule = $"IA local ({sug.Confidence:P0})" };
                }
            }
        }

        int newCount = items.Count(i => !i.IsDuplicate);
        return new ImportPreviewResponseDto("PDF (IA)", bank, isCard, items.Count, newCount, items.Count - newCount, items);
    }

    public List<AgentHistoryMessageDto> GetHistory()
    {
        lock (_sync)
        {
            return _history.Select(msg =>
            {
                if (msg.ProposedActions is null || msg.ProposedActions.Count == 0) return msg;
                List<AgentPendingActionDto> synced = msg.ProposedActions
                    .Select(a => _pendingActions.TryGetValue(a.Id, out PendingActionRecord? rec) ? rec.ToDto() : a)
                    .ToList();
                return msg with { ProposedActions = synced };
            }).ToList();
        }
    }

    public async Task<BotReplyDto> BuildCheckInAsync(VaultState state, string monthKey, bool useAi, CancellationToken ct = default)
    {
        string mKey = FinanceEngine.NormalizeMonthKey(monthKey);
        BotReplyDto offline = FinancialAdvisorBotService.BuildCheckIn(state, mKey);
        AiAgentStatusDto status = BuildStatus(state.AiAgent);

        if (!useAi || !status.IsConfigured)
        {
            BotReplyDto local = offline with
            {
                Mode = "offline",
                ProviderLabel = GetProviderLabel(ProviderOffline),
                SuggestedFollowUps = status.IsConfigured ? DefaultSuggestedFollowUps.ToList() : offline.SuggestedFollowUps
            };
            RecordHistoryMessage(null, local);
            return local;
        }

        string prompt = $"Faça um check-in financeiro objetivo e motivador do mês {FinanceEngine.FormatMonthLabel(mKey, false)}. " +
                        "Destaque pontos fortes, riscos imediatos (cartão, empréstimos, categorias acima do limite) e 2 a 3 ações práticas prioritárias. " +
                        "Não proponha ações de escrita a menos que seja extremamente óbvio e pedido.";

        try
        {
            BotReplyDto aiReply = await RunAiTurnAsync(state, mKey, prompt, includeHistory: false, ct);
            RecordHistoryMessage(null, aiReply);
            return aiReply;
        }
        catch (Exception ex) when (IsFallbackable(ex))
        {
            BotReplyDto fallback = offline with
            {
                Mode = "offline-fallback",
                ProviderLabel = GetProviderLabel(ProviderOffline),
                FallbackReason = FormatFallbackReason(status.ProviderLabel, ex)
            };
            RecordHistoryMessage(null, fallback);
            return fallback;
        }
    }

    public async Task<BotReplyDto> AskAsync(VaultState state, string monthKey, string question, CancellationToken ct = default)
    {
        string mKey = FinanceEngine.NormalizeMonthKey(monthKey);
        string cleanQ = (question ?? "").Trim();
        if (cleanQ.Length > MaxQuestionLength) cleanQ = cleanQ[..MaxQuestionLength];
        if (string.IsNullOrEmpty(cleanQ))
        {
            return await BuildCheckInAsync(state, mKey, useAi: false, ct);
        }

        AiAgentStatusDto status = BuildStatus(state.AiAgent);
        if (!status.IsConfigured)
        {
            BotReplyDto offline = FinancialAdvisorBotService.AnswerQuestion(state, mKey, cleanQ) with
            {
                Mode = "offline",
                ProviderLabel = GetProviderLabel(ProviderOffline)
            };
            RecordHistoryMessage(cleanQ, offline);
            return offline;
        }

        try
        {
            BotReplyDto aiReply = await RunAiTurnAsync(state, mKey, cleanQ, includeHistory: true, ct);
            RecordHistoryMessage(cleanQ, aiReply);
            return aiReply;
        }
        catch (Exception ex) when (IsFallbackable(ex))
        {
            BotReplyDto offline = FinancialAdvisorBotService.AnswerQuestion(state, mKey, cleanQ) with
            {
                Mode = "offline-fallback",
                ProviderLabel = GetProviderLabel(ProviderOffline),
                FallbackReason = FormatFallbackReason(status.ProviderLabel, ex)
            };
            RecordHistoryMessage(cleanQ, offline);
            return offline;
        }
    }

    public PendingActionRecord GetPendingActionForConfirmation(string actionId)
    {
        lock (_sync)
        {
            if (!_pendingActions.TryGetValue(actionId, out PendingActionRecord? rec))
            {
                throw new KeyNotFoundException("Ação não encontrada ou expirada.");
            }
            if (rec.Status != "pending")
            {
                throw new InvalidOperationException($"Esta ação já foi marcada como '{rec.Status}'.");
            }
            return rec;
        }
    }

    public void MarkActionStatus(string actionId, string status)
    {
        lock (_sync)
        {
            if (_pendingActions.TryGetValue(actionId, out PendingActionRecord? rec))
            {
                rec.Status = status;
            }
        }
    }

    public AgentActionResultDto RejectAction(string actionId)
    {
        lock (_sync)
        {
            if (!_pendingActions.TryGetValue(actionId, out PendingActionRecord? rec))
            {
                throw new KeyNotFoundException("Ação não encontrada ou expirada.");
            }
            if (rec.Status != "pending")
            {
                return new AgentActionResultDto(rec.Id, rec.Status, "Ação já processada anteriormente.", false);
            }
            rec.Status = "rejected";
            return new AgentActionResultDto(rec.Id, "rejected", $"Ação \"{rec.Title}\" cancelada. Nenhuma alteração foi salva.", false);
        }
    }

    public string ApplyActionToState(VaultState state, PendingActionRecord action)
    {
        return action.Type switch
        {
            "add_transaction" => ApplyAddTransaction(state, action.ParamsJson, action.MonthKey),
            "update_transaction" => ApplyUpdateTransaction(state, action.ParamsJson),
            "delete_transaction" => ApplyDeleteTransaction(state, action.ParamsJson),
            "pay_card_invoice" => ApplyPayCardInvoice(state, action.ParamsJson, action.MonthKey),
            "pay_loan_installment" => ApplyPayLoanInstallment(state, action.ParamsJson, action.MonthKey),
            "project_missing_installments" => ApplyProjectMissingInstallments(state, action.ParamsJson),
            "create_goal" => ApplyCreateGoal(state, action.ParamsJson),
            "contribute_goal" => ApplyContributeGoal(state, action.ParamsJson, action.MonthKey),
            "contribute_emergency_fund" => ApplyContributeEmergencyFund(state, action.ParamsJson, action.MonthKey),
            "set_category_limit" => ApplySetCategoryLimit(state, action.ParamsJson),
            "create_rule" => ApplyCreateRule(state, action.ParamsJson),
            "update_budget_rule" => ApplyUpdateBudgetRule(state, action.ParamsJson),
            "update_profile" => ApplyUpdateProfile(state, action.ParamsJson),
            _ => throw new InvalidOperationException($"Tipo de ação não suportado: {action.Type}")
        };
    }

    // --- Core AI Execution ---

    private async Task<BotReplyDto> RunAiTurnAsync(VaultState state, string monthKey, string userPrompt, bool includeHistory, CancellationToken ct)
    {
        AiAgentConfigModel cfg = state.AiAgent ?? new AiAgentConfigModel();
        AiAgentStatusDto status = BuildStatus(cfg);
        string systemPrompt = BuildSystemPrompt(state, monthKey, status.SystemInstructions);

        var turns = new List<(string Role, string Content)>();
        if (includeHistory)
        {
            lock (_sync)
            {
                var recent = _history.TakeLast(MaxHistoryTurnsSent);
                foreach (AgentHistoryMessageDto msg in recent)
                {
                    if (msg.Role is "user" or "assistant" && !string.IsNullOrWhiteSpace(msg.Content))
                    {
                        turns.Add((msg.Role, msg.Content));
                    }
                }
            }
        }
        turns.Add(("user", userPrompt));

        string raw = await CallProviderAsync(cfg, systemPrompt, turns, ct);
        ParsedAgentResponse parsed = ParseAgentResponse(raw);

        List<AgentPendingActionDto> pendingDtos = [];
        if (parsed.Actions.Count > 0)
        {
            lock (_sync)
            {
                PruneOldActionsLocked();
                foreach (RawProposedAction rawAction in parsed.Actions.Take(5))
                {
                    if (TryBuildPendingAction(state, monthKey, rawAction, out PendingActionRecord? record))
                    {
                        _pendingActions[record!.Id] = record;
                        pendingDtos.Add(record.ToDto());
                    }
                }
            }
        }

        return new BotReplyDto(
            string.IsNullOrWhiteSpace(parsed.Answer) ? "Não consegui formular uma resposta agora. Tente reformular sua pergunta." : parsed.Answer.Trim(),
            parsed.Highlights.Take(5).ToList(),
            parsed.SuggestedFollowUps.Count > 0 ? parsed.SuggestedFollowUps.Take(4).ToList() : DefaultSuggestedFollowUps.ToList(),
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            "ai",
            status.ProviderLabel,
            null,
            pendingDtos.Count > 0 ? pendingDtos : null);
    }

    private async Task<string> CallProviderAsync(AiAgentConfigModel cfg, string systemPrompt, List<(string Role, string Content)> turns, CancellationToken ct)
    {
        AiAgentStatusDto status = BuildStatus(cfg);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                return status.Provider switch
                {
                    ProviderGemini => await CallGeminiAsync(status.BaseUrl, cfg.ApiKey.Trim(), status.Model, systemPrompt, turns, ct),
                    ProviderOpenAi => await CallOpenAiAsync(status.BaseUrl, cfg.ApiKey.Trim(), status.Model, systemPrompt, turns, ct),
                    ProviderOllama => await CallOllamaAsync(status.BaseUrl, status.Model, systemPrompt, turns, ct),
                    _ => throw new InvalidOperationException("Provedor de IA offline.")
                };
            }
            catch (InvalidOperationException ex) when (attempt == 0 && (ex.Message.Contains("HTTP 503", StringComparison.Ordinal) || ex.Message.Contains("HTTP 429", StringComparison.Ordinal)))
            {
                await Task.Delay(1200, ct);
            }
        }
        throw new InvalidOperationException("Falha ao consultar o provedor de IA.");
    }

    private async Task<string> CallGeminiAsync(string baseUrl, string apiKey, string model, string systemPrompt, List<(string Role, string Content)> turns, CancellationToken ct)
    {
        string cleanModel = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? model["models/".Length..] : model;
        string url = $"{baseUrl.TrimEnd('/')}/models/{Uri.EscapeDataString(cleanModel)}:generateContent";
        var contents = turns.Select(t => new
        {
            role = t.Role == "assistant" ? "model" : "user",
            parts = new[] { new { text = t.Content } }
        }).ToList();

        var payload = new
        {
            systemInstruction = new { parts = new[] { new { text = systemPrompt } } },
            contents,
            generationConfig = new
            {
                temperature = 0.35,
                responseMimeType = "application/json"
            }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        req.Headers.Add("x-goog-api-key", apiKey);
        using HttpResponseMessage resp = await _http.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Gemini retornou HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(body)}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("candidates", out JsonElement candidates) && candidates.GetArrayLength() > 0)
        {
            JsonElement first = candidates[0];
            if (first.TryGetProperty("content", out JsonElement content)
                && content.TryGetProperty("parts", out JsonElement parts)
                && parts.GetArrayLength() > 0
                && parts[0].TryGetProperty("text", out JsonElement textEl))
            {
                return textEl.GetString() ?? "";
            }
        }
        throw new InvalidOperationException("Resposta inesperada da API Gemini.");
    }

    private async Task<string> CallOpenAiAsync(string baseUrl, string apiKey, string model, string systemPrompt, List<(string Role, string Content)> turns, CancellationToken ct)
    {
        string url = $"{baseUrl.TrimEnd('/')}/chat/completions";
        var messages = new List<object> { new { role = "system", content = systemPrompt } };
        foreach ((string role, string content) in turns)
        {
            messages.Add(new { role = role == "assistant" ? "assistant" : "user", content });
        }

        var payload = new
        {
            model,
            temperature = 0.35,
            response_format = new { type = "json_object" },
            messages
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);

        using HttpResponseMessage resp = await _http.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"OpenAI retornou HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(body)}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("choices", out JsonElement choices) && choices.GetArrayLength() > 0)
        {
            JsonElement msg = choices[0].GetProperty("message");
            if (msg.TryGetProperty("content", out JsonElement contentEl))
            {
                return contentEl.GetString() ?? "";
            }
        }
        throw new InvalidOperationException("Resposta inesperada da API OpenAI.");
    }

    private async Task<string> CallOllamaAsync(string baseUrl, string model, string systemPrompt, List<(string Role, string Content)> turns, CancellationToken ct)
    {
        string url = $"{baseUrl.TrimEnd('/')}/api/chat";
        var messages = new List<object> { new { role = "system", content = systemPrompt } };
        foreach ((string role, string content) in turns)
        {
            messages.Add(new { role = role == "assistant" ? "assistant" : "user", content });
        }

        var payload = new
        {
            model,
            stream = false,
            format = "json",
            messages,
            options = new { temperature = 0.35 }
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(payload)
        };
        using HttpResponseMessage resp = await _http.SendAsync(req, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Ollama retornou HTTP {(int)resp.StatusCode}: {ExtractErrorMessage(body)}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        if (doc.RootElement.TryGetProperty("message", out JsonElement msg)
            && msg.TryGetProperty("content", out JsonElement contentEl))
        {
            return contentEl.GetString() ?? "";
        }
        throw new InvalidOperationException("Resposta inesperada do Ollama.");
    }

    // --- Prompt & Context ---

    private static string BuildSystemPrompt(VaultState state, string monthKey, string userInstructions)
    {
        string today = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.AppendLine("Você é o Velo Coach IA, um agente financeiro pessoal prático, empático, direto e rigoroso com números.");
        sb.AppendLine("Responda SEMPRE em português do Brasil, usando R$ no formato brasileiro (ex: R$ 1.250,00).");
        sb.AppendLine("Nunca invente transações, saldos ou valores. Use exclusivamente os dados do cofre abaixo.");
        sb.AppendLine("Sempre que o usuário pedir para registrar, criar, alterar ou aportar algo (ex: 'gastei 45 no almoço', 'cria meta de viagem', 'ajusta limite de lazer para 400'), NÃO diga que já salvou — proponha a ação no array 'actions' e informe que ela aguarda confirmação do usuário no botão abaixo.");
        sb.AppendLine("Você também pode propor uma ação quando o usuário pedir explicitamente uma sugestão pronta para aplicar, mas não spamme ações em perguntas puramente analíticas.");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(userInstructions))
        {
            sb.AppendLine("Preferências e objetivos pessoais do usuário:");
            sb.AppendLine(userInstructions);
            sb.AppendLine();
        }
        sb.AppendLine("FORMATO DE RESPOSTA OBRIGATÓRIO (APENAS JSON VÁLIDO, SEM MARKDOWN):");
        sb.AppendLine("{");
        sb.AppendLine("  \"answer\": \"Texto principal claro, organizado com quebras de linha e bullets simples (•) quando útil.\",");
        sb.AppendLine("  \"highlights\": [\"Até 4 etiquetas curtas com números-chave\"],");
        sb.AppendLine("  \"suggestedFollowUps\": [\"Até 4 perguntas ou comandos curtos de continuação\"],");
        sb.AppendLine("  \"actions\": [");
        sb.AppendLine("    {");
        sb.AppendLine("      \"type\": \"add_transaction | update_transaction | delete_transaction | pay_card_invoice | pay_loan_installment | project_missing_installments | create_goal | contribute_goal | contribute_emergency_fund | set_category_limit | create_rule | update_budget_rule | update_profile\",");
        sb.AppendLine("      \"title\": \"Título curto (ex: Lançar almoço)\",");
        sb.AppendLine("      \"summary\": \"Resumo humano em 1 frase\",");
        sb.AppendLine("      \"params\": { ... }");
        sb.AppendLine("    }");
        sb.AppendLine("  ]");
        sb.AppendLine("}");
        sb.AppendLine();
        sb.AppendLine("Parâmetros por tipo de ação:");
        sb.AppendLine($"- add_transaction: {{ type: 'expense'|'income', description, amount (number), date ('YYYY-MM-DD', padrão '{today}'), categoryId (ou categoryName), nature: 'fixa'|'variavel', paymentMethod: 'pix'|'debito'|'dinheiro'|'credito', cardId (ou cardName, obrigatório se credito), installments (int >=1, padrão 1), notes (opcional) }}");
        sb.AppendLine("- update_transaction: { transactionId (ou description para localizar), newDescription (opcional), amount (opcional), date (opcional), categoryId (ou categoryName, opcional), nature (opcional), notes (opcional) }");
        sb.AppendLine("- delete_transaction: { transactionId (ou description para localizar), scope: 'single'|'group' (padrão 'single') }");
        sb.AppendLine("- pay_card_invoice: { cardId (ou cardName), month ('YYYY-MM', padrão mês selecionado), paid (bool, padrão true) }");
        sb.AppendLine("- pay_loan_installment: { loanId (ou loanName), createTransaction (bool, padrão true), month ('YYYY-MM', opcional) }");
        sb.AppendLine("- project_missing_installments: { groupKey (opcional — omita para projetar todas as faltantes) }");
        sb.AppendLine("- create_goal: { name, targetAmount, currentAmount (padrão 0), monthlyPlanned (padrão 0), deadline ('YYYY-MM-DD' opcional) }");
        sb.AppendLine("- contribute_goal: { goalId (ou goalName), amount, createTransaction (bool, padrão true) }");
        sb.AppendLine("- contribute_emergency_fund: { amount, createTransaction (bool, padrão true) }");
        sb.AppendLine("- set_category_limit: { categoryId (ou categoryName), monthlyLimit }");
        sb.AppendLine("- create_rule: { keyword, categoryId (ou categoryName), nature: 'fixa'|'variavel', applyToExisting (bool, padrão false) }");
        sb.AppendLine("- update_budget_rule: { essenciais, estiloVida, metasDividas } (devem somar 100)");
        sb.AppendLine("- update_profile: { monthlySalary, targetSavingsRatePct (1..80), monthlyFixedOutsideCard }");
        sb.AppendLine();
        sb.AppendLine("=== DADOS ATUAIS DO COFRE ===");
        sb.AppendLine(BuildFinancialContext(state, monthKey, today));
        return sb.ToString();
    }

    public static string BuildFinancialContext(VaultState state, string monthKey, string? todayIso = null)
    {
        string mKey = FinanceEngine.NormalizeMonthKey(monthKey);
        string today = todayIso ?? DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        MonthlySummaryDto summary = FinanceEngine.GetMonthlySummary(state, mKey);
        MonthComparisonDto comp = FinanceEngine.GetMonthComparison(state, mKey);
        FinancialHealthDto health = FinanceEngine.GetFinancialHealthAndInsights(state, mKey);
        EmergencyFundSummaryDto ef = FinanceEngine.GetEmergencyFundSummary(state, mKey);
        LoansOverviewDto loans = FinanceEngine.GetLoansOverview(state, mKey);
        SavingsPlanDto plan = FinanceEngine.GetSavingsPlan(state, mKey);
        List<GoalSummaryDto> goals = FinanceEngine.GetGoalsSummary(state);
        List<AllCardsMonthProjectionDto> cardProj = FinanceEngine.GetAllCardsFutureProjection(state, mKey, 6);
        List<MissingInstallmentProposalDto> missing = FinanceEngine.DetectMissingInstallments(state);
        List<TransactionModel> monthTxs = FinanceEngine.GetMonthTransactions(state, mKey)
            .OrderByDescending(t => t.Date, StringComparer.Ordinal)
            .Take(35)
            .ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"Data de hoje: {today} | Mês selecionado: {mKey} ({FinanceEngine.FormatMonthLabel(mKey, false)})");
        sb.AppendLine($"Perfil: Salário configurado={Fmt(state.Profile.MonthlySalary)}, Meta poupança={state.Profile.TargetSavingsRatePct}%, Fixas fora do cartão={Fmt(state.Profile.MonthlyFixedOutsideCard)}");
        sb.AppendLine($"Resumo do mês: Receita bruta={Fmt(summary.GrossIncome)}, Consignado em folha={Fmt(summary.PayrollLoanDeduction)}, Receita líquida={Fmt(summary.TotalIncome)}, Despesas={Fmt(summary.TotalExpense)}, Saldo={Fmt(summary.Balance)}, Taxa poupança={summary.SavingsRate:N1}%");
        sb.AppendLine($"Composição: Fixas={Fmt(summary.FixedExpense)}, Variáveis={Fmt(summary.VariableExpense)}, Cartão={Fmt(summary.CreditCardExpense)}, Direto={Fmt(summary.DirectExpense)}");
        if (comp.ExpenseDeltaPct.HasValue || comp.IncomeDeltaPct.HasValue)
        {
            sb.AppendLine($"Comparativo mês anterior: Receita ant.={Fmt(comp.PreviousIncome)} ({comp.IncomeDeltaPct?.ToString("+0.0;-0.0;0.0") ?? "n/a"}%), Despesa ant.={Fmt(comp.PreviousExpense)} ({comp.ExpenseDeltaPct?.ToString("+0.0;-0.0;0.0") ?? "n/a"}%)");
        }
        sb.AppendLine($"Saúde financeira: {health.Score}/100 ({health.Classification}) [Poupança {health.Breakdown.SavingsPts}, Orçamento {health.Breakdown.BudgetPts}, Reserva {health.Breakdown.EfPts}, Cartão {health.Breakdown.CardPts}]");

        sb.AppendLine($"Regra {state.BudgetRule.Essenciais}/{state.BudgetRule.EstiloVida}/{state.BudgetRule.MetasDividas}:");
        foreach (BucketSummaryDto b in summary.Buckets.Values)
        {
            sb.AppendLine($"  - {b.Label}: {Fmt(b.Actual)} ({b.ActualPctOfIncome:N1}% vs meta {b.TargetPct}% = {Fmt(b.TargetAmount)}, {(b.IsOver ? "ACIMA" : "OK")})");
        }

        sb.AppendLine("Categorias (id | nome | tipo | gasto | limite):");
        var spentByCat = summary.ByCategory.ToDictionary(c => c.Category.Id, c => c.Spent, StringComparer.Ordinal);
        foreach (CategoryModel cat in state.Categories)
        {
            decimal spent = spentByCat.GetValueOrDefault(cat.Id, 0m);
            sb.AppendLine($"  - {cat.Id} | {cat.Name} | {cat.Type} | gasto={Fmt(spent)} | limite={Fmt(cat.MonthlyLimit)}");
        }

        if (state.Cards.Count > 0)
        {
            sb.AppendLine("Cartões:");
            foreach (CreditCardModel c in state.Cards)
            {
                CardSummaryDto? cs = FinanceEngine.GetCardSummary(state, c.Id, mKey);
                if (cs is not null)
                {
                    sb.AppendLine($"  - {c.Id} | {c.Name} | limite={Fmt(c.Limit)} | usado={Fmt(cs.UsedLimit)} | disp={Fmt(cs.AvailableLimit)} | fatura atual={Fmt(cs.InvoiceTotal)} ({(cs.IsPaid ? "paga" : "aberta")}) | fecha dia {c.ClosingDay}, vence dia {c.DueDay}");
                }
            }
            sb.AppendLine("Projeção total faturas (6m): " + string.Join(", ", cardProj.Select(p => $"{p.Label}={Fmt(p.Total)}")));
        }

        if (missing.Count > 0)
        {
            sb.AppendLine($"Parcelas faltantes detectadas: {missing.Sum(m => m.MissingNumbers.Count)} parcela(s) em {missing.Count} compra(s):");
            foreach (MissingInstallmentProposalDto mp in missing.Take(5))
            {
                sb.AppendLine($"  - groupKey={mp.GroupKey} | {mp.Description} ({mp.CardName}): faltam {string.Join(',', mp.MissingNumbers)} de {mp.InstallmentTotal}");
            }
        }

        if (loans.ActiveCount > 0)
        {
            sb.AppendLine($"Empréstimos ativos ({loans.ActiveCount}): parcela mensal total={Fmt(loans.TotalMonthlyBurden)} (consignado={Fmt(loans.PayrollMonthlyBurden)}, comum={Fmt(loans.OtherMonthlyBurden)}), saldo devedor={Fmt(loans.TotalRemainingDebt)}, estratégia={loans.RecommendedStrategy}");
            foreach (LoanSummaryDto l in loans.Items.Where(x => !x.Completed))
            {
                sb.AppendLine($"  - {l.Loan.Id} | {l.Loan.Name} ({l.Loan.Lender}): {Fmt(l.Loan.MonthlyInstallment)}/mês, restam {l.RemainingInstallments}/{l.Loan.TotalInstallments}, saldo={Fmt(l.RemainingTotal)}, juros={l.Loan.MonthlyInterestRatePct:N2}% a.m., {(l.Loan.DeductFromSalary ? "consignado" : "comum")}");
            }
        }

        sb.AppendLine($"Reserva de emergência: {Fmt(ef.CurrentAmount)} / {Fmt(ef.TargetAmount)} ({ef.MonthsCovered:N1} de {ef.TargetMonths} meses, {ef.ProgressPct:N1}%)");

        if (goals.Count > 0)
        {
            sb.AppendLine("Metas:");
            foreach (GoalSummaryDto g in goals)
            {
                sb.AppendLine($"  - {g.Goal.Id} | {g.Goal.Name}: {Fmt(g.CurrentAmount)} / {Fmt(g.TargetAmount)} ({g.ProgressPct:N1}%), planejado={Fmt(g.Goal.MonthlyPlanned)}/mês, prazo={(string.IsNullOrEmpty(g.Goal.Deadline) ? "sem prazo" : g.Goal.Deadline)}");
            }
        }

        if (plan.Projection12Months.Count > 0)
        {
            sb.AppendLine("Projeção salarial próximos 4 meses (sobra): " + string.Join(", ", plan.Projection12Months.Take(4).Select(p => $"{p.Label}={Fmt(p.ProjectedSurplus)}")));
        }

        if (monthTxs.Count > 0)
        {
            var catNames = state.Categories.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
            var cardNames = state.Cards.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
            sb.AppendLine($"Últimos lançamentos de {mKey} (máx 35, id | data | tipo | desc | valor | cat | meio):");
            foreach (TransactionModel tx in monthTxs)
            {
                string catName = catNames.GetValueOrDefault(tx.CategoryId, tx.CategoryId);
                string cardTag = tx.CardId is not null ? $"/{cardNames.GetValueOrDefault(tx.CardId, tx.CardId)}" : "";
                string instTag = tx.InstallmentTotal > 1 ? $" ({tx.InstallmentNumber}/{tx.InstallmentTotal})" : "";
                sb.AppendLine($"  - {tx.Id} | {tx.Date} | {(tx.Type == "income" ? "REC" : "DESP")} | {tx.Description}{instTag} | {Fmt(tx.Amount)} | {catName} | {tx.PaymentMethod}{cardTag}");
            }
        }

        return sb.ToString();
    }

    // --- Action Building & Execution ---

    private static bool TryBuildPendingAction(VaultState state, string monthKey, RawProposedAction raw, out PendingActionRecord? record)
    {
        record = null;
        string type = (raw.Type ?? "").Trim().ToLowerInvariant();
        if (raw.Params.ValueKind != JsonValueKind.Object) return false;

        var details = new Dictionary<string, string>(StringComparer.Ordinal);
        string title = (raw.Title ?? "").Trim();
        string summary = (raw.Summary ?? "").Trim();

        try
        {
            switch (type)
            {
                case "add_transaction":
                {
                    string txType = GetString(raw.Params, "type", "expense").ToLowerInvariant() == "income" ? "income" : "expense";
                    string desc = GetString(raw.Params, "description", "").Trim();
                    decimal amount = GetDecimal(raw.Params, "amount");
                    if (string.IsNullOrEmpty(desc) || amount <= 0m) return false;
                    string date = GetString(raw.Params, "date", DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    string catId = ResolveCategoryId(state, raw.Params, txType);
                    string catName = state.Categories.FirstOrDefault(c => c.Id == catId)?.Name ?? catId;
                    string method = GetString(raw.Params, "paymentMethod", "pix").ToLowerInvariant();
                    if (method is not ("pix" or "debito" or "dinheiro" or "credito")) method = "pix";
                    if (txType == "income" && method == "credito") method = "pix";
                    int installments = Math.Clamp(GetInt(raw.Params, "installments", 1), 1, 24);

                    details["Tipo"] = txType == "income" ? "Receita" : "Despesa";
                    details["Descrição"] = desc;
                    details["Valor"] = Fmt(amount) + (installments > 1 ? $" ({installments}x)" : "");
                    details["Data"] = date;
                    details["Categoria"] = catName;
                    details["Pagamento"] = method.ToUpperInvariant();
                    if (txType == "expense" && method == "credito")
                    {
                        string? cardId = ResolveCardId(state, raw.Params);
                        string cardName = state.Cards.FirstOrDefault(c => c.Id == cardId)?.Name ?? "Cartão não informado";
                        details["Cartão"] = cardName;
                    }
                    if (string.IsNullOrEmpty(title)) title = txType == "income" ? "Lançar receita" : "Lançar despesa";
                    if (string.IsNullOrEmpty(summary)) summary = $"{details["Tipo"]} de {details["Valor"]} em {catName} ({desc}).";
                    break;
                }
                case "update_transaction":
                {
                    TransactionModel? tx = ResolveTransaction(state, raw.Params, monthKey);
                    if (tx is null) return false;
                    string newDesc = GetString(raw.Params, "newDescription", tx.Description).Trim();
                    decimal newAmt = GetDecimal(raw.Params, "amount", tx.Amount);
                    string newDate = GetString(raw.Params, "date", tx.Date).Trim();
                    details["Original"] = $"{tx.Description} ({Fmt(tx.Amount)})";
                    if (newDesc != tx.Description) details["Nova descrição"] = newDesc;
                    if (newAmt != tx.Amount && newAmt > 0m) details["Novo valor"] = Fmt(newAmt);
                    if (newDate != tx.Date) details["Nova data"] = newDate;
                    if (raw.Params.TryGetProperty("categoryId", out _) || raw.Params.TryGetProperty("categoryName", out _))
                    {
                        string cid = ResolveCategoryId(state, raw.Params, tx.Type);
                        details["Nova categoria"] = state.Categories.FirstOrDefault(c => c.Id == cid)?.Name ?? cid;
                    }
                    if (string.IsNullOrEmpty(title)) title = $"Editar: {tx.Description}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Atualizar lançamento \"{tx.Description}\" ({Fmt(tx.Amount)} → {Fmt(newAmt)}).";
                    break;
                }
                case "delete_transaction":
                {
                    TransactionModel? tx = ResolveTransaction(state, raw.Params, monthKey);
                    if (tx is null) return false;
                    string scope = GetString(raw.Params, "scope", "single").ToLowerInvariant() == "group" ? "group" : "single";
                    details["Lançamento"] = tx.Description;
                    details["Valor"] = Fmt(tx.Amount);
                    details["Data"] = tx.Date;
                    if (scope == "group" && !string.IsNullOrEmpty(tx.InstallmentGroupId)) details["Escopo"] = "Todas as parcelas";
                    if (string.IsNullOrEmpty(title)) title = $"Excluir: {tx.Description}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Remover \"{tx.Description}\" de {Fmt(tx.Amount)} ({tx.Date}).";
                    break;
                }
                case "pay_card_invoice":
                {
                    string? cardId = ResolveCardId(state, raw.Params);
                    CreditCardModel? card = state.Cards.FirstOrDefault(c => c.Id == cardId);
                    if (card is null) return false;
                    string mKey = FinanceEngine.NormalizeMonthKey(GetString(raw.Params, "month", monthKey));
                    bool paid = GetBool(raw.Params, "paid", true);
                    details["Cartão"] = card.Name;
                    details["Fatura"] = FinanceEngine.FormatMonthLabel(mKey, true);
                    details["Status"] = paid ? "Marcar como paga" : "Reabrir fatura";
                    if (string.IsNullOrEmpty(title)) title = paid ? $"Pagar fatura {card.Name}" : $"Reabrir fatura {card.Name}";
                    if (string.IsNullOrEmpty(summary)) summary = $"{details["Status"]} do {card.Name} ({details["Fatura"]}).";
                    break;
                }
                case "pay_loan_installment":
                {
                    LoanModel? loan = ResolveLoan(state, raw.Params);
                    if (loan is null || loan.PaidInstallments >= loan.TotalInstallments) return false;
                    details["Empréstimo"] = loan.Name;
                    details["Parcela"] = $"{loan.PaidInstallments + 1}/{loan.TotalInstallments} ({Fmt(loan.MonthlyInstallment)})";
                    details["Criar lançamento"] = GetBool(raw.Params, "createTransaction", true) ? "Sim" : "Não";
                    if (string.IsNullOrEmpty(title)) title = $"Pagar parcela: {loan.Name}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Registrar pagamento da parcela {loan.PaidInstallments + 1}/{loan.TotalInstallments} de {loan.Name}.";
                    break;
                }
                case "project_missing_installments":
                {
                    List<MissingInstallmentProposalDto> missing = FinanceEngine.DetectMissingInstallments(state);
                    string gk = GetString(raw.Params, "groupKey", "").Trim();
                    int count = string.IsNullOrEmpty(gk)
                        ? missing.Sum(m => m.MissingNumbers.Count)
                        : missing.Where(m => m.GroupKey == gk).Sum(m => m.MissingNumbers.Count);
                    if (count == 0) return false;
                    details["Parcelas a projetar"] = count.ToString(CultureInfo.InvariantCulture);
                    if (string.IsNullOrEmpty(title)) title = "Projetar parcelas faltantes";
                    if (string.IsNullOrEmpty(summary)) summary = $"Criar {count} parcela(s) futura(s) faltante(s) detectada(s).";
                    break;
                }
                case "create_goal":
                {
                    string name = GetString(raw.Params, "name", "").Trim();
                    decimal target = GetDecimal(raw.Params, "targetAmount");
                    if (string.IsNullOrEmpty(name) || target <= 0m) return false;
                    decimal current = Math.Max(0m, GetDecimal(raw.Params, "currentAmount"));
                    decimal monthly = Math.Max(0m, GetDecimal(raw.Params, "monthlyPlanned"));
                    string deadline = GetString(raw.Params, "deadline", "");
                    details["Meta"] = name;
                    details["Alvo"] = Fmt(target);
                    if (current > 0m) details["Inicial"] = Fmt(current);
                    if (monthly > 0m) details["Aporte mensal"] = Fmt(monthly);
                    if (!string.IsNullOrWhiteSpace(deadline)) details["Prazo"] = deadline;
                    if (string.IsNullOrEmpty(title)) title = $"Criar meta: {name}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Nova meta \"{name}\" com alvo de {Fmt(target)}.";
                    break;
                }
                case "contribute_goal":
                {
                    decimal amount = GetDecimal(raw.Params, "amount");
                    GoalModel? goal = ResolveGoal(state, raw.Params);
                    if (goal is null || amount == 0m) return false;
                    details["Meta"] = goal.Name;
                    details["Valor"] = Fmt(amount);
                    details["Criar lançamento"] = GetBool(raw.Params, "createTransaction", true) ? "Sim" : "Não";
                    if (string.IsNullOrEmpty(title)) title = $"Aportar em {goal.Name}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Adicionar {Fmt(amount)} à meta \"{goal.Name}\".";
                    break;
                }
                case "contribute_emergency_fund":
                {
                    decimal amount = GetDecimal(raw.Params, "amount");
                    if (amount == 0m) return false;
                    details["Valor"] = Fmt(amount);
                    details["Criar lançamento"] = GetBool(raw.Params, "createTransaction", true) ? "Sim" : "Não";
                    if (string.IsNullOrEmpty(title)) title = "Aportar na Reserva";
                    if (string.IsNullOrEmpty(summary)) summary = $"Adicionar {Fmt(amount)} na reserva de emergência.";
                    break;
                }
                case "set_category_limit":
                {
                    string catId = ResolveCategoryId(state, raw.Params, "expense");
                    CategoryModel? cat = state.Categories.FirstOrDefault(c => c.Id == catId && c.Type == "expense");
                    decimal limit = GetDecimal(raw.Params, "monthlyLimit");
                    if (cat is null || limit < 0m) return false;
                    details["Categoria"] = cat.Name;
                    details["Limite atual"] = Fmt(cat.MonthlyLimit);
                    details["Novo limite"] = Fmt(limit);
                    if (string.IsNullOrEmpty(title)) title = $"Ajustar limite: {cat.Name}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Definir limite mensal de {cat.Name} para {Fmt(limit)}.";
                    break;
                }
                case "create_rule":
                {
                    string kw = GetString(raw.Params, "keyword", "").Trim();
                    string catId = ResolveCategoryId(state, raw.Params, null);
                    CategoryModel? cat = state.Categories.FirstOrDefault(c => c.Id == catId);
                    if (string.IsNullOrEmpty(kw) || cat is null) return false;
                    string nature = GetString(raw.Params, "nature", "variavel").ToLowerInvariant() == "fixa" ? "fixa" : "variavel";
                    details["Palavra-chave"] = kw;
                    details["Categoria"] = cat.Name;
                    details["Natureza"] = nature == "fixa" ? "Fixa" : "Variável";
                    details["Aplicar existentes"] = GetBool(raw.Params, "applyToExisting", false) ? "Sim" : "Não";
                    if (string.IsNullOrEmpty(title)) title = $"Nova regra: {kw}";
                    if (string.IsNullOrEmpty(summary)) summary = $"Categorizar \"{kw}\" como {cat.Name}.";
                    break;
                }
                case "update_budget_rule":
                {
                    int ess = GetInt(raw.Params, "essenciais", 50);
                    int est = GetInt(raw.Params, "estiloVida", 30);
                    int met = GetInt(raw.Params, "metasDividas", 20);
                    if (ess < 0 || est < 0 || met < 0 || ess + est + met != 100) return false;
                    details["Essenciais"] = $"{ess}%";
                    details["Estilo de Vida"] = $"{est}%";
                    details["Metas / Dívidas"] = $"{met}%";
                    if (string.IsNullOrEmpty(title)) title = $"Atualizar regra ({ess}/{est}/{met})";
                    if (string.IsNullOrEmpty(summary)) summary = $"Alterar divisão do orçamento para {ess}% / {est}% / {met}%.";
                    break;
                }
                case "update_profile":
                {
                    decimal salary = GetDecimal(raw.Params, "monthlySalary", state.Profile.MonthlySalary);
                    int pct = Math.Clamp(GetInt(raw.Params, "targetSavingsRatePct", state.Profile.TargetSavingsRatePct), 1, 80);
                    decimal fixedOther = GetDecimal(raw.Params, "monthlyFixedOutsideCard", state.Profile.MonthlyFixedOutsideCard);
                    if (salary < 0m || fixedOther < 0m) return false;
                    details["Salário líquido"] = Fmt(salary);
                    details["Meta de poupança"] = $"{pct}%";
                    details["Fixas fora do cartão"] = Fmt(fixedOther);
                    if (string.IsNullOrEmpty(title)) title = "Atualizar perfil salarial";
                    if (string.IsNullOrEmpty(summary)) summary = $"Salário {Fmt(salary)}, meta {pct}%, fixas {Fmt(fixedOther)}.";
                    break;
                }
                default:
                    return false;
            }
        }
        catch
        {
            return false;
        }

        record = new PendingActionRecord(
            FinanceEngine.GenerateId("act"),
            type,
            title.Length > 80 ? title[..80] : title,
            summary.Length > 240 ? summary[..240] : summary,
            details,
            raw.Params.GetRawText(),
            monthKey,
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        return true;
    }

    private static string ApplyAddTransaction(VaultState state, string paramsJson, string monthKey)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        string txType = GetString(p, "type", "expense").ToLowerInvariant() == "income" ? "income" : "expense";
        string desc = GetString(p, "description", "").Trim();
        decimal amount = FinanceEngine.RoundCents(GetDecimal(p, "amount"));
        string date = GetString(p, "date", DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        string catId = ResolveCategoryId(state, p, txType);
        string nature = GetString(p, "nature", "variavel").ToLowerInvariant() == "fixa" ? "fixa" : "variavel";
        string method = GetString(p, "paymentMethod", "pix").ToLowerInvariant();
        if (method is not ("pix" or "debito" or "dinheiro" or "credito")) method = "pix";
        if (txType == "income" && method == "credito") method = "pix";
        string? cardId = txType == "expense" && method == "credito" ? ResolveCardId(state, p) : null;
        int installments = Math.Clamp(GetInt(p, "installments", 1), 1, 24);
        string? notes = GetString(p, "notes", "");
        if (string.IsNullOrWhiteSpace(notes)) notes = "Criado via Velo Coach IA";
        string? billingMonth = GetString(p, "billingMonth", "");
        if (string.IsNullOrWhiteSpace(billingMonth)) billingMonth = null;

        var input = new TransactionInput(txType, desc, amount, date, catId, nature, method, cardId, installments, notes, billingMonth);
        List<TransactionModel> records = FinanceEngine.BuildTransactionRecords(input, state.Cards, state.Categories);
        state.Transactions.AddRange(records);
        return records.Count > 1
            ? $"Lançamento \"{desc}\" salvo em {records.Count} parcelas ({Fmt(amount)} total)."
            : $"Lançamento \"{desc}\" de {Fmt(amount)} salvo com sucesso.";
    }

    private static string ApplyUpdateTransaction(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        TransactionModel tx = ResolveTransaction(state, p, null) ?? throw new KeyNotFoundException("Lançamento não encontrado.");
        string newDesc = GetString(p, "newDescription", tx.Description).Trim();
        if (!string.IsNullOrEmpty(newDesc) && newDesc.Length <= 120) tx.Description = newDesc;
        decimal newAmt = GetDecimal(p, "amount", tx.Amount);
        if (newAmt > 0m) tx.Amount = FinanceEngine.RoundCents(newAmt);
        string newDate = GetString(p, "date", "").Trim();
        if (!string.IsNullOrEmpty(newDate))
        {
            DateOnly d = FinanceEngine.ParseExactDate(newDate);
            tx.Date = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        if (p.TryGetProperty("categoryId", out _) || p.TryGetProperty("categoryName", out _))
        {
            string cid = ResolveCategoryId(state, p, tx.Type);
            if (state.Categories.Any(c => c.Id == cid && c.Type == tx.Type)) tx.CategoryId = cid;
        }
        string nature = GetString(p, "nature", "").ToLowerInvariant();
        if (nature is "fixa" or "variavel") tx.Nature = nature;
        if (p.TryGetProperty("notes", out _)) tx.Notes = Truncate(GetString(p, "notes", "").Trim(), 240);
        return $"Lançamento \"{tx.Description}\" atualizado ({Fmt(tx.Amount)}).";
    }

    private static string ApplyDeleteTransaction(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        TransactionModel tx = ResolveTransaction(state, p, null) ?? throw new KeyNotFoundException("Lançamento não encontrado.");
        string scope = GetString(p, "scope", "single").ToLowerInvariant() == "group" ? "group" : "single";
        if (scope == "group" && !string.IsNullOrEmpty(tx.InstallmentGroupId))
        {
            int removed = state.Transactions.RemoveAll(t => t.InstallmentGroupId == tx.InstallmentGroupId);
            return $"Removidas {removed} parcela(s) de \"{tx.Description}\".";
        }
        state.Transactions.Remove(tx);
        return $"Lançamento \"{tx.Description}\" ({Fmt(tx.Amount)}) excluído.";
    }

    private static string ApplyPayCardInvoice(VaultState state, string paramsJson, string monthKey)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        string? cardId = ResolveCardId(state, p);
        CreditCardModel card = state.Cards.FirstOrDefault(c => c.Id == cardId) ?? throw new KeyNotFoundException("Cartão não encontrado.");
        string mKey = FinanceEngine.NormalizeMonthKey(GetString(p, "month", monthKey));
        bool paid = GetBool(p, "paid", true);
        string key = $"{card.Id}_{mKey}";
        if (paid) state.PaidInvoices[key] = true;
        else state.PaidInvoices.Remove(key);
        return paid
            ? $"Fatura do cartão {card.Name} ({FinanceEngine.FormatMonthLabel(mKey, true)}) marcada como paga."
            : $"Fatura do cartão {card.Name} ({FinanceEngine.FormatMonthLabel(mKey, true)}) reaberta.";
    }

    private static string ApplyPayLoanInstallment(VaultState state, string paramsJson, string monthKey)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        LoanModel loan = ResolveLoan(state, p) ?? throw new KeyNotFoundException("Empréstimo não encontrado.");
        if (loan.PaidInstallments >= loan.TotalInstallments)
            throw new InvalidOperationException("Este empréstimo já está 100% quitado.");
        loan.PaidInstallments++;
        bool createTx = GetBool(p, "createTransaction", true);
        string mKey = FinanceEngine.NormalizeMonthKey(GetString(p, "month", monthKey));
        if (createTx && loan.MonthlyInstallment > 0m)
        {
            AddContributionTx(state, loan.MonthlyInstallment, $"Parcela {loan.PaidInstallments}/{loan.TotalInstallments}: {loan.Name}", "cat_dividas", mKey);
        }
        return $"Parcela {loan.PaidInstallments}/{loan.TotalInstallments} de \"{loan.Name}\" registrada como paga.";
    }

    private static string ApplyProjectMissingInstallments(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        string? gk = GetString(p, "groupKey", "").Trim();
        if (string.IsNullOrEmpty(gk)) gk = null;
        int created = FinanceEngine.ProjectMissingInstallments(state, gk);
        return created > 0
            ? $"{created} parcela(s) futura(s) projetada(s) com sucesso."
            : "Nenhuma parcela faltante encontrada para projetar.";
    }

    private static TransactionModel? ResolveTransaction(VaultState state, JsonElement p, string? preferMonth)
    {
        string rawId = GetString(p, "transactionId", "").Trim();
        if (!string.IsNullOrEmpty(rawId))
        {
            TransactionModel? byId = state.Transactions.FirstOrDefault(t => t.Id == rawId);
            if (byId is not null) return byId;
        }
        string rawDesc = GetString(p, "description", "").Trim();
        if (!string.IsNullOrEmpty(rawDesc))
        {
            IEnumerable<TransactionModel> pool = state.Transactions
                .OrderByDescending(t => t.Date, StringComparer.Ordinal);
            if (!string.IsNullOrEmpty(preferMonth))
            {
                TransactionModel? inMonth = pool.FirstOrDefault(t =>
                    t.BillingMonth == preferMonth && t.Description.Contains(rawDesc, StringComparison.OrdinalIgnoreCase));
                if (inMonth is not null) return inMonth;
            }
            return pool.FirstOrDefault(t => t.Description.Contains(rawDesc, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    private static LoanModel? ResolveLoan(VaultState state, JsonElement p)
    {
        string rawId = GetString(p, "loanId", "").Trim();
        if (!string.IsNullOrEmpty(rawId))
        {
            LoanModel? byId = state.Loans.FirstOrDefault(l => l.Id == rawId);
            if (byId is not null) return byId;
        }
        string rawName = GetString(p, "loanName", "").Trim();
        if (!string.IsNullOrEmpty(rawName))
        {
            return state.Loans.FirstOrDefault(l =>
                l.Name.Equals(rawName, StringComparison.OrdinalIgnoreCase)
                || l.Name.Contains(rawName, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    private static string ApplyCreateGoal(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        string name = GetString(p, "name", "").Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80) throw new ArgumentException("Nome da meta inválido.");
        decimal target = FinanceEngine.RoundCents(GetDecimal(p, "targetAmount"));
        if (target <= 0m) throw new ArgumentException("Valor alvo deve ser maior que zero.");
        decimal current = Math.Max(0m, FinanceEngine.RoundCents(GetDecimal(p, "currentAmount")));
        decimal monthly = Math.Max(0m, FinanceEngine.RoundCents(GetDecimal(p, "monthlyPlanned")));
        string deadline = GetString(p, "deadline", "").Trim();
        if (!string.IsNullOrEmpty(deadline))
        {
            deadline = FinanceEngine.ParseExactDate(deadline).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        state.Goals.Add(new GoalModel
        {
            Id = FinanceEngine.GenerateId("goal"),
            Name = name,
            TargetAmount = target,
            CurrentAmount = current,
            MonthlyPlanned = monthly,
            Deadline = deadline,
            Color = "#059669"
        });
        return $"Meta \"{name}\" ({Fmt(target)}) criada com sucesso.";
    }

    private static string ApplyContributeGoal(VaultState state, string paramsJson, string monthKey)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        GoalModel goal = ResolveGoal(state, p) ?? throw new KeyNotFoundException("Meta não encontrada.");
        decimal amt = FinanceEngine.RoundCents(GetDecimal(p, "amount"));
        if (amt == 0m) throw new ArgumentException("Valor do aporte inválido.");
        bool createTx = GetBool(p, "createTransaction", true);
        string mKey = FinanceEngine.NormalizeMonthKey(GetString(p, "month", monthKey));

        goal.CurrentAmount = Math.Max(0m, FinanceEngine.RoundCents(goal.CurrentAmount + amt));
        if (createTx && amt > 0m)
        {
            AddContributionTx(state, amt, $"Aporte: {goal.Name}", "cat_dividas", mKey);
        }
        return $"Aporte de {Fmt(amt)} registrado na meta \"{goal.Name}\" (novo saldo: {Fmt(goal.CurrentAmount)}).";
    }

    private static string ApplyContributeEmergencyFund(VaultState state, string paramsJson, string monthKey)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        decimal amt = FinanceEngine.RoundCents(GetDecimal(p, "amount"));
        if (amt == 0m) throw new ArgumentException("Valor do aporte inválido.");
        bool createTx = GetBool(p, "createTransaction", true);
        string mKey = FinanceEngine.NormalizeMonthKey(GetString(p, "month", monthKey));

        state.EmergencyFund.CurrentAmount = Math.Max(0m, FinanceEngine.RoundCents(state.EmergencyFund.CurrentAmount + amt));
        if (createTx && amt > 0m)
        {
            AddContributionTx(state, amt, "Reserva de Emergência", "cat_reserva", mKey);
        }
        return $"Aporte de {Fmt(amt)} registrado na reserva de emergência (novo saldo: {Fmt(state.EmergencyFund.CurrentAmount)}).";
    }

    private static string ApplySetCategoryLimit(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        string catId = ResolveCategoryId(state, p, "expense");
        CategoryModel cat = state.Categories.FirstOrDefault(c => c.Id == catId && c.Type == "expense")
            ?? throw new KeyNotFoundException("Categoria de despesa não encontrada.");
        decimal limit = Math.Max(0m, FinanceEngine.RoundCents(GetDecimal(p, "monthlyLimit")));
        cat.MonthlyLimit = limit;
        return $"Limite mensal de \"{cat.Name}\" atualizado para {Fmt(limit)}.";
    }

    private static string ApplyCreateRule(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        string kw = GetString(p, "keyword", "").Trim();
        if (string.IsNullOrEmpty(kw) || kw.Length > 50) throw new ArgumentException("Palavra-chave inválida.");
        string catId = ResolveCategoryId(state, p, null);
        CategoryModel cat = state.Categories.FirstOrDefault(c => c.Id == catId)
            ?? throw new ArgumentException("Categoria inválida.");
        string nature = GetString(p, "nature", "variavel").ToLowerInvariant() == "fixa" ? "fixa" : "variavel";
        bool applyExisting = GetBool(p, "applyToExisting", false);

        var rule = new CategorizationRuleModel
        {
            Id = FinanceEngine.GenerateId("rule"),
            Keyword = kw,
            CategoryId = cat.Id,
            Nature = nature
        };
        state.CategorizationRules.Insert(0, rule);
        int updated = applyExisting ? FinanceEngine.ApplyCategorizationRuleToExisting(state, rule) : 0;
        return updated > 0
            ? $"Regra \"{kw}\" → {cat.Name} criada e aplicada em {updated} lançamento(s) existente(s)."
            : $"Regra \"{kw}\" → {cat.Name} criada com sucesso.";
    }

    private static string ApplyUpdateBudgetRule(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        int ess = GetInt(p, "essenciais", 50);
        int est = GetInt(p, "estiloVida", 30);
        int met = GetInt(p, "metasDividas", 20);
        if (ess < 0 || est < 0 || met < 0 || ess + est + met != 100)
        {
            throw new ArgumentException("Os percentuais da regra devem somar exatamente 100%.");
        }
        state.BudgetRule = new BudgetRuleModel { Essenciais = ess, EstiloVida = est, MetasDividas = met };
        return $"Regra de orçamento atualizada para {ess}/{est}/{met}.";
    }

    private static string ApplyUpdateProfile(VaultState state, string paramsJson)
    {
        using JsonDocument doc = JsonDocument.Parse(paramsJson);
        JsonElement p = doc.RootElement;
        decimal salary = FinanceEngine.RoundCents(GetDecimal(p, "monthlySalary", state.Profile.MonthlySalary));
        int pct = GetInt(p, "targetSavingsRatePct", state.Profile.TargetSavingsRatePct);
        decimal fixedOther = FinanceEngine.RoundCents(GetDecimal(p, "monthlyFixedOutsideCard", state.Profile.MonthlyFixedOutsideCard));
        if (salary < 0m || fixedOther < 0m) throw new ArgumentException("Valores não podem ser negativos.");
        if (pct is < 1 or > 80) throw new ArgumentException("A meta de poupança deve estar entre 1% e 80%.");
        state.Profile = new FinancialProfileModel
        {
            MonthlySalary = salary,
            TargetSavingsRatePct = pct,
            MonthlyFixedOutsideCard = fixedOther
        };
        return $"Perfil atualizado: salário {Fmt(salary)}, meta de poupança {pct}%, fixas fora do cartão {Fmt(fixedOther)}.";
    }

    private static void AddContributionTx(VaultState state, decimal amount, string description, string preferredCatId, string mKey)
    {
        FinanceEngine.TryParseMonthKey(mKey, out int y, out int m);
        int maxDay = DateTime.DaysInMonth(y, m);
        int day = mKey == FinanceEngine.GetCurrentMonthKey() ? Math.Min(DateTime.Now.Day, maxDay) : Math.Min(10, maxDay);
        string catId = state.Categories.Any(c => c.Id == preferredCatId)
            ? preferredCatId
            : (state.Categories.FirstOrDefault(c => c.Type == "expense" && c.Bucket == "metas_dividas")?.Id
                ?? state.Categories.First(c => c.Type == "expense").Id);

        state.Transactions.Add(new TransactionModel
        {
            Id = FinanceEngine.GenerateId("tx"),
            Type = "expense",
            Description = description,
            Amount = amount,
            Date = $"{y:D4}-{m:D2}-{day:D2}",
            BillingMonth = mKey,
            CategoryId = catId,
            Nature = "variavel",
            PaymentMethod = "pix",
            CardId = null,
            InstallmentNumber = 1,
            InstallmentTotal = 1,
            Notes = "Gerado automaticamente via Velo Coach IA"
        });
    }

    // --- Parsing & Helpers ---

    private static ParsedAgentResponse ParseAgentResponse(string raw)
    {
        string trimmed = (raw ?? "").Trim();
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0) trimmed = trimmed[(firstNewline + 1)..];
            int lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) trimmed = trimmed[..lastFence];
            trimmed = trimmed.Trim();
        }

        int start = trimmed.IndexOf('{');
        int end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            string candidate = trimmed[start..(end + 1)];
            try
            {
                using JsonDocument doc = JsonDocument.Parse(candidate);
                JsonElement root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    string answer = GetString(root, "answer", "");
                    List<string> highlights = GetStringList(root, "highlights");
                    List<string> followUps = GetStringList(root, "suggestedFollowUps");
                    List<RawProposedAction> actions = [];
                    if (root.TryGetProperty("actions", out JsonElement actsEl) && actsEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in actsEl.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object) continue;
                            string type = GetString(item, "type", "");
                            string title = GetString(item, "title", "");
                            string summary = GetString(item, "summary", "");
                            JsonElement prms = item.TryGetProperty("params", out JsonElement pe) ? pe.Clone() : default;
                            if (!string.IsNullOrWhiteSpace(type) && prms.ValueKind == JsonValueKind.Object)
                            {
                                actions.Add(new RawProposedAction(type, title, summary, prms));
                            }
                        }
                    }
                    if (!string.IsNullOrWhiteSpace(answer) || actions.Count > 0)
                    {
                        return new ParsedAgentResponse(answer, highlights, followUps, actions);
                    }
                }
            }
            catch
            {
                // fallback below
            }
        }

        return new ParsedAgentResponse(trimmed, [], [], []);
    }

    private void RecordHistoryMessage(string? userQuestion, BotReplyDto reply)
    {
        lock (_sync)
        {
            if (!string.IsNullOrWhiteSpace(userQuestion))
            {
                _history.Add(new AgentHistoryMessageDto(
                    "user",
                    userQuestion,
                    DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)));
            }
            _history.Add(new AgentHistoryMessageDto(
                "assistant",
                reply.Answer,
                reply.TimestampIso,
                reply.Mode,
                reply.ProviderLabel,
                reply.FallbackReason,
                reply.Highlights,
                reply.ProposedActions));

            while (_history.Count > MaxHistoryItems)
            {
                _history.RemoveAt(0);
            }
        }
    }

    private void PruneOldActionsLocked()
    {
        if (_pendingActions.Count < MaxPendingActions) return;
        List<string> toRemove = _pendingActions.Values
            .OrderBy(a => a.CreatedAtIso, StringComparer.Ordinal)
            .Take(_pendingActions.Count - MaxPendingActions + 10)
            .Select(a => a.Id)
            .ToList();
        foreach (string id in toRemove)
        {
            _pendingActions.Remove(id);
        }
    }

    private static string ResolveCategoryId(VaultState state, JsonElement p, string? requiredType)
    {
        string rawId = GetString(p, "categoryId", "").Trim();
        if (!string.IsNullOrEmpty(rawId) && state.Categories.Any(c => c.Id == rawId && (requiredType is null || c.Type == requiredType)))
        {
            return rawId;
        }
        string rawName = GetString(p, "categoryName", "").Trim();
        if (!string.IsNullOrEmpty(rawName))
        {
            CategoryModel? byName = state.Categories.FirstOrDefault(c =>
                (requiredType is null || c.Type == requiredType)
                && (c.Name.Equals(rawName, StringComparison.OrdinalIgnoreCase)
                    || c.Name.Contains(rawName, StringComparison.OrdinalIgnoreCase)));
            if (byName is not null) return byName.Id;
        }
        return state.Categories.FirstOrDefault(c => requiredType is null || c.Type == requiredType)?.Id ?? "";
    }

    private static string? ResolveCardId(VaultState state, JsonElement p)
    {
        string rawId = GetString(p, "cardId", "").Trim();
        if (!string.IsNullOrEmpty(rawId) && state.Cards.Any(c => c.Id == rawId)) return rawId;
        string rawName = GetString(p, "cardName", "").Trim();
        if (!string.IsNullOrEmpty(rawName))
        {
            CreditCardModel? byName = state.Cards.FirstOrDefault(c =>
                c.Name.Equals(rawName, StringComparison.OrdinalIgnoreCase)
                || c.Name.Contains(rawName, StringComparison.OrdinalIgnoreCase));
            if (byName is not null) return byName.Id;
        }
        return state.Cards.Count == 1 ? state.Cards[0].Id : null;
    }

    private static GoalModel? ResolveGoal(VaultState state, JsonElement p)
    {
        string rawId = GetString(p, "goalId", "").Trim();
        if (!string.IsNullOrEmpty(rawId))
        {
            GoalModel? byId = state.Goals.FirstOrDefault(g => g.Id == rawId);
            if (byId is not null) return byId;
        }
        string rawName = GetString(p, "goalName", "").Trim();
        if (!string.IsNullOrEmpty(rawName))
        {
            return state.Goals.FirstOrDefault(g =>
                g.Name.Equals(rawName, StringComparison.OrdinalIgnoreCase)
                || g.Name.Contains(rawName, StringComparison.OrdinalIgnoreCase));
        }
        return null;
    }

    private static string GetString(JsonElement obj, string prop, string fallback)
    {
        if (obj.TryGetProperty(prop, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.String) return el.GetString() ?? fallback;
            if (el.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False) return el.ToString();
        }
        return fallback;
    }

    private static decimal GetDecimal(JsonElement obj, string prop, decimal fallback = 0m)
    {
        if (obj.TryGetProperty(prop, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out decimal d)) return d;
            if (el.ValueKind == JsonValueKind.String)
            {
                string s = (el.GetString() ?? "").Replace("R$", "").Trim().Replace(",", ".");
                if (decimal.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal parsed)) return parsed;
            }
        }
        return fallback;
    }

    private static int GetInt(JsonElement obj, string prop, int fallback = 0)
    {
        if (obj.TryGetProperty(prop, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out int i)) return i;
            if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out decimal d)) return (int)Math.Round(d);
            if (el.ValueKind == JsonValueKind.String && int.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)) return parsed;
        }
        return fallback;
    }

    private static bool GetBool(JsonElement obj, string prop, bool fallback)
    {
        if (obj.TryGetProperty(prop, out JsonElement el))
        {
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString(), out bool b)) return b;
        }
        return fallback;
    }

    private static List<string> GetStringList(JsonElement obj, string prop)
    {
        var list = new List<string>();
        if (obj.TryGetProperty(prop, out JsonElement el) && el.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    string s = (item.GetString() ?? "").Trim();
                    if (!string.IsNullOrEmpty(s)) list.Add(s);
                }
            }
        }
        return list;
    }

    private static string NormalizeProvider(string? raw)
    {
        string p = (raw ?? "").Trim().ToLowerInvariant();
        return p is ProviderGemini or ProviderOpenAi or ProviderOllama ? p : ProviderOffline;
    }

    public static string GetProviderLabel(string provider) => NormalizeProvider(provider) switch
    {
        ProviderGemini => "Gemini",
        ProviderOpenAi => "OpenAI",
        ProviderOllama => "Ollama (Local)",
        _ => "Offline (Local)"
    };

    public static string GetDefaultModel(string provider) => NormalizeProvider(provider) switch
    {
        ProviderGemini => DefaultGeminiModel,
        ProviderOpenAi => DefaultOpenAiModel,
        ProviderOllama => DefaultOllamaModel,
        _ => ""
    };

    public static string GetDefaultBaseUrl(string provider) => NormalizeProvider(provider) switch
    {
        ProviderGemini => DefaultGeminiBaseUrl,
        ProviderOpenAi => DefaultOpenAiBaseUrl,
        ProviderOllama => DefaultOllamaBaseUrl,
        _ => ""
    };

    private static string MaskSecret(string secret)
    {
        if (string.IsNullOrEmpty(secret)) return "";
        return secret.Length <= 4
            ? new string('*', secret.Length)
            : new string('*', Math.Min(12, secret.Length - 4)) + secret[^4..];
    }

    private static bool IsFallbackable(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException or InvalidOperationException or JsonException or TimeoutException;

    private static string FormatFallbackReason(string providerLabel, Exception ex)
    {
        string detail = ex is TaskCanceledException
            ? "tempo limite esgotado"
            : Truncate(ex.Message, 140);
        return $"Não foi possível usar {providerLabel} ({detail}). Respondendo com o motor offline.";
    }

    private static string ExtractErrorMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "sem detalhes";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out JsonElement err))
            {
                if (err.ValueKind == JsonValueKind.String) return Truncate(err.GetString() ?? "", 280);
                if (err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out JsonElement msg))
                {
                    return Truncate(msg.GetString() ?? "", 280);
                }
            }
        }
        catch { }
        return Truncate(body, 140);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private static string Fmt(decimal value) => FinanceEngine.FormatCurrency(value);

    private sealed record RawProposedAction(string Type, string Title, string Summary, JsonElement Params);

    private sealed record ParsedAgentResponse(
        string Answer,
        List<string> Highlights,
        List<string> SuggestedFollowUps,
        List<RawProposedAction> Actions);

    public sealed class PendingActionRecord(
        string id,
        string type,
        string title,
        string summary,
        Dictionary<string, string> details,
        string paramsJson,
        string monthKey,
        string createdAtIso)
    {
        public string Id { get; } = id;
        public string Type { get; } = type;
        public string Title { get; } = title;
        public string Summary { get; } = summary;
        public Dictionary<string, string> Details { get; } = details;
        public string ParamsJson { get; } = paramsJson;
        public string MonthKey { get; } = monthKey;
        public string CreatedAtIso { get; } = createdAtIso;
        public string Status { get; set; } = "pending";

        public AgentPendingActionDto ToDto() =>
            new(Id, Type, Title, Summary, new Dictionary<string, string>(Details, StringComparer.Ordinal), Status, CreatedAtIso);
    }
}
