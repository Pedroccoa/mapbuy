using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControleGastos.Web.Models;
using ControleGastos.Web.Services;

namespace ControleGastos.Web;

public static class Program
{
    public static void Main(string[] args)
    {
        WebApplication app = BuildApp(args, out int resolvedPort);
        bool noBrowser = args.Any(a => a.Equals("--no-browser", StringComparison.OrdinalIgnoreCase))
            || string.Equals(Environment.GetEnvironmentVariable("VELO_NO_BROWSER"), "1", StringComparison.Ordinal)
            || string.Equals(Environment.GetEnvironmentVariable("MAPBUY_NO_BROWSER"), "1", StringComparison.Ordinal);

        string url = $"http://127.0.0.1:{resolvedPort}";
        app.Lifetime.ApplicationStarted.Register(() =>
        {
            Console.WriteLine();
            Console.WriteLine("============================================================");
            Console.WriteLine("  Velo — Gestao Financeira Pessoal e Privada");
            Console.WriteLine($"  Endereco : {url}");
            Console.WriteLine("  Seguranca: AES-256-GCM local (127.0.0.1)");
            Console.WriteLine("  Mantenha esta janela aberta enquanto utiliza o Velo.");
            Console.WriteLine("============================================================");
            Console.WriteLine();

            if (!noBrowser)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch
                {
                    // Se nao for possivel abrir o navegador automaticamente, o usuario pode acessar a URL exibida
                }
            }
        });

        app.Run();
    }

    public static WebApplication BuildApp(
        string[] args,
        string? dataDirOverride = null,
        int? portOverride = null,
        PluggyOpenFinanceService? pluggyOverride = null,
        FinancialAiAgentService? aiAgentOverride = null)
        => BuildApp(args, out _, dataDirOverride, portOverride, pluggyOverride, aiAgentOverride);

    private static WebApplication BuildApp(
        string[] args,
        out int port,
        string? dataDirOverride = null,
        int? portOverride = null,
        PluggyOpenFinanceService? pluggyOverride = null,
        FinancialAiAgentService? aiAgentOverride = null)
    {
        string contentRoot = ResolveContentRoot();
        WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ContentRootPath = contentRoot,
            WebRootPath = Path.Combine(contentRoot, "wwwroot")
        });

        port = ResolvePort(portOverride);
        int activePort = port;
        string? envDataDir = Environment.GetEnvironmentVariable("VELO_DATA_DIR")
            ?? Environment.GetEnvironmentVariable("MAPBUY_DATA_DIR");
        string dataDir = dataDirOverride
            ?? (!string.IsNullOrWhiteSpace(envDataDir) ? envDataDir : Path.Combine(contentRoot, "data"));

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = 2 * 1024 * 1024; // 2 MB
            options.Listen(IPAddress.Loopback, activePort);
        });

        builder.Services.ConfigureHttpJsonOptions(opts =>
        {
            opts.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        });

        var vaultRepo = new VaultRepository(dataDir);
        var sessionService = new SessionAuthService();
        var pluggyService = pluggyOverride ?? new PluggyOpenFinanceService();
        var aiAgentService = aiAgentOverride ?? new FinancialAiAgentService();

        builder.Services.AddSingleton(vaultRepo);
        builder.Services.AddSingleton(sessionService);
        builder.Services.AddSingleton(pluggyService);
        builder.Services.AddSingleton(aiAgentService);

        WebApplication app = builder.Build();

        // 1. Headers de Segurança em todas as respostas
        app.Use(async (ctx, next) =>
        {
            ctx.Response.Headers["Content-Security-Policy"] =
                "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'; form-action 'self'";
            ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
            ctx.Response.Headers["Permissions-Policy"] = "geolocation=(), microphone=(), camera=(), payment=(), usb=()";

            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.Headers["Cache-Control"] = "no-store, no-cache, must-revalidate";
                ctx.Response.Headers["Pragma"] = "no-cache";
            }

            await next();
        });

        // 2. Autenticação, Origem e CSRF para /api/*
        app.Use(async (ctx, next) =>
        {
            PathString path = ctx.Request.Path;
            if (!path.StartsWithSegments("/api"))
            {
                await next();
                return;
            }

            // Validação de Origem quando o navegador envia o header Origin
            string? origin = ctx.Request.Headers.Origin.FirstOrDefault();
            if (!string.IsNullOrEmpty(origin))
            {
                bool allowedOrigin = string.Equals(origin, $"http://127.0.0.1:{activePort}", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(origin, $"http://localhost:{activePort}", StringComparison.OrdinalIgnoreCase);
                if (!allowedOrigin)
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Origem não permitida." });
                    return;
                }
            }

            bool isPublicAuth = path.Equals("/api/auth/status", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/api/auth/setup", StringComparison.OrdinalIgnoreCase)
                || path.Equals("/api/auth/unlock", StringComparison.OrdinalIgnoreCase);

            if (isPublicAuth)
            {
                await next();
                return;
            }

            ctx.Request.Cookies.TryGetValue(SessionAuthService.SessionCookieName, out string? cookieToken);
            SessionEntry? session = sessionService.ValidateSession(cookieToken);

            if (session is null || !vaultRepo.IsUnlocked())
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await ctx.Response.WriteAsJsonAsync(new { error = "Cofre bloqueado ou sessão expirada. Faça login novamente." });
                return;
            }

            string method = ctx.Request.Method;
            if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
            {
                string? csrfHeader = ctx.Request.Headers["X-CSRF-Token"].FirstOrDefault();
                if (!sessionService.ValidateCsrf(session, csrfHeader))
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await ctx.Response.WriteAsJsonAsync(new { error = "Token CSRF inválido ou ausente." });
                    return;
                }
            }

            await next();
        });

        app.UseDefaultFiles();
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = ctx =>
            {
                ctx.Context.Response.Headers["Cache-Control"] = "no-cache, no-store, must-revalidate";
                ctx.Context.Response.Headers["Pragma"] = "no-cache";
            }
        });

        // --- Rotas de Autenticação e Cofre ---

        app.MapGet("/api/auth/status", (HttpContext ctx, VaultRepository repo, SessionAuthService auth) =>
        {
            ctx.Request.Cookies.TryGetValue(SessionAuthService.SessionCookieName, out string? token);
            SessionEntry? session = auth.ValidateSession(token);
            bool unlocked = repo.IsUnlocked() && session is not null;
            return Results.Ok(new AuthStatusResponse(repo.VaultExists(), unlocked, unlocked ? session!.CsrfToken : null));
        });

        app.MapPost("/api/auth/setup", async (PasswordRequest req, HttpContext ctx, VaultRepository repo, SessionAuthService auth) =>
        {
            try
            {
                await repo.SetupNewVaultAsync(req.Password);
                SessionEntry session = auth.CreateSession();
                SetSessionCookie(ctx, session.SessionToken);
                return Results.Ok(new AuthStatusResponse(true, true, session.CsrfToken));
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        app.MapPost("/api/auth/unlock", async (PasswordRequest req, HttpContext ctx, VaultRepository repo, SessionAuthService auth) =>
        {
            if (auth.IsUnlockRateLimited(out int retrySeconds))
            {
                ctx.Response.Headers["Retry-After"] = retrySeconds.ToString(CultureInfo.InvariantCulture);
                return Results.Json(new { error = $"Muitas tentativas inválidas. Aguarde {retrySeconds}s." }, statusCode: StatusCodes.Status429TooManyRequests);
            }

            try
            {
                await repo.UnlockAsync(req.Password);
                auth.ResetFailedUnlocks();
                SessionEntry session = auth.CreateSession();
                SetSessionCookie(ctx, session.SessionToken);
                return Results.Ok(new AuthStatusResponse(true, true, session.CsrfToken));
            }
            catch (CryptographicException)
            {
                auth.RegisterFailedUnlock();
                return Results.Json(new { error = "Senha incorreta ou arquivo do cofre corrompido." }, statusCode: StatusCodes.Status401Unauthorized);
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/auth/lock", (HttpContext ctx, VaultRepository repo, SessionAuthService auth, FinancialAiAgentService aiAgent) =>
        {
            repo.Lock();
            auth.InvalidateAll();
            aiAgent.ClearSessionState();
            ctx.Response.Cookies.Delete(SessionAuthService.SessionCookieName, new CookieOptions { Path = "/" });
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/auth/change-password", async (ChangePasswordRequest req, HttpContext ctx, VaultRepository repo, SessionAuthService auth) =>
        {
            try
            {
                await repo.ChangePasswordAsync(req.CurrentPassword, req.NewPassword);
                auth.InvalidateAll();
                SessionEntry newSession = auth.CreateSession();
                SetSessionCookie(ctx, newSession.SessionToken);
                return Results.Ok(new AuthStatusResponse(true, true, newSession.CsrfToken));
            }
            catch (CryptographicException ex)
            {
                return Results.Json(new { error = ex.Message }, statusCode: StatusCodes.Status401Unauthorized);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // --- Visão Consolidada & Preferências ---

        app.MapGet("/api/overview", async (string? month, VaultRepository repo) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(month);
            OverviewResponseDto dto = await repo.ReadAsync(state => FinanceEngine.BuildOverview(state, mKey));
            return Results.Ok(dto);
        });

        app.MapPut("/api/theme", async (ThemeRequest req, VaultRepository repo) =>
        {
            string theme = req.Theme == "stellar-light" ? "stellar-light"
                : req.Theme == "light" ? "light"
                : "dark";
            await repo.MutateAsync(state =>
            {
                state.Theme = theme;
                return true;
            });
            return Results.Ok(new { theme });
        });

        app.MapPost("/api/demo", async (string? month, VaultRepository repo, FinancialAiAgentService aiAgent) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(month);
            await repo.MutateAsync(state =>
            {
                VaultState demo = FinanceEngine.CreateDemoState(mKey, state.Theme);
                state.BudgetRule = demo.BudgetRule;
                state.EmergencyFund = demo.EmergencyFund;
                state.Categories = demo.Categories;
                state.Cards = demo.Cards;
                state.Transactions = demo.Transactions;
                state.PaidInvoices = demo.PaidInvoices;
                state.Goals = demo.Goals;
                return true;
            });
            aiAgent.ClearSessionState();
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/reset", async (VaultRepository repo, FinancialAiAgentService aiAgent) =>
        {
            await repo.MutateAsync(state =>
            {
                string keepTheme = state.Theme;
                VaultState fresh = FinanceEngine.CreateDefaultState();
                state.Theme = keepTheme;
                state.BudgetRule = fresh.BudgetRule;
                state.EmergencyFund = fresh.EmergencyFund;
                state.Categories = fresh.Categories;
                state.Cards = fresh.Cards;
                state.Transactions = fresh.Transactions;
                state.PaidInvoices = fresh.PaidInvoices;
                state.Goals = fresh.Goals;
                state.CategorizationRules = fresh.CategorizationRules;
                state.OpenFinance = new OpenFinanceConfigModel();
                state.Loans = [];
                state.Profile = new FinancialProfileModel();
                state.AiAgent = new AiAgentConfigModel();
                return true;
            });
            aiAgent.ClearSessionState();
            return Results.Ok(new { ok = true });
        });

        // --- Lançamentos ---

        app.MapPost("/api/transactions", async (TransactionInput input, VaultRepository repo) =>
        {
            try
            {
                int createdCount = await repo.MutateAsync(state =>
                {
                    List<TransactionModel> records = FinanceEngine.BuildTransactionRecords(input, state.Cards, state.Categories);
                    state.Transactions.AddRange(records);
                    return records.Count;
                });
                return Results.Ok(new { createdCount });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/transactions/{id}", async (string id, TransactionInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.Transactions.FindIndex(t => t.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Lançamento não encontrado.");

                    TransactionModel prev = state.Transactions[idx];
                    List<TransactionModel> built = FinanceEngine.BuildTransactionRecords(
                        input with { Installments = 1 }, state.Cards, state.Categories);
                    TransactionModel updated = built[0];

                    // Se for edição de uma parcela sem trocar data/cartão nem informar fatura explícita, preserva a fatura e o vínculo do parcelamento
                    string billingMonth = updated.BillingMonth;
                    bool hasExplicitBillingMonth = !string.IsNullOrWhiteSpace(input.BillingMonth)
                        && FinanceEngine.TryParseMonthKey(input.BillingMonth.Trim(), out _, out _);
                    if (!hasExplicitBillingMonth && prev.InstallmentTotal > 1 && prev.Date == updated.Date && prev.CardId == updated.CardId)
                    {
                        billingMonth = prev.BillingMonth;
                    }

                    state.Transactions[idx] = new TransactionModel
                    {
                        Id = prev.Id,
                        Type = updated.Type,
                        Description = updated.Description,
                        Amount = updated.Amount,
                        Date = updated.Date,
                        BillingMonth = billingMonth,
                        CategoryId = updated.CategoryId,
                        Nature = updated.Nature,
                        PaymentMethod = updated.PaymentMethod,
                        CardId = updated.CardId,
                        InstallmentGroupId = prev.InstallmentGroupId,
                        InstallmentNumber = prev.InstallmentNumber,
                        InstallmentTotal = prev.InstallmentTotal,
                        Notes = updated.Notes
                    };
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/transactions/{id}", async (string id, string? scope, VaultRepository repo) =>
        {
            try
            {
                List<TransactionModel> removedItems = await repo.MutateAsync(state =>
                {
                    TransactionModel? tx = state.Transactions.FirstOrDefault(t => t.Id == id)
                        ?? throw new KeyNotFoundException("Lançamento não encontrado.");

                    List<TransactionModel> targets;
                    if (scope == "group" && !string.IsNullOrEmpty(tx.InstallmentGroupId))
                    {
                        string gid = tx.InstallmentGroupId;
                        targets = state.Transactions.Where(t => t.InstallmentGroupId == gid).ToList();
                        state.Transactions.RemoveAll(t => t.InstallmentGroupId == gid);
                    }
                    else
                    {
                        targets = [tx];
                        state.Transactions.RemoveAll(t => t.Id == id);
                    }
                    return targets;
                });
                return Results.Ok(new { removed = removedItems.Count, deleted = removedItems });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/transactions/clone-fixed", async (string? month, VaultRepository repo) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(month);
            int clonedCount = await repo.MutateAsync(state =>
            {
                List<TransactionModel> cloned = FinanceEngine.CloneFixedTransactionsFromPreviousMonth(state, mKey);
                state.Transactions.AddRange(cloned);
                return cloned.Count;
            });
            return Results.Ok(new { clonedCount });
        });

        app.MapPost("/api/transactions/batch-update", async (BatchUpdateTransactionsInput input, VaultRepository repo) =>
        {
            try
            {
                (int updatedCount, int skippedTypeMismatch) = await repo.MutateAsync(state =>
                    FinanceEngine.BatchUpdateTransactions(state, input));
                return Results.Ok(new { updatedCount, skippedTypeMismatch });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/transactions/batch-delete", async (BatchDeleteTransactionsInput input, VaultRepository repo) =>
        {
            try
            {
                List<TransactionModel> removedItems = await repo.MutateAsync(state =>
                {
                    if (input.Ids is null || input.Ids.Count == 0)
                    {
                        throw new ArgumentException("Selecione ao menos um lançamento para excluir.");
                    }
                    if (input.Ids.Count > 500)
                    {
                        throw new ArgumentException("Limite máximo de 500 lançamentos por exclusão em lote.");
                    }
                    var idSet = new HashSet<string>(input.Ids, StringComparer.Ordinal);
                    List<TransactionModel> targets = state.Transactions.Where(t => idSet.Contains(t.Id)).ToList();
                    FinanceEngine.BatchDeleteTransactions(state, input);
                    return targets;
                });
                return Results.Ok(new { removed = removedItems.Count, deleted = removedItems });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/transactions/restore", async (RestoreTransactionsInput input, VaultRepository repo) =>
        {
            try
            {
                int restored = await repo.MutateAsync(state =>
                    FinanceEngine.RestoreTransactions(state, input.Transactions));
                return Results.Ok(new { restored });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // --- Orçamento e Categorias ---

        app.MapPut("/api/budget/rule", async (BudgetRuleInput input, VaultRepository repo) =>
        {
            if (input.Essenciais < 0 || input.EstiloVida < 0 || input.MetasDividas < 0 ||
                input.Essenciais + input.EstiloVida + input.MetasDividas != 100)
            {
                return Results.BadRequest(new { error = "A soma dos percentuais deve ser exatamente 100%." });
            }

            await repo.MutateAsync(state =>
            {
                state.BudgetRule = new BudgetRuleModel
                {
                    Essenciais = input.Essenciais,
                    EstiloVida = input.EstiloVida,
                    MetasDividas = input.MetasDividas
                };
                return true;
            });
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/categories", async (CategoryInput input, VaultRepository repo) =>
        {
            try
            {
                CategoryModel created = await repo.MutateAsync(state =>
                {
                    CategoryModel cat = ValidateAndBuildCategory(FinanceEngine.GenerateId("cat"), input);
                    state.Categories.Add(cat);
                    return cat;
                });
                return Results.Ok(created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/categories/{id}", async (string id, CategoryInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.Categories.FindIndex(c => c.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Categoria não encontrada.");
                    state.Categories[idx] = ValidateAndBuildCategory(id, input);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPatch("/api/categories/{id}/limit", async (string id, CategoryLimitInput input, VaultRepository repo) =>
        {
            if (input.MonthlyLimit < 0m) return Results.BadRequest(new { error = "O limite não pode ser negativo." });
            try
            {
                await repo.MutateAsync(state =>
                {
                    CategoryModel cat = state.Categories.FirstOrDefault(c => c.Id == id)
                        ?? throw new KeyNotFoundException("Categoria não encontrada.");
                    cat.MonthlyLimit = FinanceEngine.RoundCents(input.MonthlyLimit);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/categories/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    if (state.Transactions.Any(t => t.CategoryId == id))
                    {
                        throw new InvalidOperationException("Não é possível excluir uma categoria que já possui lançamentos.");
                    }
                    int removed = state.Categories.RemoveAll(c => c.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Categoria não encontrada.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        // --- Cartões ---

        app.MapPost("/api/cards", async (CardInput input, VaultRepository repo) =>
        {
            try
            {
                CreditCardModel card = await repo.MutateAsync(state =>
                {
                    CreditCardModel created = ValidateAndBuildCard(FinanceEngine.GenerateId("card"), input);
                    state.Cards.Add(created);
                    return created;
                });
                return Results.Ok(card);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/cards/{id}", async (string id, CardInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.Cards.FindIndex(c => c.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Cartão não encontrado.");
                    state.Cards[idx] = ValidateAndBuildCard(id, input);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/cards/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.Cards.RemoveAll(c => c.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Cartão não encontrado.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/cards/{id}/invoice-paid", async (string id, InvoicePaidInput input, VaultRepository repo) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(input.Month);
            try
            {
                await repo.MutateAsync(state =>
                {
                    if (!state.Cards.Any(c => c.Id == id)) throw new KeyNotFoundException("Cartão não encontrado.");
                    string key = $"{id}_{mKey}";
                    if (input.Paid) state.PaidInvoices[key] = true;
                    else state.PaidInvoices.Remove(key);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/cards/{id}/invoice-clear", async (string id, ClearInvoiceInput input, VaultRepository repo) =>
        {
            try
            {
                List<TransactionModel> removedItems = await repo.MutateAsync(state =>
                    FinanceEngine.ClearCardInvoiceMonth(state, id, input.Month));
                return Results.Ok(new { removed = removedItems.Count, deleted = removedItems });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        // --- Reserva de Emergência e Metas ---

        app.MapPut("/api/emergency-fund/config", async (EmergencyFundConfigInput input, VaultRepository repo) =>
        {
            if (input.TargetMonths < 1 || input.TargetMonths > 24)
            {
                return Results.BadRequest(new { error = "Os meses desejados devem estar entre 1 e 24." });
            }
            if (input.CustomMonthlyEssential is <= 0m)
            {
                input = input with { CustomMonthlyEssential = null };
            }

            await repo.MutateAsync(state =>
            {
                state.EmergencyFund.TargetMonths = input.TargetMonths;
                state.EmergencyFund.CustomMonthlyEssential = input.CustomMonthlyEssential.HasValue
                    ? FinanceEngine.RoundCents(input.CustomMonthlyEssential.Value)
                    : null;
                return true;
            });
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/emergency-fund/contribute", async (ContributionInput input, VaultRepository repo) =>
        {
            if (input.Amount == 0m) return Results.BadRequest(new { error = "Informe um valor diferente de zero." });

            await repo.MutateAsync(state =>
            {
                decimal amt = FinanceEngine.RoundCents(input.Amount);
                state.EmergencyFund.CurrentAmount = Math.Max(0m, FinanceEngine.RoundCents(state.EmergencyFund.CurrentAmount + amt));

                if (input.CreateTransaction && amt > 0m)
                {
                    AddContributionTransaction(state, amt, "Reserva de Emergência", "cat_reserva", input.Month);
                }
                return true;
            });
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/goals", async (GoalInput input, VaultRepository repo) =>
        {
            try
            {
                GoalModel created = await repo.MutateAsync(state =>
                {
                    GoalModel goal = ValidateAndBuildGoal(FinanceEngine.GenerateId("goal"), input);
                    state.Goals.Add(goal);
                    return goal;
                });
                return Results.Ok(created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/goals/{id}", async (string id, GoalInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.Goals.FindIndex(g => g.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Meta não encontrada.");
                    state.Goals[idx] = ValidateAndBuildGoal(id, input);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/goals/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.Goals.RemoveAll(g => g.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Meta não encontrada.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/goals/{id}/contribute", async (string id, ContributionInput input, VaultRepository repo) =>
        {
            if (input.Amount == 0m) return Results.BadRequest(new { error = "Informe um valor diferente de zero." });
            try
            {
                await repo.MutateAsync(state =>
                {
                    GoalModel goal = state.Goals.FirstOrDefault(g => g.Id == id)
                        ?? throw new KeyNotFoundException("Meta não encontrada.");
                    decimal amt = FinanceEngine.RoundCents(input.Amount);
                    goal.CurrentAmount = Math.Max(0m, FinanceEngine.RoundCents(goal.CurrentAmount + amt));

                    if (input.CreateTransaction && amt > 0m)
                    {
                        AddContributionTransaction(state, amt, $"Aporte: {goal.Name}", "cat_dividas", input.Month);
                    }
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        // --- Exportação CSV e Backup Criptografado ---

        app.MapGet("/api/export/csv", async (string? month, VaultRepository repo) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(month);
            string csv = await repo.ReadAsync(state => FinanceEngine.ExportTransactionsCsv(state, mKey));
            byte[] bytes = Encoding.UTF8.GetBytes(csv);
            return Results.File(bytes, "text/csv; charset=utf-8", $"velo-lancamentos-{mKey}.csv");
        });

        app.MapGet("/api/backup/encrypted", async (VaultRepository repo) =>
        {
            byte[] bytes = await repo.GetRawEncryptedBytesAsync();
            string stamp = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return Results.File(bytes, "application/octet-stream", $"velo-backup-{stamp}.enc");
        });

        app.MapPost("/api/backup/restore", async (HttpRequest request, VaultRepository repo) =>
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "Envie o arquivo via formulário multipart." });
            }

            IFormCollection form = await request.ReadFormAsync();
            IFormFile? file = form.Files.GetFile("file");
            string backupPassword = form["backupPassword"].FirstOrDefault() ?? "";

            if (file is null || file.Length == 0 || file.Length > 2 * 1024 * 1024)
            {
                return Results.BadRequest(new { error = "Arquivo de backup inválido ou grande demais." });
            }

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);

            try
            {
                await repo.RestoreEncryptedVaultAsync(ms.ToArray(), backupPassword);
                return Results.Ok(new { ok = true });
            }
            catch (CryptographicException)
            {
                return Results.BadRequest(new { error = "Senha do arquivo de backup incorreta ou arquivo corrompido." });
            }
        });

        app.MapPost("/api/backup/rollback", async (VaultRepository repo) =>
        {
            try
            {
                await repo.RollbackToLastBackupAsync();
                return Results.Ok(new { ok = true });
            }
            catch (Exception ex) when (ex is InvalidOperationException or CryptographicException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // --- Importação de Extratos (OFX / CSV) e Regras de Categorização ---

        app.MapPost("/api/import/preview", async (HttpRequest request, VaultRepository repo) =>
        {
            if (!request.HasFormContentType)
            {
                return Results.BadRequest(new { error = "Envie o arquivo via formulário multipart." });
            }

            IFormCollection form = await request.ReadFormAsync();
            string sourceMode = (form["sourceMode"].FirstOrDefault() ?? "auto").Trim().ToLowerInvariant();

            var uploaded = form.Files.Where(f => f.Length > 0).ToList();
            if (uploaded.Count == 0)
            {
                return Results.BadRequest(new { error = "Selecione ao menos um arquivo OFX ou CSV válido." });
            }

            long totalSize = uploaded.Sum(f => f.Length);
            if (totalSize > 2 * 1024 * 1024)
            {
                return Results.BadRequest(new { error = "O tamanho total dos arquivos excede 2 MB." });
            }

            var fileBuffers = new List<(byte[] Bytes, string FileName)>(uploaded.Count);
            foreach (IFormFile f in uploaded)
            {
                using var ms = new MemoryStream();
                await f.CopyToAsync(ms);
                fileBuffers.Add((ms.ToArray(), f.FileName));
            }

            try
            {
                ImportPreviewResponseDto preview = await repo.ReadAsync(state =>
                    BankStatementImporter.PreviewFiles(fileBuffers, sourceMode, state));
                return Results.Ok(preview);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/import/confirm", async (ImportConfirmRequest req, VaultRepository repo) =>
        {
            try
            {
                (int imported, int skipped) = await repo.MutateAsync(state =>
                    BankStatementImporter.ConfirmImport(state, req));
                return Results.Ok(new { importedCount = imported, skippedCount = skipped });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/rules", async (CategorizationRuleInput input, VaultRepository repo) =>
        {
            string kw = (input.Keyword ?? "").Trim();
            if (string.IsNullOrEmpty(kw) || kw.Length > 50)
            {
                return Results.BadRequest(new { error = "A palavra-chave deve ter entre 1 e 50 caracteres." });
            }

            try
            {
                (CategorizationRuleModel created, int updatedTransactionsCount) = await repo.MutateAsync(state =>
                {
                    if (!state.Categories.Any(c => c.Id == input.CategoryId))
                    {
                        throw new ArgumentException("Categoria inválida para a regra.");
                    }

                    var rule = new CategorizationRuleModel
                    {
                        Id = FinanceEngine.GenerateId("rule"),
                        Keyword = kw,
                        CategoryId = input.CategoryId,
                        Nature = input.Nature == "fixa" ? "fixa" : "variavel"
                    };
                    state.CategorizationRules.Insert(0, rule);
                    int updated = input.ApplyToExisting
                        ? FinanceEngine.ApplyCategorizationRuleToExisting(state, rule)
                        : 0;
                    return (rule, updated);
                });
                return Results.Ok(new
                {
                    id = created.Id,
                    keyword = created.Keyword,
                    categoryId = created.CategoryId,
                    nature = created.Nature,
                    rule = created,
                    updatedTransactionsCount
                });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/rules/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.CategorizationRules.RemoveAll(r => r.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Regra não encontrada.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        // --- Open Finance Brasil (Pluggy) ---

        app.MapPut("/api/open-finance/credentials", async (PluggyCredentialsInput input, VaultRepository repo, PluggyOpenFinanceService pluggy) =>
        {
            string cid = (input.ClientId ?? "").Trim();
            string csec = (input.ClientSecret ?? "").Trim();
            if (string.IsNullOrEmpty(cid) || string.IsNullOrEmpty(csec))
            {
                return Results.BadRequest(new { error = "Informe Client ID e Client Secret da Pluggy." });
            }

            if (input.TestConnection)
            {
                try
                {
                    await pluggy.AuthenticateAsync(cid, csec);
                }
                catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or ArgumentException)
                {
                    return Results.BadRequest(new { error = ex.Message });
                }
            }

            await repo.MutateAsync(state =>
            {
                state.OpenFinance.Provider = "pluggy";
                state.OpenFinance.ClientId = cid;
                state.OpenFinance.ClientSecret = csec;
                return true;
            });

            return Results.Ok(new { ok = true });
        });

        app.MapDelete("/api/open-finance/credentials", async (VaultRepository repo) =>
        {
            await repo.MutateAsync(state =>
            {
                state.OpenFinance.ClientId = "";
                state.OpenFinance.ClientSecret = "";
                return true;
            });
            return Results.Ok(new { ok = true });
        });

        app.MapPost("/api/open-finance/connect-token", async (PluggyConnectTokenRequest? req, VaultRepository repo, PluggyOpenFinanceService pluggy) =>
        {
            (string cid, string csec) = await repo.ReadAsync(s => (s.OpenFinance.ClientId, s.OpenFinance.ClientSecret));
            if (string.IsNullOrWhiteSpace(cid) || string.IsNullOrWhiteSpace(csec))
            {
                return Results.BadRequest(new { error = "Configure suas credenciais Pluggy antes de gerar o link de conexão." });
            }

            try
            {
                (string accessToken, string connectUrl) = await pluggy.CreateConnectTokenAsync(cid, csec, req?.ItemId);
                return Results.Ok(new { accessToken, connectUrl });
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or ArgumentException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPost("/api/open-finance/connections", async (PluggyConnectionInput input, VaultRepository repo) =>
        {
            string itemId = (input.ItemId ?? "").Trim();
            string name = (input.InstitutionName ?? "").Trim();
            if (string.IsNullOrEmpty(itemId) || string.IsNullOrEmpty(name))
            {
                return Results.BadRequest(new { error = "Informe o Item ID e o nome do banco/instituição." });
            }

            string pay = input.DefaultPaymentMethod is "pix" or "debito" or "credito" ? input.DefaultPaymentMethod : "pix";
            BankConnectionModel created = await repo.MutateAsync(state =>
            {
                string? cardId = pay == "credito" && !string.IsNullOrWhiteSpace(input.MappedCardId)
                    && state.Cards.Any(c => c.Id == input.MappedCardId)
                    ? input.MappedCardId
                    : null;

                var conn = new BankConnectionModel
                {
                    Id = FinanceEngine.GenerateId("bank"),
                    ItemId = itemId,
                    InstitutionName = name.Length > 60 ? name[..60] : name,
                    DefaultPaymentMethod = pay,
                    MappedCardId = cardId,
                    Status = "active"
                };
                state.OpenFinance.Connections.Add(conn);
                return conn;
            });

            return Results.Ok(created);
        });

        app.MapDelete("/api/open-finance/connections/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.OpenFinance.Connections.RemoveAll(c => c.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Conexão bancária não encontrada.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/open-finance/connections/{id}/sync", async (string id, SyncBankRequest? req, VaultRepository repo, PluggyOpenFinanceService pluggy) =>
        {
            (string cid, string csec, BankConnectionModel? conn) = await repo.ReadAsync(s =>
            {
                BankConnectionModel? found = s.OpenFinance.Connections.FirstOrDefault(c => c.Id == id);
                return (s.OpenFinance.ClientId, s.OpenFinance.ClientSecret, found);
            });

            if (conn is null)
            {
                return Results.NotFound(new { error = "Conexão bancária não encontrada." });
            }
            if (string.IsNullOrWhiteSpace(cid) || string.IsNullOrWhiteSpace(csec))
            {
                return Results.BadRequest(new { error = "Configure suas credenciais Pluggy antes de sincronizar." });
            }

            DateOnly toDate = !string.IsNullOrWhiteSpace(req?.ToDate)
                ? FinanceEngine.ParseExactDate(req.ToDate)
                : DateOnly.FromDateTime(DateTime.Today);
            DateOnly fromDate = !string.IsNullOrWhiteSpace(req?.FromDate)
                ? FinanceEngine.ParseExactDate(req.FromDate)
                : toDate.AddDays(-30);

            try
            {
                List<RawImportedTransaction> rawTxs = await pluggy.FetchItemTransactionsAsync(cid, csec, conn.ItemId, fromDate, toDate);

                (int imported, int skipped) = await repo.MutateAsync(state =>
                {
                    BankConnectionModel targetConn = state.OpenFinance.Connections.First(c => c.Id == id);
                    string mode = targetConn.DefaultPaymentMethod == "credito" ? "card" : "account";
                    List<ImportPreviewItemDto> preview = BankStatementImporter.BuildPreviewItems(rawTxs, state, mode);

                    var toConfirm = preview
                        .Where(p => !p.IsDuplicate)
                        .Select(p => new ImportConfirmItemInput(
                            p.ExternalId,
                            p.Date,
                            p.Description,
                            p.Amount,
                            p.Type,
                            p.CategoryId,
                            p.Nature,
                            p.Type == "expense" ? targetConn.DefaultPaymentMethod : "pix",
                            targetConn.MappedCardId))
                        .ToList();

                    (int impCount, int skipCount) = toConfirm.Count > 0
                        ? BankStatementImporter.ConfirmImport(state, new ImportConfirmRequest(toConfirm))
                        : (0, 0);

                    targetConn.LastSyncUtc = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
                    targetConn.LastSyncCount = impCount;
                    targetConn.Status = "active";
                    return (impCount, skipCount + (preview.Count - toConfirm.Count));
                });

                return Results.Ok(new { importedCount = imported, skippedCount = skipped });
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or ArgumentException)
            {
                await repo.MutateAsync(state =>
                {
                    BankConnectionModel? targetConn = state.OpenFinance.Connections.FirstOrDefault(c => c.Id == id);
                    if (targetConn is not null) targetConn.Status = "error";
                    return true;
                });
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        // --- Projeção de Parcelas Faltantes ---

        app.MapPost("/api/cards/project-installments", async (ProjectInstallmentsRequest? req, VaultRepository repo) =>
        {
            int createdCount = await repo.MutateAsync(state =>
                FinanceEngine.ProjectMissingInstallments(state, req?.GroupKey));
            return Results.Ok(new { createdCount });
        });

        // --- Empréstimos ---

        app.MapPost("/api/loans", async (LoanInput input, VaultRepository repo) =>
        {
            try
            {
                LoanModel created = await repo.MutateAsync(state =>
                {
                    LoanModel loan = ValidateAndBuildLoan(FinanceEngine.GenerateId("loan"), input);
                    state.Loans.Add(loan);
                    return loan;
                });
                return Results.Ok(created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/loans/{id}", async (string id, LoanInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.Loans.FindIndex(l => l.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Empréstimo não encontrado.");
                    state.Loans[idx] = ValidateAndBuildLoan(id, input);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapDelete("/api/loans/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.Loans.RemoveAll(l => l.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Empréstimo não encontrado.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/loans/{id}/pay", async (string id, LoanPayInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    LoanModel loan = state.Loans.FirstOrDefault(l => l.Id == id)
                        ?? throw new KeyNotFoundException("Empréstimo não encontrado.");
                    if (loan.PaidInstallments >= loan.TotalInstallments)
                    {
                        throw new InvalidOperationException("Este empréstimo já está 100% quitado.");
                    }

                    loan.PaidInstallments++;
                    if (input.CreateTransaction && loan.MonthlyInstallment > 0m)
                    {
                        AddContributionTransaction(
                            state,
                            loan.MonthlyInstallment,
                            $"Parcela {loan.PaidInstallments}/{loan.TotalInstallments}: {loan.Name}",
                            "cat_dividas",
                            input.Month);
                    }
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        app.MapPost("/api/loans/{id}/unpay", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    LoanModel loan = state.Loans.FirstOrDefault(l => l.Id == id)
                        ?? throw new KeyNotFoundException("Empréstimo não encontrado.");
                    if (loan.PaidInstallments <= 0)
                    {
                        throw new InvalidOperationException("Nenhuma parcela paga para estornar.");
                    }
                    loan.PaidInstallments--;
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { error = ex.Message });
            }
        });

        app.MapPatch("/api/loans/{id}/payroll", async (string id, LoanPayrollToggleInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    LoanModel loan = state.Loans.FirstOrDefault(l => l.Id == id)
                        ?? throw new KeyNotFoundException("Empréstimo não encontrado.");
                    loan.DeductFromSalary = input.DeductFromSalary;
                    return true;
                });
                return Results.Ok(new { ok = true, deductFromSalary = input.DeductFromSalary });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        // --- Perfil Salarial & Bot de Acompanhamento ---

        app.MapPut("/api/profile", async (FinancialProfileInput input, VaultRepository repo) =>
        {
            if (input.MonthlySalary < 0m || input.MonthlyFixedOutsideCard < 0m)
            {
                return Results.BadRequest(new { error = "Os valores de salário e gastos fixos não podem ser negativos." });
            }
            if (input.TargetSavingsRatePct < 1 || input.TargetSavingsRatePct > 80)
            {
                return Results.BadRequest(new { error = "A meta de poupança deve estar entre 1% e 80%." });
            }

            await repo.MutateAsync(state =>
            {
                state.Profile = new FinancialProfileModel
                {
                    MonthlySalary = FinanceEngine.RoundCents(input.MonthlySalary),
                    TargetSavingsRatePct = input.TargetSavingsRatePct,
                    MonthlyFixedOutsideCard = FinanceEngine.RoundCents(input.MonthlyFixedOutsideCard)
                };
                return true;
            });
            return Results.Ok(new { ok = true });
        });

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
            BotReplyDto reply = await aiAgent.AskAsync(snapshot, mKey, input.Question, ct);
            return Results.Ok(reply);
        });

        // --- Agente de IA Financeiro (Configuração, Histórico e Ações com Confirmação) ---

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
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException)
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

        app.MapGet("/api/agent/history", (FinancialAiAgentService aiAgent) =>
        {
            return Results.Ok(new { messages = aiAgent.GetHistory() });
        });

        app.MapPost("/api/agent/reset", (FinancialAiAgentService aiAgent) =>
        {
            aiAgent.ClearSessionState();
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

        return app;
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

    private static void SetSessionCookie(HttpContext ctx, string sessionToken)
    {
        ctx.Response.Cookies.Append(SessionAuthService.SessionCookieName, sessionToken, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Path = "/",
            IsEssential = true
        });
    }

    private static CategoryModel ValidateAndBuildCategory(string id, CategoryInput input)
    {
        string name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 60)
        {
            throw new ArgumentException("Nome da categoria deve ter entre 1 e 60 caracteres.");
        }

        string type = input.Type == "income" ? "income" : "expense";
        string? bucket = type == "income"
            ? null
            : (input.Bucket is "essenciais" or "estilo_vida" or "metas_dividas" ? input.Bucket : "estilo_vida");

        string color = !string.IsNullOrWhiteSpace(input.Color) && input.Color.StartsWith('#') && input.Color.Length == 7
            ? input.Color
            : "#4f46e5";

        return new CategoryModel
        {
            Id = id,
            Name = name,
            Icon = string.IsNullOrWhiteSpace(input.Icon) ? "📌" : input.Icon.Trim()[..Math.Min(4, input.Icon.Trim().Length)],
            Type = type,
            Bucket = bucket,
            DefaultNature = input.DefaultNature == "fixa" ? "fixa" : "variavel",
            MonthlyLimit = type == "income" ? 0m : Math.Max(0m, FinanceEngine.RoundCents(input.MonthlyLimit)),
            Color = color
        };
    }

    private static CreditCardModel ValidateAndBuildCard(string id, CardInput input)
    {
        string name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 60)
        {
            throw new ArgumentException("Nome do cartão deve ter entre 1 e 60 caracteres.");
        }
        if (input.Limit <= 0m) throw new ArgumentException("Limite do cartão deve ser maior que zero.");

        string theme = FinanceEngine.AllowedCardThemes.Contains(input.ThemeClass)
            ? input.ThemeClass
            : "card-purple";

        return new CreditCardModel
        {
            Id = id,
            Name = name,
            Limit = FinanceEngine.RoundCents(input.Limit),
            ClosingDay = Math.Clamp(input.ClosingDay, 1, 31),
            DueDay = Math.Clamp(input.DueDay, 1, 31),
            ThemeClass = theme
        };
    }

    private static GoalModel ValidateAndBuildGoal(string id, GoalInput input)
    {
        string name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80)
        {
            throw new ArgumentException("Nome da meta deve ter entre 1 e 80 caracteres.");
        }
        if (input.TargetAmount <= 0m) throw new ArgumentException("O valor alvo da meta deve ser maior que zero.");

        string deadline = "";
        if (!string.IsNullOrWhiteSpace(input.Deadline))
        {
            DateOnly d = FinanceEngine.ParseExactDate(input.Deadline.Trim());
            deadline = d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return new GoalModel
        {
            Id = id,
            Name = name,
            TargetAmount = FinanceEngine.RoundCents(input.TargetAmount),
            CurrentAmount = Math.Max(0m, FinanceEngine.RoundCents(input.CurrentAmount)),
            MonthlyPlanned = Math.Max(0m, FinanceEngine.RoundCents(input.MonthlyPlanned)),
            Deadline = deadline,
            Color = "#059669"
        };
    }

    private static LoanModel ValidateAndBuildLoan(string id, LoanInput input)
    {
        string name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 80)
        {
            throw new ArgumentException("Nome do empréstimo deve ter entre 1 e 80 caracteres.");
        }
        if (input.MonthlyInstallment <= 0m)
        {
            throw new ArgumentException("O valor da parcela mensal deve ser maior que zero.");
        }
        if (input.TotalInstallments is < 1 or > 480)
        {
            throw new ArgumentException("O total de parcelas deve estar entre 1 e 480.");
        }
        int paid = Math.Clamp(input.PaidInstallments, 0, input.TotalInstallments);
        decimal rate = Math.Clamp(FinanceEngine.RoundCents(input.MonthlyInterestRatePct), 0m, 100m);
        string startMonth = FinanceEngine.NormalizeMonthKey(input.StartMonth);
        string lender = (input.Lender ?? "").Trim();
        if (lender.Length > 60) lender = lender[..60];
        string notes = (input.Notes ?? "").Trim();
        if (notes.Length > 240) notes = notes[..240];

        return new LoanModel
        {
            Id = id,
            Name = name,
            Lender = lender,
            PrincipalAmount = Math.Max(0m, FinanceEngine.RoundCents(input.PrincipalAmount)),
            MonthlyInstallment = FinanceEngine.RoundCents(input.MonthlyInstallment),
            TotalInstallments = input.TotalInstallments,
            PaidInstallments = paid,
            MonthlyInterestRatePct = rate,
            DueDay = Math.Clamp(input.DueDay, 1, 31),
            StartMonth = startMonth,
            DeductFromSalary = input.DeductFromSalary,
            Notes = notes
        };
    }

    private static void AddContributionTransaction(VaultState state, decimal amount, string description, string preferredCatId, string? month)
    {
        string mKey = FinanceEngine.NormalizeMonthKey(month);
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
            Notes = "Gerado automaticamente ao registrar aporte"
        });
    }

    private static int ResolvePort(int? portOverride)
    {
        if (portOverride is > 0) return portOverride.Value;

        if (int.TryParse(Environment.GetEnvironmentVariable("PORT"), out int envPort) && envPort is > 0 and <= 65535)
        {
            return envPort;
        }

        for (int candidate = 5080; candidate <= 5099; candidate++)
        {
            if (IsLoopbackPortFree(candidate))
            {
                return candidate;
            }
        }

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static bool IsLoopbackPortFree(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static string ResolveContentRoot()
    {
        static bool HasWebRoot(string dir) => File.Exists(Path.Combine(dir, "wwwroot", "index.html"));

        string? processDir = !string.IsNullOrWhiteSpace(Environment.ProcessPath)
            ? Path.GetDirectoryName(Environment.ProcessPath)
            : null;
        if (!string.IsNullOrEmpty(processDir) && HasWebRoot(processDir))
        {
            return processDir;
        }

        string baseDir = AppContext.BaseDirectory;
        if (HasWebRoot(baseDir)) return baseDir;

        string cwd = Directory.GetCurrentDirectory();
        if (HasWebRoot(cwd)) return cwd;

        string subProject = Path.Combine(cwd, "ControleGastos.Web");
        if (HasWebRoot(subProject)) return subProject;

        return !string.IsNullOrEmpty(processDir) ? processDir : cwd;
    }
}
