using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControleGastos.Web.Models;
using Microsoft.Extensions.Hosting;

namespace ControleGastos.Web.Services;

/// <summary>
/// Bot oficial do Telegram (Bot API via long-polling outbound, sem webhook nem porta aberta).
/// Roda apenas enquanto o cofre estiver desbloqueado e o Telegram estiver ativado.
/// </summary>
public sealed class TelegramBotService : BackgroundService
{
    public const string DefaultApiBaseUrl = "https://api.telegram.org";
    private const int LongPollTimeoutSeconds = 15;
    private const int MaxTelegramMessageLength = 3900;

    private readonly VaultRepository _repo;
    private readonly FinancialAiAgentService _aiAgent;
    private readonly HttpClient _http;
    private readonly string _apiBaseUrl;
    private readonly bool _enableBackgroundPolling;
    private readonly object _sync = new();

    private long _offset;
    private bool _isPolling;
    private string? _lastError;
    private string? _lastActivityIso;
    private string _activeToken = "";
    private string _activeAllowedChatId = "";
    private bool _activeEnabled;
    private bool _webhookCleared;

    public TelegramBotService(
        VaultRepository repo,
        FinancialAiAgentService aiAgent,
        HttpMessageHandler? handler = null,
        string? apiBaseUrl = null,
        bool enableBackgroundPolling = true)
    {
        _repo = repo;
        _aiAgent = aiAgent;
        _apiBaseUrl = (apiBaseUrl ?? DefaultApiBaseUrl).TrimEnd('/');
        _enableBackgroundPolling = enableBackgroundPolling;
        _http = handler is not null ? new HttpClient(handler, disposeHandler: false) : new HttpClient();
        _http.Timeout = TimeSpan.FromSeconds(LongPollTimeoutSeconds + 20);
    }

    public TelegramStatusDto BuildStatus(TelegramConfigModel? cfg)
    {
        string token = (cfg?.BotToken ?? "").Trim();
        bool hasToken = !string.IsNullOrEmpty(token);
        lock (_sync)
        {
            return new TelegramStatusDto(
                cfg?.Enabled == true,
                hasToken,
                MaskToken(token),
                (cfg?.AllowedChatId ?? "").Trim(),
                (cfg?.BotUsername ?? "").Trim(),
                cfg?.KeepSessionActive == true,
                _isPolling,
                _lastError,
                _lastActivityIso);
        }
    }

    public static TelegramConfigModel NormalizeAndValidateConfig(TelegramConfigModel? existing, TelegramConfigInput input)
    {
        string token = (input.BotToken ?? "").Trim();
        if (string.IsNullOrEmpty(token) && input.KeepExistingToken && existing is not null)
        {
            token = (existing.BotToken ?? "").Trim();
        }

        string chatId = (input.AllowedChatId ?? "").Trim();
        if (!string.IsNullOrEmpty(chatId) && !long.TryParse(chatId, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            throw new ArgumentException("O Chat ID deve ser numérico (ex.: 123456789). Envie /id para o seu bot para descobrir.");
        }

        if (input.Enabled && string.IsNullOrEmpty(token))
        {
            throw new ArgumentException("Informe o Bot Token gerado pelo @BotFather para ativar o Telegram.");
        }

        return new TelegramConfigModel
        {
            Enabled = input.Enabled,
            BotToken = token,
            AllowedChatId = chatId,
            BotUsername = existing?.BotUsername ?? "",
            KeepSessionActive = input.KeepSessionActive
        };
    }

    public async Task<string> TestConnectionAsync(string token, CancellationToken ct = default)
    {
        string clean = (token ?? "").Trim();
        if (string.IsNullOrEmpty(clean))
        {
            throw new ArgumentException("Informe o Bot Token do Telegram.");
        }

        string url = $"{_apiBaseUrl}/bot{clean}/getMe";
        using HttpResponseMessage resp = await _http.GetAsync(url, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Telegram retornou HTTP {(int)resp.StatusCode}: {ExtractTelegramError(body)}");
        }

        using JsonDocument doc = JsonDocument.Parse(body);
        JsonElement root = doc.RootElement;
        if (!root.TryGetProperty("ok", out JsonElement okEl) || okEl.ValueKind != JsonValueKind.True)
        {
            throw new InvalidOperationException($"Falha ao validar token no Telegram: {ExtractTelegramError(body)}");
        }

        string username = "";
        if (root.TryGetProperty("result", out JsonElement resEl) && resEl.TryGetProperty("username", out JsonElement uEl))
        {
            username = uEl.GetString() ?? "";
        }
        return username;
    }

    public void ApplyConfig(TelegramConfigModel? cfg)
    {
        lock (_sync)
        {
            string newToken = (cfg?.BotToken ?? "").Trim();
            if (!string.Equals(_activeToken, newToken, StringComparison.Ordinal))
            {
                _offset = 0;
                _webhookCleared = false;
            }
            _activeToken = newToken;
            _activeAllowedChatId = (cfg?.AllowedChatId ?? "").Trim();
            _activeEnabled = cfg?.Enabled == true && !string.IsNullOrEmpty(newToken);
            if (_activeEnabled)
            {
                _lastError = null;
                Console.WriteLine("[Telegram] Bot ativado (aguardando mensagens via long-polling).");
            }
        }
    }

    public void StopForLock()
    {
        lock (_sync)
        {
            _activeEnabled = false;
            _activeToken = "";
            _activeAllowedChatId = "";
            _isPolling = false;
            _webhookCleared = false;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_enableBackgroundPolling) return;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_repo.IsUnlocked())
                {
                    StopForLock();
                    await Task.Delay(1500, stoppingToken);
                    continue;
                }

                string token;
                string allowedChatId;
                bool enabled;
                long offset;

                lock (_sync)
                {
                    token = _activeToken;
                    allowedChatId = _activeAllowedChatId;
                    enabled = _activeEnabled;
                    offset = _offset;
                }

                if (!enabled || string.IsNullOrEmpty(token))
                {
                    // Sincroniza uma vez caso o cofre tenha acabado de ser desbloqueado
                    try
                    {
                        TelegramConfigModel cfg = await _repo.ReadAsync(s => s.Telegram ?? new TelegramConfigModel());
                        ApplyConfig(cfg);
                    }
                    catch
                    {
                        // cofre bloqueou no meio
                    }

                    lock (_sync) _isPolling = false;
                    await Task.Delay(1500, stoppingToken);
                    continue;
                }

                bool needClearWebhook;
                lock (_sync)
                {
                    _isPolling = true;
                    needClearWebhook = !_webhookCleared;
                }

                if (needClearWebhook)
                {
                    try
                    {
                        using HttpResponseMessage whResp = await _http.PostAsJsonAsync(
                            $"{_apiBaseUrl}/bot{token}/deleteWebhook",
                            new { drop_pending_updates = false },
                            stoppingToken);
                        if (whResp.IsSuccessStatusCode)
                        {
                            lock (_sync) _webhookCleared = true;
                        }
                    }
                    catch { }
                }

                string url = $"{_apiBaseUrl}/bot{token}/getUpdates";
                using HttpResponseMessage resp = await _http.PostAsJsonAsync(url, new
                {
                    timeout = LongPollTimeoutSeconds,
                    offset,
                    allowed_updates = new[] { "message", "callback_query" }
                }, stoppingToken);
                string body = await resp.Content.ReadAsStringAsync(stoppingToken);

                if (!resp.IsSuccessStatusCode)
                {
                    string err = Sanitize($"HTTP {(int)resp.StatusCode}: {ExtractTelegramError(body)}", token);
                    Console.WriteLine($"[Telegram] Erro no getUpdates: {err}");
                    lock (_sync) _lastError = err;
                    await Task.Delay(5000, stoppingToken);
                    continue;
                }

                lock (_sync) _lastError = null;

                using JsonDocument doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("result", out JsonElement results) && results.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement update in results.EnumerateArray())
                    {
                        if (update.TryGetProperty("update_id", out JsonElement uidEl) && uidEl.TryGetInt64(out long uid))
                        {
                            lock (_sync)
                            {
                                if (uid >= _offset) _offset = uid + 1;
                            }
                        }

                        if (!_repo.IsUnlocked()) break;
                        await ProcessUpdateJsonAsync(update, token, allowedChatId, stoppingToken);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                string tok;
                lock (_sync)
                {
                    tok = _activeToken;
                    _isPolling = false;
                    _lastError = Sanitize(Truncate(ex.Message, 180), tok);
                }
                Console.WriteLine($"[Telegram] Excecao no polling: {Sanitize(Truncate(ex.Message, 180), tok)}");
                try { await Task.Delay(4000, stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }

        lock (_sync) _isPolling = false;
    }

    public async Task ProcessUpdateJsonAsync(JsonElement update, string token, string allowedChatId, CancellationToken ct = default)
    {
        if (update.TryGetProperty("callback_query", out JsonElement cbq) && cbq.ValueKind == JsonValueKind.Object)
        {
            await HandleCallbackQueryAsync(cbq, token, allowedChatId, ct);
            return;
        }

        if (update.TryGetProperty("message", out JsonElement msg) && msg.ValueKind == JsonValueKind.Object)
        {
            await HandleMessageAsync(msg, token, allowedChatId, ct);
        }
    }

    private async Task HandleMessageAsync(JsonElement msg, string token, string allowedChatId, CancellationToken ct)
    {
        if (!msg.TryGetProperty("chat", out JsonElement chatEl)
            || !chatEl.TryGetProperty("id", out JsonElement chatIdEl)
            || !chatIdEl.TryGetInt64(out long chatId))
        {
            return;
        }

        string chatIdStr = chatId.ToString(CultureInfo.InvariantCulture);
        string text = msg.TryGetProperty("text", out JsonElement textEl) && textEl.ValueKind == JsonValueKind.String
            ? (textEl.GetString() ?? "").Trim()
            : "";

        if (string.IsNullOrEmpty(text))
        {
            if (IsAuthorized(chatIdStr, allowedChatId))
            {
                await SendMessageAsync(token, chatIdStr, "Por enquanto aceito apenas mensagens de texto (ex.: <i>gastei 45 no almoço no pix</i>).", null, ct);
            }
            return;
        }

        string cmd = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0].ToLowerInvariant();
        int atIdx = cmd.IndexOf('@');
        if (atIdx > 0) cmd = cmd[..atIdx];

        if (cmd == "/id")
        {
            await SendMessageAsync(token, chatIdStr, $"Seu <b>Chat ID</b> é: <code>{chatIdStr}</code>\n\nCole esse número em <b>Configurar Telegram</b> no Velo para liberar este chat.", null, ct);
            TouchActivity();
            return;
        }

        if (!IsAuthorized(chatIdStr, allowedChatId))
        {
            if (string.IsNullOrWhiteSpace(allowedChatId))
            {
                await SendMessageAsync(token, chatIdStr,
                    $"🔒 <b>Velo Bot aguardando vínculo.</b>\n\nSeu Chat ID é: <code>{chatIdStr}</code>\n" +
                    "Cole esse número em <b>Velo → Previsão &amp; Assistente → Telegram</b> e salve para liberar comandos financeiros.", null, ct);
            }
            return;
        }

        TouchActivity();

        if (!_repo.IsUnlocked())
        {
            await SendMessageAsync(token, chatIdStr, "🔒 O cofre do Velo está bloqueado no computador. Desbloqueie no navegador para continuar.", null, ct);
            return;
        }

        if (cmd is "/start" or "/ajuda" or "/help")
        {
            VaultState snap = await SnapshotVaultAsync();
            AiAgentStatusDto aiStatus = FinancialAiAgentService.BuildStatus(snap.AiAgent);
            string modeLine = aiStatus.IsConfigured
                ? $"IA ativa: <b>{HtmlEscape(aiStatus.ProviderLabel)}</b> ({HtmlEscape(aiStatus.Model)})"
                : "Modo atual: <b>Offline (local)</b>";
            string help =
                "👋 <b>Olá! Sou o Velo Coach IA.</b>\n" +
                modeLine + "\n\n" +
                "<b>Exemplos do que você pode mandar:</b>\n" +
                "• <i>Gastei 45 no almoço no Pix</i>\n" +
                "• <i>Comprei fone de 300 em 3x no Nubank</i>\n" +
                "• <i>Quanto sobra este mês?</i>\n" +
                "• <i>Cria meta viagem de 5000</i>\n" +
                "• <i>Muda o almoço de hoje para 52</i>\n\n" +
                "<b>Comandos rápidos:</b>\n" +
                "/resumo — resumo do mês atual\n" +
                "/nova — limpa o histórico da conversa\n" +
                "/id — mostra seu Chat ID\n\n" +
                "<i>Todas as alterações no cofre pedem confirmação nos botões antes de salvar.</i>";
            await SendMessageAsync(token, chatIdStr, help, null, ct);
            return;
        }

        if (cmd == "/nova")
        {
            _aiAgent.ClearSessionState();
            await _repo.MutateAsync(s =>
            {
                s.AiAgent ??= new AiAgentConfigModel();
                s.AiAgent.SavedHistory = [];
                return true;
            });
            await SendMessageAsync(token, chatIdStr, "🧹 Conversa reiniciada.", null, ct);
            return;
        }

        string mKey = FinanceEngine.GetCurrentMonthKey();

        if (cmd == "/resumo")
        {
            VaultState snap = await SnapshotVaultAsync();
            MonthlySummaryDto sum = FinanceEngine.GetMonthlySummary(snap, mKey);
            FinancialHealthDto health = FinanceEngine.GetFinancialHealthAndInsights(snap, mKey);
            var sb = new StringBuilder();
            sb.AppendLine($"📊 <b>Resumo — {HtmlEscape(FinanceEngine.FormatMonthLabel(mKey, false))}</b>");
            sb.AppendLine();
            sb.AppendLine($"• Receita líquida: <b>{FinanceEngine.FormatCurrency(sum.TotalIncome)}</b>");
            sb.AppendLine($"• Despesas: <b>{FinanceEngine.FormatCurrency(sum.TotalExpense)}</b>");
            sb.AppendLine($"• Saldo: <b>{FinanceEngine.FormatCurrency(sum.Balance)}</b> ({sum.SavingsRate:N1}% poupança)");
            sb.AppendLine($"• Saúde financeira: <b>{health.Score}/100</b> ({HtmlEscape(health.Classification)})");
            var topCats = sum.ByCategory.Where(c => c.Spent > 0m).OrderByDescending(c => c.Spent).Take(3).ToList();
            if (topCats.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("<b>Maiores gastos:</b>");
                foreach (CategorySpendingDto c in topCats)
                {
                    sb.AppendLine($"  - {HtmlEscape(c.Category.Name)}: {FinanceEngine.FormatCurrency(c.Spent)}");
                }
            }
            await SendMessageAsync(token, chatIdStr, sb.ToString().Trim(), null, ct);
            return;
        }

        // Mensagem livre -> Velo Coach IA
        await SendTypingAsync(token, chatIdStr, ct);

        VaultState stateSnap = await SnapshotVaultAsync();
        _aiAgent.HydrateHistoryFromVault(stateSnap);
        BotReplyDto reply = await _aiAgent.AskAsync(stateSnap, mKey, text, ct);

        if (stateSnap.AiAgent?.PersistHistory == true && _repo.IsUnlocked())
        {
            List<AgentHistoryMessageDto> exported = _aiAgent.ExportHistoryForVault();
            await _repo.MutateAsync(s =>
            {
                s.AiAgent ??= new AiAgentConfigModel();
                if (s.AiAgent.PersistHistory) s.AiAgent.SavedHistory = exported;
                return true;
            });
        }

        var msgSb = new StringBuilder();
        msgSb.Append(HtmlEscape(reply.Answer));
        if (!string.IsNullOrWhiteSpace(reply.FallbackReason))
        {
            msgSb.Append("\n\n⚠️ <i>").Append(HtmlEscape(reply.FallbackReason)).Append("</i>");
        }
        if (reply.Highlights is { Count: > 0 })
        {
            msgSb.Append("\n\n");
            foreach (string h in reply.Highlights.Take(4))
            {
                msgSb.Append("▪ ").Append(HtmlEscape(h)).Append('\n');
            }
        }

        await SendMessageAsync(token, chatIdStr, msgSb.ToString().Trim(), null, ct);

        if (reply.ProposedActions is { Count: > 0 })
        {
            foreach (AgentPendingActionDto act in reply.ProposedActions)
            {
                var aSb = new StringBuilder();
                aSb.AppendLine($"⚡ <b>{HtmlEscape(act.Title)}</b>");
                if (!string.IsNullOrWhiteSpace(act.Summary))
                {
                    aSb.AppendLine(HtmlEscape(act.Summary));
                }
                if (act.Details is { Count: > 0 })
                {
                    aSb.AppendLine();
                    foreach ((string k, string v) in act.Details)
                    {
                        aSb.AppendLine($"• <b>{HtmlEscape(k)}:</b> {HtmlEscape(v)}");
                    }
                }

                object keyboard = new
                {
                    inline_keyboard = new[]
                    {
                        new[]
                        {
                            new { text = "✅ Confirmar e salvar", callback_data = $"act:confirm:{act.Id}" },
                            new { text = "❌ Cancelar", callback_data = $"act:reject:{act.Id}" }
                        }
                    }
                };
                await SendMessageAsync(token, chatIdStr, aSb.ToString().Trim(), keyboard, ct);
            }
        }
    }

    private async Task HandleCallbackQueryAsync(JsonElement cbq, string token, string allowedChatId, CancellationToken ct)
    {
        string cbqId = cbq.TryGetProperty("id", out JsonElement idEl) ? (idEl.GetString() ?? "") : "";
        string data = cbq.TryGetProperty("data", out JsonElement dEl) ? (dEl.GetString() ?? "") : "";
        if (!cbq.TryGetProperty("message", out JsonElement msgEl)
            || !msgEl.TryGetProperty("chat", out JsonElement chatEl)
            || !chatEl.TryGetProperty("id", out JsonElement chatIdEl)
            || !chatIdEl.TryGetInt64(out long chatId))
        {
            return;
        }
        long messageId = msgEl.TryGetProperty("message_id", out JsonElement mIdEl) && mIdEl.TryGetInt64(out long mid) ? mid : 0;
        string chatIdStr = chatId.ToString(CultureInfo.InvariantCulture);

        if (!IsAuthorized(chatIdStr, allowedChatId))
        {
            await AnswerCallbackAsync(token, cbqId, "Acesso não autorizado.", ct);
            return;
        }

        TouchActivity();

        if (!_repo.IsUnlocked())
        {
            await AnswerCallbackAsync(token, cbqId, "Cofre bloqueado no computador.", ct);
            return;
        }

        string[] parts = data.Split(':', 3, StringSplitOptions.None);
        if (parts.Length != 3 || parts[0] != "act")
        {
            await AnswerCallbackAsync(token, cbqId, "Comando inválido.", ct);
            return;
        }

        string decision = parts[1];
        string actionId = parts[2];

        try
        {
            if (decision == "confirm")
            {
                FinancialAiAgentService.PendingActionRecord action = _aiAgent.GetPendingActionForConfirmation(actionId);
                string resultMsg = await _repo.MutateAsync(state => _aiAgent.ApplyActionToState(state, action));
                _aiAgent.MarkActionStatus(actionId, "confirmed");
                await AnswerCallbackAsync(token, cbqId, "Salvo no cofre!", ct);
                if (messageId > 0)
                {
                    await EditMessageAsync(token, chatIdStr, messageId, $"✅ <b>Confirmado</b>\n{HtmlEscape(resultMsg)}", ct);
                }
            }
            else if (decision == "reject")
            {
                AgentActionResultDto res = _aiAgent.RejectAction(actionId);
                await AnswerCallbackAsync(token, cbqId, "Cancelado.", ct);
                if (messageId > 0)
                {
                    await EditMessageAsync(token, chatIdStr, messageId, $"❌ <b>Cancelado</b>\n{HtmlEscape(res.Message)}", ct);
                }
            }
        }
        catch (Exception ex) when (ex is KeyNotFoundException or ArgumentException or InvalidOperationException)
        {
            await AnswerCallbackAsync(token, cbqId, Truncate(ex.Message, 180), ct);
            if (messageId > 0)
            {
                await EditMessageAsync(token, chatIdStr, messageId, $"⚠️ <b>Não concluído</b>\n{HtmlEscape(ex.Message)}", ct);
            }
        }
    }

    private async Task SendTypingAsync(string token, string chatId, CancellationToken ct)
    {
        try
        {
            string url = $"{_apiBaseUrl}/bot{token}/sendChatAction";
            using HttpResponseMessage _ = await _http.PostAsJsonAsync(url, new { chat_id = chatId, action = "typing" }, ct);
        }
        catch { }
    }

    private async Task SendMessageAsync(string token, string chatId, string htmlText, object? replyMarkup, CancellationToken ct)
    {
        string url = $"{_apiBaseUrl}/bot{token}/sendMessage";
        List<string> chunks = SplitMessage(htmlText);
        for (int i = 0; i < chunks.Count; i++)
        {
            bool isLast = i == chunks.Count - 1;
            object payload = isLast && replyMarkup is not null
                ? new { chat_id = chatId, text = chunks[i], parse_mode = "HTML", reply_markup = replyMarkup }
                : new { chat_id = chatId, text = chunks[i], parse_mode = "HTML" };
            using HttpResponseMessage resp = await _http.PostAsJsonAsync(url, payload, ct);
            if (!resp.IsSuccessStatusCode)
            {
                // Fallback sem parse_mode caso algum HTML fique malformado no corte
                object plain = isLast && replyMarkup is not null
                    ? new { chat_id = chatId, text = StripHtml(chunks[i]), reply_markup = replyMarkup }
                    : new { chat_id = chatId, text = StripHtml(chunks[i]) };
                using HttpResponseMessage _ = await _http.PostAsJsonAsync(url, plain, ct);
            }
        }
    }

    private async Task EditMessageAsync(string token, string chatId, long messageId, string htmlText, CancellationToken ct)
    {
        try
        {
            string url = $"{_apiBaseUrl}/bot{token}/editMessageText";
            using HttpResponseMessage _ = await _http.PostAsJsonAsync(url, new
            {
                chat_id = chatId,
                message_id = messageId,
                text = htmlText,
                parse_mode = "HTML"
            }, ct);
        }
        catch { }
    }

    private async Task AnswerCallbackAsync(string token, string callbackQueryId, string text, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(callbackQueryId)) return;
        try
        {
            string url = $"{_apiBaseUrl}/bot{token}/answerCallbackQuery";
            using HttpResponseMessage _ = await _http.PostAsJsonAsync(url, new
            {
                callback_query_id = callbackQueryId,
                text = Truncate(text, 190)
            }, ct);
        }
        catch { }
    }

    private async Task<VaultState> SnapshotVaultAsync()
    {
        return await _repo.ReadAsync(state =>
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(state, VaultCryptoService.JsonOptions);
            try
            {
                VaultState clone = JsonSerializer.Deserialize<VaultState>(bytes, VaultCryptoService.JsonOptions)!;
                FinanceEngine.EnsureStateIntegrity(clone);
                return clone;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        });
    }

    private static bool IsAuthorized(string incomingChatId, string allowedChatId) =>
        !string.IsNullOrWhiteSpace(allowedChatId)
        && string.Equals(incomingChatId.Trim(), allowedChatId.Trim(), StringComparison.Ordinal);

    private void TouchActivity()
    {
        lock (_sync) _lastActivityIso = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    }

    private static string MaskToken(string token)
    {
        if (string.IsNullOrEmpty(token)) return "";
        return token.Length <= 6
            ? new string('*', token.Length)
            : token[..Math.Min(4, token.Length)] + new string('*', 8) + token[^4..];
    }

    private static string Sanitize(string text, string secret) =>
        string.IsNullOrEmpty(secret) ? text : text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);

    private static string ExtractTelegramError(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return "sem detalhes";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("description", out JsonElement desc))
            {
                return Truncate(desc.GetString() ?? "", 220);
            }
        }
        catch { }
        return Truncate(body, 220);
    }

    private static List<string> SplitMessage(string text)
    {
        if (text.Length <= MaxTelegramMessageLength) return [text];
        var parts = new List<string>();
        int idx = 0;
        while (idx < text.Length)
        {
            int len = Math.Min(MaxTelegramMessageLength, text.Length - idx);
            parts.Add(text.Substring(idx, len));
            idx += len;
        }
        return parts;
    }

    private static string HtmlEscape(string? s) =>
        string.IsNullOrEmpty(s) ? "" : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static string StripHtml(string s) =>
        s.Replace("<b>", "").Replace("</b>", "").Replace("<i>", "").Replace("</i>", "").Replace("<code>", "").Replace("</code>", "");

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];
}
