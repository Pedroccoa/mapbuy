using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

public static partial class FinancialAdvisorBotService
{
    public static BotReplyDto BuildCheckIn(VaultState state, string monthKey)
    {
        string mKey = FinanceEngine.NormalizeMonthKey(monthKey);
        MonthlySummaryDto summary = FinanceEngine.GetMonthlySummary(state, mKey);
        FinancialHealthDto health = FinanceEngine.GetFinancialHealthAndInsights(state, mKey);
        SavingsPlanDto plan = FinanceEngine.GetSavingsPlan(state, mKey);
        LoansOverviewDto loans = FinanceEngine.GetLoansOverview(state, mKey);
        EmergencyFundSummaryDto ef = FinanceEngine.GetEmergencyFundSummary(state, mKey);
        List<MissingInstallmentProposalDto> missing = FinanceEngine.DetectMissingInstallments(state);

        var highlights = new List<string>
        {
            $"Índice de Saúde: {health.Score}/100 ({health.Classification}) em {FinanceEngine.FormatMonthLabel(mKey, true)}",
            $"Faturas/Despesas no mês: {FinanceEngine.FormatCurrency(summary.TotalExpense)}"
        };

        if (plan.EffectiveMonthlyIncome > 0m)
        {
            highlights.Add($"Meta de economia ({plan.TargetSavingsRatePct}%): {FinanceEngine.FormatCurrency(plan.RecommendedMonthlySavings)}/mês");
        }
        if (loans.ActiveCount > 0)
        {
            string consigNote = loans.PayrollMonthlyBurden > 0m
                ? $" (inclui {FinanceEngine.FormatCurrency(loans.PayrollMonthlyBurden)} descontados direto no salário)"
                : "";
            highlights.Add($"Empréstimos ativos: {loans.ActiveCount} ({FinanceEngine.FormatCurrency(loans.TotalMonthlyBurden)}/mês • Saldo {FinanceEngine.FormatCurrency(loans.TotalRemainingDebt)})");
            if (loans.PayrollMonthlyBurden > 0m)
            {
                highlights.Add($"Consignado em folha: -{FinanceEngine.FormatCurrency(loans.PayrollMonthlyBurden)}/mês");
            }
            _ = consigNote;
        }
        if (missing.Count > 0)
        {
            highlights.Add($"Parcelas faltantes detectadas: {missing.Sum(m => m.MissingNumbers.Count)} para projetar");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"Olá! Aqui está o acompanhamento do seu desempenho em {FinanceEngine.FormatMonthLabel(mKey, false)}:");
        sb.AppendLine();

        if (plan.EffectiveMonthlyIncome <= 0m && loans.PayrollMonthlyBurden <= 0m)
        {
            sb.AppendLine("1. Primeiro passo: informe seu salário líquido mensal no Planejador ao lado para que eu calcule exatamente quanto você deve guardar por mês e projete seu saldo nos próximos 12 meses.");
        }
        else
        {
            if (loans.PayrollMonthlyBurden > 0m)
            {
                sb.AppendLine($"• Empréstimo consignado ativo: -{FinanceEngine.FormatCurrency(loans.PayrollMonthlyBurden)}/mês descontado diretamente da sua receita/salário (salário líquido disponível: {FinanceEngine.FormatCurrency(plan.EffectiveMonthlyIncome)}).");
            }
            if (plan.EffectiveMonthlyIncome > 0m)
            {
                decimal pctCommitted = FinanceEngine.RoundCents(plan.CurrentMonthCommitted / plan.EffectiveMonthlyIncome * 100m);
                sb.AppendLine($"• Sobre sua receita líquida de {FinanceEngine.FormatCurrency(plan.EffectiveMonthlyIncome)}, sua meta ideal de economia é {FinanceEngine.FormatCurrency(plan.RecommendedMonthlySavings)}/mês ({plan.TargetSavingsRatePct}%).");
                sb.AppendLine($"• Compromissos extras (cartão + outros empréstimos + fixas) somam {FinanceEngine.FormatCurrency(plan.CurrentMonthCommitted)} ({pctCommitted:N1}% da receita líquida).");
                if (plan.Projection12Months.Count > 0)
                {
                    decimal surplus = plan.Projection12Months[0].ProjectedSurplus;
                    sb.AppendLine(surplus >= plan.RecommendedMonthlySavings
                        ? $"• Ótimo sinal: sobra estimada de {FinanceEngine.FormatCurrency(surplus)}, suficiente para bater sua meta neste mês."
                        : $"• Ponto de atenção: faltam {FinanceEngine.FormatCurrency(plan.RecommendedMonthlySavings - surplus)} na sobra deste mês para atingir os {plan.TargetSavingsRatePct}%.");
                }
            }
        }

        if (ef.TargetAmount > 0m)
        {
            sb.AppendLine($"• Reserva de emergência: {FinanceEngine.FormatCurrency(ef.CurrentAmount)} de {FinanceEngine.FormatCurrency(ef.TargetAmount)} ({ef.MonthsCovered:N1} de {ef.TargetMonths} meses).");
        }

        if (missing.Count > 0)
        {
            sb.AppendLine($"• Atenção: existem {missing.Sum(m => m.MissingNumbers.Count)} parcela(s) futura(s) intermediária(s) ainda não lançada(s) no cartão. Use \"Projetar Parcelas Faltantes\" na aba Cartões para não ter surpresa no fluxo de caixa.");
        }

        return new BotReplyDto(
            sb.ToString().Trim(),
            highlights,
            [
                "Quanto preciso guardar do meu salário?",
                "Como melhorar meu desempenho financeiro?",
                "Quando minha fatura do cartão alivia?",
                "Simule guardar R$ 500 por mês"
            ],
            DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
    }

    public static BotReplyDto AnswerQuestion(VaultState state, string monthKey, string question)
    {
        string mKey = FinanceEngine.NormalizeMonthKey(monthKey);
        string rawQ = (question ?? "").Trim();
        if (string.IsNullOrEmpty(rawQ))
        {
            return BuildCheckIn(state, mKey);
        }

        string norm = Normalize(rawQ);
        SavingsPlanDto plan = FinanceEngine.GetSavingsPlan(state, mKey);
        MonthlySummaryDto summary = FinanceEngine.GetMonthlySummary(state, mKey);
        LoansOverviewDto loans = FinanceEngine.GetLoansOverview(state, mKey);
        EmergencyFundSummaryDto ef = FinanceEngine.GetEmergencyFundSummary(state, mKey);
        FinancialHealthDto health = FinanceEngine.GetFinancialHealthAndInsights(state, mKey);
        List<AllCardsMonthProjectionDto> cardProj = FinanceEngine.GetAllCardsFutureProjection(state, mKey, 12);

        decimal? extractedMoney = TryExtractMoneyValue(rawQ);

        // 1. Simulação com valor extra informado pelo usuário
        if ((norm.Contains("simule") || norm.Contains("simular") || norm.Contains("e se") || norm.Contains("extra")) && extractedMoney is > 0m)
        {
            decimal val = FinanceEngine.RoundCents(extractedMoney.Value);
            decimal yearly = FinanceEngine.RoundCents(val * 12m);
            int? monthsEf = ef.Remaining > 0m ? (int)Math.Ceiling(ef.Remaining / val) : 0;

            var sb = new StringBuilder();
            sb.AppendLine($"Simulação mantendo {FinanceEngine.FormatCurrency(val)}/mês:");
            sb.AppendLine($"• Em 12 meses você acumula {FinanceEngine.FormatCurrency(yearly)} (sem contar rendimentos).");
            if (ef.Remaining > 0m)
            {
                sb.AppendLine($"• Para completar sua Reserva de Emergência (faltam {FinanceEngine.FormatCurrency(ef.Remaining)}), você levaria cerca de {monthsEf} mês(es).");
            }
            if (loans.ActiveCount > 0)
            {
                LoanSummaryDto firstLoan = loans.Items.Where(i => !i.Completed).OrderByDescending(i => i.Loan.MonthlyInterestRatePct).ThenBy(i => i.RemainingTotal).First();
                int monthsSaved = firstLoan.Loan.MonthlyInstallment > 0m ? (int)Math.Floor(yearly / firstLoan.Loan.MonthlyInstallment) : 0;
                sb.AppendLine($"• Aplicando esse valor na amortização de \"{firstLoan.Loan.Name}\", você reduziria até ~{monthsSaved} parcela(s) em um ano.");
            }

            return new BotReplyDto(
                sb.ToString().Trim(),
                [$"Aporte simulado: {FinanceEngine.FormatCurrency(val)}/mês", $"Em 12 meses: {FinanceEngine.FormatCurrency(yearly)}"],
                ["Quanto preciso guardar do meu salário?", "Como melhorar meu desempenho financeiro?", "Quais empréstimos devo priorizar?"],
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        // 2. Salário / Quanto guardar
        if (norm.Contains("salario") || norm.Contains("guardar") || norm.Contains("poupar") || norm.Contains("economizar"))
        {
            if (plan.EffectiveMonthlyIncome <= 0m)
            {
                return new BotReplyDto(
                    "Ainda não encontrei seu salário mensal no cofre. Preencha o campo \"Salário Mensal Líquido\" no Planejador acima e clique em Salvar para eu calcular exatamente quanto você deve separar por mês (regra 50/30/20).",
                    ["Salário ainda não informado"],
                    ["Como melhorar meu desempenho financeiro?", "Simule guardar R$ 600 por mês"],
                    DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            }

            decimal essIdeal = FinanceEngine.RoundCents(plan.EffectiveMonthlyIncome * state.BudgetRule.Essenciais / 100m);
            decimal estIdeal = FinanceEngine.RoundCents(plan.EffectiveMonthlyIncome * state.BudgetRule.EstiloVida / 100m);
            decimal firstSurplus = plan.Projection12Months.FirstOrDefault()?.ProjectedSurplus ?? 0m;

            var sb = new StringBuilder();
            if (loans.PayrollMonthlyBurden > 0m)
            {
                sb.AppendLine($"Você possui {FinanceEngine.FormatCurrency(loans.PayrollMonthlyBurden)}/mês em empréstimo consignado descontado diretamente do seu salário (sobrando {FinanceEngine.FormatCurrency(plan.EffectiveMonthlyIncome)}/mês líquidos).");
            }
            else
            {
                sb.AppendLine($"Com base no seu salário de {FinanceEngine.FormatCurrency(plan.EffectiveMonthlyIncome)}:");
            }
            sb.AppendLine($"• Meta recomendada para guardar ({plan.TargetSavingsRatePct}% sobre o líquido): {FinanceEngine.FormatCurrency(plan.RecommendedMonthlySavings)}/mês.");
            sb.AppendLine($"• Teto sugerido pela regra {state.BudgetRule.Essenciais}/{state.BudgetRule.EstiloVida}/{state.BudgetRule.MetasDividas}: até {FinanceEngine.FormatCurrency(essIdeal)} em Essenciais e até {FinanceEngine.FormatCurrency(estIdeal)} em Estilo de Vida.");
            sb.AppendLine($"• Sobra projetada neste mês: {FinanceEngine.FormatCurrency(firstSurplus)} | Sobra média em 12 meses: {FinanceEngine.FormatCurrency(plan.Avg12MonthSurplus)}/mês.");
            if (plan.MonthsToEmergencyGoal is > 0)
            {
                sb.AppendLine($"• Mantendo a sobra média projetada, você completa sua Reserva de Emergência em ~{plan.MonthsToEmergencyGoal} mês(es).");
            }

            return new BotReplyDto(
                sb.ToString().Trim(),
                [
                    $"Guardar ideal: {FinanceEngine.FormatCurrency(plan.RecommendedMonthlySavings)}/mês",
                    $"Sobra média 12m: {FinanceEngine.FormatCurrency(plan.Avg12MonthSurplus)}/mês"
                ],
                ["Como melhorar meu desempenho financeiro?", "Quando minha fatura do cartão alivia?", "Quais empréstimos devo priorizar?"],
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        // 3. Cartão / Faturas / Parcelas
        if (norm.Contains("cartao") || norm.Contains("fatura") || norm.Contains("parcela") || norm.Contains("alivia") || norm.Contains("limite"))
        {
            AllCardsMonthProjectionDto cur = cardProj[0];
            AllCardsMonthProjectionDto? relief = cardProj.Skip(1).FirstOrDefault(p => p.Total < cur.Total * 0.65m);
            List<MissingInstallmentProposalDto> missing = FinanceEngine.DetectMissingInstallments(state);

            var sb = new StringBuilder();
            sb.AppendLine($"Resumo das suas faturas de cartão a partir de {cur.Label}:");
            sb.AppendLine($"• Fatura atual ({cur.Label}): {FinanceEngine.FormatCurrency(cur.Total)} ({cur.ItemCount} lançamentos).");
            foreach (AllCardsMonthProjectionDto p in cardProj.Skip(1).Take(5))
            {
                sb.AppendLine($"• {p.Label}: {FinanceEngine.FormatCurrency(p.Total)} ({p.ItemCount} itens)");
            }
            if (relief is not null)
            {
                sb.AppendLine($"• Alívio relevante previsto em {relief.Label}, caindo para {FinanceEngine.FormatCurrency(relief.Total)}.");
            }
            if (missing.Count > 0)
            {
                sb.AppendLine($"• Dica importante: existem {missing.Sum(m => m.MissingNumbers.Count)} parcela(s) intermediária(s) faltante(s). Projete-as na aba Cartões para enxergar o peso real dos próximos meses.");
            }

            return new BotReplyDto(
                sb.ToString().Trim(),
                [$"Fatura {cur.Label}: {FinanceEngine.FormatCurrency(cur.Total)}"],
                ["Quanto preciso guardar do meu salário?", "Como melhorar meu desempenho financeiro?"],
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        // 4. Empréstimos / Dívidas
        if (norm.Contains("emprestimo") || norm.Contains("divida") || norm.Contains("juros") || norm.Contains("quitar") || norm.Contains("renegociacao"))
        {
            var sb = new StringBuilder();
            if (loans.ActiveCount == 0)
            {
                sb.AppendLine("Você não possui empréstimos cadastrados na aba Empréstimos.");
                sb.AppendLine("Caso tenha renegociações ou financiamentos fora ou dentro do cartão que queira acompanhar com taxa de juros e prazo de quitação, cadastre-os na aba Empréstimos (atalho 7).");
            }
            else
            {
                sb.AppendLine($"Você possui {loans.ActiveCount} empréstimo(s) ativo(s), consumindo {FinanceEngine.FormatCurrency(loans.TotalMonthlyBurden)}/mês e somando {FinanceEngine.FormatCurrency(loans.TotalRemainingDebt)} em saldo restante:");
                if (loans.PayrollMonthlyBurden > 0m)
                {
                    sb.AppendLine($"• Consignado descontado direto no salário: -{FinanceEngine.FormatCurrency(loans.PayrollMonthlyBurden)}/mês.");
                }
                foreach (LoanSummaryDto l in loans.Items.Where(i => !i.Completed).Take(4))
                {
                    string modeTag = l.Loan.DeductFromSalary ? " [Consignado]" : "";
                    sb.AppendLine($"• {l.Loan.Name}{modeTag}: {FinanceEngine.FormatCurrency(l.Loan.MonthlyInstallment)}/mês • faltam {l.RemainingInstallments}x (quitação em {l.EstimatedPayoffMonth})");
                }
                sb.AppendLine($"• Estratégia: {loans.RecommendedStrategy}");
            }

            return new BotReplyDto(
                sb.ToString().Trim(),
                [$"Dívida restante: {FinanceEngine.FormatCurrency(loans.TotalRemainingDebt)}", $"Parcela mensal: {FinanceEngine.FormatCurrency(loans.TotalMonthlyBurden)}"],
                ["Quanto preciso guardar do meu salário?", "Simule guardar R$ 400 por mês"],
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        // 5. Como melhorar desempenho financeiro
        if (norm.Contains("melhorar") || norm.Contains("desempenho") || norm.Contains("score") || norm.Contains("dica") || norm.Contains("plano") || norm.Contains("cortar"))
        {
            List<CategorySpendingDto> topCats = summary.ByCategory.Where(c => c.Spent > 0m).OrderByDescending(c => c.Spent).Take(3).ToList();
            var sb = new StringBuilder();
            sb.AppendLine($"Seu Índice de Saúde atual é {health.Score}/100 ({health.Classification}). Plano prático para subir sua nota:");
            sb.AppendLine("1. Pague-se primeiro: ao receber o salário, transfira sua meta de poupança antes de liberar o limite para gastos variáveis.");
            if (topCats.Count > 0)
            {
                string topText = string.Join(", ", topCats.Select(c => $"{c.Category.Name} ({FinanceEngine.FormatCurrency(c.Spent)})"));
                sb.AppendLine($"2. Maiores ralos em {FinanceEngine.FormatMonthLabel(mKey, true)}: {topText}. Reduzir 15% nas categorias de Estilo de Vida libera caixa imediato.");
            }
            if (loans.ActiveCount > 0)
            {
                sb.AppendLine($"3. Dívidas: {loans.RecommendedStrategy}");
            }
            else
            {
                sb.AppendLine("3. Evite novos parcelamentos no cartão até as parcelas atuais reduzirem abaixo de 25% do seu salário.");
            }
            if (ef.MonthsCovered < 3m)
            {
                sb.AppendLine($"4. Reserva de emergência: você está em {ef.MonthsCovered:N1} meses; priorize alcançar 3 meses antes de assumir novas compras parceladas.");
            }

            return new BotReplyDto(
                sb.ToString().Trim(),
                [$"Score: {health.Score}/100 ({health.Classification})", $"Poupança {health.Breakdown.SavingsPts}/35 • Cartões {health.Breakdown.CardPts}/15"],
                ["Quanto preciso guardar do meu salário?", "Quando minha fatura do cartão alivia?", "Simule guardar R$ 500 por mês"],
                DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
        }

        return BuildCheckIn(state, mKey);
    }

    private static decimal? TryExtractMoneyValue(string text)
    {
        Match m = MoneyValueRegex().Match(text);
        if (!m.Success) return null;
        string raw = m.Groups[1].Value.Replace(".", "", StringComparison.Ordinal).Replace(',', '.');
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal val) ? val : null;
    }

    private static string Normalize(string input)
    {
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

    [GeneratedRegex("(\\d{1,3}(?:\\.\\d{3})*(?:,\\d{1,2})?|\\d+(?:[.,]\\d{1,2})?)")]
    private static partial Regex MoneyValueRegex();
}
