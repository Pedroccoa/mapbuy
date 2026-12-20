using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControleGastos.Web.Models;
using ControleGastos.Web.Services;
using Microsoft.AspNetCore.Builder;

namespace ControleGastos.Tests;

internal static class Program
{
    private static int _passed;
    private static int _failed;

    public static async Task<int> Main()
    {
        Console.WriteLine("=== Executando suíte de testes C# / .NET 10 (Segurança + Motor Financeiro) ===");

        RunTest("AES-256-GCM: criptografia, descriptografia, rejeição de senha errada e adulteração", TestCrypto);
        RunTest("Decimal: SplitInstallments divide centavos exatamente sem perder nem sobrar", TestSplitInstallments);
        RunTest("Cartão: GetFirstBillingMonth respeita fechamento e virada de ano", TestClosingDay);
        RunTest("Cartão: limite usado vs disponível e liberação ao pagar fatura", TestCardLimitAndPaidInvoice);
        RunTest("Resumo mensal: totais, fixas vs variáveis e 50/30/20 sem dupla contagem", TestMonthlySummary);
        RunTest("Clonagem de fixas: ajusta dia 31 para fevereiro e evita duplicatas", TestCloneFixed);
        RunTest("Comparativo mensal MoM: calcula variação percentual exata e null quando mês anterior é zero", TestMonthComparison);
        RunTest("Reserva de emergência, metas, insights e CSV UTF-8 BOM", TestGoalsEmergencyAndCsv);
        RunTest("Importador OFX: SGML, Latin-1, detecção de banco/cartão, regras e anti-duplicação FITID", TestOfxImporter);
        RunTest("Importador OFX Nubank Real: UTF-8 c/ CHARSET:1252, FID 260, FITID repetido em parcelas e Pagamento recebido", TestNubankRealOfxQuirks);
        RunTest("Importador CSV: formato BR (; e vírgula), modo fatura de cartão e regra customizada", TestCsvImporterAndRules);
        RunTest("Projeção de Parcelas Faltantes: detecta 6/10..9/10, projeta e concilia com OFX futuro", TestMissingInstallmentsProjection);
        RunTest("Empréstimos e Projeção Salarial 12m: saldo restante, Avalanche e sobra mensal", TestLoansAndSavingsProjection);
        RunTest("Cartão: fatura explícita (BillingMonth), limpeza isolada por mês e restauração (Undo)", TestExplicitBillingMonthClearInvoiceAndRestore);
        RunTest("Cartão: separação de faturas (CSV/OFX aberto) e RecalculateCardBillingMonths", TestInvoiceSeparationAndRecalculate);

        await RunAsyncTest("HTTP E2E Segurança: CSP, Auth 401, Vault criptografado em disco, CSRF 403, Lock e Rate Limit 429", TestHttpSecurityEndToEnd);
        await RunAsyncTest("Open Finance Pluggy Mock + Import HTTP E2E: segredo protegido, cursor v2, regras e deduplicação", TestPluggyOpenFinanceMockAndHttpE2E);
        await RunAsyncTest("Bot Financeiro Local + Empréstimos + Perfil + Projeção HTTP E2E", TestFinancialAdvisorBotAndHttpE2E);
        await RunAsyncTest("Backup .bak Criptografado + Edição/Exclusão em Lote + Regras Retroativas", TestBatchOperationsRetroactiveRulesAndRollingBackup);
        await RunAsyncTest("Agente IA Financeiro (Gemini/Ollama/Fallback) + Confirmação de Ações HTTP E2E", TestFinancialAiAgentAndActionConfirmationE2E);
        await RunAsyncTest("ML Local (Naive Bayes), Assinaturas, Listagem de Modelos, Ações Avançadas e Histórico Criptografado", TestAdvancedAiFeaturesAndLocalMlE2E);
        await RunAsyncTest("Bot Telegram (getMe, /id, bloqueio de terceiros, ação inline + confirmação) HTTP E2E", TestTelegramBotAndInlineConfirmationE2E);
        await RunAsyncTest("Contas, Recorrências, Tags, Patrimônio Líquido, PWA e Backup Diário HTTP E2E", TestAccountsRecurringNetWorthTagsAndDailyBackupHttpE2E);

        Console.WriteLine();
        Console.WriteLine($"Resultado: {_passed} passou(aram), {_failed} falhou(aram).");
        return _failed == 0 ? 0 : 1;
    }

    private static void RunTest(string name, Action action)
    {
        try
        {
            action();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex.Message}");
        }
    }

    private static async Task RunAsyncTest(string name, Func<Task> action)
    {
        try
        {
            await action();
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine($"[FAIL] {name}: {ex}");
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void TestCrypto()
    {
        VaultState state = FinanceEngine.CreateDemoState("2026-11");
        EncryptedVaultEnvelope env1 = VaultCryptoService.Encrypt(state, "SenhaForte#2026");
        EncryptedVaultEnvelope env2 = VaultCryptoService.Encrypt(state, "SenhaForte#2026", Convert.FromBase64String(env1.Salt));

        Assert(env1.Nonce != env2.Nonce, "Cada gravação deve gerar um nonce aleatório único.");

        (VaultState dec, _) = VaultCryptoService.Decrypt(env1, "SenhaForte#2026");
        Assert(dec.Transactions.Count == state.Transactions.Count, "Transações restauradas devem corresponder.");

        bool wrongPwdThrew = false;
        try { VaultCryptoService.Decrypt(env1, "SenhaErrada123"); }
        catch (CryptographicException) { wrongPwdThrew = true; }
        Assert(wrongPwdThrew, "Senha incorreta deve lançar CryptographicException.");

        byte[] tamperedBytes = Convert.FromBase64String(env1.Ciphertext);
        tamperedBytes[0] ^= 0xFF;
        env1.Ciphertext = Convert.ToBase64String(tamperedBytes);

        bool tamperThrew = false;
        try { VaultCryptoService.Decrypt(env1, "SenhaForte#2026"); }
        catch (CryptographicException) { tamperThrew = true; }
        Assert(tamperThrew, "Ciphertext adulterado deve ser rejeitado pela tag GCM.");
    }

    private static void TestSplitInstallments()
    {
        List<decimal> parts = FinanceEngine.SplitInstallments(100m, 3);
        Assert(parts.Count == 3 && parts[0] == 33.34m && parts[1] == 33.33m && parts[2] == 33.33m,
            "100m / 3 deve gerar [33.34, 33.33, 33.33].");
        Assert(parts.Sum() == 100m, "Soma exata deve ser 100m.");

        List<decimal> parts7 = FinanceEngine.SplitInstallments(250.55m, 7);
        Assert(parts7.Count == 7 && parts7.Sum() == 250.55m, "Soma de 250.55 em 7x deve bater no centavo.");
    }

    private static void TestClosingDay()
    {
        Assert(FinanceEngine.GetFirstBillingMonth(new DateOnly(2026, 11, 8), 8) == "2026-11", "Dia igual ao fechamento fica no mesmo mês.");
        Assert(FinanceEngine.GetFirstBillingMonth(new DateOnly(2026, 11, 9), 8) == "2026-12", "Dia após fechamento vai para mês seguinte.");
        Assert(FinanceEngine.GetFirstBillingMonth(new DateOnly(2026, 12, 15), 10) == "2027-01", "Virada de dezembro para janeiro.");
    }

    private static void TestCardLimitAndPaidInvoice()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Cards.Add(new CreditCardModel { Id = "c1", Name = "Teste", Limit = 1000m, ClosingDay = 10, DueDay = 17, ThemeClass = "card-purple" });

        List<TransactionModel> recs = FinanceEngine.BuildTransactionRecords(
            new TransactionInput("expense", "Compra 2x", 400m, "2026-11-05", "cat_compras", "variavel", "credito", "c1", 2),
            state.Cards,
            state.Categories);
        state.Transactions.AddRange(recs);

        CardSummaryDto? before = FinanceEngine.GetCardSummary(state, "c1", "2026-11");
        Assert(before is not null && before.InvoiceTotal == 200m && before.UsedLimit == 400m && before.AvailableLimit == 600m,
            "Antes do pagamento, limite usado deve ser 400 e disponível 600.");

        state.PaidInvoices["c1_2026-11"] = true;
        CardSummaryDto? after = FinanceEngine.GetCardSummary(state, "c1", "2026-11");
        Assert(after is not null && after.IsPaid && after.UsedLimit == 200m && after.AvailableLimit == 800m,
            "Após pagar fatura de nov, limite usado cai para 200 e disponível sobe para 800.");
    }

    private static void TestMonthlySummary()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Cards.Add(new CreditCardModel { Id = "c1", Name = "Card", Limit = 3000m, ClosingDay = 10, DueDay = 17, ThemeClass = "card-purple" });
        state.Transactions.AddRange([
            new TransactionModel { Id = "t1", Type = "income", Description = "Salário", Amount = 5000m, Date = "2026-11-05", BillingMonth = "2026-11", CategoryId = "cat_sal", Nature = "fixa", PaymentMethod = "pix" },
            new TransactionModel { Id = "t2", Type = "expense", Description = "Aluguel", Amount = 1500m, Date = "2026-11-06", BillingMonth = "2026-11", CategoryId = "cat_moradia", Nature = "fixa", PaymentMethod = "pix" },
            new TransactionModel { Id = "t3", Type = "expense", Description = "Jantar", Amount = 500m, Date = "2026-11-08", BillingMonth = "2026-11", CategoryId = "cat_rest", Nature = "variavel", PaymentMethod = "credito", CardId = "c1" },
            new TransactionModel { Id = "t4", Type = "expense", Description = "Reserva", Amount = 1000m, Date = "2026-11-09", BillingMonth = "2026-11", CategoryId = "cat_reserva", Nature = "fixa", PaymentMethod = "pix" }
        ]);
        state.PaidInvoices["c1_2026-11"] = true;

        MonthlySummaryDto s = FinanceEngine.GetMonthlySummary(state, "2026-11");
        Assert(s.TotalIncome == 5000m && s.TotalExpense == 3000m && s.Balance == 2000m && s.SavingsRate == 40m,
            "Totais e taxa de poupança devem ser exatos sem dupla contagem.");
        Assert(s.FixedExpense == 2500m && s.VariableExpense == 500m, "Separação fixa/variável incorreta.");
        Assert(s.Buckets["essenciais"].Actual == 1500m && s.Buckets["essenciais"].ActualPctOfIncome == 30m, "Bucket essenciais incorreto.");
    }

    private static void TestCloneFixed()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Transactions.Add(new TransactionModel
        {
            Id = "f1", Type = "expense", Description = "Internet Fibra", Amount = 120m,
            Date = "2026-01-31", BillingMonth = "2026-01", CategoryId = "cat_contas",
            Nature = "fixa", PaymentMethod = "pix"
        });
        state.Transactions.Add(new TransactionModel
        {
            Id = "v1", Type = "expense", Description = "Cinema", Amount = 60m,
            Date = "2026-01-15", BillingMonth = "2026-01", CategoryId = "cat_lazer",
            Nature = "variavel", PaymentMethod = "pix"
        });

        List<TransactionModel> cloned = FinanceEngine.CloneFixedTransactionsFromPreviousMonth(state, "2026-02");
        Assert(cloned.Count == 1 && cloned[0].Date == "2026-02-28" && cloned[0].BillingMonth == "2026-02",
            "Deve clonar apenas a fixa e ajustar dia 31 para 28/02.");

        state.Transactions.AddRange(cloned);
        List<TransactionModel> clonedAgain = FinanceEngine.CloneFixedTransactionsFromPreviousMonth(state, "2026-02");
        Assert(clonedAgain.Count == 0, "Não deve duplicar na segunda chamada.");
    }

    private static void TestMonthComparison()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Transactions.AddRange([
            new TransactionModel { Id = "p1", Type = "income", Description = "Salário Out", Amount = 4000m, Date = "2026-10-05", BillingMonth = "2026-10", CategoryId = "cat_sal", Nature = "fixa", PaymentMethod = "pix" },
            new TransactionModel { Id = "p2", Type = "expense", Description = "Aluguel Out", Amount = 2000m, Date = "2026-10-06", BillingMonth = "2026-10", CategoryId = "cat_moradia", Nature = "fixa", PaymentMethod = "pix" },
            new TransactionModel { Id = "c1", Type = "income", Description = "Salário Nov", Amount = 5000m, Date = "2026-11-05", BillingMonth = "2026-11", CategoryId = "cat_sal", Nature = "fixa", PaymentMethod = "pix" },
            new TransactionModel { Id = "c2", Type = "expense", Description = "Aluguel Nov", Amount = 1500m, Date = "2026-11-06", BillingMonth = "2026-11", CategoryId = "cat_moradia", Nature = "fixa", PaymentMethod = "pix" }
        ]);

        MonthComparisonDto novComp = FinanceEngine.GetMonthComparison(state, "2026-11");
        Assert(novComp.PreviousIncome == 4000m && novComp.PreviousExpense == 2000m && novComp.PreviousBalance == 2000m,
            "Totais do mês anterior incorretos.");
        Assert(novComp.IncomeDeltaPct == 25.00m, "Receita subiu 25% de 4000 para 5000.");
        Assert(novComp.ExpenseDeltaPct == -25.00m, "Despesa caiu 25% de 2000 para 1500.");

        MonthComparisonDto octComp = FinanceEngine.GetMonthComparison(state, "2026-10");
        Assert(octComp.IncomeDeltaPct is null && octComp.ExpenseDeltaPct is null,
            "Sem histórico no mês anterior, deltas devem ser null.");
    }

    private static void TestGoalsEmergencyAndCsv()
    {
        VaultState demo = FinanceEngine.CreateDemoState("2026-11");
        EmergencyFundSummaryDto ef = FinanceEngine.GetEmergencyFundSummary(demo, "2026-11");
        Assert(ef.MonthlyEssentialBase > 0m && ef.TargetAmount == FinanceEngine.RoundCents(ef.MonthlyEssentialBase * 6m),
            "Reserva de emergência inconsistente.");

        List<GoalSummaryDto> goals = FinanceEngine.GetGoalsSummary(demo);
        Assert(goals.Count == 3 && goals[0].MonthsToFinish > 0, "Metas inconsistentes.");

        FinancialHealthDto health = FinanceEngine.GetFinancialHealthAndInsights(demo, "2026-11");
        Assert(health.Score is >= 0 and <= 100 && health.Insights.Count > 0, "Score/Insights inconsistentes.");

        string csv = FinanceEngine.ExportTransactionsCsv(demo, "2026-11");
        Assert(csv.StartsWith("\uFEFFData;Mês Fatura/Competência;", StringComparison.Ordinal), "CSV deve iniciar com UTF-8 BOM e ';'.");
        Assert(csv.Contains(";Salário Mensal;", StringComparison.Ordinal), "CSV deve conter o salário.");
    }

    private static async Task TestHttpSecurityEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5197;
        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler
            {
                CookieContainer = new CookieContainer(),
                UseCookies = true
            };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };

            // 1. Headers de segurança em "/"
            HttpResponseMessage homeResp = await client.GetAsync("/");
            Assert(homeResp.IsSuccessStatusCode, "GET / deve retornar 200.");
            Assert(homeResp.Headers.TryGetValues("Content-Security-Policy", out var cspVals) &&
                   cspVals.First().Contains("script-src 'self'", StringComparison.Ordinal) &&
                   cspVals.First().Contains("style-src 'self'", StringComparison.Ordinal),
                "CSP estrita ausente.");
            Assert(homeResp.Headers.TryGetValues("X-Frame-Options", out var xfo) && xfo.First() == "DENY",
                "X-Frame-Options: DENY ausente.");
            Assert(homeResp.Headers.TryGetValues("X-Content-Type-Options", out var xcto) && xcto.First() == "nosniff",
                "X-Content-Type-Options: nosniff ausente.");

            // 2. Acesso sem autenticação a /api/overview retorna 401 + Cache-Control no-store
            HttpResponseMessage unauthResp = await client.GetAsync("/api/overview");
            Assert(unauthResp.StatusCode == HttpStatusCode.Unauthorized, "GET /api/overview sem login deve retornar 401.");
            Assert(unauthResp.Headers.CacheControl?.NoStore == true, "API deve enviar Cache-Control: no-store.");

            // 3. Setup cria cofre criptografado em disco e devolve CSRF token + cookie HttpOnly
            HttpResponseMessage setupResp = await client.PostAsJsonAsync("/api/auth/setup", new { password = "Mestre@Seguro2026" });
            Assert(setupResp.IsSuccessStatusCode, "Setup deve retornar 200.");
            AuthStatusResponse? auth = await setupResp.Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            Assert(auth is { Unlocked: true, VaultExists: true } && !string.IsNullOrEmpty(auth.CsrfToken),
                "Setup deve retornar unlocked=true e csrfToken.");

            string vaultPath = Path.Combine(tempDir, "vault.enc");
            Assert(File.Exists(vaultPath), "Arquivo vault.enc deve existir em disco.");
            string rawVault = await File.ReadAllTextAsync(vaultPath);
            Assert(!rawVault.Contains("Salário", StringComparison.Ordinal) && rawVault.Contains("AES-256-GCM", StringComparison.Ordinal),
                "vault.enc não pode conter texto claro.");

            // 4. Criar cartão SEM CSRF -> 403 Forbidden
            HttpResponseMessage noCsrfResp = await client.PostAsJsonAsync("/api/cards", new { name = "Inter", limit = 3000m, closingDay = 5, dueDay = 12, themeClass = "card-orange" });
            Assert(noCsrfResp.StatusCode == HttpStatusCode.Forbidden, "POST sem X-CSRF-Token deve retornar 403.");

            // 5. Criar cartão e lançamento parcelado COM CSRF -> 200 OK
            using var cardReq = new HttpRequestMessage(HttpMethod.Post, "/api/cards")
            {
                Content = JsonContent.Create(new { name = "Inter", limit = 3000m, closingDay = 5, dueDay = 12, themeClass = "card-orange" })
            };
            cardReq.Headers.Add("X-CSRF-Token", auth!.CsrfToken);
            HttpResponseMessage cardResp = await client.SendAsync(cardReq);
            Assert(cardResp.IsSuccessStatusCode, "Criação de cartão com CSRF deve funcionar.");
            CreditCardModel? createdCard = await cardResp.Content.ReadFromJsonAsync<CreditCardModel>(VaultCryptoService.JsonOptions);
            Assert(createdCard is not null, "Cartão criado deve ser retornado.");

            using var txReq = new HttpRequestMessage(HttpMethod.Post, "/api/transactions")
            {
                Content = JsonContent.Create(new
                {
                    type = "expense",
                    description = "Compra Teste Secreta",
                    amount = 300m,
                    date = "2026-11-04",
                    categoryId = "cat_compras",
                    nature = "variavel",
                    paymentMethod = "credito",
                    cardId = createdCard!.Id,
                    installments = 3
                })
            };
            txReq.Headers.Add("X-CSRF-Token", auth.CsrfToken);
            HttpResponseMessage txResp = await client.SendAsync(txReq);
            Assert(txResp.IsSuccessStatusCode, "Criação de compra 3x com CSRF deve funcionar.");

            // Confirma que texto sensível não vazou em claro no vault.enc após gravação
            string rawVaultAfterTx = await File.ReadAllTextAsync(vaultPath);
            Assert(!rawVaultAfterTx.Contains("Compra Teste Secreta", StringComparison.Ordinal),
                "Descrição do lançamento não pode aparecer em texto claro no vault.enc.");

            // 6. Bloquear cofre -> invalida sessão imediatamente
            using var lockReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/lock");
            lockReq.Headers.Add("X-CSRF-Token", auth.CsrfToken);
            HttpResponseMessage lockResp = await client.SendAsync(lockReq);
            Assert(lockResp.IsSuccessStatusCode, "Lock deve retornar 200.");

            HttpResponseMessage afterLockResp = await client.GetAsync("/api/overview");
            Assert(afterLockResp.StatusCode == HttpStatusCode.Unauthorized, "Após bloquear, /api/overview deve retornar 401.");

            // 7. 5 tentativas erradas de unlock -> 401 e na 6ª tentativa -> 429 Too Many Requests
            for (int i = 0; i < 5; i++)
            {
                HttpResponseMessage badUnlock = await client.PostAsJsonAsync("/api/auth/unlock", new { password = "Errada" + i });
                Assert(badUnlock.StatusCode == HttpStatusCode.Unauthorized, $"Tentativa errada {i + 1} deve retornar 401.");
            }
            HttpResponseMessage rateLimited = await client.PostAsJsonAsync("/api/auth/unlock", new { password = "Mestre@Seguro2026" });
            Assert(rateLimited.StatusCode == HttpStatusCode.TooManyRequests, "Após 5 falhas, deve retornar 429 Too Many Requests.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void TestOfxImporter()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        string ofxSgml = """
            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102
            CHARSET:1252
            <OFX>
            <BANKMSGSRSV1>
            <STMTTRNRS>
            <STMTRS>
            <BANKACCTFROM>
            <BANKID>0341
            <ACCTID>12345-6
            </BANKACCTFROM>
            <BANKTRANLIST>
            <STMTTRN>
            <TRNTYPE>DEBIT
            <DTPOSTED>20261110120000[-3:BRT]
            <TRNAMT>-48.90
            <FITID>FIT_ITAU_001
            <MEMO>IFOOD *RESTAURANTE SÃO PAULO
            </STMTTRN>
            <STMTTRN>
            <TRNTYPE>CREDIT
            <DTPOSTED>20261105120000[-3:BRT]
            <TRNAMT>5500.00
            <FITID>FIT_ITAU_002
            <MEMO>PAGAMENTO SALARIO EMPRESA
            </STMTTRN>
            </BANKTRANLIST>
            </STMTRS>
            </STMTTRNRS>
            </BANKMSGSRSV1>
            </OFX>
            """;

        byte[] latin1Bytes = Encoding.Latin1.GetBytes(ofxSgml);
        ImportPreviewResponseDto p1 = BankStatementImporter.PreviewFile(latin1Bytes, "extrato.ofx", "auto", state);
        Assert(p1.DetectedFormat == "OFX" && p1.DetectedBank == "Itaú Unibanco" && !p1.SuggestedCreditCardMode,
            "Deve detectar OFX e Itaú Unibanco.");
        Assert(p1.TotalRows == 2 && p1.NewCount == 2 && p1.DuplicateCount == 0, "Deve identificar 2 novos lançamentos.");

        ImportPreviewItemDto ifood = p1.Items.First(i => i.Description.Contains("IFOOD"));
        Assert(ifood.CategoryId == "cat_rest" && ifood.Type == "expense" && ifood.Amount == 48.90m && ifood.Description.Contains("SÃO PAULO"),
            "IFOOD deve cair em Restaurantes preservando acento Latin-1.");

        ImportPreviewItemDto sal = p1.Items.First(i => i.Type == "income");
        Assert(sal.CategoryId == "cat_sal" && sal.Nature == "fixa" && sal.Amount == 5500.00m,
            "SALARIO deve cair em Salário (fixa).");

        var confirmReq = new ImportConfirmRequest(p1.Items.Select(i =>
            new ImportConfirmItemInput(i.ExternalId, i.Date, i.Description, i.Amount, i.Type, i.CategoryId, i.Nature, i.PaymentMethod, null)).ToList());
        (int imp, int skip) = BankStatementImporter.ConfirmImport(state, confirmReq);
        Assert(imp == 2 && skip == 0 && state.Transactions.Count == 2, "Deve gravar 2 transações.");

        // Reimportando mesmo OFX -> 2 duplicados por FITID
        ImportPreviewResponseDto p2 = BankStatementImporter.PreviewFile(latin1Bytes, "extrato.ofx", "auto", state);
        Assert(p2.NewCount == 0 && p2.DuplicateCount == 2 && p2.Items.All(i => i.IsDuplicate),
            "Reimportação pelo FITID deve acusar 100% duplicados.");
    }

    private static void TestNubankRealOfxQuirks()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Cards.Add(new CreditCardModel { Id = "c_nu", Name = "Nubank", Limit = 5000m, ClosingDay = 5, DueDay = 12 });

        string ofxDec = """
            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102
            CHARSET:1252
            <OFX>
            <SIGNONMSGSRSV1><SONRS><FI><ORG>NU PAGAMENTOS S.A.</ORG><FID>260</FID></FI></SONRS></SIGNONMSGSRSV1>
            <CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><BANKTRANLIST>
            <DTSTART>20261105000000[-3:BRT]</DTSTART>
            <DTEND>20261205000000[-3:BRT]</DTEND>
            <STMTTRN>
            <TRNTYPE>CREDIT</TRNTYPE>
            <DTPOSTED>20261106000000[-3:BRT]</DTPOSTED>
            <TRNAMT>5335.69</TRNAMT>
            <FITID>6aee0410-f69c-4d2e-8e00-f6f713d5734f</FITID>
            <MEMO>Pagamento recebido</MEMO>
            </STMTTRN>
            <STMTTRN>
            <TRNTYPE>DEBIT</TRNTYPE>
            <DTPOSTED>20261105000000[-3:BRT]</DTPOSTED>
            <TRNAMT>-1212.69</TRNAMT>
            <FITID>69fcb064-1e98-40a4-acb3-72d35c362525</FITID>
            <MEMO>Renegociação de pendências (12/Maio) - 7/10</MEMO>
            </STMTTRN>
            </BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1>
            </OFX>
            """;

        string ofxJan = """
            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102
            CHARSET:1252
            <OFX>
            <SIGNONMSGSRSV1><SONRS><FI><ORG>NU PAGAMENTOS S.A.</ORG><FID>260</FID></FI></SONRS></SIGNONMSGSRSV1>
            <CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><BANKTRANLIST>
            <DTSTART>20261205000000[-3:BRT]</DTSTART>
            <DTEND>20270105000000[-3:BRT]</DTEND>
            <STMTTRN>
            <TRNTYPE>DEBIT</TRNTYPE>
            <DTPOSTED>20261212000000[-3:BRT]</DTPOSTED>
            <TRNAMT>-1212.69</TRNAMT>
            <FITID>69fcb064-1e98-40a4-acb3-72d35c362525</FITID>
            <MEMO>Renegociação de pendências (12/Maio) - 8/10</MEMO>
            </STMTTRN>
            </BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1>
            </OFX>
            """;

        ImportPreviewResponseDto batch = BankStatementImporter.PreviewFiles(
            [(Encoding.UTF8.GetBytes(ofxDec), "Nubank_2026-12-12.ofx"), (Encoding.UTF8.GetBytes(ofxJan), "Nubank_2027-01-12.ofx")],
            "auto",
            state);

        Assert(batch.DetectedBank.Contains("Nubank", StringComparison.Ordinal) && batch.SuggestedCreditCardMode,
            "Deve detectar Nubank via FID 260 e modo cartão.");
        Assert(batch.TotalRows == 3 && batch.NewCount == 3,
            "Parcelas 7/10 e 8/10 com mesmo FITID em faturas diferentes não podem colidir.");

        ImportPreviewItemDto pgto = batch.Items.First(i => i.Description.Contains("Pagamento recebido"));
        Assert(pgto.IsBillPayment, "Pagamento recebido na fatura deve ser marcado como IsBillPayment.");

        ImportPreviewItemDto p7 = batch.Items.First(i => i.Description.Contains("7/10"));
        ImportPreviewItemDto p8 = batch.Items.First(i => i.Description.Contains("8/10"));
        Assert(p7.Description.Contains("Renegociação", StringComparison.Ordinal) && p7.BillingMonth == "2026-12" && p7.InstallmentNumber == 7 && p7.InstallmentTotal == 10,
            "Parcela 7/10 deve preservar UTF-8, competência 2026-12 e parcela 7/10.");
        Assert(p8.BillingMonth == "2027-01" && p8.InstallmentNumber == 8 && p8.InstallmentTotal == 10 && p7.ExternalId != p8.ExternalId,
            "Parcela 8/10 deve ter competência 2027-01 e ExternalId distinto de 7/10.");

        var confirmReq = new ImportConfirmRequest(batch.Items.Where(i => !i.IsBillPayment).Select(i =>
            new ImportConfirmItemInput(i.ExternalId, i.Date, i.Description, i.Amount, i.Type, i.CategoryId, i.Nature, "credito", "c_nu", i.BillingMonth, i.InstallmentNumber, i.InstallmentTotal, i.InstallmentGroupId)).ToList());
        (int imp, _) = BankStatementImporter.ConfirmImport(state, confirmReq);
        Assert(imp == 2 && state.Transactions.Count == 2, "Deve importar as duas parcelas em seus meses corretos.");

        ImportPreviewResponseDto recheck = BankStatementImporter.PreviewFiles(
            [(Encoding.UTF8.GetBytes(ofxDec), "Nubank_2026-12-12.ofx")],
            "auto",
            state);
        Assert(recheck.Items.First(i => i.Description.Contains("7/10")).IsDuplicate,
            "Reenviar a fatura de dezembro deve marcar parcela 7/10 como duplicada.");
    }

    private static void TestCsvImporterAndRules()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Cards.Add(new CreditCardModel { Id = "c_nu", Name = "Nubank", Limit = 5000m, ClosingDay = 8, DueDay = 15 });
        state.CategorizationRules.Insert(0, new CategorizationRuleModel
        {
            Id = "r_petz",
            Keyword = "PETZ",
            CategoryId = "cat_compras",
            Nature = "variavel"
        });

        string csvCard = "Data;Descrição;Valor\n09/11/2026;PETZ LOJA 12;1.234,56\n10/11/2026;UBER *TRIP;32,40\n";
        byte[] csvBytes = Encoding.UTF8.GetBytes(csvCard);

        ImportPreviewResponseDto preview = BankStatementImporter.PreviewFile(csvBytes, "fatura-nubank.csv", "card", state);
        Assert(preview.DetectedFormat == "CSV" && preview.DetectedBank == "Nubank (CSV)" && preview.SuggestedCreditCardMode,
            "Deve detectar CSV do Nubank em modo fatura de cartão.");
        Assert(preview.Items.Count == 2, "Deve ler 2 linhas CSV.");
        Assert(preview.Items[0].Amount == 1234.56m && preview.Items[0].CategoryId == "cat_compras" && preview.Items[0].Type == "expense",
            "Valor BR 1.234,56 e regra PETZ devem funcionar no modo fatura.");
        Assert(preview.Items[1].CategoryId == "cat_transp" && preview.Items[1].PaymentMethod == "credito",
            "UBER deve ir para Transporte no crédito.");

        var confirm = new ImportConfirmRequest(preview.Items.Select(i =>
            new ImportConfirmItemInput(i.ExternalId, i.Date, i.Description, i.Amount, i.Type, i.CategoryId, i.Nature, "credito", "c_nu")).ToList());
        (int imp, _) = BankStatementImporter.ConfirmImport(state, confirm);
        Assert(imp == 2 && state.Transactions.All(t => t.BillingMonth == "2026-12"),
            "Compras nos dias 09 e 10 após fechamento dia 8 devem cair na fatura 2026-12.");
    }

    private static async Task TestPluggyOpenFinanceMockAndHttpE2E()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_of_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5198;

        var mockHandler = new MockPluggyHttpMessageHandler();
        var pluggyService = new PluggyOpenFinanceService(mockHandler, "https://api.pluggy.ai");
        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort, pluggyService);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };

            HttpResponseMessage setupResp = await client.PostAsJsonAsync("/api/auth/setup", new { password = "Cofre@OpenFinance2026" });
            setupResp.EnsureSuccessStatusCode();
            AuthStatusResponse? auth = await setupResp.Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            string csrf = auth!.CsrfToken!;

            // 1. Salvar credenciais Pluggy testando autenticação
            using var credReq = new HttpRequestMessage(HttpMethod.Put, "/api/open-finance/credentials")
            {
                Content = JsonContent.Create(new { clientId = "pluggy_cid_12345678", clientSecret = "SUPER_SECRET_XYZ_999", testConnection = true })
            };
            credReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage credResp = await client.SendAsync(credReq);
            Assert(credResp.IsSuccessStatusCode, "Salvar credenciais Pluggy deve retornar 200.");

            // Confirma que o secret NÃO está em texto claro em vault.enc e NÃO é exposto no /api/overview
            string rawVault = await File.ReadAllTextAsync(Path.Combine(tempDir, "vault.enc"));
            Assert(!rawVault.Contains("SUPER_SECRET_XYZ_999", StringComparison.Ordinal), "ClientSecret não pode aparecer em claro no vault.enc.");

            OverviewResponseDto? ov = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview", VaultCryptoService.JsonOptions);
            Assert(ov is not null && ov.OpenFinance.HasCredentials && ov.OpenFinance.ClientIdMasked.EndsWith("5678", StringComparison.Ordinal),
                "Overview deve mascarar ClientId e nunca retornar ClientSecret.");

            // 2. Gerar connect_token
            using var ctReq = new HttpRequestMessage(HttpMethod.Post, "/api/open-finance/connect-token")
            {
                Content = JsonContent.Create(new { })
            };
            ctReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage ctResp = await client.SendAsync(ctReq);
            Assert(ctResp.IsSuccessStatusCode, "connect-token deve retornar 200.");
            string ctBody = await ctResp.Content.ReadAsStringAsync();
            Assert(ctBody.Contains("https://connect.pluggy.ai/?connect_token=tok_mock_abc", StringComparison.Ordinal),
                "Deve retornar URL oficial de conexão da Pluggy.");

            // 3. Vincular conexão bancária (itemId) e sincronizar (com paginação cursor)
            using var connReq = new HttpRequestMessage(HttpMethod.Post, "/api/open-finance/connections")
            {
                Content = JsonContent.Create(new { itemId = "item_itau_01", institutionName = "Itaú Open Finance", defaultPaymentMethod = "pix", mappedCardId = (string?)null })
            };
            connReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage connResp = await client.SendAsync(connReq);
            BankConnectionModel? conn = await connResp.Content.ReadFromJsonAsync<BankConnectionModel>(VaultCryptoService.JsonOptions);
            Assert(conn is not null, "Conexão deve ser criada.");

            using var syncReq1 = new HttpRequestMessage(HttpMethod.Post, $"/api/open-finance/connections/{conn!.Id}/sync")
            {
                Content = JsonContent.Create(new { fromDate = "2026-11-01", toDate = "2026-11-26" })
            };
            syncReq1.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage syncResp1 = await client.SendAsync(syncReq1);
            Assert(syncResp1.IsSuccessStatusCode, "Primeira sincronização deve retornar 200.");
            JsonDocument doc1 = JsonDocument.Parse(await syncResp1.Content.ReadAsStringAsync());
            Assert(doc1.RootElement.GetProperty("importedCount").GetInt32() == 2, "Deve importar 2 transações paginadas da Pluggy.");

            // Segunda sincronização: 0 novos, 2 ignorados (deduplicação)
            using var syncReq2 = new HttpRequestMessage(HttpMethod.Post, $"/api/open-finance/connections/{conn.Id}/sync")
            {
                Content = JsonContent.Create(new { fromDate = "2026-11-01", toDate = "2026-11-26" })
            };
            syncReq2.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage syncResp2 = await client.SendAsync(syncReq2);
            JsonDocument doc2 = JsonDocument.Parse(await syncResp2.Content.ReadAsStringAsync());
            Assert(doc2.RootElement.GetProperty("importedCount").GetInt32() == 0 &&
                   doc2.RootElement.GetProperty("skippedCount").GetInt32() == 2,
                "Segunda sincronização não deve duplicar transações.");

            // 4. Importação HTTP OFX preview + confirm
            using var mp = new MultipartFormDataContent();
            mp.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("OFXHEADER:100\n<OFX><BANKTRANLIST><STMTTRN><DTPOSTED>20261112<TRNAMT>-75.00<FITID>FIT_HTTP_1<MEMO>SPOTIFY</STMTTRN></BANKTRANLIST></OFX>")), "file", "banco.ofx");
            mp.Add(new StringContent("auto"), "sourceMode");
            using var prevReq = new HttpRequestMessage(HttpMethod.Post, "/api/import/preview") { Content = mp };
            prevReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage prevResp = await client.SendAsync(prevReq);
            Assert(prevResp.IsSuccessStatusCode, "HTTP /api/import/preview deve retornar 200.");
            ImportPreviewResponseDto? prevDto = await prevResp.Content.ReadFromJsonAsync<ImportPreviewResponseDto>(VaultCryptoService.JsonOptions);
            Assert(prevDto is { NewCount: 1 } && prevDto.Items[0].CategoryId == "cat_assin", "SPOTIFY via HTTP deve cair em Assinaturas.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class MockPluggyHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string pathAndQuery = request.RequestUri?.PathAndQuery ?? "";
            if (pathAndQuery.StartsWith("/auth", StringComparison.Ordinal))
            {
                return JsonOk(new { apiKey = "mock_api_key_xyz" });
            }
            if (pathAndQuery.StartsWith("/connect_token", StringComparison.Ordinal))
            {
                return JsonOk(new { accessToken = "tok_mock_abc" });
            }
            if (pathAndQuery.StartsWith("/accounts", StringComparison.Ordinal))
            {
                return JsonOk(new { results = new[] { new { id = "acc_1", type = "BANK" } } });
            }
            if (pathAndQuery.StartsWith("/v2/transactions", StringComparison.Ordinal))
            {
                if (!pathAndQuery.Contains("after=", StringComparison.Ordinal))
                {
                    return JsonOk(new
                    {
                        results = new[]
                        {
                            new { id = "ptx_1", description = "IFOOD PEDIDO 99", amount = 55.20m, date = "2026-11-10T10:00:00Z", type = "DEBIT" }
                        },
                        next = "cursor_p2"
                    });
                }
                return JsonOk(new
                {
                    results = new[]
                    {
                        new { id = "ptx_2", description = "SALARIO EMPRESA", amount = 4200.00m, date = "2026-11-05T10:00:00Z", type = "CREDIT" }
                    },
                    next = (string?)null
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static Task<HttpResponseMessage> JsonOk(object payload)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload)
            });
        }
    }

    private static void TestMissingInstallmentsProjection()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Cards.Add(new CreditCardModel { Id = "c_nu", Name = "Nubank", Limit = 12300m, ClosingDay = 5, DueDay = 12 });

        string fitId = "6aef6f87-c2b4-40f5-b21e-64ce4fa4b017";
        string grpId = "ofx_grp_" + fitId;

        // Simula parcelas 5/10 (2027-04) e 10/10 (2027-09) já importadas, faltando 6/10..9/10
        state.Transactions.Add(new TransactionModel
        {
            Id = "tx_5", Type = "expense", Description = "Venanciojoias - Parcela 5/10", Amount = 560m,
            Date = "2026-11-08", BillingMonth = "2027-04", CategoryId = "cat_compras", Nature = "variavel",
            PaymentMethod = "credito", CardId = "c_nu", InstallmentGroupId = grpId, InstallmentNumber = 5, InstallmentTotal = 10,
            ExternalId = $"ofx_{fitId}_2027-04_5of10"
        });
        state.Transactions.Add(new TransactionModel
        {
            Id = "tx_10", Type = "expense", Description = "Venanciojoias - Parcela 10/10", Amount = 560m,
            Date = "2026-11-08", BillingMonth = "2027-09", CategoryId = "cat_compras", Nature = "variavel",
            PaymentMethod = "credito", CardId = "c_nu", InstallmentGroupId = grpId, InstallmentNumber = 10, InstallmentTotal = 10,
            ExternalId = $"ofx_{fitId}_2027-09_10of10"
        });

        List<MissingInstallmentProposalDto> proposals = FinanceEngine.DetectMissingInstallments(state);
        Assert(proposals.Count == 1, "Deve detectar 1 compra com parcelas faltantes.");
        Assert(proposals[0].MissingNumbers.SequenceEqual([6, 7, 8, 9]), "Deve detectar exatamente parcelas 6, 7, 8 e 9.");
        Assert(proposals[0].MissingBillingMonths.SequenceEqual(["2027-05", "2027-06", "2027-07", "2027-08"]),
            "Meses faltantes devem ser 2027-05 até 2027-08.");

        int created = FinanceEngine.ProjectMissingInstallments(state);
        Assert(created == 4 && state.Transactions.Count == 6, "Deve projetar as 4 parcelas faltantes.");
        Assert(FinanceEngine.DetectMissingInstallments(state).Count == 0, "Após projetar, não deve restar lacunas.");

        // Se o usuário baixar o OFX real de Maio/2027 depois, a prévia reconhece como Duplicado
        string ofxMay2027 = $"""
            OFXHEADER:100
            DATA:OFXSGML
            VERSION:102
            CHARSET:1252
            <OFX><SIGNONMSGSRSV1><SONRS><FI><ORG>NU PAGAMENTOS S.A.</ORG><FID>260</FID></FI></SONRS></SIGNONMSGSRSV1>
            <CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><BANKTRANLIST>
            <DTSTART>20270405000000[-3:BRT]</DTSTART><DTEND>20270505000000[-3:BRT]</DTEND>
            <STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20270407000000[-3:BRT]</DTPOSTED><TRNAMT>-560.00</TRNAMT><FITID>{fitId}</FITID><MEMO>Venanciojoias - Parcela 6/10</MEMO></STMTTRN>
            </BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>
            """;
        ImportPreviewResponseDto mayPreview = BankStatementImporter.PreviewFile(Encoding.UTF8.GetBytes(ofxMay2027), "Nubank_2027-05-12.ofx", "auto", state);
        Assert(mayPreview.DuplicateCount == 1 && mayPreview.NewCount == 0,
            "OFX real de 2027-05 deve conciliar com a parcela 6/10 projetada sem duplicar.");
    }

    private static void TestLoansAndSavingsProjection()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Profile = new FinancialProfileModel { MonthlySalary = 7000m, TargetSavingsRatePct = 20, MonthlyFixedOutsideCard = 1500m };
        state.Loans.Add(new LoanModel
        {
            Id = "l1", Name = "Empréstimo Banco X", Lender = "Banco X", PrincipalAmount = 6000m,
            MonthlyInstallment = 600m, TotalInstallments = 10, PaidInstallments = 4,
            MonthlyInterestRatePct = 2.5m, DueDay = 10, StartMonth = "2026-08"
        });
        state.Loans.Add(new LoanModel
        {
            Id = "l2", Name = "Parcelamento Familiar", Lender = "Outro", PrincipalAmount = 2000m,
            MonthlyInstallment = 400m, TotalInstallments = 5, PaidInstallments = 2,
            MonthlyInterestRatePct = 0.5m, DueDay = 15, StartMonth = "2026-10"
        });

        LoansOverviewDto loans = FinanceEngine.GetLoansOverview(state, "2026-11");
        Assert(loans.ActiveCount == 2 && loans.TotalMonthlyBurden == 1000m && loans.TotalRemainingDebt == 4800m,
            "Totais de empréstimos incorretos (6*600 + 3*400 = 4800).");
        Assert(loans.RecommendedStrategy.Contains("Avalanche", StringComparison.Ordinal) && loans.RecommendedStrategy.Contains("Empréstimo Banco X", StringComparison.Ordinal),
            "Estratégia deve priorizar maior taxa de juros (Avalanche).");

        SavingsPlanDto plan = FinanceEngine.GetSavingsPlan(state, "2026-11");
        Assert(plan.EffectiveMonthlyIncome == 7000m && plan.RecommendedMonthlySavings == 1400m,
            "20% de 7000 deve ser 1400.");
        Assert(plan.Projection12Months.Count == 12, "Projeção deve ter 12 meses.");
        // Mês 0: 7000 - 1000 (empréstimos) - 1500 (fixas) = 4500 sobra
        Assert(plan.Projection12Months[0].ProjectedSurplus == 4500m, "Sobra inicial esperada de 4500.");
        // Mês 3 (após 3 parcelas do l2): l2 quitado, empréstimos cai para 600 -> sobra 4900
        Assert(plan.Projection12Months[3].ProjectedLoans == 600m && plan.Projection12Months[3].ProjectedSurplus == 4900m,
            "Após quitar l2 em 3 parcelas, comprometimento cai para 600.");
        // Mês 6 (após 6 parcelas do l1): ambos quitados -> empréstimos = 0
        Assert(plan.Projection12Months[6].ProjectedLoans == 0m && plan.Projection12Months[6].ProjectedSurplus == 5500m,
            "Após quitar l1, empréstimos devem zerar na projeção.");

        // Testar Empréstimo Consignado descontando diretamente da receita/salário
        VaultState payrollState = FinanceEngine.CreateDefaultState();
        payrollState.Profile = new FinancialProfileModel { MonthlySalary = 6000m, TargetSavingsRatePct = 20, MonthlyFixedOutsideCard = 1000m };
        payrollState.Transactions.Add(new TransactionModel
        {
            Id = "tx_sal", Type = "income", Description = "Salário", Amount = 6000m,
            Date = "2026-11-05", BillingMonth = "2026-11", CategoryId = "cat_sal", Nature = "fixa", PaymentMethod = "pix"
        });
        payrollState.Loans.Add(new LoanModel
        {
            Id = "lp1", Name = "Consignado Banco Y", Lender = "Banco Y", PrincipalAmount = 6000m,
            MonthlyInstallment = 600m, TotalInstallments = 10, PaidInstallments = 0,
            MonthlyInterestRatePct = 1.5m, DueDay = 5, StartMonth = "2026-11", DeductFromSalary = true
        });
        MonthlySummaryDto ps = FinanceEngine.GetMonthlySummary(payrollState, "2026-11");
        Assert(ps.GrossIncome == 6000m && ps.PayrollLoanDeduction == 600m && ps.TotalIncome == 5400m && ps.Balance == 5400m,
            "Consignado deve descontar diretamente da receita bruta (6000 - 600 = 5400).");
        MonthlySummaryDto psAfterEnd = FinanceEngine.GetMonthlySummary(payrollState, "2027-09");
        Assert(psAfterEnd.PayrollLoanDeduction == 0m, "Após 10 parcelas (2027-09), consignado não deve mais descontar.");

        SavingsPlanDto pPlan = FinanceEngine.GetSavingsPlan(payrollState, "2026-11");
        Assert(pPlan.EffectiveMonthlyIncome == 5400m
            && pPlan.Projection12Months[0].ProjectedIncome == 5400m
            && pPlan.Projection12Months[0].ProjectedPayrollDeduction == 600m
            && pPlan.Projection12Months[0].ProjectedLoans == 0m
            && pPlan.Projection12Months[0].ProjectedSurplus == 4400m,
            "Projeção 12m deve descontar consignado do salário (5400) sem duplicar em Outros Empréstimos.");
        Assert(pPlan.Projection12Months[10].ProjectedIncome == 6000m && pPlan.Projection12Months[10].ProjectedPayrollDeduction == 0m,
            "Mês 10 após fim das 10 parcelas deve restaurar salário integral de 6000.");

        // Mês com despesa e perfil salarial configurado (sem receita manual) aplica salário base; mês vazio continua 0
        VaultState profOnlyState = FinanceEngine.CreateDefaultState();
        profOnlyState.Profile = new FinancialProfileModel { MonthlySalary = 8000m, TargetSavingsRatePct = 20 };
        profOnlyState.Transactions.Add(new TransactionModel
        {
            Id = "tx_f_only", Type = "expense", Description = "Fatura Cartão", Amount = 1200m,
            Date = "2026-12-05", BillingMonth = "2026-12", CategoryId = "cat_compras", Nature = "variavel", PaymentMethod = "credito"
        });
        MonthlySummaryDto profActive = FinanceEngine.GetMonthlySummary(profOnlyState, "2026-12");
        MonthlySummaryDto profEmpty = FinanceEngine.GetMonthlySummary(profOnlyState, "2027-03");
        Assert(profActive.TotalIncome == 8000m && profActive.Balance == 6800m, "Mês ativo sem receita manual deve usar salário do perfil (8000).");
        Assert(profEmpty.TotalIncome == 0m && profEmpty.Balance == 0m, "Mês totalmente vazio deve permanecer zerado.");
    }

    private static async Task TestFinancialAdvisorBotAndHttpE2E()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_bot_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5199;
        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };

            HttpResponseMessage setupResp = await client.PostAsJsonAsync("/api/auth/setup", new { password = "Bot@Financeiro2026" });
            setupResp.EnsureSuccessStatusCode();
            AuthStatusResponse? auth = await setupResp.Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            string csrf = auth!.CsrfToken!;

            // 1. Configurar salário via /api/profile
            using var profReq = new HttpRequestMessage(HttpMethod.Put, "/api/profile")
            {
                Content = JsonContent.Create(new { monthlySalary = 6000m, targetSavingsRatePct = 20, monthlyFixedOutsideCard = 1200m })
            };
            profReq.Headers.Add("X-CSRF-Token", csrf);
            Assert((await client.SendAsync(profReq)).IsSuccessStatusCode, "PUT /api/profile deve retornar 200.");

            // 2. Criar empréstimo via /api/loans e pagar 1 parcela via /api/loans/{id}/pay
            using var loanReq = new HttpRequestMessage(HttpMethod.Post, "/api/loans")
            {
                Content = JsonContent.Create(new
                {
                    name = "Crédito Pessoal",
                    lender = "Banco A",
                    principalAmount = 5000m,
                    monthlyInstallment = 500m,
                    totalInstallments = 10,
                    paidInstallments = 2,
                    monthlyInterestRatePct = 1.9m,
                    dueDay = 10,
                    startMonth = "2026-09"
                })
            };
            loanReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage loanResp = await client.SendAsync(loanReq);
            Assert(loanResp.IsSuccessStatusCode, "POST /api/loans deve retornar 200.");
            LoanModel? createdLoan = await loanResp.Content.ReadFromJsonAsync<LoanModel>(VaultCryptoService.JsonOptions);

            using var payReq = new HttpRequestMessage(HttpMethod.Post, $"/api/loans/{createdLoan!.Id}/pay")
            {
                Content = JsonContent.Create(new { createTransaction = true, month = "2026-11" })
            };
            payReq.Headers.Add("X-CSRF-Token", csrf);
            Assert((await client.SendAsync(payReq)).IsSuccessStatusCode, "POST /api/loans/{id}/pay deve retornar 200.");

            OverviewResponseDto? ov = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-11", VaultCryptoService.JsonOptions);
            Assert(ov is not null && ov.Loans.Items[0].Loan.PaidInstallments == 3 && ov.FutureProjection.Count == 12,
                "Empréstimo deve estar com 3 parcelas pagas e projeção com 12 meses.");
            Assert(ov!.SuggestedActiveMonth == "2026-11" && ov.ActiveMonths.Contains("2026-11"), "Mês com movimentação deve ser sugerido como ativo e listado em ActiveMonths.");

            // Testar vinculação 1-clique Consignado via PATCH /api/loans/{id}/payroll
            using var payrollReq = new HttpRequestMessage(HttpMethod.Patch, $"/api/loans/{createdLoan.Id}/payroll")
            {
                Content = JsonContent.Create(new { deductFromSalary = true })
            };
            payrollReq.Headers.Add("X-CSRF-Token", csrf);
            Assert((await client.SendAsync(payrollReq)).IsSuccessStatusCode, "PATCH /api/loans/{id}/payroll deve retornar 200.");

            OverviewResponseDto? ovPayroll = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-11", VaultCryptoService.JsonOptions);
            Assert(ovPayroll is not null && ovPayroll.Loans.PayrollMonthlyBurden == 500m && ovPayroll.Loans.Items[0].Loan.DeductFromSalary,
                "Empréstimo vinculado deve marcar DeductFromSalary = true e somar em PayrollMonthlyBurden.");

            // Verificar ordenação estritamente cronológica dos meses no BuildOverview e GetActiveMonths
            VaultState unorderedState = FinanceEngine.CreateDefaultState();
            unorderedState.Transactions.Add(new TransactionModel { Id = "u1", Type = "expense", Description = "A", Amount = 10m, Date = "2027-09-01", BillingMonth = "2027-09", CategoryId = "cat_outros" });
            unorderedState.Transactions.Add(new TransactionModel { Id = "u2", Type = "expense", Description = "B", Amount = 10m, Date = "2026-12-01", BillingMonth = "2026-12", CategoryId = "cat_outros" });
            unorderedState.Transactions.Add(new TransactionModel { Id = "u3", Type = "expense", Description = "C", Amount = 10m, Date = "2027-01-01", BillingMonth = "2027-1", CategoryId = "cat_outros" });
            unorderedState.Transactions.Add(new TransactionModel { Id = "u4", Type = "expense", Description = "D", Amount = 10m, Date = "2026-11-01", BillingMonth = "2026-11", CategoryId = "cat_outros" });
            FinanceEngine.EnsureStateIntegrity(unorderedState);
            List<string> orderedActive = FinanceEngine.GetActiveMonths(unorderedState);
            Assert(orderedActive.SequenceEqual(["2026-11", "2026-12", "2027-01", "2027-09"]),
                "GetActiveMonths deve normalizar (2027-1 -> 2027-01) e ordenar cronologicamente.");

            OverviewResponseDto orderedOv = FinanceEngine.BuildOverview(unorderedState, "2026-11");
            Assert(orderedOv.ActiveMonths.SequenceEqual(["2026-11", "2026-12", "2027-01", "2027-09"])
                && orderedOv.FutureProjection.Count == 12
                && orderedOv.SavingsPlan.Projection12Months.Count == 12
                && orderedOv.CashflowHistory.Select(p => p.MonthKey).SequenceEqual(["2026-06", "2026-07", "2026-08", "2026-09", "2026-10", "2026-11"]),
                "BuildOverview otimizado deve retornar séries mensais em ordem cronológica exata.");

            // Verificar persistência criptografada em disco após mutações usando o cache de chave da sessão
            var freshRepo = new VaultRepository(tempDir);
            await freshRepo.UnlockAsync("Bot@Financeiro2026");
            bool verifiedFromDisk = await freshRepo.ReadAsync(st => st.Loans.Count == 1 && st.Loans[0].DeductFromSalary);
            Assert(verifiedFromDisk, "Nova instância VaultRepository deve descriptografar do disco após gravações com cache de chave.");

            // Verificar headers anti-cache em arquivos estáticos e detecção de mês ativo
            HttpResponseMessage htmlResp = await client.GetAsync("/");
            HttpResponseMessage jsResp = await client.GetAsync("/js/app.js");
            string htmlCache = string.Join(" ", htmlResp.Headers.CacheControl?.ToString() ?? "");
            string jsCache = string.Join(" ", jsResp.Headers.CacheControl?.ToString() ?? "");
            Assert(htmlCache.Contains("no-cache", StringComparison.OrdinalIgnoreCase) && htmlCache.Contains("no-store", StringComparison.OrdinalIgnoreCase),
                "HTML raiz deve responder com Cache-Control no-cache, no-store.");
            Assert(jsCache.Contains("no-cache", StringComparison.OrdinalIgnoreCase) && jsCache.Contains("no-store", StringComparison.OrdinalIgnoreCase),
                "app.js deve responder com Cache-Control no-cache, no-store.");

            VaultState futureOnlyState = FinanceEngine.CreateDefaultState();
            futureOnlyState.Transactions.Add(new TransactionModel
            {
                Id = "t_f1", Type = "expense", Description = "Fatura Nubank", Amount = 560m,
                Date = "2026-11-10", BillingMonth = "2026-12", CategoryId = "cat_compras",
                Nature = "variavel", PaymentMethod = "credito"
            });
            Assert(FinanceEngine.ResolveSuggestedActiveMonth(futureOnlyState, "2026-11") == "2026-12",
                "Quando mês atual está vazio, deve sugerir próximo mês com movimentações (2026-12).");
            Assert(FinanceEngine.GetActiveMonths(futureOnlyState).SequenceEqual(["2026-12"]),
                "GetActiveMonths deve retornar os meses únicos ordenados.");

            // 3. Consultar Bot check-in e pergunta de simulação
            BotReplyDto? checkin = await client.GetFromJsonAsync<BotReplyDto>("/api/bot/checkin?month=2026-11", VaultCryptoService.JsonOptions);
            Assert(checkin is not null && checkin.Answer.Contains("1.200,00", StringComparison.Ordinal),
                "Check-in do bot deve calcular 20% de R$ 6.000,00 = R$ 1.200,00.");

            using var askReq = new HttpRequestMessage(HttpMethod.Post, "/api/bot/ask")
            {
                Content = JsonContent.Create(new { question = "Simule guardar R$ 500 por mês", month = "2026-11" })
            };
            askReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage askResp = await client.SendAsync(askReq);
            Assert(askResp.IsSuccessStatusCode, "POST /api/bot/ask deve retornar 200.");
            BotReplyDto? simReply = await askResp.Content.ReadFromJsonAsync<BotReplyDto>(VaultCryptoService.JsonOptions);
            Assert(simReply is not null && simReply.Answer.Contains("6.000,00", StringComparison.Ordinal),
                "Simulação de R$ 500/mês em 12 meses deve calcular R$ 6.000,00.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task TestBatchOperationsRetroactiveRulesAndRollingBackup()
    {
        // 1. Testes unitários de lote e regras retroativas
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Transactions.AddRange([
            new TransactionModel { Id = "b1", Type = "expense", Description = "PETZ LOJA 01", Amount = 90m, Date = "2026-11-05", BillingMonth = "2026-11", CategoryId = "cat_compras", Nature = "variavel", PaymentMethod = "pix" },
            new TransactionModel { Id = "b2", Type = "expense", Description = "SUPERMERCADO EXTRA", Amount = 210m, Date = "2026-11-06", BillingMonth = "2026-11", CategoryId = "cat_mercado", Nature = "variavel", PaymentMethod = "pix" },
            new TransactionModel { Id = "b3", Type = "income", Description = "REEMBOLSO PETZ", Amount = 45m, Date = "2026-11-07", BillingMonth = "2026-11", CategoryId = "cat_sal", Nature = "variavel", PaymentMethod = "pix" }
        ]);

        (int updatedCount, int skippedTypeMismatch) = FinanceEngine.BatchUpdateTransactions(
            state,
            new BatchUpdateTransactionsInput(["b1", "b2", "b3"], "cat_lazer", "fixa"));
        Assert(updatedCount == 3 && skippedTypeMismatch == 1,
            "Batch update deve atualizar categoria+fixa nas 2 despesas e apenas fixa na receita (1 mismatch de tipo).");
        Assert(state.Transactions[0].CategoryId == "cat_lazer" && state.Transactions[0].Nature == "fixa", "b1 deve estar em Lazer / Fixa.");
        Assert(state.Transactions[2].CategoryId == "cat_sal" && state.Transactions[2].Nature == "fixa", "b3 não deve receber categoria de despesa.");

        var rule = new CategorizationRuleModel { Id = "r1", Keyword = "PETZ", CategoryId = "cat_outros", Nature = "variavel" };
        int retroUpdated = FinanceEngine.ApplyCategorizationRuleToExisting(state, rule);
        Assert(retroUpdated == 1 && state.Transactions[0].CategoryId == "cat_outros" && state.Transactions[0].Nature == "variavel",
            "Regra retroativa deve atualizar apenas PETZ LOJA 01 (despesa).");
        Assert(state.Transactions[1].CategoryId == "cat_lazer" && state.Transactions[2].CategoryId == "cat_sal",
            "SUPERMERCADO e receita REEMBOLSO PETZ devem permanecer intactos.");

        int batchRemoved = FinanceEngine.BatchDeleteTransactions(state, new BatchDeleteTransactionsInput(["b1", "b2"]));
        Assert(batchRemoved == 2 && state.Transactions.Count == 1 && state.Transactions[0].Id == "b3",
            "Batch delete deve remover exatamente b1 e b2.");

        // 2. HTTP E2E: vault.enc.bak após segunda gravação + /api/rules retroativo + batch-update/delete
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_batch_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5201;
        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };

            HttpResponseMessage setupResp = await client.PostAsJsonAsync("/api/auth/setup", new { password = "Lote@Seguro2026" });
            setupResp.EnsureSuccessStatusCode();
            AuthStatusResponse? auth = await setupResp.Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            string csrf = auth!.CsrfToken!;

            // Cria 2 despesas (a primeira gravação após setup cria vault.enc.bak)
            foreach (string desc in new[] { "PETZ COMPRA 1", "FARMACIA CENTRO" })
            {
                using var txReq = new HttpRequestMessage(HttpMethod.Post, "/api/transactions")
                {
                    Content = JsonContent.Create(new
                    {
                        type = "expense",
                        description = desc,
                        amount = 100m,
                        date = "2026-11-10",
                        categoryId = "cat_compras",
                        nature = "variavel",
                        paymentMethod = "pix",
                        installments = 1
                    })
                };
                txReq.Headers.Add("X-CSRF-Token", csrf);
                (await client.SendAsync(txReq)).EnsureSuccessStatusCode();
            }

            string bakPath = Path.Combine(tempDir, "vault.enc.bak");
            Assert(File.Exists(bakPath), "Segunda gravação no cofre deve gerar backup rolante vault.enc.bak.");
            string rawBak = await File.ReadAllTextAsync(bakPath);
            Assert(!rawBak.Contains("PETZ COMPRA 1", StringComparison.Ordinal) && rawBak.Contains("AES-256-GCM", StringComparison.Ordinal),
                "vault.enc.bak deve estar criptografado em AES-256-GCM.");

            // Regra retroativa via POST /api/rules
            using var ruleReq = new HttpRequestMessage(HttpMethod.Post, "/api/rules")
            {
                Content = JsonContent.Create(new { keyword = "PETZ", categoryId = "cat_outros", nature = "fixa", applyToExisting = true })
            };
            ruleReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage ruleResp = await client.SendAsync(ruleReq);
            ruleResp.EnsureSuccessStatusCode();
            JsonDocument ruleDoc = JsonDocument.Parse(await ruleResp.Content.ReadAsStringAsync());
            Assert(ruleDoc.RootElement.GetProperty("updatedTransactionsCount").GetInt32() == 1,
                "POST /api/rules com applyToExisting=true deve retornar updatedTransactionsCount=1.");

            OverviewResponseDto? ov = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-11", VaultCryptoService.JsonOptions);
            List<string> txIds = ov!.MonthTransactions.Select(t => t.Id).ToList();
            Assert(txIds.Count == 2, "Deve haver 2 lançamentos em 2026-11.");

            // POST /api/transactions/batch-update
            using var buReq = new HttpRequestMessage(HttpMethod.Post, "/api/transactions/batch-update")
            {
                Content = JsonContent.Create(new { ids = txIds, categoryId = "cat_saude", nature = "fixa" })
            };
            buReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage buResp = await client.SendAsync(buReq);
            buResp.EnsureSuccessStatusCode();

            // POST /api/transactions/batch-delete
            using var bdReq = new HttpRequestMessage(HttpMethod.Post, "/api/transactions/batch-delete")
            {
                Content = JsonContent.Create(new { ids = txIds })
            };
            bdReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage bdResp = await client.SendAsync(bdReq);
            bdResp.EnsureSuccessStatusCode();
            JsonDocument bdDoc = JsonDocument.Parse(await bdResp.Content.ReadAsStringAsync());
            Assert(bdDoc.RootElement.GetProperty("removed").GetInt32() == 2, "Batch delete HTTP deve remover os 2 lançamentos.");

            // POST /api/backup/rollback restaura os 2 lançamentos excluídos a partir do vault.enc.bak
            using var rbReq = new HttpRequestMessage(HttpMethod.Post, "/api/backup/rollback");
            rbReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage rbResp = await client.SendAsync(rbReq);
            rbResp.EnsureSuccessStatusCode();
            OverviewResponseDto? ovAfterRollback = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-11", VaultCryptoService.JsonOptions);
            Assert(ovAfterRollback is not null && ovAfterRollback.MonthTransactions.Count == 2,
                "Rollback deve restaurar os 2 lançamentos antes da exclusão em lote.");

            // Empréstimo: pay + unpay
            using var loanReq = new HttpRequestMessage(HttpMethod.Post, "/api/loans")
            {
                Content = JsonContent.Create(new
                {
                    name = "Emprestimo Teste Unpay",
                    lender = "Banco B",
                    principalAmount = 1000m,
                    monthlyInstallment = 100m,
                    totalInstallments = 10,
                    paidInstallments = 1,
                    monthlyInterestRatePct = 1.0m,
                    dueDay = 10,
                    startMonth = "2026-11",
                    deductFromSalary = true
                })
            };
            loanReq.Headers.Add("X-CSRF-Token", csrf);
            LoanModel? loan = await (await client.SendAsync(loanReq)).Content.ReadFromJsonAsync<LoanModel>(VaultCryptoService.JsonOptions);

            using var payReq = new HttpRequestMessage(HttpMethod.Post, $"/api/loans/{loan!.Id}/pay")
            {
                Content = JsonContent.Create(new { createTransaction = false, month = "2026-11" })
            };
            payReq.Headers.Add("X-CSRF-Token", csrf);
            (await client.SendAsync(payReq)).EnsureSuccessStatusCode();

            using var unpayReq = new HttpRequestMessage(HttpMethod.Post, $"/api/loans/{loan.Id}/unpay");
            unpayReq.Headers.Add("X-CSRF-Token", csrf);
            (await client.SendAsync(unpayReq)).EnsureSuccessStatusCode();

            OverviewResponseDto? ovUnpay = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-11", VaultCryptoService.JsonOptions);
            Assert(ovUnpay is not null && ovUnpay.Loans.Items[0].Loan.PaidInstallments == 1,
                "Unpay deve estornar a parcela paga de 2 de volta para 1.");

            // ChangePassword sem _activePassword em memória (validado via VerifyPasswordWithKey)
            using var wrongPwdReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password")
            {
                Content = JsonContent.Create(new { currentPassword = "SenhaErrada99", newPassword = "NovaSenha@2027" })
            };
            wrongPwdReq.Headers.Add("X-CSRF-Token", csrf);
            Assert((await client.SendAsync(wrongPwdReq)).StatusCode == HttpStatusCode.Unauthorized,
                "Senha atual incorreta deve ser rejeitada (401) mesmo sem _activePassword em memória.");

            using var okPwdReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password")
            {
                Content = JsonContent.Create(new { currentPassword = "Lote@Seguro2026", newPassword = "NovaSenha@2027" })
            };
            okPwdReq.Headers.Add("X-CSRF-Token", csrf);
            (await client.SendAsync(okPwdReq)).EnsureSuccessStatusCode();

            var verifyNewRepo = new VaultRepository(tempDir);
            await verifyNewRepo.UnlockAsync("NovaSenha@2027");
            Assert(verifyNewRepo.IsUnlocked(), "Novo VaultRepository deve desbloquear com a nova senha após ChangePasswordAsync.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void TestInvoiceSeparationAndRecalculate()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        state.Cards.Add(new CreditCardModel { Id = "c_nu", Name = "Nubank", Limit = 5000m, ClosingDay = 5, DueDay = 12 });

        // 1. CSV de cartão com compras antes (03/12) e depois (18/12) do fechamento dia 5
        string csv = "date,title,amount\n2026-12-03,Mercado Antes,100.00\n2026-12-18,Restaurante Depois,80.00\n";
        ImportPreviewResponseDto prev = BankStatementImporter.PreviewFiles(
            [(Encoding.UTF8.GetBytes(csv), "fatura.csv")], "card", state);
        ImportPreviewItemDto antes = prev.Items.First(i => i.Description == "Mercado Antes");
        ImportPreviewItemDto depois = prev.Items.First(i => i.Description == "Restaurante Depois");
        Assert(antes.BillingMonth == "2026-12" && !antes.HasExplicitBillingMonth, "Compra antes do fechamento deve ficar em 2026-12.");
        Assert(depois.BillingMonth == "2027-01" && !depois.HasExplicitBillingMonth, "Compra após o fechamento deve ir para 2027-01.");

        // 2. ConfirmImport com billingMonth=null (modo auto do frontend) deve separar conforme ClosingDay
        var confirmReq = new ImportConfirmRequest(prev.Items.Select(i =>
            new ImportConfirmItemInput(i.ExternalId, i.Date, i.Description, i.Amount, i.Type, i.CategoryId, i.Nature, "credito", "c_nu", null)).ToList());
        BankStatementImporter.ConfirmImport(state, confirmReq);
        Assert(state.Transactions.First(t => t.Description == "Mercado Antes").BillingMonth == "2026-12", "Confirmado antes -> 2026-12.");
        Assert(state.Transactions.First(t => t.Description == "Restaurante Depois").BillingMonth == "2027-01", "Confirmado depois -> 2027-01.");

        // 3. OFX de fatura em aberto (DTEND = 20261218 > ClosingDay 5) deve cair em 2027-01
        string openOfx = """
            <OFX><CREDITCARDMSGSRSV1><CCSTMTTRNRS><CCSTMTRS><BANKTRANLIST>
            <DTSTART>20261206000000[-3:BRT]</DTSTART>
            <DTEND>20261218000000[-3:BRT]</DTEND>
            <STMTTRN><TRNTYPE>DEBIT</TRNTYPE><DTPOSTED>20261210000000[-3:BRT]</DTPOSTED><TRNAMT>-55.00</TRNAMT><FITID>open1</FITID><MEMO>Farmacia</MEMO></STMTTRN>
            </BANKTRANLIST></CCSTMTRS></CCSTMTTRNRS></CREDITCARDMSGSRSV1></OFX>
            """;
        ImportPreviewResponseDto openPrev = BankStatementImporter.PreviewFiles(
            [(Encoding.UTF8.GetBytes(openOfx), "aberta.ofx")], "card", state);
        Assert(openPrev.Items[0].BillingMonth == "2027-01", $"Fatura em aberto (DTEND 18/12, fecha dia 5) deve ir para 2027-01, veio {openPrev.Items[0].BillingMonth}.");

        // 4. RecalculateCardBillingMonths corrige compras à vista misturadas e preserva parceladas
        state.Transactions.Add(new TransactionModel
        {
            Id = "mix1", Type = "expense", Description = "Misturada", Amount = 120m,
            Date = "2026-12-20", BillingMonth = "2026-12", CategoryId = "cat_outros",
            PaymentMethod = "credito", CardId = "c_nu", InstallmentNumber = 1, InstallmentTotal = 1
        });
        state.Transactions.Add(new TransactionModel
        {
            Id = "parc1", Type = "expense", Description = "Parcelada 2/5", Amount = 200m,
            Date = "2026-12-20", BillingMonth = "2026-12", CategoryId = "cat_outros",
            PaymentMethod = "credito", CardId = "c_nu", InstallmentNumber = 2, InstallmentTotal = 5
        });
        (int updated, int skipped) = FinanceEngine.RecalculateCardBillingMonths(state, "c_nu");
        Assert(updated == 1 && skipped == 1, $"Esperado updated=1, skipped=1; veio {updated}/{skipped}.");
        Assert(state.Transactions.First(t => t.Id == "mix1").BillingMonth == "2027-01", "Compra misturada deve ser movida para 2027-01.");
        Assert(state.Transactions.First(t => t.Id == "parc1").BillingMonth == "2026-12", "Compra parcelada não deve ser alterada.");
    }

    private static void TestExplicitBillingMonthClearInvoiceAndRestore()
    {
        VaultState state = FinanceEngine.CreateDefaultState();
        var card1 = new CreditCardModel { Id = "c1", Name = "Nubank", Limit = 5000m, ClosingDay = 10, DueDay = 17, ThemeClass = "card-purple" };
        var card2 = new CreditCardModel { Id = "c2", Name = "Inter", Limit = 3000m, ClosingDay = 10, DueDay = 17, ThemeClass = "card-orange" };
        state.Cards.AddRange([card1, card2]);

        // Compra em 28/11 após fechamento dia 10, mas forçada para 2026-11 explicitamente (2x -> 2026-11 e 2026-12)
        List<TransactionModel> c1Records = FinanceEngine.BuildTransactionRecords(
            new TransactionInput("expense", "Hotel", 600m, "2026-11-28", "cat_compras", "variavel", "credito", "c1", 2, null, "2026-11"),
            state.Cards,
            state.Categories);

        Assert(c1Records.Count == 2 && c1Records[0].BillingMonth == "2026-11" && c1Records[1].BillingMonth == "2026-12",
            "BillingMonth explícito deve fixar a 1ª parcela na fatura escolhida e avançar sequencialmente.");

        List<TransactionModel> c2Records = FinanceEngine.BuildTransactionRecords(
            new TransactionInput("expense", "Supermercado", 150m, "2026-11-05", "cat_mercado", "variavel", "credito", "c2", 1, null, "2026-11"),
            state.Cards,
            state.Categories);

        state.Transactions.AddRange(c1Records);
        state.Transactions.AddRange(c2Records);
        state.PaidInvoices["c1_2026-11"] = true;

        List<TransactionModel> removed = FinanceEngine.ClearCardInvoiceMonth(state, "c1", "2026-11");
        Assert(removed.Count == 1 && removed[0].BillingMonth == "2026-11" && removed[0].CardId == "c1",
            "ClearCardInvoiceMonth deve remover apenas os gastos daquela fatura daquele cartão.");
        Assert(state.Cards.Count == 2, "Limpar fatura nunca deve remover nenhum cartão.");
        Assert(!state.PaidInvoices.ContainsKey("c1_2026-11"), "Status paga da fatura limpa deve ser removido.");
        Assert(state.Transactions.Any(t => t.CardId == "c1" && t.BillingMonth == "2026-12"),
            "Parcelas futuras do mesmo cartão em outros meses devem permanecer intactas.");
        Assert(state.Transactions.Any(t => t.CardId == "c2" && t.BillingMonth == "2026-11"),
            "Fatura de outros cartões no mesmo mês deve permanecer intacta.");

        int restored = FinanceEngine.RestoreTransactions(state, removed);
        int restoredAgain = FinanceEngine.RestoreTransactions(state, removed);
        Assert(restored == 1 && restoredAgain == 0,
            "RestoreTransactions deve restaurar itens excluídos sem duplicar os já existentes.");
        Assert(state.Transactions.Count == 3, "Todos os 3 lançamentos devem estar de volta ao cofre.");
    }

    private sealed class MockAiHttpHandler : HttpMessageHandler
    {
        public Func<HttpRequestMessage, string, HttpResponseMessage>? Responder { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is not null ? await request.Content.ReadAsStringAsync(cancellationToken) : "";
            return Responder?.Invoke(request, body) ?? new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }
    }

    private static async Task TestFinancialAiAgentAndActionConfirmationE2E()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_ai_agent_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5201;
        var mockHandler = new MockAiHttpHandler();
        var aiService = new FinancialAiAgentService(mockHandler);
        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort, null, aiService);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };

            HttpResponseMessage setupResp = await client.PostAsJsonAsync("/api/auth/setup", new { password = "Agent@Financeiro2026" });
            setupResp.EnsureSuccessStatusCode();
            AuthStatusResponse? auth = await setupResp.Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            string csrf = auth!.CsrfToken!;

            // 1. Configurar Gemini com TestConnection=true (mockado)
            const string secretKey = "AIzaSy-TEST-SECRET-KEY-9876";
            mockHandler.Responder = (req, _) =>
            {
                Assert(req.RequestUri!.ToString().Contains("generateContent", StringComparison.Ordinal), "Deve chamar endpoint Gemini.");
                string json = JsonSerializer.Serialize(new
                {
                    candidates = new[] { new { content = new { parts = new[] { new { text = "{\"ok\":true}" } } } } }
                });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            };

            using (var cfgReq = new HttpRequestMessage(HttpMethod.Put, "/api/agent/config"))
            {
                cfgReq.Headers.Add("X-CSRF-Token", csrf);
                cfgReq.Content = JsonContent.Create(new
                {
                    provider = "gemini",
                    apiKey = secretKey,
                    model = "gemini-3.5-flash-lite",
                    systemInstructions = "Focar em quitar o cartão.",
                    testConnection = true
                });
                HttpResponseMessage cfgResp = await client.SendAsync(cfgReq);
                Assert(cfgResp.IsSuccessStatusCode, "PUT /api/agent/config (Gemini) deve retornar 200.");
                AiAgentStatusDto? status = await cfgResp.Content.ReadFromJsonAsync<AiAgentStatusDto>(VaultCryptoService.JsonOptions);
                Assert(status!.IsConfigured && status.HasApiKey && status.Provider == "gemini", "Status deve indicar Gemini configurado.");
                Assert(!status.ApiKeyMasked.Contains("TEST-SECRET", StringComparison.Ordinal) && status.ApiKeyMasked.EndsWith("9876", StringComparison.Ordinal),
                    "API Key deve voltar mascarada.");
            }

            // Verificar que a chave não aparece em texto puro no vault.enc
            string vaultRaw = await File.ReadAllTextAsync(Path.Combine(tempDir, "vault.enc"));
            Assert(!vaultRaw.Contains(secretKey, StringComparison.Ordinal), "API Key nunca pode aparecer em texto puro no vault.enc.");

            // 2. Pedir para lançar despesa -> deve propor ação pending sem salvar ainda
            string agentJson = JsonSerializer.Serialize(new
            {
                answer = "Preparei o lançamento do almoço de R$ 45,00. Clique em confirmar para salvar.",
                highlights = new[] { "Almoço: R$ 45,00" },
                suggestedFollowUps = new[] { "Ver resumo do mês" },
                actions = new[]
                {
                    new
                    {
                        type = "add_transaction",
                        title = "Lançar almoço",
                        summary = "Despesa de R$ 45,00 via Pix.",
                        @params = new
                        {
                            type = "expense",
                            description = "Almoço executivo",
                            amount = 45.0m,
                            date = "2026-12-17",
                            categoryName = "Alimentação",
                            nature = "variavel",
                            paymentMethod = "pix"
                        }
                    }
                }
            });
            mockHandler.Responder = (_, _) =>
            {
                string json = JsonSerializer.Serialize(new
                {
                    candidates = new[] { new { content = new { parts = new[] { new { text = agentJson } } } } }
                });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            };

            string actionId;
            using (var askReq = new HttpRequestMessage(HttpMethod.Post, "/api/bot/ask"))
            {
                askReq.Headers.Add("X-CSRF-Token", csrf);
                askReq.Content = JsonContent.Create(new { question = "Gastei 45 no almoço no pix", month = "2026-12" });
                HttpResponseMessage askResp = await client.SendAsync(askReq);
                Assert(askResp.IsSuccessStatusCode, "POST /api/bot/ask deve retornar 200.");
                BotReplyDto? reply = await askResp.Content.ReadFromJsonAsync<BotReplyDto>(VaultCryptoService.JsonOptions);
                Assert(reply!.Mode == "ai" && reply.ProviderLabel == "Gemini", "Resposta deve vir no modo IA (Gemini).");
                Assert(reply.ProposedActions is { Count: 1 } && reply.ProposedActions[0].Status == "pending", "Deve propor 1 ação pendente.");
                actionId = reply.ProposedActions![0].Id;
            }

            // Antes de confirmar, não existe lançamento
            OverviewResponseDto? ovBefore = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-12", VaultCryptoService.JsonOptions);
            Assert(!ovBefore!.MonthTransactions.Any(t => t.Description == "Almoço executivo"), "Não deve salvar antes da confirmação.");

            // 3. Confirmar ação -> deve salvar e impedir reconfirmação
            using (var confirmReq = new HttpRequestMessage(HttpMethod.Post, $"/api/agent/actions/{actionId}/confirm"))
            {
                confirmReq.Headers.Add("X-CSRF-Token", csrf);
                HttpResponseMessage confResp = await client.SendAsync(confirmReq);
                Assert(confResp.IsSuccessStatusCode, "POST confirm deve retornar 200.");
                AgentActionResultDto? res = await confResp.Content.ReadFromJsonAsync<AgentActionResultDto>(VaultCryptoService.JsonOptions);
                Assert(res!.VaultChanged && res.Status == "confirmed", "Ação deve alterar o cofre e ficar confirmada.");
            }

            OverviewResponseDto? ovAfter = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-12", VaultCryptoService.JsonOptions);
            Assert(ovAfter!.MonthTransactions.Any(t => t.Description == "Almoço executivo" && t.Amount == 45.0m), "Lançamento confirmado deve estar no cofre.");

            using (var confirmAgainReq = new HttpRequestMessage(HttpMethod.Post, $"/api/agent/actions/{actionId}/confirm"))
            {
                confirmAgainReq.Headers.Add("X-CSRF-Token", csrf);
                HttpResponseMessage confAgain = await client.SendAsync(confirmAgainReq);
                Assert(confAgain.StatusCode == HttpStatusCode.BadRequest, "Reconfirmar ação já processada deve retornar 400.");
            }

            // 4. Trocar para Ollama local (sem chave) e rejeitar criação de meta
            using (var ollamaCfg = new HttpRequestMessage(HttpMethod.Put, "/api/agent/config"))
            {
                ollamaCfg.Headers.Add("X-CSRF-Token", csrf);
                ollamaCfg.Content = JsonContent.Create(new { provider = "ollama", model = "llama3.2", baseUrl = "http://127.0.0.1:11434" });
                Assert((await client.SendAsync(ollamaCfg)).IsSuccessStatusCode, "Configurar Ollama deve retornar 200.");
            }

            string goalAgentJson = JsonSerializer.Serialize(new
            {
                answer = "Posso criar a meta Viagem de R$ 5.000.",
                actions = new[]
                {
                    new
                    {
                        type = "create_goal",
                        title = "Criar meta Viagem",
                        summary = "Alvo de R$ 5.000,00.",
                        @params = new { name = "Viagem", targetAmount = 5000m }
                    }
                }
            });
            mockHandler.Responder = (req, _) =>
            {
                Assert(req.RequestUri!.ToString().EndsWith("/api/chat", StringComparison.Ordinal), "Deve chamar /api/chat do Ollama.");
                string json = JsonSerializer.Serialize(new { message = new { role = "assistant", content = goalAgentJson } });
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            };

            string goalActionId;
            using (var askGoal = new HttpRequestMessage(HttpMethod.Post, "/api/bot/ask"))
            {
                askGoal.Headers.Add("X-CSRF-Token", csrf);
                askGoal.Content = JsonContent.Create(new { question = "Crie uma meta viagem de 5000", month = "2026-12" });
                BotReplyDto? reply = await (await client.SendAsync(askGoal)).Content.ReadFromJsonAsync<BotReplyDto>(VaultCryptoService.JsonOptions);
                Assert(reply!.Mode == "ai" && reply.ProviderLabel == "Ollama (Local)", "Deve responder via Ollama.");
                goalActionId = reply.ProposedActions![0].Id;
            }

            using (var rejReq = new HttpRequestMessage(HttpMethod.Post, $"/api/agent/actions/{goalActionId}/reject"))
            {
                rejReq.Headers.Add("X-CSRF-Token", csrf);
                AgentActionResultDto? rejRes = await (await client.SendAsync(rejReq)).Content.ReadFromJsonAsync<AgentActionResultDto>(VaultCryptoService.JsonOptions);
                Assert(rejRes!.Status == "rejected" && !rejRes.VaultChanged, "Rejeitar não deve alterar o cofre.");
            }

            OverviewResponseDto? ovGoal = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-12", VaultCryptoService.JsonOptions);
            Assert(!ovGoal!.Goals.Any(g => g.Goal.Name == "Viagem"), "Meta rejeitada não deve existir.");

            // 5. Falha do provedor -> fallback offline automático
            mockHandler.Responder = (_, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent("{\"error\":\"ollama indisponivel\"}", Encoding.UTF8, "application/json")
            };
            using (var askFail = new HttpRequestMessage(HttpMethod.Post, "/api/bot/ask"))
            {
                askFail.Headers.Add("X-CSRF-Token", csrf);
                askFail.Content = JsonContent.Create(new { question = "Quanto preciso guardar?", month = "2026-12" });
                BotReplyDto? reply = await (await client.SendAsync(askFail)).Content.ReadFromJsonAsync<BotReplyDto>(VaultCryptoService.JsonOptions);
                Assert(reply!.Mode == "offline-fallback" && !string.IsNullOrWhiteSpace(reply.FallbackReason),
                    "Em erro do provedor, deve retornar offline-fallback com motivo.");
            }

            // 6. Bloquear cofre limpa histórico em memória
            using (var lockReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/lock"))
            {
                lockReq.Headers.Add("X-CSRF-Token", csrf);
                Assert((await client.SendAsync(lockReq)).IsSuccessStatusCode, "Lock deve retornar 200.");
            }
            Assert(aiService.GetHistory().Count == 0, "Lock deve limpar o histórico do agente em memória.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task TestAdvancedAiFeaturesAndLocalMlE2E()
    {
        // 1. Teste unitário: SmartCategorizerService (Naive Bayes) e DetectRecurringExpenses
        VaultState mlState = FinanceEngine.CreateDefaultState();
        mlState.CategorizationRules.Clear();
        mlState.Transactions.AddRange([
            new TransactionModel { Id = "t1", Type = "expense", Description = "Quitanda Sol Nascente", Amount = 18m, Date = "2026-10-05", BillingMonth = "2026-10", CategoryId = "cat_mercado", Nature = "variavel" },
            new TransactionModel { Id = "t2", Type = "expense", Description = "Quitanda Boa Terra", Amount = 22m, Date = "2026-11-05", BillingMonth = "2026-11", CategoryId = "cat_mercado", Nature = "variavel" },
            new TransactionModel { Id = "t3", Type = "expense", Description = "Quitanda Central", Amount = 15m, Date = "2026-12-05", BillingMonth = "2026-12", CategoryId = "cat_mercado", Nature = "variavel" },
            new TransactionModel { Id = "t4", Type = "expense", Description = "Oficina Express", Amount = 48m, Date = "2026-12-02", BillingMonth = "2026-12", CategoryId = "cat_transp", Nature = "variavel" },
            new TransactionModel { Id = "t5", Type = "expense", Description = "Netflix Assinatura", Amount = 44.90m, Date = "2026-10-10", BillingMonth = "2026-10", CategoryId = "cat_assin", Nature = "fixa", PaymentMethod = "credito" },
            new TransactionModel { Id = "t6", Type = "expense", Description = "Netflix Assinatura", Amount = 44.90m, Date = "2026-11-10", BillingMonth = "2026-11", CategoryId = "cat_assin", Nature = "fixa", PaymentMethod = "credito" },
            new TransactionModel { Id = "t7", Type = "expense", Description = "Netflix Assinatura", Amount = 44.90m, Date = "2026-12-10", BillingMonth = "2026-12", CategoryId = "cat_assin", Nature = "fixa", PaymentMethod = "credito" }
        ]);
        CategorySuggestionDto sug = SmartCategorizerService.Suggest(mlState, "Quitanda do Bairro", "expense");
        Assert(sug.CategoryId == "cat_mercado" && sug.Source == "ml-local", $"Esperado cat_mercado via ml-local, veio {sug.CategoryId}/{sug.Source}.");

        SubscriptionsOverviewDto subs = SmartCategorizerService.DetectRecurringExpenses(mlState, "2026-12");
        Assert(subs.Items.Any(s => s.Description.Contains("Netflix", StringComparison.OrdinalIgnoreCase) && s.Occurrences == 3),
            "Deve detectar Netflix recorrente em 3 meses.");

        // 2. Teste HTTP E2E: ListModels, PersistHistory após lock/unlock e ações update/delete/pay_card_invoice/pay_loan
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_ai_adv_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5202;
        var mockHandler = new MockAiHttpHandler();
        var aiService = new FinancialAiAgentService(mockHandler);
        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort, null, aiService);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };

            AuthStatusResponse? auth = await (await client.PostAsJsonAsync("/api/auth/setup", new { password = "Adv@Agent2026" }))
                .Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            string csrf = auth!.CsrfToken!;

            // Listar modelos Gemini (mock)
            mockHandler.Responder = (req, _) =>
            {
                if (req.RequestUri!.ToString().Contains("/models?", StringComparison.Ordinal))
                {
                    string j = JsonSerializer.Serialize(new
                    {
                        models = new[]
                        {
                            new { name = "models/gemini-3.5-flash-lite", supportedGenerationMethods = new[] { "generateContent" } },
                            new { name = "models/embedding-001", supportedGenerationMethods = new[] { "embedContent" } }
                        }
                    });
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(j, Encoding.UTF8, "application/json") };
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"{\\\"answer\\\":\\\"Ok!\\\"}\"}]}}]}", Encoding.UTF8, "application/json")
                };
            };

            using (var modReq = new HttpRequestMessage(HttpMethod.Post, "/api/agent/models"))
            {
                modReq.Headers.Add("X-CSRF-Token", csrf);
                modReq.Content = JsonContent.Create(new { provider = "gemini", apiKey = "AIzaSy-TEST-KEY-0001" });
                AiAgentModelsResponse? modRes = await (await client.SendAsync(modReq)).Content.ReadFromJsonAsync<AiAgentModelsResponse>(VaultCryptoService.JsonOptions);
                Assert(modRes!.Models.Contains("gemini-3.5-flash-lite") && !modRes.Models.Contains("embedding-001"),
                    "Deve filtrar apenas modelos generateContent do Gemini.");
            }

            // Salvar config com persistHistory=true
            using (var cfgReq = new HttpRequestMessage(HttpMethod.Put, "/api/agent/config"))
            {
                cfgReq.Headers.Add("X-CSRF-Token", csrf);
                cfgReq.Content = JsonContent.Create(new { provider = "gemini", apiKey = "AIzaSy-TEST-KEY-0001", model = "gemini-3.5-flash-lite", persistHistory = true });
                Assert((await client.SendAsync(cfgReq)).IsSuccessStatusCode, "Config com persistHistory deve salvar.");
            }

            // Perguntar e confirmar que sobrevive lock + unlock via GET /api/agent/history
            using (var askReq = new HttpRequestMessage(HttpMethod.Post, "/api/bot/ask"))
            {
                askReq.Headers.Add("X-CSRF-Token", csrf);
                askReq.Content = JsonContent.Create(new { question = "Oi agente", month = "2026-12" });
                Assert((await client.SendAsync(askReq)).IsSuccessStatusCode, "Ask deve retornar 200.");
            }

            using (var lockReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/lock"))
            {
                lockReq.Headers.Add("X-CSRF-Token", csrf);
                Assert((await client.SendAsync(lockReq)).IsSuccessStatusCode, "Lock deve retornar 200.");
            }
            Assert(aiService.GetHistory().Count == 0, "RAM deve estar limpa após lock.");

            AuthStatusResponse? reAuth = await (await client.PostAsJsonAsync("/api/auth/unlock", new { password = "Adv@Agent2026" }))
                .Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            csrf = reAuth!.CsrfToken!;

            string histJson = await client.GetStringAsync("/api/agent/history");
            Assert(histJson.Contains("Oi agente", StringComparison.Ordinal), "Histórico criptografado deve ser hidratado após unlock.");

            // Testar /api/subscriptions
            SubscriptionsOverviewDto? subApi = await client.GetFromJsonAsync<SubscriptionsOverviewDto>("/api/subscriptions?month=2026-12", VaultCryptoService.JsonOptions);
            Assert(subApi is not null && subApi.Count == 0, "Cofre novo deve retornar 0 assinaturas.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task TestTelegramBotAndInlineConfirmationE2E()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_tg_test_" + Guid.NewGuid().ToString("N"));
        int testPort = 5203;
        var sentCalls = new List<(string Path, string Body)>();
        var tgMock = new MockAiHttpHandler
        {
            Responder = (req, body) =>
            {
                string path = req.RequestUri!.AbsolutePath;
                sentCalls.Add((path, body));
                if (path.EndsWith("/getMe", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent("{\"ok\":true,\"result\":{\"id\":999,\"is_bot\":true,\"username\":\"velo_finance_bot\"}}", Encoding.UTF8, "application/json")
                    };
                }
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"ok\":true,\"result\":true}", Encoding.UTF8, "application/json")
                };
            }
        };

        string actionJson = JsonSerializer.Serialize(new
        {
            answer = "Posso lançar o café de R$ 12,50 no Pix.",
            actions = new[]
            {
                new
                {
                    type = "add_transaction",
                    title = "Lançar café",
                    summary = "Despesa de R$ 12,50 via Pix.",
                    @params = new { type = "expense", description = "Café expresso", amount = 12.50m, date = "2026-12-18", categoryName = "Restaurantes", paymentMethod = "pix" }
                }
            }
        });
        var aiMock = new MockAiHttpHandler
        {
            Responder = (_, _) => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { message = new { role = "assistant", content = actionJson } }), Encoding.UTF8, "application/json")
            }
        };
        var aiService = new FinancialAiAgentService(aiMock);

        WebApplication app = ControleGastos.Web.Program.BuildApp([], tempDir, testPort, null, aiService, tgMock, enableTelegramPolling: false);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), UseCookies = true };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{testPort}") };
            AuthStatusResponse? auth = await (await client.PostAsJsonAsync("/api/auth/setup", new { password = "Tg@Financeiro2026" }))
                .Content.ReadFromJsonAsync<AuthStatusResponse>(VaultCryptoService.JsonOptions);
            string csrf = auth!.CsrfToken!;

            // Configurar Ollama mockado
            using (var aiCfg = new HttpRequestMessage(HttpMethod.Put, "/api/agent/config"))
            {
                aiCfg.Headers.Add("X-CSRF-Token", csrf);
                aiCfg.Content = JsonContent.Create(new { provider = "ollama", model = "velo-coach", baseUrl = "http://127.0.0.1:11434" });
                Assert((await client.SendAsync(aiCfg)).IsSuccessStatusCode, "Config Ollama deve salvar.");
            }

            // 1. Configurar Telegram com testConnection=true -> token mascarado + @username + criptografado em disco
            const string botToken = "123456:FAKE-TELEGRAM-TOKEN-9999";
            using (var tgCfg = new HttpRequestMessage(HttpMethod.Put, "/api/telegram/config"))
            {
                tgCfg.Headers.Add("X-CSRF-Token", csrf);
                tgCfg.Content = JsonContent.Create(new
                {
                    enabled = true,
                    botToken,
                    allowedChatId = "5511999",
                    keepSessionActive = true,
                    testConnection = true
                });
                HttpResponseMessage resp = await client.SendAsync(tgCfg);
                Assert(resp.IsSuccessStatusCode, "PUT /api/telegram/config deve retornar 200.");
                TelegramStatusDto? status = await resp.Content.ReadFromJsonAsync<TelegramStatusDto>(VaultCryptoService.JsonOptions);
                Assert(status!.Enabled && status.HasToken && status.BotUsername == "velo_finance_bot", "Status deve retornar username do getMe.");
                Assert(!status.TokenMasked.Contains("FAKE-TELEGRAM", StringComparison.Ordinal) && status.TokenMasked.EndsWith("9999", StringComparison.Ordinal),
                    "Token do Telegram deve voltar mascarado.");
            }

            string vaultRaw = await File.ReadAllTextAsync(Path.Combine(tempDir, "vault.enc"));
            Assert(!vaultRaw.Contains(botToken, StringComparison.Ordinal), "BotToken não pode aparecer em texto puro no vault.enc.");

            TelegramBotService tgSvc = (TelegramBotService)app.Services.GetService(typeof(TelegramBotService))!;

            // 2. Mensagem de chat NÃO autorizado deve ser ignorada
            sentCalls.Clear();
            using (JsonDocument unauthDoc = JsonDocument.Parse("{\"update_id\":1,\"message\":{\"chat\":{\"id\":888888},\"text\":\"/resumo\"}}"))
            {
                await tgSvc.ProcessUpdateJsonAsync(unauthDoc.RootElement, botToken, "5511999");
            }
            Assert(sentCalls.Count == 0, "Chat não autorizado não deve receber nenhuma resposta.");

            // 3. Comando /id responde com o Chat ID
            using (JsonDocument idDoc = JsonDocument.Parse("{\"update_id\":2,\"message\":{\"chat\":{\"id\":5511999},\"text\":\"/id\"}}"))
            {
                await tgSvc.ProcessUpdateJsonAsync(idDoc.RootElement, botToken, "5511999");
            }
            Assert(sentCalls.Any(c => c.Path.EndsWith("/sendMessage") && c.Body.Contains("5511999")), "/id deve responder o Chat ID.");

            // 4. Mensagem livre propõe ação com botão inline act:confirm:<id>
            sentCalls.Clear();
            using (JsonDocument askDoc = JsonDocument.Parse("{\"update_id\":3,\"message\":{\"chat\":{\"id\":5511999},\"text\":\"Gastei 12,50 no cafe\"}}"))
            {
                await tgSvc.ProcessUpdateJsonAsync(askDoc.RootElement, botToken, "5511999");
            }
            var actionMsg = sentCalls.FirstOrDefault(c => c.Path.EndsWith("/sendMessage") && c.Body.Contains("act:confirm:"));
            Assert(!string.IsNullOrEmpty(actionMsg.Body), "Deve enviar mensagem com botão inline act:confirm:<id>.");

            int markerIdx = actionMsg.Body.IndexOf("act:confirm:", StringComparison.Ordinal) + "act:confirm:".Length;
            int endIdx = actionMsg.Body.IndexOf('"', markerIdx);
            string actionId = actionMsg.Body[markerIdx..endIdx];

            // 5. Callback query confirma e salva no cofre
            sentCalls.Clear();
            string cbJson = $"{{\"update_id\":4,\"callback_query\":{{\"id\":\"cb_1\",\"data\":\"act:confirm:{actionId}\",\"message\":{{\"message_id\":42,\"chat\":{{\"id\":5511999}}}}}}}}";
            using (JsonDocument cbDoc = JsonDocument.Parse(cbJson))
            {
                await tgSvc.ProcessUpdateJsonAsync(cbDoc.RootElement, botToken, "5511999");
            }
            Assert(sentCalls.Any(c => c.Path.EndsWith("/answerCallbackQuery")), "Deve responder callback_query.");
            Assert(sentCalls.Any(c => c.Path.EndsWith("/editMessageText") && c.Body.Contains("Confirmado")), "Deve editar mensagem para Confirmado.");

            OverviewResponseDto? ov = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-12", VaultCryptoService.JsonOptions);
            Assert(ov!.MonthTransactions.Any(t => t.Description == "Café expresso" && t.Amount == 12.50m), "Lançamento confirmado no Telegram deve estar salvo no cofre.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static async Task TestAccountsRecurringNetWorthTagsAndDailyBackupHttpE2E()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "cg_wealth_v2_e2e_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        int port = 5216;
        WebApplication app = ControleGastos.Web.Program.BuildApp(["--no-browser"], dataDirOverride: tempDir, portOverride: port);
        await app.StartAsync();

        try
        {
            var handler = new HttpClientHandler { UseCookies = true, CookieContainer = new CookieContainer() };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };

            HttpResponseMessage manifestResp = await client.GetAsync("/manifest.json");
            Assert(manifestResp.StatusCode == HttpStatusCode.OK, "GET /manifest.json deve retornar 200.");

            HttpResponseMessage setupResp = await client.PostAsJsonAsync("/api/auth/setup", new { password = "SenhaInicial#2026" });
            setupResp.EnsureSuccessStatusCode();
            string csrf = JsonDocument.Parse(await setupResp.Content.ReadAsStringAsync()).RootElement.GetProperty("csrfToken").GetString()!;

            using var acc1Req = new HttpRequestMessage(HttpMethod.Post, "/api/accounts")
            {
                Content = JsonContent.Create(new { name = "Conta Principal", accountType = "checking", balance = 5000m, color = "#0d9488" })
            };
            acc1Req.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage acc1Resp = await client.SendAsync(acc1Req);
            acc1Resp.EnsureSuccessStatusCode();
            string acc1Id = JsonDocument.Parse(await acc1Resp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;

            using var acc2Req = new HttpRequestMessage(HttpMethod.Post, "/api/accounts")
            {
                Content = JsonContent.Create(new { name = "Investimentos", accountType = "investment", balance = 1000m, color = "#2563eb" })
            };
            acc2Req.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage acc2Resp = await client.SendAsync(acc2Req);
            acc2Resp.EnsureSuccessStatusCode();
            string acc2Id = JsonDocument.Parse(await acc2Resp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;

            using var trReq = new HttpRequestMessage(HttpMethod.Post, "/api/accounts/transfer")
            {
                Content = JsonContent.Create(new { fromAccountId = acc1Id, toAccountId = acc2Id, amount = 750m })
            };
            trReq.Headers.Add("X-CSRF-Token", csrf);
            (await client.SendAsync(trReq)).EnsureSuccessStatusCode();

            using var recReq = new HttpRequestMessage(HttpMethod.Post, "/api/recurring")
            {
                Content = JsonContent.Create(new { description = "Internet Escritório", amount = 149.90m, type = "expense", categoryId = "cat_moradia", dueDay = 10, paymentMethod = "pix", tags = "#empresa, fixo" })
            };
            recReq.Headers.Add("X-CSRF-Token", csrf);
            (await client.SendAsync(recReq)).EnsureSuccessStatusCode();

            using var payAllReq = new HttpRequestMessage(HttpMethod.Post, "/api/recurring/pay-all")
            {
                Content = JsonContent.Create(new { month = "2026-12" })
            };
            payAllReq.Headers.Add("X-CSRF-Token", csrf);
            HttpResponseMessage payAllResp = await client.SendAsync(payAllReq);
            payAllResp.EnsureSuccessStatusCode();
            Assert(JsonDocument.Parse(await payAllResp.Content.ReadAsStringAsync()).RootElement.GetProperty("createdCount").GetInt32() == 1,
                "pay-all deve lançar 1 recorrência pendente.");

            OverviewResponseDto? ov = await client.GetFromJsonAsync<OverviewResponseDto>("/api/overview?month=2026-12", VaultCryptoService.JsonOptions);
            Assert(ov is not null && ov.NetWorth is not null, "Overview deve retornar NetWorth.");
            Assert(ov!.NetWorth!.AccountsBalance == 6000m && ov.NetWorth.NetWorth == 6000m, "Patrimônio líquido das duas contas deve somar R$ 6.000,00.");
            Assert(ov.Accounts!.First(a => a.Id == acc1Id).Balance == 4250m && ov.Accounts!.First(a => a.Id == acc2Id).Balance == 1750m,
                "Transferência entre contas deve ajustar saldos com precisão.");
            Assert(ov.RecurringBills!.Count == 1 && ov.RecurringBills[0].PaidInMonth, "Recorrência deve constar como paga em 2026-12.");
            Assert(ov.MonthTransactions.Count == 1 && ov.MonthTransactions[0].Tags == "empresa, fixo", "Tags devem ser normalizadas sem '#'.");

            string backupsDir = Path.Combine(tempDir, "backups");
            Assert(Directory.Exists(backupsDir) && Directory.GetFiles(backupsDir, "vault-*.enc").Length == 1,
                "Snapshot diário criptografado deve ser criado em backups/vault-YYYY-MM-DD.enc.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
