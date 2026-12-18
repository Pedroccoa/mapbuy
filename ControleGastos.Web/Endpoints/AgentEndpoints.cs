using System.Security.Cryptography;
using System.Text.Json;
using ControleGastos.Web.Models;
using ControleGastos.Web.Services;

namespace ControleGastos.Web.Endpoints;

public static class AgentEndpoints
{
    public static void MapAgentEndpoints(this WebApplication app)
    {
        app.MapGet("/api/bot/checkin", async (string? month, bool? ai, VaultRepository repo, FinancialAiAgentService aiAgent, CancellationToken ct) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(month);
            VaultState snapshot = await SnapshotVaultAsync(repo);
            BotReplyDto reply = await aiAgent.BuildCheckInAsync(snapshot, mKey, useAi: ai == true, ct);
            return Results.Ok(reply);
        });

        app.MapPost("/api/bot/ask", async (BotQuestionInput input, VaultRepository repo, FinancialAiAgentService aiAgent, CancellationToken ct) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(input.Month);
            VaultState snapshot = await SnapshotVaultAsync(repo);
            aiAgent.HydrateHistoryFromVault(snapshot);
            BotReplyDto reply = await aiAgent.AskAsync(snapshot, mKey, input.Question, ct);

            if (snapshot.AiAgent?.PersistHistory == true)
            {
                List<AgentHistoryMessageDto> exported = aiAgent.ExportHistoryForVault();
                await repo.MutateAsync(state =>
                {
                    state.AiAgent ??= new AiAgentConfigModel();
                    if (state.AiAgent.PersistHistory)
                    {
                        state.AiAgent.SavedHistory = exported;
                    }
                    return true;
                });
            }

            return Results.Ok(reply);
        });

        app.MapGet("/api/agent/config", async (VaultRepository repo) =>
        {
            AiAgentStatusDto status = await repo.ReadAsync(state => FinancialAiAgentService.BuildStatus(state.AiAgent));
            return Results.Ok(status);
        });

        app.MapPut("/api/agent/config", async (AiAgentConfigInput input, VaultRepository repo, FinancialAiAgentService aiAgent, CancellationToken ct) =>
        {
            try
            {
                AiAgentConfigModel existing = await repo.ReadAsync(state => state.AiAgent ?? new AiAgentConfigModel());
                AiAgentConfigModel normalized = FinancialAiAgentService.NormalizeAndValidateConfig(existing, input);

                if (input.TestConnection && normalized.Provider != FinancialAiAgentService.ProviderOffline)
                {
                    await aiAgent.TestConnectionAsync(normalized, ct);
                }

                await repo.MutateAsync(state =>
                {
                    state.AiAgent = normalized;
                    return true;
                });

                return Results.Ok(FinancialAiAgentService.BuildStatus(normalized));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/agent/config", async (VaultRepository repo) =>
        {
            var empty = new AiAgentConfigModel();
            await repo.MutateAsync(state =>
            {
                state.AiAgent = empty;
                return true;
            });
            return Results.Ok(FinancialAiAgentService.BuildStatus(empty));
        });

        app.MapPost("/api/agent/models", async (AiAgentModelsRequest input, VaultRepository repo, FinancialAiAgentService aiAgent, CancellationToken ct) =>
        {
            try
            {
                AiAgentConfigModel existing = await repo.ReadAsync(state => state.AiAgent ?? new AiAgentConfigModel());
                string rawProvider = (input.Provider ?? "").Trim().ToLowerInvariant();
                if (rawProvider is not (FinancialAiAgentService.ProviderGemini or FinancialAiAgentService.ProviderOpenAi or FinancialAiAgentService.ProviderOllama))
                {
                    return Results.Ok(new AiAgentModelsResponse("offline", []));
                }

                string apiKey = (input.ApiKey ?? "").Trim();
                if (string.IsNullOrEmpty(apiKey) && input.KeepExistingApiKey
                    && string.Equals(existing.Provider, rawProvider, StringComparison.OrdinalIgnoreCase))
                {
                    apiKey = (existing.ApiKey ?? "").Trim();
                }

                var probeCfg = new AiAgentConfigModel
                {
                    Provider = rawProvider,
                    ApiKey = apiKey,
                    BaseUrl = (input.BaseUrl ?? "").Trim()
                };

                List<string> models = await aiAgent.ListModelsAsync(probeCfg, ct);
                return Results.Ok(new AiAgentModelsResponse(rawProvider, models));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapGet("/api/agent/history", async (VaultRepository repo, FinancialAiAgentService aiAgent) =>
        {
            VaultState snapshot = await SnapshotVaultAsync(repo);
            aiAgent.HydrateHistoryFromVault(snapshot);
            return Results.Ok(new { messages = aiAgent.GetHistory() });
        });

        app.MapPost("/api/agent/reset", async (VaultRepository repo, FinancialAiAgentService aiAgent) =>
        {
            aiAgent.ClearSessionState();
            await repo.MutateAsync(state =>
            {
                state.AiAgent ??= new AiAgentConfigModel();
                state.AiAgent.SavedHistory = [];
                return true;
            });
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/agent/actions/{id}/confirm", async (string id, VaultRepository repo, FinancialAiAgentService aiAgent) =>
        {
            try
            {
                FinancialAiAgentService.PendingActionRecord action = aiAgent.GetPendingActionForConfirmation(id);
                string message = await repo.MutateAsync(state => aiAgent.ApplyActionToState(state, action));
                aiAgent.MarkActionStatus(id, "confirmed");
                return Results.Ok(new AgentActionResultDto(id, "confirmed", message, true));
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/agent/actions/{id}/reject", (string id, FinancialAiAgentService aiAgent) =>
        {
            try
            {
                AgentActionResultDto result = aiAgent.RejectAction(id);
                return Results.Ok(result);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/agent/parse-statement", async (HttpRequest request, VaultRepository repo, FinancialAiAgentService aiAgent, CancellationToken ct) =>
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "Envie o arquivo PDF via formulário multipart." });
            }
            IFormCollection form = await request.ReadFormAsync(ct);
            string sourceMode = (form["sourceMode"].FirstOrDefault() ?? "auto").Trim().ToLowerInvariant();
            IFormFile? file = form.Files.FirstOrDefault(f => f.Length > 0);
            if (file is null)
            {
                return Results.BadRequest(new { error = "Selecione um arquivo PDF válido." });
            }
            if (file.Length > 2 * 1024 * 1024)
            {
                return Results.BadRequest(new { error = "O arquivo PDF excede o limite de 2 MB." });
            }

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms, ct);
            byte[] bytes = ms.ToArray();

            try
            {
                VaultState snapshot = await SnapshotVaultAsync(repo);
                ImportPreviewResponseDto preview = await aiAgent.ParseStatementPdfAsync(snapshot, bytes, file.FileName, sourceMode, ct);
                return Results.Ok(preview);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // --- ML Local (Categorizador) & Assinaturas/Recorrências ---

        app.MapPost("/api/ml/suggest-category", async (CategorySuggestionRequest input, VaultRepository repo) =>
        {
            CategorySuggestionDto sug = await repo.ReadAsync(state =>
                SmartCategorizerService.Suggest(state, input.Description, input.Type));
            return Results.Ok(sug);
        });

        app.MapGet("/api/subscriptions", async (string? month, VaultRepository repo) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(month);
            SubscriptionsOverviewDto overview = await repo.ReadAsync(state =>
                SmartCategorizerService.DetectRecurringExpenses(state, mKey));
            return Results.Ok(overview);
        });

        // --- Bot Telegram (Entrada rápida mobile via long-polling) ---

        app.MapGet("/api/telegram/config", async (VaultRepository repo, TelegramBotService telegram) =>
        {
            TelegramConfigModel cfg = await repo.ReadAsync(state => state.Telegram ?? new TelegramConfigModel());
            return Results.Ok(telegram.BuildStatus(cfg));
        });

        app.MapPut("/api/telegram/config", async (TelegramConfigInput input, VaultRepository repo, TelegramBotService telegram, CancellationToken ct) =>
        {
            try
            {
                TelegramConfigModel existing = await repo.ReadAsync(state => state.Telegram ?? new TelegramConfigModel());
                TelegramConfigModel normalized = TelegramBotService.NormalizeAndValidateConfig(existing, input);

                if ((input.TestConnection || normalized.Enabled) && !string.IsNullOrEmpty(normalized.BotToken))
                {
                    if (input.TestConnection)
                    {
                        string username = await telegram.TestConnectionAsync(normalized.BotToken, ct);
                        if (!string.IsNullOrEmpty(username)) normalized.BotUsername = username;
                    }
                }

                await repo.MutateAsync(state =>
                {
                    state.Telegram = normalized;
                    return true;
                });

                telegram.ApplyConfig(normalized);
                return Results.Ok(telegram.BuildStatus(normalized));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/telegram/config", async (VaultRepository repo, TelegramBotService telegram) =>
        {
            var empty = new TelegramConfigModel();
            await repo.MutateAsync(state =>
            {
                state.Telegram = empty;
                return true;
            });
            telegram.StopForLock();
            return Results.Ok(telegram.BuildStatus(empty));
        });
    }

    private static async Task<VaultState> SnapshotVaultAsync(VaultRepository repo)
    {
        return await repo.ReadAsync(state =>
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
}
