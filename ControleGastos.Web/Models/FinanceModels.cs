namespace ControleGastos.Web.Models;

public sealed class VaultState
{
    public int Version { get; set; } = 1;
    public string Theme { get; set; } = "light";
    public BudgetRuleModel BudgetRule { get; set; } = new();
    public EmergencyFundModel EmergencyFund { get; set; } = new();
    public List<CategoryModel> Categories { get; set; } = new();
    public List<CreditCardModel> Cards { get; set; } = new();
    public List<TransactionModel> Transactions { get; set; } = new();
    public Dictionary<string, bool> PaidInvoices { get; set; } = new(StringComparer.Ordinal);
    public List<GoalModel> Goals { get; set; } = new();
    public List<CategorizationRuleModel> CategorizationRules { get; set; } = new();
    public OpenFinanceConfigModel OpenFinance { get; set; } = new();
    public List<LoanModel> Loans { get; set; } = new();
    public FinancialProfileModel Profile { get; set; } = new();
    public AiAgentConfigModel AiAgent { get; set; } = new();
    public TelegramConfigModel Telegram { get; set; } = new();
    public List<BankAccountModel> Accounts { get; set; } = new();
    public List<RecurringBillModel> RecurringBills { get; set; } = new();
}

public sealed class BudgetRuleModel
{
    public int Essenciais { get; set; } = 50;
    public int EstiloVida { get; set; } = 30;
    public int MetasDividas { get; set; } = 20;
}

public sealed class EmergencyFundModel
{
    public decimal CurrentAmount { get; set; }
    public int TargetMonths { get; set; } = 6;
    public decimal? CustomMonthlyEssential { get; set; }
}

public sealed class CategoryModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Icon { get; set; } = "📌";
    public string Type { get; set; } = "expense"; // "income" | "expense"
    public string? Bucket { get; set; } // "essenciais" | "estilo_vida" | "metas_dividas" | null
    public string DefaultNature { get; set; } = "variavel"; // "fixa" | "variavel"
    public decimal MonthlyLimit { get; set; }
    public string Color { get; set; } = "#64748b";
}

public sealed class CreditCardModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Limit { get; set; }
    public int ClosingDay { get; set; } = 8;
    public int DueDay { get; set; } = 15;
    public string ThemeClass { get; set; } = "card-purple";
}

public sealed class TransactionModel
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = "expense"; // "income" | "expense"
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public string Date { get; set; } = ""; // YYYY-MM-DD
    public string BillingMonth { get; set; } = ""; // YYYY-MM
    public string CategoryId { get; set; } = "";
    public string Nature { get; set; } = "variavel"; // "fixa" | "variavel"
    public string PaymentMethod { get; set; } = "pix"; // "pix" | "debito" | "dinheiro" | "credito"
    public string? CardId { get; set; }
    public string? InstallmentGroupId { get; set; }
    public int InstallmentNumber { get; set; } = 1;
    public int InstallmentTotal { get; set; } = 1;
    public string Notes { get; set; } = "";
    public string? ExternalId { get; set; }
    public string Tags { get; set; } = "";
    public string? RecurringId { get; set; }
}

public sealed class GoalModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal TargetAmount { get; set; }
    public decimal CurrentAmount { get; set; }
    public decimal MonthlyPlanned { get; set; }
    public string Deadline { get; set; } = "";
    public string Color { get; set; } = "#059669";
}

public sealed class CategorizationRuleModel
{
    public string Id { get; set; } = "";
    public string Keyword { get; set; } = "";
    public string CategoryId { get; set; } = "";
    public string Nature { get; set; } = "variavel"; // "fixa" | "variavel"
}

public sealed class BankConnectionModel
{
    public string Id { get; set; } = "";
    public string ItemId { get; set; } = "";
    public string InstitutionName { get; set; } = "";
    public string DefaultPaymentMethod { get; set; } = "pix"; // "pix" | "debito" | "credito"
    public string? MappedCardId { get; set; }
    public string? LastSyncUtc { get; set; }
    public int LastSyncCount { get; set; }
    public string Status { get; set; } = "active"; // "active" | "error"
}

public sealed class OpenFinanceConfigModel
{
    public string Provider { get; set; } = "pluggy";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public List<BankConnectionModel> Connections { get; set; } = new();
}

public sealed class LoanModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Lender { get; set; } = "";
    public decimal PrincipalAmount { get; set; }
    public decimal MonthlyInstallment { get; set; }
    public int TotalInstallments { get; set; }
    public int PaidInstallments { get; set; }
    public decimal MonthlyInterestRatePct { get; set; }
    public int DueDay { get; set; } = 10;
    public string StartMonth { get; set; } = "";
    public bool DeductFromSalary { get; set; }
    public string Notes { get; set; } = "";
}

public sealed class FinancialProfileModel
{
    public decimal MonthlySalary { get; set; }
    public int TargetSavingsRatePct { get; set; } = 20;
    public decimal MonthlyFixedOutsideCard { get; set; }
}

public sealed class AiAgentConfigModel
{
    public string Provider { get; set; } = "offline"; // "offline" | "gemini" | "openai" | "ollama"
    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string SystemInstructions { get; set; } = "";
    public bool PersistHistory { get; set; } = true;
    public List<AgentHistoryMessageDto> SavedHistory { get; set; } = new();
}

public sealed class TelegramConfigModel
{
    public bool Enabled { get; set; }
    public string BotToken { get; set; } = "";
    public string AllowedChatId { get; set; } = "";
    public string BotUsername { get; set; } = "";
    public bool KeepSessionActive { get; set; }
}

public sealed class BankAccountModel
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string AccountType { get; set; } = "checking"; // "checking" | "savings" | "investment" | "cash"
    public decimal Balance { get; set; }
    public string Color { get; set; } = "#0d9488";
}

public sealed class RecurringBillModel
{
    public string Id { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
    public string Type { get; set; } = "expense"; // "expense" | "income"
    public string CategoryId { get; set; } = "";
    public int DueDay { get; set; } = 10;
    public string PaymentMethod { get; set; } = "pix";
    public string Tags { get; set; } = "";
    public bool Active { get; set; } = true;
}

// --- DTOs de Entrada (Requests) ---

public sealed record PasswordRequest(string Password);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record ThemeRequest(string Theme);

public sealed record TransactionInput(
    string Type,
    string Description,
    decimal Amount,
    string Date,
    string CategoryId,
    string Nature,
    string PaymentMethod,
    string? CardId,
    int Installments = 1,
    string? Notes = null,
    string? BillingMonth = null,
    string? Tags = null
);

public sealed record BudgetRuleInput(int Essenciais, int EstiloVida, int MetasDividas);

public sealed record CategoryInput(
    string Name,
    string Icon,
    string Type,
    string? Bucket,
    string DefaultNature,
    decimal MonthlyLimit,
    string Color
);

public sealed record CategoryLimitInput(decimal MonthlyLimit);

public sealed record CardInput(string Name, decimal Limit, int ClosingDay, int DueDay, string ThemeClass);

public sealed record InvoicePaidInput(string Month, bool Paid);

public sealed record ClearInvoiceInput(string Month);

public sealed record RestoreTransactionsInput(List<TransactionModel> Transactions);

public sealed record EmergencyFundConfigInput(int TargetMonths, decimal? CustomMonthlyEssential);

public sealed record ContributionInput(decimal Amount, bool CreateTransaction, string? Month);

public sealed record GoalInput(string Name, decimal TargetAmount, decimal CurrentAmount, decimal MonthlyPlanned, string? Deadline);

public sealed record ImportConfirmItemInput(
    string ExternalId,
    string Date,
    string Description,
    decimal Amount,
    string Type,
    string CategoryId,
    string Nature,
    string PaymentMethod,
    string? CardId,
    string? BillingMonth = null,
    int InstallmentNumber = 1,
    int InstallmentTotal = 1,
    string? InstallmentGroupId = null
);

public sealed record ImportConfirmRequest(List<ImportConfirmItemInput> Items);

public sealed record CategorizationRuleInput(string Keyword, string CategoryId, string Nature, bool ApplyToExisting = false);

public sealed record BatchUpdateTransactionsInput(List<string> Ids, string? CategoryId, string? Nature);

public sealed record BatchDeleteTransactionsInput(List<string> Ids);

public sealed record BankAccountInput(string Name, string AccountType, decimal Balance, string? Color = null);

public sealed record AccountTransferInput(string FromAccountId, string ToAccountId, decimal Amount);

public sealed record RecurringBillInput(
    string Description,
    decimal Amount,
    string Type,
    string CategoryId,
    int DueDay,
    string PaymentMethod = "pix",
    string? Tags = null,
    bool Active = true
);

public sealed record RecurringBillPayInput(string? Month = null);

public sealed record PluggyCredentialsInput(string ClientId, string ClientSecret, bool TestConnection = false);

public sealed record PluggyConnectTokenRequest(string? ItemId = null);

public sealed record PluggyConnectionInput(string ItemId, string InstitutionName, string DefaultPaymentMethod, string? MappedCardId);

public sealed record SyncBankRequest(string? FromDate, string? ToDate);

public sealed record LoanInput(
    string Name,
    string Lender,
    decimal PrincipalAmount,
    decimal MonthlyInstallment,
    int TotalInstallments,
    int PaidInstallments,
    decimal MonthlyInterestRatePct,
    int DueDay,
    string StartMonth,
    string? Notes = null,
    bool DeductFromSalary = false
);

public sealed record LoanPayrollToggleInput(bool DeductFromSalary);

public sealed record LoanPayInput(bool CreateTransaction, string? Month);

public sealed record ProjectInstallmentsRequest(string? GroupKey = null);

public sealed record FinancialProfileInput(decimal MonthlySalary, int TargetSavingsRatePct, decimal MonthlyFixedOutsideCard);

public sealed record BotQuestionInput(string Question, string? Month = null);

public sealed record AiAgentConfigInput(
    string Provider,
    string? ApiKey = null,
    string? Model = null,
    string? BaseUrl = null,
    string? SystemInstructions = null,
    bool KeepExistingApiKey = true,
    bool TestConnection = false,
    bool PersistHistory = true
);

public sealed record AiAgentModelsRequest(
    string Provider,
    string? ApiKey = null,
    string? BaseUrl = null,
    bool KeepExistingApiKey = true
);

public sealed record CategorySuggestionRequest(string Description, string Type = "expense");

public sealed record TelegramConfigInput(
    bool Enabled,
    string? BotToken = null,
    string? AllowedChatId = null,
    bool KeepExistingToken = true,
    bool KeepSessionActive = false,
    bool TestConnection = false
);

// --- DTOs de Saída (Responses) ---

public sealed record AuthStatusResponse(bool VaultExists, bool Unlocked, string? CsrfToken);

public sealed record CategorySpendingDto(
    CategoryModel Category,
    decimal Spent,
    decimal Limit,
    decimal Pct,
    decimal ShareOfExpense,
    string Status
);

public sealed record BucketSummaryDto(
    string Key,
    string Label,
    decimal Actual,
    decimal ActualPctOfIncome,
    int TargetPct,
    decimal TargetAmount,
    decimal Diff,
    bool IsOver
);

public sealed record MonthlySummaryDto(
    string MonthKey,
    int TransactionsCount,
    decimal TotalIncome,
    decimal TotalExpense,
    decimal Balance,
    decimal SavingsRate,
    decimal FixedExpense,
    decimal VariableExpense,
    decimal CreditCardExpense,
    decimal DirectExpense,
    List<CategorySpendingDto> ByCategory,
    Dictionary<string, BucketSummaryDto> Buckets,
    decimal GrossIncome = 0m,
    decimal PayrollLoanDeduction = 0m
);

public sealed record FutureInvoiceMonthDto(
    string MonthKey,
    string Label,
    decimal Total,
    int Count,
    bool IsPaid
);

public sealed record CardSummaryDto(
    CreditCardModel Card,
    string MonthKey,
    List<TransactionModel> InvoiceTransactions,
    decimal InvoiceTotal,
    bool IsPaid,
    decimal UsedLimit,
    decimal AvailableLimit,
    decimal UtilizationPct,
    List<FutureInvoiceMonthDto> FutureInvoices
);

public sealed record CardProjectionSliceDto(
    string CardId,
    string CardName,
    string ThemeClass,
    decimal Total,
    bool IsPaid
);

public sealed record AllCardsMonthProjectionDto(
    string MonthKey,
    string Label,
    decimal Total,
    int ItemCount,
    List<CardProjectionSliceDto> ByCard
);

public sealed record EmergencyFundSummaryDto(
    decimal CurrentAmount,
    int TargetMonths,
    decimal MonthlyEssentialBase,
    string BaseSource,
    decimal TargetAmount,
    decimal MonthsCovered,
    decimal ProgressPct,
    decimal Remaining,
    decimal? CustomMonthlyEssential
);

public sealed record GoalSummaryDto(
    GoalModel Goal,
    decimal TargetAmount,
    decimal CurrentAmount,
    decimal Remaining,
    decimal ProgressPct,
    int? MonthsToFinish,
    bool Completed
);

public sealed record CashflowPointDto(
    string MonthKey,
    string Label,
    decimal Income,
    decimal Expense,
    decimal Balance
);

public sealed record InsightDto(string Severity, string Title, string Text);

public sealed record HealthBreakdownDto(int SavingsPts, int BudgetPts, int EfPts, int CardPts);

public sealed record FinancialHealthDto(
    int Score,
    string Classification,
    HealthBreakdownDto Breakdown,
    List<InsightDto> Insights
);

public sealed record MonthComparisonDto(
    decimal PreviousIncome,
    decimal PreviousExpense,
    decimal PreviousBalance,
    decimal? IncomeDeltaPct,
    decimal? ExpenseDeltaPct
);

public sealed record ImportPreviewItemDto(
    string ExternalId,
    string Date,
    string BillingMonth,
    string Description,
    decimal Amount,
    string Type,
    string CategoryId,
    string Nature,
    string PaymentMethod,
    bool IsDuplicate,
    bool IsBillPayment,
    int InstallmentNumber,
    int InstallmentTotal,
    string? InstallmentGroupId,
    string? MatchedRule,
    bool HasExplicitBillingMonth = false,
    string? DetectedBank = null,
    bool IsCardRefund = false
);

public sealed record ImportPreviewResponseDto(
    string DetectedFormat,
    string DetectedBank,
    bool SuggestedCreditCardMode,
    int TotalRows,
    int NewCount,
    int DuplicateCount,
    List<ImportPreviewItemDto> Items
);

public sealed record OpenFinanceStatusDto(
    bool HasCredentials,
    string ClientIdMasked,
    List<BankConnectionModel> Connections
);

public sealed record MissingInstallmentProposalDto(
    string GroupKey,
    string Description,
    string CardId,
    string CardName,
    decimal InstallmentAmount,
    int InstallmentTotal,
    List<int> MissingNumbers,
    List<string> MissingBillingMonths,
    string CategoryId
);

public sealed record LoanSummaryDto(
    LoanModel Loan,
    int RemainingInstallments,
    decimal RemainingTotal,
    decimal ProgressPct,
    string EstimatedPayoffMonth,
    bool Completed
);

public sealed record LoansOverviewDto(
    int ActiveCount,
    decimal TotalMonthlyBurden,
    decimal TotalRemainingDebt,
    List<LoanSummaryDto> Items,
    string RecommendedStrategy,
    decimal PayrollMonthlyBurden = 0m,
    decimal OtherMonthlyBurden = 0m
);

public sealed record MonthlyProjectionPointDto(
    string MonthKey,
    string Label,
    decimal ProjectedIncome,
    decimal ProjectedCardBill,
    decimal ProjectedLoans,
    decimal ProjectedFixedOther,
    decimal ProjectedSurplus,
    decimal TargetSavings,
    decimal CumulativeSavings,
    decimal ProjectedPayrollDeduction = 0m
);

public sealed record SavingsPlanDto(
    decimal EffectiveMonthlyIncome,
    int TargetSavingsRatePct,
    decimal RecommendedMonthlySavings,
    decimal CurrentMonthCommitted,
    decimal Avg12MonthSurplus,
    int? MonthsToEmergencyGoal,
    List<MonthlyProjectionPointDto> Projection12Months,
    List<InsightDto> ActionPlan
);

public sealed record AiAgentStatusDto(
    string Provider,
    string ProviderLabel,
    bool IsConfigured,
    bool HasApiKey,
    string ApiKeyMasked,
    string Model,
    string BaseUrl,
    string SystemInstructions,
    bool PersistHistory = true
);

public sealed record AiAgentModelsResponse(string Provider, List<string> Models);

public sealed record CategorySuggestionDto(
    string? CategoryId,
    string? CategoryName,
    string? Nature,
    double Confidence,
    string Source
);

public sealed record RecurringExpenseDto(
    string Key,
    string Description,
    string CategoryId,
    string CategoryName,
    decimal AverageAmount,
    decimal LastAmount,
    int Occurrences,
    string LastMonth,
    string PaymentMethod,
    bool IsFixed
);

public sealed record SubscriptionsOverviewDto(
    int Count,
    decimal MonthlyTotal,
    decimal AnnualTotal,
    List<RecurringExpenseDto> Items
);

public sealed record TelegramStatusDto(
    bool Enabled,
    bool HasToken,
    string TokenMasked,
    string AllowedChatId,
    string BotUsername,
    bool KeepSessionActive,
    bool IsPolling,
    string? LastError,
    string? LastActivityIso
);

public sealed record AgentPendingActionDto(
    string Id,
    string Type,
    string Title,
    string Summary,
    Dictionary<string, string> Details,
    string Status,
    string CreatedAtIso
);

public sealed record AgentActionResultDto(
    string Id,
    string Status,
    string Message,
    bool VaultChanged
);

public sealed record AgentHistoryMessageDto(
    string Role,
    string Content,
    string TimestampIso,
    string? Mode = null,
    string? ProviderLabel = null,
    string? FallbackReason = null,
    List<string>? Highlights = null,
    List<AgentPendingActionDto>? ProposedActions = null
);

public sealed record BotReplyDto(
    string Answer,
    List<string> Highlights,
    List<string> SuggestedFollowUps,
    string TimestampIso,
    string Mode = "offline",
    string? ProviderLabel = null,
    string? FallbackReason = null,
    List<AgentPendingActionDto>? ProposedActions = null
);

public sealed record RecurringBillStatusDto(
    RecurringBillModel Bill,
    bool PaidInMonth,
    string? PaidTransactionId,
    string DueDateIso,
    bool IsOverdue
);

public sealed record NetWorthSummaryDto(
    decimal AccountsBalance,
    decimal EmergencyFundBalance,
    decimal GoalsBalance,
    decimal TotalAssets,
    decimal LoansDebt,
    decimal FutureCardsDebt,
    decimal TotalLiabilities,
    decimal NetWorth
);

public sealed record OverviewResponseDto(
    string MonthKey,
    string MonthLabel,
    string Theme,
    bool HasAnyTransactions,
    BudgetRuleModel BudgetRule,
    List<CategoryModel> Categories,
    List<TransactionModel> MonthTransactions,
    MonthlySummaryDto Summary,
    MonthComparisonDto Comparison,
    List<CardSummaryDto> Cards,
    List<AllCardsMonthProjectionDto> FutureProjection,
    EmergencyFundSummaryDto EmergencyFund,
    List<GoalSummaryDto> Goals,
    List<CashflowPointDto> CashflowHistory,
    FinancialHealthDto Health,
    List<CategorizationRuleModel> CategorizationRules,
    OpenFinanceStatusDto OpenFinance,
    LoansOverviewDto Loans,
    List<MissingInstallmentProposalDto> MissingInstallments,
    FinancialProfileModel Profile,
    SavingsPlanDto SavingsPlan,
    string SuggestedActiveMonth,
    List<string> ActiveMonths,
    List<BankAccountModel>? Accounts = null,
    List<RecurringBillStatusDto>? RecurringBills = null,
    NetWorthSummaryDto? NetWorth = null
);
