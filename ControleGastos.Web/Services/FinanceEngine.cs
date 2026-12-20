using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControleGastos.Web.Models;

namespace ControleGastos.Web.Services;

public static partial class FinanceEngine
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private static readonly string[] MonthNamesPt =
    [
        "Janeiro", "Fevereiro", "Março", "Abril", "Maio", "Junho",
        "Julho", "Agosto", "Setembro", "Outubro", "Novembro", "Dezembro"
    ];

    private static readonly string[] MonthShortPt =
    [
        "Jan", "Fev", "Mar", "Abr", "Mai", "Jun",
        "Jul", "Ago", "Set", "Out", "Nov", "Dez"
    ];

    public static readonly string[] AllowedCardThemes =
    [
        "card-purple", "card-orange", "card-blue", "card-rose", "card-emerald", "card-dark"
    ];

    public static decimal RoundCents(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    public static string GenerateId(string prefix)
    {
        return $"{prefix}_{Guid.NewGuid():N}"[..Math.Min(prefix.Length + 13, prefix.Length + 1 + 32)];
    }

    public static string GetCurrentMonthKey()
    {
        DateTime now = DateTime.Now;
        return $"{now.Year:D4}-{now.Month:D2}";
    }

    public static string NormalizeMonthKey(string? monthKey)
    {
        if (string.IsNullOrWhiteSpace(monthKey) || !TryParseMonthKey(monthKey, out int y, out int m))
        {
            return GetCurrentMonthKey();
        }
        return $"{y:D4}-{m:D2}";
    }

    public static bool TryParseMonthKey(string monthKey, out int year, out int month)
    {
        year = 0;
        month = 0;
        if (monthKey.Length != 7 || monthKey[4] != '-') return false;
        return int.TryParse(monthKey[..4], NumberStyles.None, CultureInfo.InvariantCulture, out year)
            && int.TryParse(monthKey[5..7], NumberStyles.None, CultureInfo.InvariantCulture, out month)
            && year >= 1900 && year <= 2200 && month >= 1 && month <= 12;
    }

    public static string AddMonths(string monthKey, int offset)
    {
        if (!TryParseMonthKey(monthKey, out int year, out int month))
        {
            monthKey = GetCurrentMonthKey();
            TryParseMonthKey(monthKey, out year, out month);
        }

        int total = year * 12 + (month - 1) + offset;
        int newYear = total / 12;
        int newMonth = (total % 12 + 12) % 12 + 1;
        if (total < 0 && total % 12 != 0)
        {
            newYear--;
        }
        return $"{newYear:D4}-{newMonth:D2}";
    }

    public static string FormatMonthLabel(string monthKey, bool shortFormat = false)
    {
        if (!TryParseMonthKey(monthKey, out int year, out int month)) return monthKey;
        string name = shortFormat ? MonthShortPt[month - 1] : MonthNamesPt[month - 1];
        return shortFormat ? $"{name}/{year % 100:D2}" : $"{name} de {year}";
    }

    public static string FormatCurrency(decimal value)
    {
        return RoundCents(value).ToString("C2", PtBr);
    }

    public static DateOnly ParseExactDate(string isoDate)
    {
        if (!DateOnly.TryParseExact(isoDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly parsed))
        {
            throw new ArgumentException("Data inválida. Utilize o formato AAAA-MM-DD.");
        }
        return parsed;
    }

    public static string GetFirstBillingMonth(DateOnly purchaseDate, int closingDay)
    {
        int close = Math.Clamp(closingDay, 1, 31);
        string baseMonth = $"{purchaseDate.Year:D4}-{purchaseDate.Month:D2}";
        return purchaseDate.Day > close ? AddMonths(baseMonth, 1) : baseMonth;
    }

    public static (int UpdatedCount, int SkippedInstallmentsCount) RecalculateCardBillingMonths(VaultState state, string? cardId = null)
    {
        var cardMap = state.Cards.ToDictionary(c => c.Id, StringComparer.Ordinal);
        int updated = 0;
        int skippedInstallments = 0;

        foreach (TransactionModel tx in state.Transactions)
        {
            if (tx.Type != "expense" || tx.PaymentMethod != "credito" || string.IsNullOrWhiteSpace(tx.CardId)) continue;
            if (!string.IsNullOrWhiteSpace(cardId) && tx.CardId != cardId) continue;
            if (!cardMap.TryGetValue(tx.CardId, out CreditCardModel? card)) continue;

            if (tx.InstallmentTotal > 1)
            {
                skippedInstallments++;
                continue;
            }

            if (!DateOnly.TryParseExact(tx.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly purchaseDate))
            {
                continue;
            }

            string expected = GetFirstBillingMonth(purchaseDate, card.ClosingDay);
            if (!string.Equals(tx.BillingMonth, expected, StringComparison.Ordinal))
            {
                tx.BillingMonth = expected;
                updated++;
            }
        }

        return (updated, skippedInstallments);
    }

    public static List<decimal> SplitInstallments(decimal totalAmount, int count)
    {
        if (totalAmount <= 0) throw new ArgumentException("O valor deve ser maior que zero.");
        int n = Math.Clamp(count, 1, 24);
        long totalCents = (long)Math.Round(totalAmount * 100m, 0, MidpointRounding.AwayFromZero);
        long baseCents = totalCents / n;
        long remainder = totalCents - baseCents * n;

        var list = new List<decimal>(n);
        for (int i = 0; i < n; i++)
        {
            long cents = baseCents + (i == 0 ? remainder : 0);
            list.Add(cents / 100m);
        }
        return list;
    }

    public static VaultState CreateDefaultState()
    {
        return new VaultState
        {
            Version = 1,
            Theme = "light",
            BudgetRule = new BudgetRuleModel { Essenciais = 50, EstiloVida = 30, MetasDividas = 20 },
            EmergencyFund = new EmergencyFundModel { CurrentAmount = 0m, TargetMonths = 6, CustomMonthlyEssential = null },
            Categories =
            [
                new() { Id = "cat_sal", Name = "Salário", Icon = "💼", Type = "income", Bucket = null, DefaultNature = "fixa", MonthlyLimit = 0m, Color = "#059669" },
                new() { Id = "cat_extra", Name = "Renda Extra / Freelance", Icon = "🚀", Type = "income", Bucket = null, DefaultNature = "variavel", MonthlyLimit = 0m, Color = "#10b981" },
                new() { Id = "cat_rend", Name = "Rendimentos", Icon = "📈", Type = "income", Bucket = null, DefaultNature = "variavel", MonthlyLimit = 0m, Color = "#14b8a6" },
                new() { Id = "cat_out_rec", Name = "Outras Receitas", Icon = "💰", Type = "income", Bucket = null, DefaultNature = "variavel", MonthlyLimit = 0m, Color = "#0d9488" },

                new() { Id = "cat_moradia", Name = "Moradia", Icon = "🏠", Type = "expense", Bucket = "essenciais", DefaultNature = "fixa", MonthlyLimit = 1800m, Color = "#2563eb" },
                new() { Id = "cat_mercado", Name = "Alimentação / Mercado", Icon = "🛒", Type = "expense", Bucket = "essenciais", DefaultNature = "variavel", MonthlyLimit = 900m, Color = "#0284c7" },
                new() { Id = "cat_transp", Name = "Transporte", Icon = "🚗", Type = "expense", Bucket = "essenciais", DefaultNature = "variavel", MonthlyLimit = 450m, Color = "#0ea5e9" },
                new() { Id = "cat_contas", Name = "Contas Básicas", Icon = "💡", Type = "expense", Bucket = "essenciais", DefaultNature = "fixa", MonthlyLimit = 400m, Color = "#3b82f6" },
                new() { Id = "cat_saude", Name = "Saúde", Icon = "🩺", Type = "expense", Bucket = "essenciais", DefaultNature = "fixa", MonthlyLimit = 350m, Color = "#06b6d4" },
                new() { Id = "cat_educ", Name = "Educação", Icon = "📚", Type = "expense", Bucket = "essenciais", DefaultNature = "fixa", MonthlyLimit = 300m, Color = "#6366f1" },

                new() { Id = "cat_rest", Name = "Restaurantes & Delivery", Icon = "🍔", Type = "expense", Bucket = "estilo_vida", DefaultNature = "variavel", MonthlyLimit = 500m, Color = "#f97316" },
                new() { Id = "cat_lazer", Name = "Lazer", Icon = "🎬", Type = "expense", Bucket = "estilo_vida", DefaultNature = "variavel", MonthlyLimit = 350m, Color = "#ec4899" },
                new() { Id = "cat_compras", Name = "Compras Pessoais", Icon = "🛍️", Type = "expense", Bucket = "estilo_vida", DefaultNature = "variavel", MonthlyLimit = 400m, Color = "#a855f7" },
                new() { Id = "cat_assin", Name = "Assinaturas", Icon = "📺", Type = "expense", Bucket = "estilo_vida", DefaultNature = "fixa", MonthlyLimit = 150m, Color = "#8b5cf6" },
                new() { Id = "cat_outros", Name = "Outros", Icon = "📦", Type = "expense", Bucket = "estilo_vida", DefaultNature = "variavel", MonthlyLimit = 200m, Color = "#64748b" },

                new() { Id = "cat_reserva", Name = "Reserva de Emergência", Icon = "🛡️", Type = "expense", Bucket = "metas_dividas", DefaultNature = "fixa", MonthlyLimit = 500m, Color = "#10b981" },
                new() { Id = "cat_invest", Name = "Investimentos", Icon = "📊", Type = "expense", Bucket = "metas_dividas", DefaultNature = "fixa", MonthlyLimit = 600m, Color = "#059669" },
                new() { Id = "cat_dividas", Name = "Metas & Quitação de Dívidas", Icon = "🎯", Type = "expense", Bucket = "metas_dividas", DefaultNature = "variavel", MonthlyLimit = 400m, Color = "#f59e0b" }
            ],
            Cards = [],
            Transactions = [],
            PaidInvoices = new Dictionary<string, bool>(StringComparer.Ordinal),
            Goals = [],
            CategorizationRules = CreateDefaultRules(),
            OpenFinance = new OpenFinanceConfigModel(),
            Loans = [],
            Profile = new FinancialProfileModel()
        };
    }

    public static List<CategorizationRuleModel> CreateDefaultRules()
    {
        return
        [
            new() { Id = "rule_ifood", Keyword = "IFOOD", CategoryId = "cat_rest", Nature = "variavel" },
            new() { Id = "rule_99food", Keyword = "99FOOD", CategoryId = "cat_rest", Nature = "variavel" },
            new() { Id = "rule_rappi", Keyword = "RAPPI", CategoryId = "cat_rest", Nature = "variavel" },
            new() { Id = "rule_rest", Keyword = "RESTAURANTE", CategoryId = "cat_rest", Nature = "variavel" },
            new() { Id = "rule_sandwich", Keyword = "SANDWICH", CategoryId = "cat_rest", Nature = "variavel" },
            new() { Id = "rule_uber", Keyword = "UBER", CategoryId = "cat_transp", Nature = "variavel" },
            new() { Id = "rule_99", Keyword = "99APP", CategoryId = "cat_transp", Nature = "variavel" },
            new() { Id = "rule_mobilida", Keyword = "MOBILIDA", CategoryId = "cat_transp", Nature = "variavel" },
            new() { Id = "rule_posto", Keyword = "POSTO", CategoryId = "cat_transp", Nature = "variavel" },
            new() { Id = "rule_netflix", Keyword = "NETFLIX", CategoryId = "cat_assin", Nature = "fixa" },
            new() { Id = "rule_spotify", Keyword = "SPOTIFY", CategoryId = "cat_assin", Nature = "fixa" },
            new() { Id = "rule_amazon", Keyword = "AMAZON PRIME", CategoryId = "cat_assin", Nature = "fixa" },
            new() { Id = "rule_amazonbr", Keyword = "AMAZONPRIME", CategoryId = "cat_assin", Nature = "fixa" },
            new() { Id = "rule_hbomax", Keyword = "HBO MAX", CategoryId = "cat_assin", Nature = "fixa" },
            new() { Id = "rule_assinatura", Keyword = "ASSINATURA", CategoryId = "cat_assin", Nature = "fixa" },
            new() { Id = "rule_nucel", Keyword = "NUCEL", CategoryId = "cat_contas", Nature = "fixa" },
            new() { Id = "rule_mercado", Keyword = "SUPERMERCADO", CategoryId = "cat_mercado", Nature = "variavel" },
            new() { Id = "rule_sams", Keyword = "SAMS CLUB", CategoryId = "cat_mercado", Nature = "variavel" },
            new() { Id = "rule_carrefour", Keyword = "CARREFOUR", CategoryId = "cat_mercado", Nature = "variavel" },
            new() { Id = "rule_assai", Keyword = "ASSAI", CategoryId = "cat_mercado", Nature = "variavel" },
            new() { Id = "rule_farmacia", Keyword = "DROGASIL", CategoryId = "cat_saude", Nature = "variavel" },
            new() { Id = "rule_aluguel", Keyword = "ALUGUEL", CategoryId = "cat_moradia", Nature = "fixa" },
            new() { Id = "rule_condominio", Keyword = "CONDOMINIO", CategoryId = "cat_moradia", Nature = "fixa" },
            new() { Id = "rule_energia", Keyword = "ENEL", CategoryId = "cat_contas", Nature = "fixa" },
            new() { Id = "rule_vivo", Keyword = "VIVO", CategoryId = "cat_contas", Nature = "fixa" },
            new() { Id = "rule_claro", Keyword = "CLARO", CategoryId = "cat_contas", Nature = "fixa" },
            new() { Id = "rule_reneg", Keyword = "RENEGOCIACAO", CategoryId = "cat_dividas", Nature = "fixa" },
            new() { Id = "rule_escola", Keyword = "ESCOLA", CategoryId = "cat_educ", Nature = "variavel" },
            new() { Id = "rule_joias", Keyword = "JOIAS", CategoryId = "cat_compras", Nature = "variavel" },
            new() { Id = "rule_fascar", Keyword = "FASCAR", CategoryId = "cat_compras", Nature = "variavel" },
            new() { Id = "rule_sports", Keyword = "SPORTS", CategoryId = "cat_compras", Nature = "variavel" },
            new() { Id = "rule_cea", Keyword = "CEA ", CategoryId = "cat_compras", Nature = "variavel" },
            new() { Id = "rule_salario", Keyword = "SALARIO", CategoryId = "cat_sal", Nature = "fixa" },
            new() { Id = "rule_rend", Keyword = "RENDIMENTO", CategoryId = "cat_rend", Nature = "variavel" }
        ];
    }

    public static VaultState CreateDemoState(string baseMonthKey, string keepTheme = "light")
    {
        string m0 = NormalizeMonthKey(baseMonthKey);
        string mPrev1 = AddMonths(m0, -1);
        string mPrev2 = AddMonths(m0, -2);
        string mNext1 = AddMonths(m0, 1);
        string mNext2 = AddMonths(m0, 2);
        string mNext3 = AddMonths(m0, 3);

        VaultState state = CreateDefaultState();
        state.Theme = keepTheme == "dark" ? "dark" : "light";

        state.Cards =
        [
            new() { Id = "card_nubank", Name = "Nubank Ultravioleta", Limit = 6000m, ClosingDay = 8, DueDay = 15, ThemeClass = "card-purple" },
            new() { Id = "card_itau", Name = "Itaú Click", Limit = 3500m, ClosingDay = 20, DueDay = 27, ThemeClass = "card-orange" }
        ];

        state.EmergencyFund = new EmergencyFundModel
        {
            CurrentAmount = 9800m,
            TargetMonths = 6,
            CustomMonthlyEssential = null
        };

        state.Goals =
        [
            new() { Id = "goal_1", Name = "Reserva de Emergência (6 meses)", TargetAmount = 21000m, CurrentAmount = 9800m, MonthlyPlanned = 700m, Deadline = $"{AddMonths(m0, 16)}-01", Color = "#059669" },
            new() { Id = "goal_2", Name = "Viagem de Férias", TargetAmount = 6500m, CurrentAmount = 2450m, MonthlyPlanned = 450m, Deadline = $"{AddMonths(m0, 9)}-01", Color = "#2563eb" },
            new() { Id = "goal_3", Name = "Notebook Novo (À vista)", TargetAmount = 4800m, CurrentAmount = 1900m, MonthlyPlanned = 400m, Deadline = $"{AddMonths(m0, 7)}-01", Color = "#7c3aed" }
        ];

        var samples = new[]
        {
            (Mk: mPrev2, Freela: 650m, Mercado: 820m, Restaurantes: 390m, Lazer: 240m, Compras: 180m),
            (Mk: mPrev1, Freela: 1100m, Mercado: 890m, Restaurantes: 470m, Lazer: 310m, Compras: 260m),
            (Mk: m0, Freela: 850m, Mercado: 780m, Restaurantes: 540m, Lazer: 290m, Compras: 220m)
        };

        foreach (var s in samples)
        {
            TryParseMonthKey(s.Mk, out int y, out int mo);
            string D(int day) => $"{y:D4}-{mo:D2}-{Math.Clamp(day, 1, DateTime.DaysInMonth(y, mo)):D2}";

            state.Transactions.Add(MakeTx("income", "Salário Mensal", 5800m, D(5), s.Mk, "cat_sal", "fixa", "pix"));
            state.Transactions.Add(MakeTx("income", "Freela / Projeto Extra", s.Freela, D(18), s.Mk, "cat_extra", "variavel", "pix"));
            state.Transactions.Add(MakeTx("income", "Rendimento CDB / Tesouro", 115m, D(22), s.Mk, "cat_rend", "variavel", "pix"));

            state.Transactions.Add(MakeTx("expense", "Aluguel + Condomínio", 1750m, D(6), s.Mk, "cat_moradia", "fixa", "pix"));
            state.Transactions.Add(MakeTx("expense", "Energia, Água e Internet", 345m, D(10), s.Mk, "cat_contas", "fixa", "debito"));
            state.Transactions.Add(MakeTx("expense", "Plano de Saúde", 320m, D(12), s.Mk, "cat_saude", "fixa", "debito"));
            state.Transactions.Add(MakeTx("expense", "Curso / Livros", 180m, D(7), s.Mk, "cat_educ", "fixa", "credito", "card_nubank"));
            state.Transactions.Add(MakeTx("expense", "Supermercado do Mês", s.Mercado, D(4), s.Mk, "cat_mercado", "variavel", "credito", "card_nubank"));
            state.Transactions.Add(MakeTx("expense", "Combustível e Uber", 360m, D(14), s.Mk, "cat_transp", "variavel", "credito", "card_itau"));

            state.Transactions.Add(MakeTx("expense", "Restaurantes & iFood", s.Restaurantes, D(16), s.Mk, "cat_rest", "variavel", "credito", "card_nubank"));
            state.Transactions.Add(MakeTx("expense", "Cinema e Passeios", s.Lazer, D(19), s.Mk, "cat_lazer", "variavel", "credito", "card_itau"));
            state.Transactions.Add(MakeTx("expense", "Streaming + Música + Nuvem", 129.90m, D(5), s.Mk, "cat_assin", "fixa", "credito", "card_nubank"));
            state.Transactions.Add(MakeTx("expense", "Roupas e Farmácia Pessoal", s.Compras, D(11), s.Mk, "cat_compras", "variavel", "debito"));

            state.Transactions.Add(MakeTx("expense", "Aporte Reserva de Emergência", 700m, D(6), s.Mk, "cat_reserva", "fixa", "pix"));
            state.Transactions.Add(MakeTx("expense", "Aporte Tesouro / ETF", 550m, D(8), s.Mk, "cat_invest", "fixa", "pix"));
        }

        // Parcelamento 1: Smartphone 5x
        string grp1 = GenerateId("grp");
        string[] p1Months = [mPrev1, m0, mNext1, mNext2, mNext3];
        string origDate1 = $"{mPrev1}-04";
        List<decimal> split1 = SplitInstallments(2200m, 5);
        for (int i = 0; i < p1Months.Length; i++)
        {
            state.Transactions.Add(new TransactionModel
            {
                Id = GenerateId("tx"),
                Type = "expense",
                Description = "Smartphone Novo",
                Amount = split1[i],
                Date = origDate1,
                BillingMonth = p1Months[i],
                CategoryId = "cat_compras",
                Nature = "variavel",
                PaymentMethod = "credito",
                CardId = "card_nubank",
                InstallmentGroupId = grp1,
                InstallmentNumber = i + 1,
                InstallmentTotal = 5,
                Notes = ""
            });
        }

        // Parcelamento 2: Passagem 3x
        string grp2 = GenerateId("grp");
        string[] p2Months = [m0, mNext1, mNext2];
        string origDate2 = $"{m0}-09";
        List<decimal> split2 = SplitInstallments(840m, 3);
        for (int i = 0; i < p2Months.Length; i++)
        {
            state.Transactions.Add(new TransactionModel
            {
                Id = GenerateId("tx"),
                Type = "expense",
                Description = "Passagem Fim de Semana",
                Amount = split2[i],
                Date = origDate2,
                BillingMonth = p2Months[i],
                CategoryId = "cat_lazer",
                Nature = "variavel",
                PaymentMethod = "credito",
                CardId = "card_itau",
                InstallmentGroupId = grp2,
                InstallmentNumber = i + 1,
                InstallmentTotal = 3,
                Notes = ""
            });
        }

        state.PaidInvoices[$"card_nubank_{mPrev2}"] = true;
        state.PaidInvoices[$"card_itau_{mPrev2}"] = true;
        state.PaidInvoices[$"card_nubank_{mPrev1}"] = true;
        state.PaidInvoices[$"card_itau_{mPrev1}"] = true;

        state.Accounts =
        [
            new BankAccountModel { Id = "acc_nu", Name = "Conta Nubank", AccountType = "checking", Balance = 3450.00m, Color = "#7c3aed" },
            new BankAccountModel { Id = "acc_itau", Name = "Conta Itaú", AccountType = "checking", Balance = 1820.50m, Color = "#f97316" }
        ];

        state.RecurringBills =
        [
            new RecurringBillModel { Id = "rec_internet", Description = "Internet Fibra 600Mb", Amount = 129.90m, Type = "expense", CategoryId = "cat_moradia", DueDay = 10, PaymentMethod = "pix", Tags = "casa, fixo", Active = true },
            new RecurringBillModel { Id = "rec_energia", Description = "Conta de Energia", Amount = 215.00m, Type = "expense", CategoryId = "cat_moradia", DueDay = 15, PaymentMethod = "pix", Tags = "casa", Active = true }
        ];

        return state;
    }

    private static TransactionModel MakeTx(
        string type, string desc, decimal amount, string date, string billingMonth,
        string catId, string nature, string paymentMethod, string? cardId = null)
    {
        return new TransactionModel
        {
            Id = GenerateId("tx"),
            Type = type,
            Description = desc,
            Amount = RoundCents(amount),
            Date = date,
            BillingMonth = billingMonth,
            CategoryId = catId,
            Nature = nature,
            PaymentMethod = paymentMethod,
            CardId = cardId,
            InstallmentNumber = 1,
            InstallmentTotal = 1,
            Notes = ""
        };
    }

    public static void EnsureStateIntegrity(VaultState state)
    {
        state.Theme = state.Theme == "dark" ? "dark" : "light";
        state.BudgetRule ??= new BudgetRuleModel();
        if (state.BudgetRule.Essenciais + state.BudgetRule.EstiloVida + state.BudgetRule.MetasDividas != 100)
        {
            state.BudgetRule = new BudgetRuleModel { Essenciais = 50, EstiloVida = 30, MetasDividas = 20 };
        }
        state.EmergencyFund ??= new EmergencyFundModel();
        state.Categories ??= CreateDefaultState().Categories;
        if (state.Categories.Count == 0) state.Categories = CreateDefaultState().Categories;
        state.Cards ??= [];
        state.Transactions ??= [];
        state.PaidInvoices ??= new Dictionary<string, bool>(StringComparer.Ordinal);
        state.Goals ??= [];
        state.CategorizationRules ??= CreateDefaultRules();
        if (state.Version < 2)
        {
            var existingIds = new HashSet<string>(state.CategorizationRules.Select(r => r.Id), StringComparer.Ordinal);
            foreach (CategorizationRuleModel def in CreateDefaultRules())
            {
                if (existingIds.Add(def.Id))
                {
                    state.CategorizationRules.Add(def);
                }
            }
            state.Version = 2;
        }
        state.OpenFinance ??= new OpenFinanceConfigModel();
        state.OpenFinance.Connections ??= [];
        state.Loans ??= [];
        state.Profile ??= new FinancialProfileModel();
        if (state.Profile.TargetSavingsRatePct is < 1 or > 80)
        {
            state.Profile.TargetSavingsRatePct = 20;
        }
        state.AiAgent ??= new AiAgentConfigModel();
        state.AiAgent.SavedHistory ??= [];
        state.Telegram ??= new TelegramConfigModel();
        state.Accounts ??= [];
        state.RecurringBills ??= [];

        foreach (TransactionModel tx in state.Transactions)
        {
            tx.BillingMonth = NormalizeFlexibleMonth(tx.BillingMonth, tx.Date);
            tx.Tags = NormalizeTags(tx.Tags);
        }
        foreach (LoanModel loan in state.Loans)
        {
            if (!string.IsNullOrWhiteSpace(loan.StartMonth))
            {
                loan.StartMonth = NormalizeFlexibleMonth(loan.StartMonth, null);
            }
        }
    }

    private static string NormalizeFlexibleMonth(string? rawMonth, string? fallbackIsoDate)
    {
        if (!string.IsNullOrWhiteSpace(rawMonth))
        {
            string s = rawMonth.Trim();
            if (TryParseMonthKey(s, out int y, out int m))
            {
                return $"{y:D4}-{m:D2}";
            }

            string[] dashParts = s.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (dashParts.Length == 2
                && int.TryParse(dashParts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int py)
                && int.TryParse(dashParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int pm)
                && py is >= 1900 and <= 2200 && pm is >= 1 and <= 12)
            {
                return $"{py:D4}-{pm:D2}";
            }

            string[] slashParts = s.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (slashParts.Length == 2
                && int.TryParse(slashParts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int sm)
                && int.TryParse(slashParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int sy)
                && sy is >= 1900 and <= 2200 && sm is >= 1 and <= 12)
            {
                return $"{sy:D4}-{sm:D2}";
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackIsoDate) && fallbackIsoDate.Length >= 7)
        {
            string prefix = fallbackIsoDate[..7];
            if (TryParseMonthKey(prefix, out int fy, out int fm))
            {
                return $"{fy:D4}-{fm:D2}";
            }
        }

        return GetCurrentMonthKey();
    }

    public static List<TransactionModel> BuildTransactionRecords(TransactionInput input, List<CreditCardModel> cards, List<CategoryModel> categories)
    {
        string type = input.Type == "income" ? "income" : input.Type == "expense" ? "expense" : throw new ArgumentException("Tipo de lançamento inválido.");
        string desc = (input.Description ?? "").Trim();
        if (string.IsNullOrEmpty(desc) || desc.Length > 120)
        {
            throw new ArgumentException("Descrição deve ter entre 1 e 120 caracteres.");
        }

        if (input.Amount <= 0 || input.Amount > 999_999_999m)
        {
            throw new ArgumentException("O valor deve ser maior que zero.");
        }

        DateOnly parsedDate = ParseExactDate(input.Date);
        if (!categories.Any(c => c.Id == input.CategoryId && c.Type == type))
        {
            throw new ArgumentException("Categoria inválida para o tipo de lançamento selecionado.");
        }

        string nature = input.Nature == "fixa" ? "fixa" : "variavel";
        string payment = type == "income"
            ? (input.PaymentMethod is "pix" or "debito" or "dinheiro" ? input.PaymentMethod : "pix")
            : (input.PaymentMethod is "pix" or "debito" or "dinheiro" or "credito" ? input.PaymentMethod : throw new ArgumentException("Meio de pagamento inválido."));

        string notes = (input.Notes ?? "").Trim();
        if (notes.Length > 240) notes = notes[..240];
        string tags = NormalizeTags(input.Tags);

        if (type == "expense" && payment == "credito")
        {
            CreditCardModel card = cards.FirstOrDefault(c => c.Id == input.CardId)
                ?? throw new ArgumentException("Selecione um cartão de crédito válido.");

            int count = Math.Clamp(input.Installments, 1, 24);
            List<decimal> parts = SplitInstallments(input.Amount, count);
            string firstMonth = GetFirstBillingMonth(parsedDate, card.ClosingDay);
            if (!string.IsNullOrWhiteSpace(input.BillingMonth)
                && TryParseMonthKey(input.BillingMonth.Trim(), out int bmYear, out int bmMonth))
            {
                firstMonth = $"{bmYear:D4}-{bmMonth:D2}";
            }
            string? groupId = count > 1 ? GenerateId("grp") : null;

            var list = new List<TransactionModel>(count);
            for (int i = 0; i < count; i++)
            {
                list.Add(new TransactionModel
                {
                    Id = GenerateId("tx"),
                    Type = "expense",
                    Description = desc,
                    Amount = parts[i],
                    Date = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    BillingMonth = AddMonths(firstMonth, i),
                    CategoryId = input.CategoryId,
                    Nature = nature,
                    PaymentMethod = "credito",
                    CardId = card.Id,
                    InstallmentGroupId = groupId,
                    InstallmentNumber = i + 1,
                    InstallmentTotal = count,
                    Notes = notes,
                    Tags = tags
                });
            }
            return list;
        }

        string monthKey = $"{parsedDate.Year:D4}-{parsedDate.Month:D2}";
        return
        [
            new TransactionModel
            {
                Id = GenerateId("tx"),
                Type = type,
                Description = desc,
                Amount = RoundCents(input.Amount),
                Date = parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                BillingMonth = monthKey,
                CategoryId = input.CategoryId,
                Nature = nature,
                PaymentMethod = payment,
                CardId = null,
                InstallmentGroupId = null,
                InstallmentNumber = 1,
                InstallmentTotal = 1,
                Notes = notes,
                Tags = tags
            }
        ];
    }

    public static List<TransactionModel> GetMonthTransactions(VaultState state, string monthKey)
    {
        return state.Transactions
            .Where(tx => tx.BillingMonth == monthKey)
            .OrderByDescending(tx => tx.Date, StringComparer.Ordinal)
            .ToList();
    }

    public static int MonthDiff(string fromMonthKey, string toMonthKey)
    {
        if (!TryParseMonthKey(fromMonthKey, out int y1, out int m1) ||
            !TryParseMonthKey(toMonthKey, out int y2, out int m2))
        {
            return 0;
        }
        return (y2 * 12 + (m2 - 1)) - (y1 * 12 + (m1 - 1));
    }

    public static bool IsLoanActiveInMonth(LoanModel loan, string monthKey)
    {
        if (loan.MonthlyInstallment <= 0m || loan.TotalInstallments <= 0 || loan.PaidInstallments >= loan.TotalInstallments)
        {
            return false;
        }
        if (TryParseMonthKey(loan.StartMonth, out _, out _) && TryParseMonthKey(monthKey, out _, out _))
        {
            int diff = MonthDiff(loan.StartMonth, monthKey);
            return diff >= 0 && diff < loan.TotalInstallments;
        }
        return true;
    }

    public static decimal GetPayrollLoanDeductionForMonth(VaultState state, string monthKey, List<TransactionModel>? monthTxs = null)
    {
        List<TransactionModel> txs = monthTxs ?? GetMonthTransactions(state, monthKey);
        decimal sum = 0m;
        foreach (LoanModel loan in state.Loans)
        {
            if (!loan.DeductFromSalary || !IsLoanActiveInMonth(loan, monthKey)) continue;
            bool alreadyPaidAsExpenseTx = txs.Any(tx =>
                tx.Type == "expense" &&
                tx.CategoryId == "cat_dividas" &&
                tx.Description.Contains(loan.Name, StringComparison.OrdinalIgnoreCase));
            if (!alreadyPaidAsExpenseTx)
            {
                sum += RoundCents(loan.MonthlyInstallment);
            }
        }
        return RoundCents(sum);
    }

    public static MonthlySummaryDto GetMonthlySummary(VaultState state, string monthKey)
    {
        return ComputeMonthlySummary(state, monthKey, GetMonthTransactions(state, monthKey));
    }

    private static MonthlySummaryDto ComputeMonthlySummary(VaultState state, string monthKey, List<TransactionModel> txs)
    {
        Dictionary<string, CategoryModel> catById = state.Categories.ToDictionary(c => c.Id, StringComparer.Ordinal);

        decimal txIncome = 0m;
        decimal totalExpense = 0m;
        decimal fixedExpense = 0m;
        decimal variableExpense = 0m;
        decimal creditCardExpense = 0m;
        decimal directExpense = 0m;

        var categoryTotals = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var bucketTotals = new Dictionary<string, decimal>(StringComparer.Ordinal)
        {
            ["essenciais"] = 0m,
            ["estilo_vida"] = 0m,
            ["metas_dividas"] = 0m
        };

        foreach (TransactionModel tx in txs)
        {
            decimal amt = RoundCents(tx.Amount);
            if (tx.Type == "income")
            {
                txIncome += amt;
            }
            else
            {
                totalExpense += amt;
                if (tx.Nature == "fixa") fixedExpense += amt;
                else variableExpense += amt;

                if (tx.PaymentMethod == "credito") creditCardExpense += amt;
                else directExpense += amt;

                categoryTotals[tx.CategoryId] = categoryTotals.GetValueOrDefault(tx.CategoryId) + amt;
                string bucket = catById.TryGetValue(tx.CategoryId, out CategoryModel? cat) && cat.Bucket is not null && bucketTotals.ContainsKey(cat.Bucket)
                    ? cat.Bucket
                    : "estilo_vida";
                bucketTotals[bucket] += amt;
            }
        }

        decimal payrollDeduction = GetPayrollLoanDeductionForMonth(state, monthKey, txs);
        decimal grossIncome = txIncome > 0m
            ? RoundCents(txIncome)
            : ((txs.Count > 0 || payrollDeduction > 0m) && state.Profile is { MonthlySalary: > 0m } ? RoundCents(state.Profile.MonthlySalary) : 0m);
        decimal totalIncome = Math.Max(0m, RoundCents(grossIncome - payrollDeduction));
        decimal uncoveredPayroll = Math.Max(0m, RoundCents(payrollDeduction - grossIncome));

        totalExpense = RoundCents(totalExpense);
        decimal balance = RoundCents(totalIncome - totalExpense - uncoveredPayroll);
        decimal savingsRate = totalIncome > 0m ? RoundCents((balance / totalIncome) * 100m) : 0m;

        var byCategory = state.Categories
            .Where(c => c.Type == "expense")
            .Select(c =>
            {
                decimal spent = RoundCents(categoryTotals.GetValueOrDefault(c.Id));
                decimal limit = RoundCents(c.MonthlyLimit);
                decimal pct = limit > 0m ? RoundCents((spent / limit) * 100m) : 0m;
                string status = "ok";
                if (limit > 0m)
                {
                    if (spent > limit) status = "over";
                    else if (pct >= 80m) status = "warning";
                }
                decimal share = totalExpense > 0m ? RoundCents((spent / totalExpense) * 100m) : 0m;
                return new CategorySpendingDto(c, spent, limit, pct, share, status);
            })
            .ToList();

        BudgetRuleModel rule = state.BudgetRule;
        var bucketDefs = new (string Key, string Label, int TargetPct)[]
        {
            ("essenciais", "Essenciais", rule.Essenciais),
            ("estilo_vida", "Estilo de Vida", rule.EstiloVida),
            ("metas_dividas", "Metas & Futuro", rule.MetasDividas)
        };

        var buckets = new Dictionary<string, BucketSummaryDto>(StringComparer.Ordinal);
        foreach (var b in bucketDefs)
        {
            decimal actual = RoundCents(bucketTotals[b.Key]);
            decimal actualPct = totalIncome > 0m ? RoundCents((actual / totalIncome) * 100m) : 0m;
            decimal targetAmount = RoundCents((totalIncome * b.TargetPct) / 100m);
            decimal diff = RoundCents(targetAmount - actual);
            bool isOver = totalIncome > 0m && actual > targetAmount;
            buckets[b.Key] = new BucketSummaryDto(b.Key, b.Label, actual, actualPct, b.TargetPct, targetAmount, diff, isOver);
        }

        return new MonthlySummaryDto(
            monthKey, txs.Count, totalIncome, totalExpense, balance, savingsRate,
            RoundCents(fixedExpense), RoundCents(variableExpense),
            RoundCents(creditCardExpense), RoundCents(directExpense),
            byCategory, buckets, grossIncome, payrollDeduction);
    }

    public static bool IsInvoicePaid(VaultState state, string cardId, string monthKey)
    {
        return state.PaidInvoices.TryGetValue($"{cardId}_{monthKey}", out bool paid) && paid;
    }

    public static CardSummaryDto? GetCardSummary(VaultState state, string cardId, string monthKey)
    {
        CreditCardModel? card = state.Cards.FirstOrDefault(c => c.Id == cardId);
        if (card is null) return null;

        List<TransactionModel> allCardTxs = state.Transactions
            .Where(tx => tx.Type == "expense" && tx.PaymentMethod == "credito" && tx.CardId == cardId)
            .ToList();

        return BuildCardSummary(state, card, monthKey, allCardTxs);
    }

    private static CardSummaryDto BuildCardSummary(VaultState state, CreditCardModel card, string monthKey, List<TransactionModel> allCardTxs)
    {
        var invoiceTxs = new List<TransactionModel>();
        decimal usedLimit = 0m;
        var totalsByMonth = new Dictionary<string, (decimal Sum, int Count)>(StringComparer.Ordinal);

        foreach (TransactionModel tx in allCardTxs)
        {
            decimal amt = RoundCents(tx.Amount);
            if (!IsInvoicePaid(state, card.Id, tx.BillingMonth))
            {
                usedLimit += amt;
            }
            if (tx.BillingMonth == monthKey)
            {
                invoiceTxs.Add(tx);
            }
            totalsByMonth.TryGetValue(tx.BillingMonth, out (decimal Sum, int Count) cur);
            totalsByMonth[tx.BillingMonth] = (cur.Sum + amt, cur.Count + 1);
        }

        invoiceTxs.Sort(static (a, b) => string.CompareOrdinal(b.Date, a.Date));
        decimal invoiceTotal = RoundCents(totalsByMonth.GetValueOrDefault(monthKey).Sum);
        usedLimit = RoundCents(usedLimit);

        decimal limit = RoundCents(card.Limit);
        decimal availableLimit = Math.Max(0m, RoundCents(limit - usedLimit));
        decimal utilizationPct = limit > 0m ? RoundCents((usedLimit / limit) * 100m) : 0m;

        var future = new List<FutureInvoiceMonthDto>(6);
        for (int i = 0; i < 6; i++)
        {
            string mKey = AddMonths(monthKey, i);
            (decimal sum, int count) = totalsByMonth.GetValueOrDefault(mKey);
            future.Add(new FutureInvoiceMonthDto(
                mKey,
                FormatMonthLabel(mKey, shortFormat: true),
                RoundCents(sum),
                count,
                IsInvoicePaid(state, card.Id, mKey)));
        }

        return new CardSummaryDto(
            card, monthKey, invoiceTxs, invoiceTotal,
            IsInvoicePaid(state, card.Id, monthKey),
            usedLimit, availableLimit, utilizationPct, future);
    }

    public static List<AllCardsMonthProjectionDto> GetAllCardsFutureProjection(VaultState state, string startMonthKey, int monthsCount = 6)
    {
        var byCard = new Dictionary<string, List<TransactionModel>>(StringComparer.Ordinal);
        foreach (CreditCardModel c in state.Cards) byCard[c.Id] = [];
        foreach (TransactionModel tx in state.Transactions)
        {
            if (tx.Type == "expense" && tx.PaymentMethod == "credito" && tx.CardId is not null && byCard.TryGetValue(tx.CardId, out List<TransactionModel>? list))
            {
                list.Add(tx);
            }
        }
        return BuildAllCardsFutureProjection(state, startMonthKey, monthsCount, byCard);
    }

    private static List<AllCardsMonthProjectionDto> BuildAllCardsFutureProjection(
        VaultState state,
        string startMonthKey,
        int monthsCount,
        Dictionary<string, List<TransactionModel>> cardTxsByCardId)
    {
        int n = Math.Max(1, monthsCount);
        var projection = new List<AllCardsMonthProjectionDto>(n);

        var cardMonthMaps = new Dictionary<string, Dictionary<string, (decimal Sum, int Count)>>(state.Cards.Count, StringComparer.Ordinal);
        foreach (CreditCardModel card in state.Cards)
        {
            var map = new Dictionary<string, (decimal Sum, int Count)>(StringComparer.Ordinal);
            if (cardTxsByCardId.TryGetValue(card.Id, out List<TransactionModel>? txs))
            {
                foreach (TransactionModel tx in txs)
                {
                    map.TryGetValue(tx.BillingMonth, out (decimal Sum, int Count) cur);
                    map[tx.BillingMonth] = (cur.Sum + RoundCents(tx.Amount), cur.Count + 1);
                }
            }
            cardMonthMaps[card.Id] = map;
        }

        for (int i = 0; i < n; i++)
        {
            string mKey = AddMonths(startMonthKey, i);
            decimal total = 0m;
            int itemCount = 0;
            var byCard = new List<CardProjectionSliceDto>(state.Cards.Count);

            foreach (CreditCardModel card in state.Cards)
            {
                (decimal sum, int count) = cardMonthMaps[card.Id].GetValueOrDefault(mKey);
                decimal amt = RoundCents(sum);
                total += amt;
                itemCount += count;
                byCard.Add(new CardProjectionSliceDto(card.Id, card.Name, card.ThemeClass, amt, IsInvoicePaid(state, card.Id, mKey)));
            }

            projection.Add(new AllCardsMonthProjectionDto(
                mKey,
                FormatMonthLabel(mKey, shortFormat: true),
                RoundCents(total),
                itemCount,
                byCard));
        }

        return projection;
    }

    public static EmergencyFundSummaryDto GetEmergencyFundSummary(VaultState state, string monthKey)
    {
        return BuildEmergencyFundSummary(state, monthKey, m => GetMonthlySummary(state, m));
    }

    private static EmergencyFundSummaryDto BuildEmergencyFundSummary(
        VaultState state, string monthKey, Func<string, MonthlySummaryDto> getSummary)
    {
        EmergencyFundModel ef = state.EmergencyFund;
        int targetMonths = Math.Clamp(ef.TargetMonths, 1, 24);
        decimal currentAmount = RoundCents(Math.Max(0m, ef.CurrentAmount));

        decimal monthlyBase;
        string source;

        if (ef.CustomMonthlyEssential is > 0m)
        {
            monthlyBase = RoundCents(ef.CustomMonthlyEssential.Value);
            source = "manual";
        }
        else
        {
            var essentialTotals = new List<decimal>();
            for (int i = 0; i < 3; i++)
            {
                MonthlySummaryDto s = getSummary(AddMonths(monthKey, -i));
                if (s.Buckets["essenciais"].Actual > 0m)
                {
                    essentialTotals.Add(s.Buckets["essenciais"].Actual);
                }
            }

            if (essentialTotals.Count > 0)
            {
                monthlyBase = RoundCents(essentialTotals.Average());
                source = "auto";
            }
            else
            {
                monthlyBase = RoundCents(state.Categories
                    .Where(c => c.Type == "expense" && c.Bucket == "essenciais")
                    .Sum(c => c.MonthlyLimit));
                source = "limits";
            }
        }

        decimal targetAmount = RoundCents(monthlyBase * targetMonths);
        decimal monthsCovered = monthlyBase > 0m ? RoundCents(currentAmount / monthlyBase) : 0m;
        decimal progressPct = targetAmount > 0m ? Math.Min(100m, RoundCents((currentAmount / targetAmount) * 100m)) : 0m;
        decimal remaining = Math.Max(0m, RoundCents(targetAmount - currentAmount));

        return new EmergencyFundSummaryDto(
            currentAmount, targetMonths, monthlyBase, source,
            targetAmount, monthsCovered, progressPct, remaining,
            ef.CustomMonthlyEssential);
    }

    public static List<GoalSummaryDto> GetGoalsSummary(VaultState state)
    {
        return state.Goals.Select(g =>
        {
            decimal target = Math.Max(0m, RoundCents(g.TargetAmount));
            decimal current = Math.Max(0m, RoundCents(g.CurrentAmount));
            decimal remaining = Math.Max(0m, RoundCents(target - current));
            decimal progressPct = target > 0m ? Math.Min(100m, RoundCents((current / target) * 100m)) : 0m;
            decimal monthly = Math.Max(0m, RoundCents(g.MonthlyPlanned));
            int? monthsToFinish = remaining == 0m
                ? 0
                : (monthly > 0m ? (int)Math.Ceiling(remaining / monthly) : null);
            bool completed = target > 0m && current >= target;

            return new GoalSummaryDto(g, target, current, remaining, progressPct, monthsToFinish, completed);
        }).ToList();
    }

    public static List<CashflowPointDto> GetCashflowHistory(VaultState state, string endMonthKey, int count = 6)
    {
        return BuildCashflowHistory(endMonthKey, count, m => GetMonthlySummary(state, m));
    }

    private static List<CashflowPointDto> BuildCashflowHistory(
        string endMonthKey, int count, Func<string, MonthlySummaryDto> getSummary)
    {
        int n = Math.Max(1, count);
        var list = new List<CashflowPointDto>(n);
        for (int i = n - 1; i >= 0; i--)
        {
            string mKey = AddMonths(endMonthKey, -i);
            MonthlySummaryDto summary = getSummary(mKey);
            list.Add(new CashflowPointDto(
                mKey,
                FormatMonthLabel(mKey, shortFormat: true),
                summary.TotalIncome,
                summary.TotalExpense,
                summary.Balance));
        }
        return list;
    }

    public static FinancialHealthDto GetFinancialHealthAndInsights(VaultState state, string monthKey)
    {
        MonthlySummaryDto summary = GetMonthlySummary(state, monthKey);
        EmergencyFundSummaryDto ef = GetEmergencyFundSummary(state, monthKey);
        List<CardSummaryDto> cards = state.Cards.Select(c => GetCardSummary(state, c.Id, monthKey)!).ToList();
        AllCardsMonthProjectionDto? nextMonthProj = GetAllCardsFutureProjection(state, AddMonths(monthKey, 1), 1).FirstOrDefault();
        return BuildFinancialHealthAndInsights(monthKey, summary, ef, cards, nextMonthProj);
    }

    private static FinancialHealthDto BuildFinancialHealthAndInsights(
        string monthKey,
        MonthlySummaryDto summary,
        EmergencyFundSummaryDto ef,
        List<CardSummaryDto> cards,
        AllCardsMonthProjectionDto? nextMonthProj)
    {
        var insights = new List<InsightDto>();

        int savingsPts = 0;
        if (summary.TotalIncome > 0m)
        {
            if (summary.SavingsRate >= 20m) savingsPts = 35;
            else if (summary.SavingsRate > 0m) savingsPts = (int)Math.Round((summary.SavingsRate / 20m) * 35m, MidpointRounding.AwayFromZero);
        }

        List<CategorySpendingDto> budgeted = summary.ByCategory.Where(c => c.Limit > 0m).ToList();
        List<CategorySpendingDto> overCats = budgeted.Where(c => c.Status == "over").ToList();
        List<CategorySpendingDto> warnCats = budgeted.Where(c => c.Status == "warning").ToList();

        int budgetPts = 25;
        if (budgeted.Count > 0)
        {
            budgetPts = Math.Max(0, 25 - (overCats.Count * 6 + warnCats.Count * 2));
        }

        int efPts = ef.TargetAmount > 0m
            ? Math.Min(25, (int)Math.Round((ef.ProgressPct / 100m) * 25m, MidpointRounding.AwayFromZero))
            : 0;

        decimal maxUtil = 0m;
        string highCardName = "";
        foreach (CardSummaryDto cs in cards)
        {
            if (cs.UtilizationPct > maxUtil)
            {
                maxUtil = cs.UtilizationPct;
                highCardName = cs.Card.Name;
            }
        }

        int cardPts = 15;
        if (maxUtil > 85m) cardPts = 3;
        else if (maxUtil > 70m) cardPts = 8;
        else if (maxUtil > 50m) cardPts = 12;

        bool hasData = summary.TransactionsCount > 0 || ef.CurrentAmount > 0m;
        int score = hasData ? Math.Clamp(savingsPts + budgetPts + efPts + cardPts, 0, 100) : 0;

        string classification = !hasData ? "Sem dados"
            : score >= 80 ? "Excelente"
            : score >= 60 ? "Saudável"
            : score >= 40 ? "Atenção"
            : "Crítico";

        if (summary.TotalIncome > 0m)
        {
            if (summary.Balance < 0m)
            {
                insights.Add(new InsightDto("danger", "Gastos acima da receita no mês",
                    $"Você gastou {FormatCurrency(Math.Abs(summary.Balance))} a mais do que recebeu neste mês. Revise despesas variáveis imediatamente."));
            }
            else if (summary.SavingsRate >= 20m)
            {
                insights.Add(new InsightDto("positive", $"Ótima taxa de economia ({summary.SavingsRate:N1}%)",
                    "Você está poupando acima da meta recomendada de 20% da renda mensal."));
            }
            else
            {
                insights.Add(new InsightDto("warning", "Margem de poupança abaixo de 20%",
                    $"Sua economia atual está em {summary.SavingsRate:N1}%. Pequenos cortes em Estilo de Vida podem liberar espaço para suas metas."));
            }
        }

        foreach (CategorySpendingDto c in overCats.Take(2))
        {
            insights.Add(new InsightDto("danger", $"{c.Category.Name} estourou o limite",
                $"Gasto de {FormatCurrency(c.Spent)} para um limite de {FormatCurrency(c.Limit)} ({Math.Round(c.Pct)}%)."));
        }

        if (overCats.Count == 0 && warnCats.Count > 0)
        {
            CategorySpendingDto w = warnCats[0];
            insights.Add(new InsightDto("warning", $"{w.Category.Name} perto do limite",
                $"Já consumiu {Math.Round(w.Pct)}% do limite mensal ({FormatCurrency(w.Spent)} de {FormatCurrency(w.Limit)})."));
        }

        if (summary.TotalIncome > 0m && summary.Buckets["estilo_vida"].IsOver)
        {
            BucketSummaryDto est = summary.Buckets["estilo_vida"];
            insights.Add(new InsightDto("warning", "Estilo de Vida acima do planejado",
                $"Consome {est.ActualPctOfIncome:N1}% da sua renda (meta: {est.TargetPct}%)."));
        }

        if (maxUtil >= 70m && !string.IsNullOrEmpty(highCardName))
        {
            insights.Add(new InsightDto(maxUtil >= 85m ? "danger" : "warning",
                $"Uso elevado no cartão {highCardName}",
                $"{Math.Round(maxUtil)}% do limite total está comprometido com faturas em aberto e parcelas futuras."));
        }

        if (nextMonthProj is not null && summary.TotalIncome > 0m && nextMonthProj.Total > summary.TotalIncome * 0.35m)
        {
            insights.Add(new InsightDto("info", "Faturas futuras pesadas no próximo mês",
                $"Já existem {FormatCurrency(nextMonthProj.Total)} em parcelas comprometidas para {nextMonthProj.Label}."));
        }

        if (ef.TargetAmount > 0m && ef.MonthsCovered < 3m)
        {
            insights.Add(new InsightDto("info", "Fortaleça sua reserva de emergência",
                $"Sua reserva cobre {ef.MonthsCovered:N1} meses de gastos essenciais. O ideal mínimo inicial são 3 a 6 meses."));
        }

        if (insights.Count == 0)
        {
            insights.Add(new InsightDto("info", "Comece lançando suas movimentações",
                "Registre suas receitas, contas fixas e gastos no cartão para receber diagnósticos automáticos no servidor C#."));
        }

        return new FinancialHealthDto(
            score,
            classification,
            new HealthBreakdownDto(savingsPts, budgetPts, efPts, cardPts),
            insights);
    }

    public static List<TransactionModel> CloneFixedTransactionsFromPreviousMonth(VaultState state, string targetMonthKey)
    {
        string prevMonth = AddMonths(targetMonthKey, -1);
        List<TransactionModel> prevFixed = state.Transactions
            .Where(tx => tx.BillingMonth == prevMonth && tx.Nature == "fixa" && tx.InstallmentTotal == 1)
            .ToList();

        List<TransactionModel> existing = GetMonthTransactions(state, targetMonthKey);
        TryParseMonthKey(targetMonthKey, out int targetYear, out int targetMonth);
        int maxDay = DateTime.DaysInMonth(targetYear, targetMonth);

        var created = new List<TransactionModel>();
        foreach (TransactionModel src in prevFixed)
        {
            bool exists = existing.Any(t =>
                t.Type == src.Type &&
                string.Equals(t.Description, src.Description, StringComparison.OrdinalIgnoreCase) &&
                t.CategoryId == src.CategoryId &&
                RoundCents(t.Amount) == RoundCents(src.Amount));

            if (exists) continue;

            int srcDay = DateOnly.TryParseExact(src.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d)
                ? d.Day
                : 1;
            int clampedDay = Math.Clamp(srcDay, 1, maxDay);
            string newDate = $"{targetYear:D4}-{targetMonth:D2}-{clampedDay:D2}";

            created.Add(new TransactionModel
            {
                Id = GenerateId("tx"),
                Type = src.Type,
                Description = src.Description,
                Amount = RoundCents(src.Amount),
                Date = newDate,
                BillingMonth = targetMonthKey,
                CategoryId = src.CategoryId,
                Nature = "fixa",
                PaymentMethod = src.PaymentMethod,
                CardId = src.CardId,
                InstallmentGroupId = null,
                InstallmentNumber = 1,
                InstallmentTotal = 1,
                Notes = src.Notes
            });
        }

        return created;
    }

    public static MonthComparisonDto GetMonthComparison(VaultState state, string monthKey)
    {
        MonthlySummaryDto current = GetMonthlySummary(state, monthKey);
        MonthlySummaryDto prev = GetMonthlySummary(state, AddMonths(monthKey, -1));

        decimal? incomeDelta = prev.TotalIncome > 0m
            ? RoundCents(((current.TotalIncome - prev.TotalIncome) / prev.TotalIncome) * 100m)
            : null;
        decimal? expenseDelta = prev.TotalExpense > 0m
            ? RoundCents(((current.TotalExpense - prev.TotalExpense) / prev.TotalExpense) * 100m)
            : null;

        return new MonthComparisonDto(
            prev.TotalIncome,
            prev.TotalExpense,
            prev.Balance,
            incomeDelta,
            expenseDelta);
    }

    public static OpenFinanceStatusDto BuildOpenFinanceStatus(VaultState state)
    {
        OpenFinanceConfigModel cfg = state.OpenFinance ?? new OpenFinanceConfigModel();
        bool hasCreds = !string.IsNullOrWhiteSpace(cfg.ClientId) && !string.IsNullOrWhiteSpace(cfg.ClientSecret);
        string masked = "";
        if (hasCreds)
        {
            masked = cfg.ClientId.Length <= 4
                ? new string('*', cfg.ClientId.Length)
                : new string('*', Math.Min(12, cfg.ClientId.Length - 4)) + cfg.ClientId[^4..];
        }
        return new OpenFinanceStatusDto(hasCreds, masked, cfg.Connections ?? []);
    }

    public static List<MissingInstallmentProposalDto> DetectMissingInstallments(VaultState state)
    {
        var cardMap = state.Cards.ToDictionary(c => c.Id, StringComparer.Ordinal);

        var candidates = state.Transactions
            .Where(t => t.Type == "expense" && t.PaymentMethod == "credito" && t.InstallmentTotal > 1 && !string.IsNullOrWhiteSpace(t.CardId))
            .GroupBy(t => !string.IsNullOrWhiteSpace(t.InstallmentGroupId)
                ? t.InstallmentGroupId!
                : $"{t.CardId}|{StripInstallmentSuffix(t.Description).ToUpperInvariant()}|{t.InstallmentTotal}", StringComparer.Ordinal);

        var proposals = new List<MissingInstallmentProposalDto>();

        foreach (var grp in candidates)
        {
            List<TransactionModel> list = grp.OrderBy(t => t.InstallmentNumber).ToList();
            int total = list.Max(t => t.InstallmentTotal);
            int minKnown = list.Min(t => t.InstallmentNumber);
            var knownNums = list.Select(t => t.InstallmentNumber).ToHashSet();

            TransactionModel anchor = list.OrderByDescending(t => t.InstallmentNumber).First();
            if (!TryParseMonthKey(anchor.BillingMonth, out _, out _)) continue;

            var missingPairs = new List<(int Num, string Month)>();

            for (int n = minKnown; n <= total; n++)
            {
                if (knownNums.Contains(n)) continue;
                string bm = AddMonths(anchor.BillingMonth, n - anchor.InstallmentNumber);
                missingPairs.Add((n, bm));
            }

            if (missingPairs.Count == 0) continue;

            missingPairs.Sort(static (a, b) =>
            {
                int cmp = string.CompareOrdinal(a.Month, b.Month);
                return cmp != 0 ? cmp : a.Num.CompareTo(b.Num);
            });

            var missingNums = missingPairs.Select(static x => x.Num).ToList();
            var missingMonths = missingPairs.Select(static x => x.Month).ToList();

            string cardName = cardMap.TryGetValue(anchor.CardId!, out CreditCardModel? card) ? card.Name : "Cartão";
            proposals.Add(new MissingInstallmentProposalDto(
                grp.Key,
                StripInstallmentSuffix(anchor.Description),
                anchor.CardId!,
                cardName,
                RoundCents(anchor.Amount),
                total,
                missingNums,
                missingMonths,
                anchor.CategoryId));
        }

        return proposals;
    }

    public static int ProjectMissingInstallments(VaultState state, string? groupKey = null)
    {
        List<MissingInstallmentProposalDto> proposals = DetectMissingInstallments(state);
        if (!string.IsNullOrWhiteSpace(groupKey))
        {
            proposals = proposals.Where(p => string.Equals(p.GroupKey, groupKey, StringComparison.Ordinal)).ToList();
        }

        var existingExtIds = new HashSet<string>(
            state.Transactions.Where(t => !string.IsNullOrWhiteSpace(t.ExternalId)).Select(t => t.ExternalId!),
            StringComparer.OrdinalIgnoreCase);

        int created = 0;
        foreach (MissingInstallmentProposalDto prop in proposals)
        {
            TransactionModel? anchor = state.Transactions
                .Where(t => t.Type == "expense" && t.PaymentMethod == "credito" && t.CardId == prop.CardId && t.InstallmentTotal == prop.InstallmentTotal)
                .FirstOrDefault(t => (!string.IsNullOrWhiteSpace(t.InstallmentGroupId) && t.InstallmentGroupId == prop.GroupKey)
                    || string.Equals($"{t.CardId}|{StripInstallmentSuffix(t.Description).ToUpperInvariant()}|{t.InstallmentTotal}", prop.GroupKey, StringComparison.Ordinal));

            if (anchor is null) continue;

            string? fitId = (!string.IsNullOrWhiteSpace(anchor.InstallmentGroupId) && anchor.InstallmentGroupId.StartsWith("ofx_grp_", StringComparison.Ordinal))
                ? anchor.InstallmentGroupId["ofx_grp_".Length..]
                : null;

            string groupId = !string.IsNullOrWhiteSpace(anchor.InstallmentGroupId)
                ? anchor.InstallmentGroupId
                : GenerateId("grp");

            if (string.IsNullOrWhiteSpace(anchor.InstallmentGroupId))
            {
                // Vincula as existentes ao mesmo grupo
                foreach (TransactionModel t in state.Transactions.Where(t =>
                    t.CardId == prop.CardId && t.InstallmentTotal == prop.InstallmentTotal &&
                    string.Equals(StripInstallmentSuffix(t.Description), prop.Description, StringComparison.OrdinalIgnoreCase)))
                {
                    t.InstallmentGroupId = groupId;
                }
            }

            for (int i = 0; i < prop.MissingNumbers.Count; i++)
            {
                int n = prop.MissingNumbers[i];
                string bm = prop.MissingBillingMonths[i];

                // Gera ExternalId compatível com OFX futuro para não duplicar caso o usuário baixe o OFX depois
                string extId = !string.IsNullOrWhiteSpace(fitId)
                    ? $"ofx_{fitId}_{bm}_{n}of{prop.InstallmentTotal}"
                    : $"proj_{groupId}_{bm}_{n}of{prop.InstallmentTotal}";

                if (existingExtIds.Contains(extId)) continue;

                state.Transactions.Add(new TransactionModel
                {
                    Id = GenerateId("tx"),
                    Type = "expense",
                    Description = $"{prop.Description} - Parcela {n}/{prop.InstallmentTotal}",
                    Amount = prop.InstallmentAmount,
                    Date = anchor.Date,
                    BillingMonth = bm,
                    CategoryId = prop.CategoryId,
                    Nature = anchor.Nature,
                    PaymentMethod = "credito",
                    CardId = prop.CardId,
                    InstallmentGroupId = groupId,
                    InstallmentNumber = n,
                    InstallmentTotal = prop.InstallmentTotal,
                    Notes = "Parcela projetada automaticamente (conciliável com OFX futuro)",
                    ExternalId = extId
                });

                existingExtIds.Add(extId);
                created++;
            }
        }

        return created;
    }

    public static LoansOverviewDto GetLoansOverview(VaultState state, string? referenceMonthKey = null)
    {
        string baseMonth = NormalizeMonthKey(referenceMonthKey);
        var items = new List<LoanSummaryDto>(state.Loans.Count);

        foreach (LoanModel loan in state.Loans)
        {
            int remaining = Math.Max(0, loan.TotalInstallments - loan.PaidInstallments);
            decimal remainingTotal = RoundCents(loan.MonthlyInstallment * remaining);
            decimal pct = loan.TotalInstallments > 0
                ? Math.Min(100m, RoundCents((decimal)loan.PaidInstallments / loan.TotalInstallments * 100m))
                : 0m;
            bool completed = remaining == 0;
            string payoffMonth;
            if (completed)
            {
                payoffMonth = "Quitado";
            }
            else
            {
                string targetMk = TryParseMonthKey(loan.StartMonth, out _, out _)
                    ? AddMonths(loan.StartMonth, Math.Max(0, loan.TotalInstallments - 1))
                    : AddMonths(baseMonth, Math.Max(0, remaining - 1));
                if (MonthDiff(baseMonth, targetMk) < 0)
                {
                    targetMk = AddMonths(baseMonth, Math.Max(0, remaining - 1));
                }
                payoffMonth = FormatMonthLabel(targetMk, shortFormat: true);
            }

            items.Add(new LoanSummaryDto(loan, remaining, remainingTotal, pct, payoffMonth, completed));
        }

        List<LoanSummaryDto> active = items.Where(i => !i.Completed).ToList();
        decimal totalMonthly = RoundCents(active.Sum(i => i.Loan.MonthlyInstallment));
        decimal payrollMonthly = RoundCents(active.Where(i => i.Loan.DeductFromSalary).Sum(i => i.Loan.MonthlyInstallment));
        decimal otherMonthly = RoundCents(active.Where(i => !i.Loan.DeductFromSalary).Sum(i => i.Loan.MonthlyInstallment));
        decimal totalDebt = RoundCents(active.Sum(i => i.RemainingTotal));

        string strategy;
        if (active.Count == 0)
        {
            strategy = "Nenhum empréstimo ativo no momento. Mantenha seus aportes na Reserva de Emergência e Metas.";
        }
        else
        {
            LoanSummaryDto? highestRate = active.OrderByDescending(i => i.Loan.MonthlyInterestRatePct).ThenBy(i => i.RemainingTotal).First();
            LoanSummaryDto? smallestDebt = active.OrderBy(i => i.RemainingTotal).First();

            strategy = highestRate.Loan.MonthlyInterestRatePct > 0m
                ? $"Método Avalanche: priorize amortizar \"{highestRate.Loan.Name}\" primeiro (maior taxa: {highestRate.Loan.MonthlyInterestRatePct:N2}% a.m., saldo restante {FormatCurrency(highestRate.RemainingTotal)})."
                : $"Método Bola de Neve: priorize quitar \"{smallestDebt.Loan.Name}\" primeiro (menor saldo: {FormatCurrency(smallestDebt.RemainingTotal)}) para liberar {FormatCurrency(smallestDebt.Loan.MonthlyInstallment)}/mês no orçamento.";
        }

        return new LoansOverviewDto(active.Count, totalMonthly, totalDebt, items, strategy, payrollMonthly, otherMonthly);
    }

    public static decimal GetProjectedLoanBurdenForMonth(VaultState state, string startMonthKey, int monthOffset)
    {
        (decimal payroll, decimal other) = GetProjectedLoanSplitForMonth(state, startMonthKey, monthOffset);
        return RoundCents(payroll + other);
    }

    public static (decimal Payroll, decimal Other) GetProjectedLoanSplitForMonth(VaultState state, string startMonthKey, int monthOffset)
    {
        if (monthOffset < 0) return (0m, 0m);
        decimal payroll = 0m;
        decimal other = 0m;
        foreach (LoanModel loan in state.Loans)
        {
            int remaining = Math.Max(0, loan.TotalInstallments - loan.PaidInstallments);
            if (monthOffset < remaining)
            {
                if (loan.DeductFromSalary) payroll += loan.MonthlyInstallment;
                else other += loan.MonthlyInstallment;
            }
        }
        return (RoundCents(payroll), RoundCents(other));
    }

    public static SavingsPlanDto GetSavingsPlan(VaultState state, string startMonthKey)
    {
        string m0 = NormalizeMonthKey(startMonthKey);
        var summaryCache = new Dictionary<string, MonthlySummaryDto>(StringComparer.Ordinal);
        MonthlySummaryDto GetCached(string mk)
        {
            if (!summaryCache.TryGetValue(mk, out MonthlySummaryDto? s))
            {
                s = GetMonthlySummary(state, mk);
                summaryCache[mk] = s;
            }
            return s;
        }

        List<AllCardsMonthProjectionDto> cardProj = GetAllCardsFutureProjection(state, m0, 12);
        EmergencyFundSummaryDto ef = BuildEmergencyFundSummary(state, m0, GetCached);
        List<MissingInstallmentProposalDto> missing = DetectMissingInstallments(state);
        return BuildSavingsPlan(state, m0, GetCached, txByMonth: null, cardProj, ef, missing);
    }

    private static SavingsPlanDto BuildSavingsPlan(
        VaultState state,
        string m0,
        Func<string, MonthlySummaryDto> getSummary,
        Dictionary<string, List<TransactionModel>>? txByMonth,
        List<AllCardsMonthProjectionDto> cardProj,
        EmergencyFundSummaryDto ef,
        List<MissingInstallmentProposalDto> missing)
    {
        FinancialProfileModel profile = state.Profile ?? new FinancialProfileModel();
        MonthlySummaryDto curSummary = getSummary(m0);

        decimal grossSalary = profile.MonthlySalary > 0m ? RoundCents(profile.MonthlySalary) : curSummary.GrossIncome;
        if (grossSalary <= 0m)
        {
            var recentIncomes = new List<decimal>();
            for (int i = 1; i <= 3; i++)
            {
                decimal inc = getSummary(AddMonths(m0, -i)).GrossIncome;
                if (inc > 0m) recentIncomes.Add(inc);
            }
            if (recentIncomes.Count > 0) grossSalary = RoundCents(recentIncomes.Average());
        }

        (decimal m0Payroll, _) = GetProjectedLoanSplitForMonth(state, m0, 0);
        decimal effectiveIncome = Math.Max(0m, RoundCents(grossSalary - m0Payroll));

        int targetPct = Math.Clamp(profile.TargetSavingsRatePct, 1, 80);
        decimal recommendedSavings = RoundCents(effectiveIncome * targetPct / 100m);

        List<TransactionModel> m0Txs = txByMonth is not null
            ? txByMonth.GetValueOrDefault(m0) ?? []
            : state.Transactions.Where(t => t.BillingMonth == m0).ToList();

        decimal fixedOutsideCard = profile.MonthlyFixedOutsideCard > 0m
            ? RoundCents(profile.MonthlyFixedOutsideCard)
            : RoundCents(m0Txs
                .Where(t => t.Type == "expense" && t.Nature == "fixa" && t.PaymentMethod != "credito")
                .Sum(t => t.Amount));

        var points = new List<MonthlyProjectionPointDto>(12);
        decimal cumulative = 0m;

        for (int i = 0; i < 12; i++)
        {
            string mk = cardProj[i].MonthKey;
            decimal cardBill = cardProj[i].Total;
            (decimal payrollBill, decimal otherLoanBill) = GetProjectedLoanSplitForMonth(state, m0, i);
            decimal projectedNetIncome = Math.Max(0m, RoundCents(grossSalary - payrollBill));
            decimal uncovered = Math.Max(0m, RoundCents(payrollBill - grossSalary));
            decimal surplus = RoundCents(projectedNetIncome - cardBill - otherLoanBill - fixedOutsideCard - uncovered);
            if (surplus > 0m) cumulative = RoundCents(cumulative + surplus);

            points.Add(new MonthlyProjectionPointDto(
                mk,
                cardProj[i].Label,
                projectedNetIncome,
                cardBill,
                otherLoanBill,
                fixedOutsideCard,
                surplus,
                recommendedSavings,
                cumulative,
                payrollBill));
        }

        decimal currentCommitted = points.Count > 0
            ? RoundCents(points[0].ProjectedCardBill + points[0].ProjectedLoans + points[0].ProjectedFixedOther)
            : 0m;
        decimal avgSurplus = points.Count > 0 ? RoundCents(points.Average(p => p.ProjectedSurplus)) : 0m;

        decimal saveCapacity = avgSurplus > 0m ? avgSurplus : 0m;
        int? monthsToEf = ef.Remaining <= 0m
            ? 0
            : (saveCapacity > 0m ? (int)Math.Ceiling(ef.Remaining / saveCapacity) : null);

        var actionPlan = new List<InsightDto>();
        if (m0Payroll > 0m)
        {
            actionPlan.Add(new InsightDto("info", $"Consignado descontado no salário: -{FormatCurrency(m0Payroll)}/mês",
                $"Seu salário bruto base ({FormatCurrency(grossSalary)}) é ajustado automaticamente para {FormatCurrency(effectiveIncome)} líquidos em {FormatMonthLabel(m0, true)} antes dos demais gastos."));
        }
        if (effectiveIncome <= 0m)
        {
            actionPlan.Add(new InsightDto("info",
                m0Payroll > 0m ? "Informe seu salário para calcular a receita líquida" : "Informe seu salário líquido mensal",
                "Preencha seu salário no Planejador ao lado para calcular quanto você deve guardar por mês e projetar os próximos 12 meses."));
        }
        else
        {
            actionPlan.Add(new InsightDto("info", $"Meta de poupança: {FormatCurrency(recommendedSavings)}/mês ({targetPct}%)",
                $"Separando {targetPct}% logo ao receber o salário de {FormatCurrency(effectiveIncome)}, você acumularia {FormatCurrency(recommendedSavings * 12)} em 12 meses."));

            if (points[0].ProjectedSurplus < recommendedSavings)
            {
                decimal gap = RoundCents(recommendedSavings - points[0].ProjectedSurplus);
                actionPlan.Add(new InsightDto("warning", $"Déficit de {FormatCurrency(gap)} neste mês para bater a meta",
                    $"Seus compromissos atuais ({FormatCurrency(currentCommitted)}) consomem {RoundCents(currentCommitted / effectiveIncome * 100m):N1}% do salário. Reduza gastos variáveis no cartão ou antecipe a quitação de parcelas."));
            }
            else
            {
                actionPlan.Add(new InsightDto("positive", "Salário comporta a meta de economia neste mês",
                    $"Sua sobra projetada em {points[0].Label} é de {FormatCurrency(points[0].ProjectedSurplus)}, acima da meta de {FormatCurrency(recommendedSavings)}."));
            }

            MonthlyProjectionPointDto? reliefMonth = points.Skip(1).FirstOrDefault(p => p.ProjectedSurplus >= recommendedSavings && points[0].ProjectedSurplus < recommendedSavings);
            if (reliefMonth is not null)
            {
                actionPlan.Add(new InsightDto("positive", $"Ponto de virada previsto em {reliefMonth.Label}",
                    $"Com a queda das parcelas, sua sobra mensal sobe para {FormatCurrency(reliefMonth.ProjectedSurplus)} a partir de {reliefMonth.Label}."));
            }
        }

        if (missing.Count > 0)
        {
            int countMissing = missing.Sum(m => m.MissingNumbers.Count);
            actionPlan.Add(new InsightDto("warning", $"{countMissing} parcela(s) intermediária(s) não importada(s)",
                "Detectamos lacunas em compras parceladas do cartão. Clique em \"Projetar Parcelas Faltantes\" na aba Cartões para que a projeção de 12 meses reflita o compromisso real."));
        }

        return new SavingsPlanDto(
            effectiveIncome,
            targetPct,
            recommendedSavings,
            currentCommitted,
            avgSurplus,
            monthsToEf,
            points,
            actionPlan);
    }

    private static string StripInstallmentSuffix(string description)
    {
        string s = (description ?? "").Trim();
        s = InstallmentSuffixRegex().Replace(s, "").Trim();
        return string.IsNullOrEmpty(s) ? (description ?? "").Trim() : s;
    }

    [GeneratedRegex("\\s*-\\s*(?:Parcela\\s+)?\\d{1,2}\\s*/\\s*\\d{1,2}\\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallmentSuffixRegex();

    public static List<string> GetActiveMonths(VaultState state)
    {
        var parsed = new List<(int Year, int Month, string Key)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (TransactionModel tx in state.Transactions)
        {
            if (!string.IsNullOrWhiteSpace(tx.BillingMonth) && TryParseMonthKey(tx.BillingMonth, out int y, out int m))
            {
                string canonical = $"{y:D4}-{m:D2}";
                if (seen.Add(canonical))
                {
                    parsed.Add((y, m, canonical));
                }
            }
        }
        parsed.Sort(static (a, b) => a.Year != b.Year ? a.Year.CompareTo(b.Year) : a.Month.CompareTo(b.Month));
        return parsed.Select(static x => x.Key).ToList();
    }

    public static string ResolveSuggestedActiveMonth(VaultState state, string currentMonthKey)
    {
        return ResolveSuggestedActiveMonth(state, currentMonthKey, GetActiveMonths(state));
    }

    private static string ResolveSuggestedActiveMonth(VaultState state, string currentMonthKey, List<string> orderedActiveMonths)
    {
        string mKey = NormalizeMonthKey(currentMonthKey);
        if (state.Transactions.Any(t => t.BillingMonth == mKey))
        {
            return mKey;
        }

        if (orderedActiveMonths.Count == 0)
        {
            return mKey;
        }

        string? nextOrSame = orderedActiveMonths.FirstOrDefault(m => MonthDiff(mKey, m) >= 0);
        return nextOrSame ?? orderedActiveMonths[^1];
    }

    public static OverviewResponseDto BuildOverview(VaultState state, string monthKey)
    {
        string mKey = NormalizeMonthKey(monthKey);

        var txByMonth = new Dictionary<string, List<TransactionModel>>(StringComparer.Ordinal);
        var cardTxsByCardId = new Dictionary<string, List<TransactionModel>>(state.Cards.Count, StringComparer.Ordinal);
        foreach (CreditCardModel c in state.Cards)
        {
            cardTxsByCardId[c.Id] = [];
        }

        foreach (TransactionModel tx in state.Transactions)
        {
            if (!txByMonth.TryGetValue(tx.BillingMonth, out List<TransactionModel>? monthList))
            {
                monthList = [];
                txByMonth[tx.BillingMonth] = monthList;
            }
            monthList.Add(tx);

            if (tx.Type == "expense" && tx.PaymentMethod == "credito" && tx.CardId is not null
                && cardTxsByCardId.TryGetValue(tx.CardId, out List<TransactionModel>? cardList))
            {
                cardList.Add(tx);
            }
        }

        var summaryCache = new Dictionary<string, MonthlySummaryDto>(StringComparer.Ordinal);
        MonthlySummaryDto GetCachedSummary(string mk)
        {
            if (!summaryCache.TryGetValue(mk, out MonthlySummaryDto? cached))
            {
                List<TransactionModel> mTxs = txByMonth.TryGetValue(mk, out List<TransactionModel>? found) ? found : [];
                cached = ComputeMonthlySummary(state, mk, mTxs);
                summaryCache[mk] = cached;
            }
            return cached;
        }

        List<TransactionModel> monthTxs = txByMonth.TryGetValue(mKey, out List<TransactionModel>? curList)
            ? curList.OrderByDescending(static tx => tx.Date, StringComparer.Ordinal).ToList()
            : [];

        MonthlySummaryDto currentSummary = GetCachedSummary(mKey);
        MonthlySummaryDto prevSummary = GetCachedSummary(AddMonths(mKey, -1));
        MonthComparisonDto comparison = new(
            prevSummary.TotalIncome,
            prevSummary.TotalExpense,
            prevSummary.Balance,
            prevSummary.TotalIncome > 0m ? RoundCents(((currentSummary.TotalIncome - prevSummary.TotalIncome) / prevSummary.TotalIncome) * 100m) : null,
            prevSummary.TotalExpense > 0m ? RoundCents(((currentSummary.TotalExpense - prevSummary.TotalExpense) / prevSummary.TotalExpense) * 100m) : null);

        List<CardSummaryDto> cards = state.Cards
            .Select(c => BuildCardSummary(state, c, mKey, cardTxsByCardId[c.Id]))
            .ToList();

        List<AllCardsMonthProjectionDto> futureProjection = BuildAllCardsFutureProjection(state, mKey, 12, cardTxsByCardId);
        AllCardsMonthProjectionDto? nextMonthCardProj = futureProjection.Count > 1 ? futureProjection[1] : null;
        EmergencyFundSummaryDto ef = BuildEmergencyFundSummary(state, mKey, GetCachedSummary);
        List<CashflowPointDto> cashflow = BuildCashflowHistory(mKey, 6, GetCachedSummary);
        FinancialHealthDto health = BuildFinancialHealthAndInsights(mKey, currentSummary, ef, cards, nextMonthCardProj);
        LoansOverviewDto loans = GetLoansOverview(state, mKey);
        List<MissingInstallmentProposalDto> missing = DetectMissingInstallments(state);
        SavingsPlanDto savingsPlan = BuildSavingsPlan(state, mKey, GetCachedSummary, txByMonth, futureProjection, ef, missing);
        List<string> activeMonths = GetActiveMonths(state);
        string suggestedActiveMonth = ResolveSuggestedActiveMonth(state, mKey, activeMonths);
        List<GoalSummaryDto> goals = GetGoalsSummary(state);
        List<RecurringBillStatusDto> recurring = BuildRecurringBillsStatus(state, mKey, monthTxs);
        NetWorthSummaryDto netWorth = BuildNetWorthSummary(state, ef, goals, loans, cards);

        return new OverviewResponseDto(
            mKey,
            FormatMonthLabel(mKey, shortFormat: false),
            state.Theme,
            state.Transactions.Count > 0,
            state.BudgetRule,
            state.Categories,
            monthTxs,
            currentSummary,
            comparison,
            cards,
            futureProjection,
            ef,
            goals,
            cashflow,
            health,
            state.CategorizationRules,
            BuildOpenFinanceStatus(state),
            loans,
            missing,
            state.Profile ?? new FinancialProfileModel(),
            savingsPlan,
            suggestedActiveMonth,
            activeMonths,
            state.Accounts.ToList(),
            recurring,
            netWorth);
    }

    public static string NormalizeTags(string? rawTags)
    {
        if (string.IsNullOrWhiteSpace(rawTags)) return "";
        string[] parts = rawTags.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var unique = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string p in parts)
        {
            string clean = p.Trim().TrimStart('#').Trim();
            if (string.IsNullOrEmpty(clean)) continue;
            if (clean.Length > 24) clean = clean[..24];
            if (seen.Add(clean))
            {
                unique.Add(clean);
                if (unique.Count >= 6) break;
            }
        }
        return string.Join(", ", unique);
    }

    public static BankAccountModel ValidateAndBuildBankAccount(string id, BankAccountInput input)
    {
        string name = (input.Name ?? "").Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 60)
        {
            throw new ArgumentException("O nome da conta deve ter entre 1 e 60 caracteres.");
        }
        string type = input.AccountType is "checking" or "savings" or "investment" or "cash"
            ? input.AccountType
            : "checking";
        if (Math.Abs(input.Balance) > 999_999_999m)
        {
            throw new ArgumentException("Saldo fora do limite permitido.");
        }
        string color = !string.IsNullOrWhiteSpace(input.Color) && input.Color.Trim().StartsWith('#') && input.Color.Trim().Length <= 9
            ? input.Color.Trim()
            : "#0d9488";

        return new BankAccountModel
        {
            Id = id,
            Name = name,
            AccountType = type,
            Balance = RoundCents(input.Balance),
            Color = color
        };
    }

    public static RecurringBillModel ValidateAndBuildRecurringBill(string id, RecurringBillInput input, List<CategoryModel> categories)
    {
        string desc = (input.Description ?? "").Trim();
        if (string.IsNullOrEmpty(desc) || desc.Length > 100)
        {
            throw new ArgumentException("A descrição da recorrência deve ter entre 1 e 100 caracteres.");
        }
        if (input.Amount <= 0m || input.Amount > 999_999_999m)
        {
            throw new ArgumentException("O valor da recorrência deve ser maior que zero.");
        }
        string type = input.Type == "income" ? "income" : "expense";
        if (!categories.Any(c => c.Id == input.CategoryId && c.Type == type))
        {
            throw new ArgumentException("Categoria inválida para o tipo da recorrência.");
        }
        string pay = input.PaymentMethod is "pix" or "debito" or "dinheiro" ? input.PaymentMethod : "pix";
        int dueDay = Math.Clamp(input.DueDay, 1, 31);

        return new RecurringBillModel
        {
            Id = id,
            Description = desc,
            Amount = RoundCents(input.Amount),
            Type = type,
            CategoryId = input.CategoryId,
            DueDay = dueDay,
            PaymentMethod = pay,
            Tags = NormalizeTags(input.Tags),
            Active = input.Active
        };
    }

    public static List<RecurringBillStatusDto> BuildRecurringBillsStatus(VaultState state, string monthKey, List<TransactionModel>? monthTxs = null)
    {
        string mKey = NormalizeMonthKey(monthKey);
        List<TransactionModel> txs = monthTxs ?? GetMonthTransactions(state, mKey);
        TryParseMonthKey(mKey, out int y, out int m);
        int maxDay = DateTime.DaysInMonth(y, m);
        string todayIso = DateOnly.FromDateTime(DateTime.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var result = new List<RecurringBillStatusDto>(state.RecurringBills.Count);
        foreach (RecurringBillModel bill in state.RecurringBills.Where(b => b.Active).OrderBy(b => b.DueDay))
        {
            int day = Math.Min(Math.Clamp(bill.DueDay, 1, 31), maxDay);
            string dueIso = $"{y:D4}-{m:D2}-{day:D2}";
            TransactionModel? matched = txs.FirstOrDefault(tx =>
                tx.RecurringId == bill.Id ||
                (tx.Type == bill.Type && string.Equals(tx.Description, bill.Description, StringComparison.OrdinalIgnoreCase)));
            bool paid = matched is not null;
            bool overdue = !paid && string.CompareOrdinal(dueIso, todayIso) < 0;
            result.Add(new RecurringBillStatusDto(bill, paid, matched?.Id, dueIso, overdue));
        }
        return result;
    }

    public static TransactionModel PayRecurringBillInMonth(VaultState state, string billId, string? monthKey)
    {
        RecurringBillModel bill = state.RecurringBills.FirstOrDefault(b => b.Id == billId)
            ?? throw new KeyNotFoundException("Conta recorrente não encontrada.");
        string mKey = NormalizeMonthKey(monthKey);
        List<TransactionModel> monthTxs = GetMonthTransactions(state, mKey);
        TransactionModel? existing = monthTxs.FirstOrDefault(tx =>
            tx.RecurringId == bill.Id ||
            (tx.Type == bill.Type && string.Equals(tx.Description, bill.Description, StringComparison.OrdinalIgnoreCase)));
        if (existing is not null)
        {
            return existing;
        }

        TryParseMonthKey(mKey, out int y, out int m);
        int day = Math.Min(Math.Clamp(bill.DueDay, 1, 31), DateTime.DaysInMonth(y, m));
        string catId = state.Categories.Any(c => c.Id == bill.CategoryId && c.Type == bill.Type)
            ? bill.CategoryId
            : state.Categories.First(c => c.Type == bill.Type).Id;

        var tx = new TransactionModel
        {
            Id = GenerateId("tx"),
            Type = bill.Type,
            Description = bill.Description,
            Amount = RoundCents(bill.Amount),
            Date = $"{y:D4}-{m:D2}-{day:D2}",
            BillingMonth = mKey,
            CategoryId = catId,
            Nature = "fixa",
            PaymentMethod = bill.PaymentMethod,
            CardId = null,
            InstallmentNumber = 1,
            InstallmentTotal = 1,
            Notes = "Gerado de conta recorrente",
            Tags = NormalizeTags(bill.Tags),
            RecurringId = bill.Id
        };
        state.Transactions.Add(tx);
        return tx;
    }

    public static NetWorthSummaryDto BuildNetWorthSummary(
        VaultState state,
        EmergencyFundSummaryDto ef,
        List<GoalSummaryDto> goals,
        LoansOverviewDto loans,
        List<CardSummaryDto> cards)
    {
        decimal accountsBal = RoundCents(state.Accounts.Sum(a => a.Balance));
        decimal efBal = RoundCents(ef.CurrentAmount);
        decimal goalsBal = RoundCents(goals.Sum(g => g.CurrentAmount));
        decimal totalAssets = RoundCents(accountsBal + efBal + goalsBal);

        decimal loansDebt = RoundCents(loans.TotalRemainingDebt);
        decimal cardsDebt = RoundCents(cards.Sum(c => c.UsedLimit));
        decimal totalLiabilities = RoundCents(loansDebt + cardsDebt);

        return new NetWorthSummaryDto(
            accountsBal,
            efBal,
            goalsBal,
            totalAssets,
            loansDebt,
            cardsDebt,
            totalLiabilities,
            RoundCents(totalAssets - totalLiabilities));
    }

    public static string ExportTransactionsCsv(VaultState state, string? monthKey)
    {
        Dictionary<string, string> catMap = state.Categories.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);
        Dictionary<string, string> cardMap = state.Cards.ToDictionary(c => c.Id, c => c.Name, StringComparer.Ordinal);

        IEnumerable<TransactionModel> rows = state.Transactions;
        if (!string.IsNullOrWhiteSpace(monthKey))
        {
            string m = NormalizeMonthKey(monthKey);
            rows = rows.Where(tx => tx.BillingMonth == m);
        }

        var sb = new StringBuilder();
        sb.Append('\uFEFF');
        sb.AppendLine("Data;Mês Fatura/Competência;Tipo;Descrição;Categoria;Natureza;Meio de Pagamento;Cartão;Parcela;Valor (R$);Observações");

        foreach (TransactionModel tx in rows.OrderBy(t => t.Date, StringComparer.Ordinal))
        {
            string dateBr = DateOnly.TryParseExact(tx.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly d)
                ? d.ToString("dd/MM/yyyy", PtBr)
                : tx.Date;

            string payLabel = tx.PaymentMethod switch
            {
                "pix" => "Pix",
                "debito" => "Débito",
                "dinheiro" => "Dinheiro",
                "credito" => "Cartão de Crédito",
                _ => tx.PaymentMethod
            };

            string parcela = tx.InstallmentTotal > 1 ? $"{tx.InstallmentNumber}/{tx.InstallmentTotal}" : "À vista";
            string amountBr = RoundCents(tx.Amount).ToString("N2", PtBr);

            string[] cells =
            [
                dateBr,
                tx.BillingMonth,
                tx.Type == "income" ? "Receita" : "Despesa",
                tx.Description,
                catMap.GetValueOrDefault(tx.CategoryId, "Outros"),
                tx.Nature == "fixa" ? "Fixa" : "Variável",
                payLabel,
                tx.CardId is not null ? cardMap.GetValueOrDefault(tx.CardId, "") : "",
                parcela,
                amountBr,
                tx.Notes
            ];

            sb.AppendLine(string.Join(';', cells.Select(EscapeCsvCell)));
        }

        return sb.ToString();
    }

    private static string EscapeCsvCell(string? value)
    {
        string s = value ?? "";
        // Neutraliza possível fórmula injection em planilhas (=, +, -, @)
        if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@')
        {
            s = "'" + s;
        }
        if (s.Contains(';') || s.Contains('"') || s.Contains('\n') || s.Contains('\r'))
        {
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        return s;
    }

    public static (int UpdatedCount, int SkippedTypeMismatch) BatchUpdateTransactions(
        VaultState state,
        BatchUpdateTransactionsInput input)
    {
        if (input.Ids is null || input.Ids.Count == 0)
        {
            throw new ArgumentException("Selecione ao menos um lançamento.");
        }
        if (input.Ids.Count > 500)
        {
            throw new ArgumentException("Limite máximo de 500 lançamentos por alteração em lote.");
        }

        bool hasCat = !string.IsNullOrWhiteSpace(input.CategoryId);
        bool hasNat = !string.IsNullOrWhiteSpace(input.Nature);
        if (!hasCat && !hasNat)
        {
            throw new ArgumentException("Informe uma categoria ou natureza para atualizar.");
        }

        CategoryModel? targetCat = null;
        if (hasCat)
        {
            targetCat = state.Categories.FirstOrDefault(c => c.Id == input.CategoryId)
                ?? throw new ArgumentException("Categoria inválida.");
        }

        string? normalizedNature = null;
        if (hasNat)
        {
            if (input.Nature is not ("fixa" or "variavel"))
            {
                throw new ArgumentException("Natureza deve ser 'fixa' ou 'variavel'.");
            }
            normalizedNature = input.Nature;
        }

        var idSet = new HashSet<string>(input.Ids, StringComparer.Ordinal);
        int updated = 0;
        int skippedMismatch = 0;

        foreach (TransactionModel tx in state.Transactions)
        {
            if (!idSet.Contains(tx.Id)) continue;

            bool changed = false;
            if (targetCat is not null)
            {
                if (targetCat.Type != tx.Type)
                {
                    skippedMismatch++;
                }
                else if (tx.CategoryId != targetCat.Id)
                {
                    tx.CategoryId = targetCat.Id;
                    changed = true;
                }
            }

            if (normalizedNature is not null && tx.Nature != normalizedNature)
            {
                tx.Nature = normalizedNature;
                changed = true;
            }

            if (changed) updated++;
        }

        return (updated, skippedMismatch);
    }

    public static int BatchDeleteTransactions(VaultState state, BatchDeleteTransactionsInput input)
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
        return state.Transactions.RemoveAll(t => idSet.Contains(t.Id));
    }

    public static List<TransactionModel> ClearCardInvoiceMonth(VaultState state, string cardId, string? monthKey)
    {
        if (!state.Cards.Any(c => c.Id == cardId))
        {
            throw new KeyNotFoundException("Cartão não encontrado.");
        }

        string mKey = NormalizeMonthKey(monthKey);
        List<TransactionModel> removed = state.Transactions
            .Where(tx => tx.Type == "expense" && tx.PaymentMethod == "credito" && tx.CardId == cardId && tx.BillingMonth == mKey)
            .ToList();

        if (removed.Count > 0)
        {
            var idSet = new HashSet<string>(removed.Select(t => t.Id), StringComparer.Ordinal);
            state.Transactions.RemoveAll(t => idSet.Contains(t.Id));
        }

        state.PaidInvoices.Remove($"{cardId}_{mKey}");
        return removed;
    }

    public static int RestoreTransactions(VaultState state, List<TransactionModel>? transactions)
    {
        if (transactions is null || transactions.Count == 0)
        {
            throw new ArgumentException("Nenhum lançamento informado para restaurar.");
        }
        if (transactions.Count > 500)
        {
            throw new ArgumentException("Limite máximo de 500 lançamentos por restauração.");
        }

        var existingIds = new HashSet<string>(state.Transactions.Select(t => t.Id), StringComparer.Ordinal);
        int restored = 0;

        foreach (TransactionModel item in transactions)
        {
            if (string.IsNullOrWhiteSpace(item.Id) || existingIds.Contains(item.Id)) continue;
            if (item.Type is not ("income" or "expense")) continue;
            if (item.Amount <= 0 || item.Amount > 999_999_999m) continue;
            if (string.IsNullOrWhiteSpace(item.Description) || item.Description.Length > 120) continue;

            _ = ParseExactDate(item.Date);
            if (!TryParseMonthKey(item.BillingMonth ?? "", out int bmY, out int bmM)) continue;

            string safeNature = item.Nature == "fixa" ? "fixa" : "variavel";
            string safePay = item.PaymentMethod is "pix" or "debito" or "dinheiro" or "credito"
                ? item.PaymentMethod
                : "pix";

            state.Transactions.Add(new TransactionModel
            {
                Id = item.Id,
                Type = item.Type,
                Description = item.Description.Trim(),
                Amount = RoundCents(item.Amount),
                Date = item.Date,
                BillingMonth = $"{bmY:D4}-{bmM:D2}",
                CategoryId = item.CategoryId,
                Nature = safeNature,
                PaymentMethod = safePay,
                CardId = safePay == "credito" ? item.CardId : null,
                InstallmentGroupId = item.InstallmentGroupId,
                InstallmentNumber = Math.Max(1, item.InstallmentNumber),
                InstallmentTotal = Math.Max(1, item.InstallmentTotal),
                Notes = (item.Notes ?? "").Trim().Length > 240 ? item.Notes!.Trim()[..240] : (item.Notes ?? "").Trim(),
                ExternalId = item.ExternalId
            });
            existingIds.Add(item.Id);
            restored++;
        }

        return restored;
    }

    public static int ApplyCategorizationRuleToExisting(VaultState state, CategorizationRuleModel rule)
    {
        CategoryModel? targetCat = state.Categories.FirstOrDefault(c => c.Id == rule.CategoryId);
        if (targetCat is null || string.IsNullOrWhiteSpace(rule.Keyword)) return 0;

        int updated = 0;
        foreach (TransactionModel tx in state.Transactions)
        {
            if (tx.Type != targetCat.Type) continue;
            if (!tx.Description.Contains(rule.Keyword, StringComparison.OrdinalIgnoreCase)) continue;

            if (tx.CategoryId != rule.CategoryId || tx.Nature != rule.Nature)
            {
                tx.CategoryId = rule.CategoryId;
                tx.Nature = rule.Nature;
                updated++;
            }
        }
        return updated;
    }
}
