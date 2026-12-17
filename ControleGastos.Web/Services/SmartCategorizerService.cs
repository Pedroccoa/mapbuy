using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

/// <summary>
/// Motor local de aprendizado estatístico (Naive Bayes multinomial) sem dependências externas,
/// treinado diretamente sobre o histórico do cofre, além de detector de assinaturas/recorrências.
/// </summary>
public static partial class SmartCategorizerService
{
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "de", "da", "do", "das", "dos", "em", "no", "na", "nos", "nas",
        "com", "sem", "por", "para", "pix", "pag", "compra", "pagamento",
        "parcela", "debito", "credito", "transf", "transferencia", "ltda",
        "me", "sa", "eireli", "br", "brasil", "the", "and"
    };

    public static CategorySuggestionDto Suggest(VaultState state, string description, string type = "expense")
    {
        string txType = type == "income" ? "income" : "expense";
        string raw = (description ?? "").Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return new CategorySuggestionDto(null, null, null, 0, "none");
        }

        // 1. Regras explícitas do usuário têm prioridade máxima
        string normRaw = NormalizeText(raw);
        foreach (CategorizationRuleModel rule in state.CategorizationRules)
        {
            string kw = NormalizeText(rule.Keyword);
            if (string.IsNullOrEmpty(kw)) continue;
            if (normRaw.Contains(kw, StringComparison.Ordinal))
            {
                CategoryModel? cat = state.Categories.FirstOrDefault(c => c.Id == rule.CategoryId && c.Type == txType);
                if (cat is not null)
                {
                    return new CategorySuggestionDto(cat.Id, cat.Name, rule.Nature == "fixa" ? "fixa" : "variavel", 0.98, "rule");
                }
            }
        }

        // 2. Naive Bayes multinomial treinado nos lançamentos históricos do cofre
        List<string> queryTokens = Tokenize(raw);
        if (queryTokens.Count == 0)
        {
            return new CategorySuggestionDto(null, null, null, 0, "none");
        }

        var validCats = state.Categories
            .Where(c => c.Type == txType)
            .ToDictionary(c => c.Id, StringComparer.Ordinal);
        if (validCats.Count == 0)
        {
            return new CategorySuggestionDto(null, null, null, 0, "none");
        }

        var docCountByCat = new Dictionary<string, int>(StringComparer.Ordinal);
        var tokenCountsByCat = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
        var totalTokensByCat = new Dictionary<string, int>(StringComparer.Ordinal);
        var fixedVotesByCat = new Dictionary<string, (int Fixa, int Variavel)>(StringComparer.Ordinal);
        var vocabulary = new HashSet<string>(StringComparer.Ordinal);
        int totalDocs = 0;

        foreach (TransactionModel tx in state.Transactions)
        {
            if (tx.Type != txType || !validCats.ContainsKey(tx.CategoryId)) continue;
            List<string> tokens = Tokenize(tx.Description);
            if (tokens.Count == 0) continue;

            totalDocs++;
            docCountByCat[tx.CategoryId] = docCountByCat.GetValueOrDefault(tx.CategoryId) + 1;

            if (!tokenCountsByCat.TryGetValue(tx.CategoryId, out Dictionary<string, int>? map))
            {
                map = new Dictionary<string, int>(StringComparer.Ordinal);
                tokenCountsByCat[tx.CategoryId] = map;
            }
            foreach (string tok in tokens)
            {
                map[tok] = map.GetValueOrDefault(tok) + 1;
                vocabulary.Add(tok);
            }
            totalTokensByCat[tx.CategoryId] = totalTokensByCat.GetValueOrDefault(tx.CategoryId) + tokens.Count;

            (int f, int v) = fixedVotesByCat.GetValueOrDefault(tx.CategoryId);
            fixedVotesByCat[tx.CategoryId] = tx.Nature == "fixa" ? (f + 1, v) : (f, v + 1);
        }

        if (totalDocs < 3 || vocabulary.Count == 0)
        {
            return new CategorySuggestionDto(null, null, null, 0, "none");
        }

        // Verifica se ao menos 1 token existe no vocabulário aprendido
        int matchedQueryTokens = queryTokens.Count(t => vocabulary.Contains(t));
        if (matchedQueryTokens == 0)
        {
            return new CategorySuggestionDto(null, null, null, 0, "none");
        }

        int vocabSize = vocabulary.Count;
        var logScores = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach ((string catId, int docCount) in docCountByCat)
        {
            double logProb = Math.Log((double)docCount / totalDocs);
            Dictionary<string, int> catTokens = tokenCountsByCat[catId];
            double denom = totalTokensByCat[catId] + vocabSize; // Laplace smoothing (alpha = 1)
            foreach (string tok in queryTokens)
            {
                int count = catTokens.GetValueOrDefault(tok);
                logProb += Math.Log((count + 1.0) / denom);
            }
            logScores[catId] = logProb;
        }

        double maxLog = logScores.Values.Max();
        double sumExp = 0;
        string bestCatId = "";
        double bestExp = -1;
        foreach ((string catId, double lp) in logScores)
        {
            double e = Math.Exp(lp - maxLog);
            sumExp += e;
            if (e > bestExp)
            {
                bestExp = e;
                bestCatId = catId;
            }
        }

        double confidence = sumExp > 0 ? bestExp / sumExp : 0;
        if (string.IsNullOrEmpty(bestCatId) || confidence < 0.45)
        {
            return new CategorySuggestionDto(null, null, null, Math.Round(confidence, 2), "none");
        }

        CategoryModel winner = validCats[bestCatId];
        (int fw, int vw) = fixedVotesByCat.GetValueOrDefault(bestCatId);
        string nature = fw > vw ? "fixa" : "variavel";
        return new CategorySuggestionDto(winner.Id, winner.Name, nature, Math.Round(confidence, 2), "ml-local");
    }

    public static SubscriptionsOverviewDto DetectRecurringExpenses(VaultState state, string referenceMonthKey)
    {
        string refMonth = FinanceEngine.NormalizeMonthKey(referenceMonthKey);
        string cutoffMonth = FinanceEngine.AddMonths(refMonth, -5); // últimos 6 meses até refMonth

        var catMap = state.Categories.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);

        // Ignora compras parceladas (não são assinaturas/recorrências contínuas) e receitas
        var candidates = state.Transactions
            .Where(t => t.Type == "expense"
                && t.InstallmentTotal <= 1
                && t.Amount > 0m
                && string.Compare(t.BillingMonth, cutoffMonth, StringComparison.Ordinal) >= 0
                && string.Compare(t.BillingMonth, refMonth, StringComparison.Ordinal) <= 0)
            .GroupBy(t => BuildRecurringKey(t.Description), StringComparer.Ordinal)
            .Where(g => !string.IsNullOrEmpty(g.Key));

        var items = new List<RecurringExpenseDto>();
        foreach (var grp in candidates)
        {
            var distinctMonths = grp.Select(t => t.BillingMonth).Distinct(StringComparer.Ordinal).OrderBy(m => m, StringComparer.Ordinal).ToList();
            bool anyFixed = grp.Any(t => t.Nature == "fixa");
            TransactionModel latest = grp.OrderByDescending(t => t.BillingMonth, StringComparer.Ordinal)
                .ThenByDescending(t => t.Date, StringComparer.Ordinal)
                .First();

            // Considera recorrente se apareceu em 2+ meses distintos OU está marcada como fixa no mês atual/anterior
            bool recentFixed = anyFixed && string.Compare(latest.BillingMonth, FinanceEngine.AddMonths(refMonth, -1), StringComparison.Ordinal) >= 0;
            if (distinctMonths.Count < 2 && !recentFixed) continue;

            decimal avg = FinanceEngine.RoundCents(grp.Average(t => t.Amount));
            string catName = catMap.GetValueOrDefault(latest.CategoryId, "Outros");

            items.Add(new RecurringExpenseDto(
                grp.Key,
                latest.Description.Trim(),
                latest.CategoryId,
                catName,
                avg,
                FinanceEngine.RoundCents(latest.Amount),
                distinctMonths.Count,
                latest.BillingMonth,
                latest.PaymentMethod,
                anyFixed));
        }

        items = items
            .OrderByDescending(i => i.LastAmount)
            .ThenBy(i => i.Description, StringComparer.OrdinalIgnoreCase)
            .ToList();

        decimal monthlyTotal = FinanceEngine.RoundCents(items.Sum(i => i.AverageAmount));
        return new SubscriptionsOverviewDto(
            items.Count,
            monthlyTotal,
            FinanceEngine.RoundCents(monthlyTotal * 12m),
            items);
    }

    public static List<string> Tokenize(string text)
    {
        string norm = NormalizeText(text);
        var result = new List<string>();
        foreach (Match m in WordRegex().Matches(norm))
        {
            string tok = m.Value;
            if (tok.Length >= 2 && !StopWords.Contains(tok) && !tok.All(char.IsDigit))
            {
                result.Add(tok);
            }
        }
        return result;
    }

    private static string BuildRecurringKey(string description)
    {
        List<string> tokens = Tokenize(description);
        if (tokens.Count == 0) return "";
        return string.Join(' ', tokens.Take(3));
    }

    private static string NormalizeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string formD = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (char c in formD)
        {
            UnicodeCategory cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat != UnicodeCategory.NonSpacingMark)
            {
                sb.Append(c);
            }
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    [GeneratedRegex(@"[a-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex WordRegex();
}
