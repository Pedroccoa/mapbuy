using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

public sealed record RawImportedTransaction(
    string ExternalId,
    DateOnly Date,
    string Description,
    decimal SignedAmount,
    bool IsCreditCardOrigin,
    string? BillingMonthOverride = null,
    int InstallmentNumber = 1,
    int InstallmentTotal = 1,
    string? InstallmentGroupId = null
);

public static partial class BankStatementImporter
{
    private static readonly Dictionary<string, string> BrazilianBankCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["0341"] = "Itaú Unibanco",
        ["341"] = "Itaú Unibanco",
        ["0260"] = "Nubank",
        ["260"] = "Nubank",
        ["0077"] = "Banco Inter",
        ["077"] = "Banco Inter",
        ["77"] = "Banco Inter",
        ["0237"] = "Bradesco",
        ["237"] = "Bradesco",
        ["0033"] = "Santander",
        ["033"] = "Santander",
        ["0001"] = "Banco do Brasil",
        ["001"] = "Banco do Brasil",
        ["0104"] = "Caixa Econômica",
        ["104"] = "Caixa Econômica",
        ["0336"] = "C6 Bank",
        ["336"] = "C6 Bank",
        ["0208"] = "BTG Pactual",
        ["208"] = "BTG Pactual",
        ["0290"] = "PagBank",
        ["0380"] = "PicPay",
        ["0323"] = "Mercado Pago"
    };

    public static ImportPreviewResponseDto PreviewFile(byte[] fileBytes, string fileName, string sourceMode, VaultState state)
    {
        return PreviewFiles([(fileBytes, fileName)], sourceMode, state);
    }

    public static ImportPreviewResponseDto PreviewFiles(
        IReadOnlyList<(byte[] Bytes, string FileName)> files,
        string sourceMode,
        VaultState state)
    {
        if (files is null || files.Count == 0)
        {
            throw new ArgumentException("Selecione ao menos um arquivo OFX ou CSV.");
        }

        var allItems = new List<ImportPreviewItemDto>();
        var seenInBatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var formats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var banks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool anyCardSuggested = false;

        foreach ((byte[] fileBytes, string fileName) in files)
        {
            if (fileBytes.Length == 0) continue;

            string text = DecodeBytesSmart(fileBytes);
            string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
            bool looksLikeOfx = ext is ".ofx" or ".qfx"
                || text.Contains("<OFX", StringComparison.OrdinalIgnoreCase)
                || text.Contains("<STMTTRN>", StringComparison.OrdinalIgnoreCase);

            List<RawImportedTransaction> raw;
            string detectedFormat;
            string detectedBank;
            bool suggestedCard;

            if (looksLikeOfx)
            {
                CreditCardModel? refCard = state.Cards.Count == 1 ? state.Cards[0] : null;
                (raw, detectedBank, suggestedCard) = ParseOfx(text, refCard?.ClosingDay);
                detectedFormat = "OFX";
            }
            else
            {
                (raw, detectedBank, suggestedCard) = ParseCsv(text, fileName ?? "", sourceMode);
                detectedFormat = "CSV";
            }

            formats.Add(detectedFormat);
            banks.Add(detectedBank);
            if (suggestedCard) anyCardSuggested = true;

            string effectiveMode = sourceMode switch
            {
                "card" => "card",
                "account" => "account",
                _ => suggestedCard ? "card" : "account"
            };

            List<ImportPreviewItemDto> fileItems = BuildPreviewItems(raw, state, effectiveMode, detectedBank);
            foreach (ImportPreviewItemDto it in fileItems)
            {
                if (seenInBatch.Add(it.ExternalId))
                {
                    allItems.Add(it);
                }
            }
        }

        if (allItems.Count == 0)
        {
            throw new ArgumentException("Nenhum lançamento válido encontrado nos arquivos selecionados.");
        }

        string formatSummary = formats.Count == 1 ? formats.First() : string.Join(" / ", formats);
        string bankSummary = banks.Count == 1
            ? (files.Count > 1 ? $"{banks.First()} ({files.Count} arquivos)" : banks.First())
            : $"{string.Join(", ", banks.Take(2))}{(banks.Count > 2 ? "..." : "")}";

        bool effectiveCardMode = sourceMode == "card" || (sourceMode == "auto" && anyCardSuggested);
        int dupCount = allItems.Count(i => i.IsDuplicate);

        return new ImportPreviewResponseDto(
            formatSummary,
            bankSummary,
            effectiveCardMode,
            allItems.Count,
            allItems.Count - dupCount,
            dupCount,
            allItems);
    }

    public static List<ImportPreviewItemDto> BuildPreviewItems(
        List<RawImportedTransaction> rawItems,
        VaultState state,
        string effectiveMode,
        string? detectedBank = null)
    {
        var existingByExtId = new Dictionary<string, TransactionModel>(StringComparer.OrdinalIgnoreCase);
        var existingBySig = new Dictionary<string, TransactionModel>(StringComparer.Ordinal);
        foreach (TransactionModel t in state.Transactions)
        {
            if (!string.IsNullOrWhiteSpace(t.ExternalId) && !existingByExtId.ContainsKey(t.ExternalId!))
            {
                existingByExtId[t.ExternalId!] = t;
            }
            string tSig = BuildSignature(t.Date, t.BillingMonth, t.Type, t.Amount, t.Description);
            if (!existingBySig.ContainsKey(tSig))
            {
                existingBySig[tSig] = t;
            }
        }

        string fallbackExpenseCat = state.Categories.FirstOrDefault(c => c.Id == "cat_outros")?.Id
            ?? state.Categories.FirstOrDefault(c => c.Type == "expense")?.Id
            ?? "cat_outros";

        string fallbackIncomeCat = state.Categories.FirstOrDefault(c => c.Id == "cat_out_rec")?.Id
            ?? state.Categories.FirstOrDefault(c => c.Type == "income")?.Id
            ?? "cat_sal";

        var catById = state.Categories.ToDictionary(c => c.Id, StringComparer.Ordinal);
        var result = new List<ImportPreviewItemDto>(rawItems.Count);

        foreach (RawImportedTransaction raw in rawItems)
        {
            if (raw.SignedAmount == 0m) continue;

            // Em CSV de fatura de cartão (Nubank/Inter), positivo = compra (despesa) e negativo = estorno/pagamento
            bool isExpense;
            if (raw.IsCreditCardOrigin && effectiveMode == "card" && raw.ExternalId.StartsWith("csv_", StringComparison.Ordinal))
            {
                isExpense = raw.SignedAmount > 0m;
            }
            else
            {
                isExpense = raw.SignedAmount < 0m;
            }

            string type = isExpense ? "expense" : "income";
            decimal absAmount = FinanceEngine.RoundCents(Math.Abs(raw.SignedAmount));
            string dateIso = raw.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            bool hasExplicitBilling = !string.IsNullOrWhiteSpace(raw.BillingMonthOverride);
            string billingMonth;
            if (hasExplicitBilling)
            {
                billingMonth = raw.BillingMonthOverride!;
            }
            else if ((effectiveMode == "card" || raw.IsCreditCardOrigin) && isExpense && state.Cards.Count == 1)
            {
                billingMonth = FinanceEngine.GetFirstBillingMonth(raw.Date, state.Cards[0].ClosingDay);
            }
            else
            {
                billingMonth = dateIso[..7];
            }

            bool isBillPayment = (raw.IsCreditCardOrigin || effectiveMode == "card")
                && !isExpense
                && IsCreditCardBillPaymentDescription(raw.Description);

            bool isCardRefund = (raw.IsCreditCardOrigin || effectiveMode == "card")
                && !isExpense
                && !isBillPayment;

            (string catId, string nature, string? matchedRule) = CategorizeByRules(
                raw.Description, type, state.CategorizationRules, catById,
                isExpense ? fallbackExpenseCat : fallbackIncomeCat);

            string paymentMethod = effectiveMode == "card" || raw.IsCreditCardOrigin
                ? (isExpense ? "credito" : "pix")
                : "pix";

            string extId = string.IsNullOrWhiteSpace(raw.ExternalId)
                ? BuildDeterministicHash("imp", dateIso, absAmount, raw.Description)
                : raw.ExternalId;

            string sig = BuildSignature(dateIso, billingMonth, type, absAmount, raw.Description);
            TransactionModel? matchedExisting = existingByExtId.GetValueOrDefault(extId)
                ?? existingBySig.GetValueOrDefault(sig);
            bool canLinkCard = matchedExisting is not null
                && isExpense
                && effectiveMode == "card"
                && string.IsNullOrWhiteSpace(matchedExisting.CardId);
            bool isDup = matchedExisting is not null && !canLinkCard;

            result.Add(new ImportPreviewItemDto(
                extId,
                dateIso,
                billingMonth,
                raw.Description,
                absAmount,
                type,
                catId,
                nature,
                paymentMethod,
                isDup,
                isBillPayment,
                raw.InstallmentNumber,
                raw.InstallmentTotal,
                raw.InstallmentGroupId,
                matchedRule,
                hasExplicitBilling,
                detectedBank,
                isCardRefund));
        }

        return result;
    }

    public static (int ImportedCount, int SkippedCount) ConfirmImport(VaultState state, ImportConfirmRequest request)
    {
        if (request.Items is null || request.Items.Count == 0)
        {
            throw new ArgumentException("Nenhum lançamento selecionado para importação.");
        }

        var existingByExtId = new Dictionary<string, TransactionModel>(StringComparer.OrdinalIgnoreCase);
        var existingBySig = new Dictionary<string, TransactionModel>(StringComparer.Ordinal);
        foreach (TransactionModel t in state.Transactions)
        {
            if (!string.IsNullOrWhiteSpace(t.ExternalId) && !existingByExtId.ContainsKey(t.ExternalId!))
            {
                existingByExtId[t.ExternalId!] = t;
            }
            string tSig = BuildSignature(t.Date, t.BillingMonth, t.Type, t.Amount, t.Description);
            if (!existingBySig.ContainsKey(tSig))
            {
                existingBySig[tSig] = t;
            }
        }

        int imported = 0;
        int skipped = 0;

        foreach (ImportConfirmItemInput item in request.Items)
        {
            string desc = (item.Description ?? "").Trim();
            if (string.IsNullOrEmpty(desc) || item.Amount <= 0m)
            {
                skipped++;
                continue;
            }
            if (desc.Length > 120) desc = desc[..120];

            DateOnly parsedDate = FinanceEngine.ParseExactDate(item.Date);
            string dateIso = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string type = item.Type == "income" ? "income" : "expense";
            decimal amount = FinanceEngine.RoundCents(item.Amount);

            string extId = string.IsNullOrWhiteSpace(item.ExternalId)
                ? BuildDeterministicHash("imp", dateIso, amount, desc)
                : item.ExternalId.Trim();

            if (!state.Categories.Any(c => c.Id == item.CategoryId && c.Type == type))
            {
                throw new ArgumentException($"Categoria inválida para o item '{desc}'.");
            }

            string nature = item.Nature == "fixa" ? "fixa" : "variavel";
            string payment = type == "income"
                ? (item.PaymentMethod is "pix" or "debito" or "dinheiro" ? item.PaymentMethod : "pix")
                : (item.PaymentMethod is "pix" or "debito" or "dinheiro" or "credito" ? item.PaymentMethod : "pix");

            string? cardId = null;
            bool hasExplicitBilling = !string.IsNullOrWhiteSpace(item.BillingMonth)
                && FinanceEngine.TryParseMonthKey(item.BillingMonth.Trim(), out _, out _);

            string billingMonth = hasExplicitBilling
                ? item.BillingMonth!.Trim()
                : $"{parsedDate.Year:D4}-{parsedDate.Month:D2}";

            if (type == "expense" && payment == "credito")
            {
                CreditCardModel? card = !string.IsNullOrWhiteSpace(item.CardId)
                    ? state.Cards.FirstOrDefault(c => c.Id == item.CardId)
                    : null;

                if (card is not null)
                {
                    cardId = card.Id;
                    if (!hasExplicitBilling)
                    {
                        billingMonth = FinanceEngine.GetFirstBillingMonth(parsedDate, card.ClosingDay);
                    }
                }
                else
                {
                    payment = "debito";
                }
            }

            string sig = BuildSignature(dateIso, billingMonth, type, amount, desc);
            TransactionModel? matchedExisting = existingByExtId.GetValueOrDefault(extId)
                ?? existingBySig.GetValueOrDefault(sig);
            if (matchedExisting is not null)
            {
                if (type == "expense" && payment == "credito" && cardId is not null && string.IsNullOrWhiteSpace(matchedExisting.CardId))
                {
                    matchedExisting.PaymentMethod = "credito";
                    matchedExisting.CardId = cardId;
                    matchedExisting.BillingMonth = billingMonth;
                    if (!string.IsNullOrWhiteSpace(item.CategoryId))
                    {
                        matchedExisting.CategoryId = item.CategoryId;
                    }
                    imported++;
                }
                else
                {
                    skipped++;
                }
                continue;
            }

            int instTotal = Math.Clamp(item.InstallmentTotal, 1, 48);
            int instNum = Math.Clamp(item.InstallmentNumber, 1, instTotal);

            var newTx = new TransactionModel
            {
                Id = FinanceEngine.GenerateId("tx"),
                Type = type,
                Description = desc,
                Amount = amount,
                Date = dateIso,
                BillingMonth = billingMonth,
                CategoryId = item.CategoryId,
                Nature = nature,
                PaymentMethod = payment,
                CardId = cardId,
                InstallmentGroupId = instTotal > 1 ? item.InstallmentGroupId : null,
                InstallmentNumber = instNum,
                InstallmentTotal = instTotal,
                Notes = "Importado de extrato bancário",
                ExternalId = extId
            };
            state.Transactions.Add(newTx);

            existingByExtId.TryAdd(extId, newTx);
            existingBySig.TryAdd(sig, newTx);
            imported++;
        }

        return (imported, skipped);
    }

    private static (List<RawImportedTransaction> Items, string Bank, bool IsCard) ParseOfx(string text, int? closingDayHint = null)
    {
        bool isCard = text.Contains("<CREDITCARDMSGSRSV1", StringComparison.OrdinalIgnoreCase)
            || text.Contains("<CCSTMTRS", StringComparison.OrdinalIgnoreCase);

        string org = ExtractOfxTag(text, "ORG");
        string bankId = ExtractOfxTag(text, "BANKID");
        string fid = ExtractOfxTag(text, "FID");
        string bankCode = !string.IsNullOrWhiteSpace(bankId) ? bankId.Trim() : fid.Trim();

        string bankName = !string.IsNullOrWhiteSpace(bankCode) && BrazilianBankCodes.TryGetValue(bankCode, out string? known)
            ? known
            : (!string.IsNullOrWhiteSpace(org) ? org.Trim() : "Banco (OFX)");

        // Para faturas de cartão, <DTEND> / <DTASOF> define o mês real da fatura (ex: 20261205 -> 2026-12)
        string? statementMonth = null;
        if (isCard)
        {
            string dtEndRaw = ExtractOfxTag(text, "DTEND");
            string dtAsOfRaw = ExtractOfxTag(text, "DTASOF");
            if (TryParseOfxDate(dtEndRaw, out DateOnly dtEnd))
            {
                statementMonth = closingDayHint.HasValue
                    ? FinanceEngine.GetFirstBillingMonth(dtEnd, closingDayHint.Value)
                    : $"{dtEnd.Year:D4}-{dtEnd.Month:D2}";
            }
            else if (TryParseOfxDate(dtAsOfRaw, out DateOnly dtAsOf))
            {
                statementMonth = closingDayHint.HasValue
                    ? FinanceEngine.GetFirstBillingMonth(dtAsOf, closingDayHint.Value)
                    : $"{dtAsOf.Year:D4}-{dtAsOf.Month:D2}";
            }
        }

        MatchCollection matches = OfxTransactionBlockRegex().Matches(text);
        var items = new List<RawImportedTransaction>(matches.Count);

        foreach (Match m in matches)
        {
            string block = m.Groups[1].Value;
            string dtRaw = ExtractOfxTag(block, "DTPOSTED");
            string amtRaw = ExtractOfxTag(block, "TRNAMT");
            string fitId = ExtractOfxTag(block, "FITID");
            string name = ExtractOfxTag(block, "NAME");
            string memo = ExtractOfxTag(block, "MEMO");

            if (!TryParseOfxDate(dtRaw, out DateOnly date)) continue;
            if (!TryParseDecimalFlexible(amtRaw, out decimal amount) || amount == 0m) continue;

            string desc = CombineDescription(name, memo);
            (int instNum, int instTotal) = ExtractInstallmentInfo(desc);

            string billingMonth = statementMonth ?? $"{date.Year:D4}-{date.Month:D2}";
            string cleanFitId = fitId.Trim();
            string extId;
            string? instGroupId = null;

            if (!string.IsNullOrWhiteSpace(cleanFitId))
            {
                // Nubank reutiliza o mesmo FITID em parcelas mensais; compor por fatura + parcela evita falso duplicado entre meses
                extId = (isCard || instTotal > 1)
                    ? $"ofx_{cleanFitId}_{billingMonth}_{instNum}of{instTotal}"
                    : $"ofx_{cleanFitId}";
                if (instTotal > 1)
                {
                    instGroupId = $"ofx_grp_{cleanFitId}";
                }
            }
            else
            {
                extId = BuildDeterministicHash("ofx", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + billingMonth, Math.Abs(amount), desc);
            }

            items.Add(new RawImportedTransaction(
                extId,
                date,
                desc,
                amount,
                isCard,
                statementMonth,
                instNum,
                instTotal,
                instGroupId));
        }

        if (items.Count == 0)
        {
            throw new ArgumentException("Nenhuma transação válida (<STMTTRN>) encontrada no arquivo OFX.");
        }

        return (items, bankName, isCard);
    }

    private static (List<RawImportedTransaction> Items, string Bank, bool IsCard) ParseCsv(string text, string fileName, string sourceMode)
    {
        string[] lines = text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (lines.Length < 2)
        {
            throw new ArgumentException("O arquivo CSV deve conter cabeçalho e ao menos uma linha de lançamento.");
        }

        char sep = lines[0].Count(c => c == ';') >= lines[0].Count(c => c == ',') ? ';' : ',';
        List<string> headers = SplitCsvLine(lines[0], sep).Select(NormalizeForMatch).ToList();

        int idxDate = FindColumnIndex(headers, "data", "date", "dt", "data lancamento", "data da compra");
        int idxDesc = FindColumnIndex(headers, "descricao", "title", "historico", "estabelecimento", "lancamento", "memo", "description", "nome");
        int idxAmount = FindColumnIndex(headers, "valor", "amount", "quantia", "valor (r$)", "valor r$");
        int idxCredit = FindColumnIndex(headers, "credito", "entrada", "receita");
        int idxDebit = FindColumnIndex(headers, "debito", "saida", "despesa");

        if (idxDate < 0 || idxDesc < 0 || (idxAmount < 0 && idxCredit < 0 && idxDebit < 0))
        {
            throw new ArgumentException("Cabeçalho CSV não reconhecido. Esperado: colunas de Data, Descrição e Valor.");
        }

        bool looksLikeCard = sourceMode == "card"
            || headers.Contains("title")
            || fileName.Contains("fatura", StringComparison.OrdinalIgnoreCase)
            || fileName.Contains("cartao", StringComparison.OrdinalIgnoreCase);

        string bank = DetectBankFromFileName(fileName);
        var items = new List<RawImportedTransaction>(lines.Length - 1);

        for (int i = 1; i < lines.Length; i++)
        {
            List<string> cols = SplitCsvLine(lines[i], sep);
            if (cols.Count <= Math.Max(idxDate, idxDesc)) continue;

            if (!TryParseCsvDate(cols[idxDate], out DateOnly date)) continue;
            string desc = CleanWhitespace(cols[idxDesc]);
            if (string.IsNullOrEmpty(desc)) continue;

            decimal signedAmount = 0m;
            if (idxAmount >= 0 && idxAmount < cols.Count && TryParseDecimalFlexible(cols[idxAmount], out decimal amt))
            {
                signedAmount = amt;
            }
            else
            {
                decimal cr = (idxCredit >= 0 && idxCredit < cols.Count && TryParseDecimalFlexible(cols[idxCredit], out decimal cVal)) ? Math.Abs(cVal) : 0m;
                decimal db = (idxDebit >= 0 && idxDebit < cols.Count && TryParseDecimalFlexible(cols[idxDebit], out decimal dVal)) ? Math.Abs(dVal) : 0m;
                signedAmount = cr > 0m ? cr : (db > 0m ? -db : 0m);
            }

            if (signedAmount == 0m) continue;

            (int instNum, int instTotal) = ExtractInstallmentInfo(desc);
            string extId = BuildDeterministicHash(
                "csv",
                date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Math.Abs(signedAmount),
                desc + "|" + i);

            items.Add(new RawImportedTransaction(extId, date, desc, signedAmount, looksLikeCard, null, instNum, instTotal, null));
        }

        if (items.Count == 0)
        {
            throw new ArgumentException("Nenhum lançamento válido foi encontrado nas linhas do CSV.");
        }

        return (items, bank, looksLikeCard);
    }

    private static (int Number, int Total) ExtractInstallmentInfo(string description)
    {
        Match m1 = ParcelaKeywordRegex().Match(description);
        if (m1.Success &&
            int.TryParse(m1.Groups[1].Value, out int n1) &&
            int.TryParse(m1.Groups[2].Value, out int t1) &&
            n1 >= 1 && t1 >= n1 && t1 <= 48)
        {
            return (n1, t1);
        }

        Match m2 = TrailingSlashInstallmentRegex().Match(description);
        if (m2.Success &&
            int.TryParse(m2.Groups[1].Value, out int n2) &&
            int.TryParse(m2.Groups[2].Value, out int t2) &&
            n2 >= 1 && t2 >= n2 && t2 <= 48)
        {
            return (n2, t2);
        }

        return (1, 1);
    }

    private static bool IsCreditCardBillPaymentDescription(string description)
    {
        string norm = NormalizeForMatch(description);
        return norm.Contains("pagamento recebido", StringComparison.Ordinal)
            || norm.Contains("pagamento de fatura", StringComparison.Ordinal)
            || norm.Contains("pgto fatura", StringComparison.Ordinal);
    }

    private static (string CategoryId, string Nature, string? MatchedRule) CategorizeByRules(
        string description,
        string type,
        List<CategorizationRuleModel> rules,
        Dictionary<string, CategoryModel> catById,
        string fallbackCategoryId)
    {
        string normDesc = NormalizeForMatch(description);
        foreach (CategorizationRuleModel rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Keyword)) continue;
            if (!catById.TryGetValue(rule.CategoryId, out CategoryModel? cat) || cat.Type != type) continue;

            string normKw = NormalizeForMatch(rule.Keyword);
            if (!string.IsNullOrEmpty(normKw) && normDesc.Contains(normKw, StringComparison.Ordinal))
            {
                return (cat.Id, rule.Nature == "fixa" ? "fixa" : "variavel", rule.Keyword);
            }
        }

        return (fallbackCategoryId, "variavel", null);
    }

    private static string DecodeBytesSmart(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        // Nubank declara CHARSET:1252 no cabeçalho OFX mesmo gravando UTF-8; valida UTF-8 estrito primeiro
        try
        {
            var strictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            return strictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static string ExtractOfxTag(string block, string tag)
    {
        var match = Regex.Match(
            block,
            $"<{tag}>([^<\\r\\n]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success ? WebUtilityDecode(match.Groups[1].Value.Trim()) : "";
    }

    private static string WebUtilityDecode(string s) => System.Net.WebUtility.HtmlDecode(s);

    private static string CombineDescription(string name, string memo)
    {
        string n = CleanWhitespace(name);
        string m = CleanWhitespace(memo);
        if (string.IsNullOrEmpty(n)) return string.IsNullOrEmpty(m) ? "Lançamento bancário" : m;
        if (string.IsNullOrEmpty(m) || string.Equals(n, m, StringComparison.OrdinalIgnoreCase)) return n;
        if (m.Contains(n, StringComparison.OrdinalIgnoreCase)) return m;
        if (n.Contains(m, StringComparison.OrdinalIgnoreCase)) return n;
        return $"{n} — {m}";
    }

    private static bool TryParseOfxDate(string raw, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(raw) || raw.Length < 8) return false;
        string ymd = raw[..8];
        return DateOnly.TryParseExact(ymd, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool TryParseCsvDate(string raw, out DateOnly date)
    {
        date = default;
        string s = (raw ?? "").Trim();
        if (s.Length > 10 && s[10] is 'T' or ' ') s = s[..10];
        string[] formats = ["dd/MM/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "d/M/yyyy"];
        return DateOnly.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
    }

    private static bool TryParseDecimalFlexible(string raw, out decimal value)
    {
        value = 0m;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string s = raw.Trim()
            .Replace("R$", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "", StringComparison.Ordinal);

        if (s.Contains(',') && s.Contains('.'))
        {
            if (s.LastIndexOf(',') > s.LastIndexOf('.'))
            {
                s = s.Replace(".", "", StringComparison.Ordinal).Replace(',', '.');
            }
            else
            {
                s = s.Replace(",", "", StringComparison.Ordinal);
            }
        }
        else if (s.Contains(','))
        {
            s = s.Replace(',', '.');
        }

        return decimal.TryParse(s, NumberStyles.Number | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    private static List<string> SplitCsvLine(string line, char sep)
    {
        var cols = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    sb.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == sep && !inQuotes)
            {
                cols.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else
            {
                sb.Append(c);
            }
        }
        cols.Add(sb.ToString().Trim());
        return cols;
    }

    private static int FindColumnIndex(List<string> normalizedHeaders, params string[] candidates)
    {
        foreach (string cand in candidates)
        {
            int idx = normalizedHeaders.FindIndex(h => h == cand || h.Contains(cand, StringComparison.Ordinal));
            if (idx >= 0) return idx;
        }
        return -1;
    }

    private static string DetectBankFromFileName(string fileName)
    {
        string n = NormalizeForMatch(fileName);
        if (n.Contains("nubank", StringComparison.Ordinal)) return "Nubank (CSV)";
        if (n.Contains("itau", StringComparison.Ordinal)) return "Itaú (CSV)";
        if (n.Contains("inter", StringComparison.Ordinal)) return "Banco Inter (CSV)";
        if (n.Contains("bradesco", StringComparison.Ordinal)) return "Bradesco (CSV)";
        if (n.Contains("santander", StringComparison.Ordinal)) return "Santander (CSV)";
        if (n.Contains("c6", StringComparison.Ordinal)) return "C6 Bank (CSV)";
        if (n.Contains("bb", StringComparison.Ordinal) || n.Contains("brasil", StringComparison.Ordinal)) return "Banco do Brasil (CSV)";
        return "Arquivo CSV";
    }

    private static string CleanWhitespace(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        return MultiSpaceRegex().Replace(s.Trim(), " ");
    }

    private static string NormalizeForMatch(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return "";
        string decomposed = input.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    private static string BuildSignature(string dateIso, string billingMonth, string type, decimal amount, string desc)
    {
        return $"{dateIso}|{billingMonth}|{type}|{FinanceEngine.RoundCents(amount).ToString("F2", CultureInfo.InvariantCulture)}|{NormalizeForMatch(CleanWhitespace(desc))}";
    }

    private static string BuildDeterministicHash(string prefix, string dateIso, decimal absAmount, string desc)
    {
        string raw = $"{dateIso}|{absAmount.ToString("F2", CultureInfo.InvariantCulture)}|{NormalizeForMatch(desc)}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return $"{prefix}_{Convert.ToHexString(hash)[..16].ToLowerInvariant()}";
    }

    [GeneratedRegex("<STMTTRN>([\\s\\S]*?)</STMTTRN>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OfxTransactionBlockRegex();

    [GeneratedRegex("\\bParcela\\s+(\\d{1,2})\\s*/\\s*(\\d{1,2})\\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ParcelaKeywordRegex();

    [GeneratedRegex("-\\s*(\\d{1,2})\\s*/\\s*(\\d{1,2})\\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex TrailingSlashInstallmentRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex MultiSpaceRegex();
}
