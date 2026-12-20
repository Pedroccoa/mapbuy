using ControleGastos.Web.Models;
using ControleGastos.Web.Services;

namespace ControleGastos.Web.Endpoints;

public static class WealthAndRecurringEndpoints
{
    public static void Map(WebApplication app)
    {
        app.MapPost("/api/accounts", async (BankAccountInput input, VaultRepository repo) =>
        {
            try
            {
                BankAccountModel created = await repo.MutateAsync(state =>
                {
                    BankAccountModel acc = FinanceEngine.ValidateAndBuildBankAccount(FinanceEngine.GenerateId("acc"), input);
                    state.Accounts.Add(acc);
                    return acc;
                });
                return Results.Ok(created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/accounts/{id}", async (string id, BankAccountInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.Accounts.FindIndex(a => a.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Conta não encontrada.");
                    state.Accounts[idx] = FinanceEngine.ValidateAndBuildBankAccount(id, input);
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

        app.MapDelete("/api/accounts/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.Accounts.RemoveAll(a => a.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Conta não encontrada.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/accounts/transfer", async (AccountTransferInput input, VaultRepository repo) =>
        {
            if (input.Amount <= 0m || input.Amount > 999_999_999m)
            {
                return Results.BadRequest(new { error = "O valor da transferência deve ser maior que zero." });
            }
            if (string.Equals(input.FromAccountId, input.ToAccountId, StringComparison.Ordinal))
            {
                return Results.BadRequest(new { error = "Selecione contas de origem e destino diferentes." });
            }

            try
            {
                await repo.MutateAsync(state =>
                {
                    BankAccountModel from = state.Accounts.FirstOrDefault(a => a.Id == input.FromAccountId)
                        ?? throw new KeyNotFoundException("Conta de origem não encontrada.");
                    BankAccountModel to = state.Accounts.FirstOrDefault(a => a.Id == input.ToAccountId)
                        ?? throw new KeyNotFoundException("Conta de destino não encontrada.");

                    decimal amt = FinanceEngine.RoundCents(input.Amount);
                    from.Balance = FinanceEngine.RoundCents(from.Balance - amt);
                    to.Balance = FinanceEngine.RoundCents(to.Balance + amt);
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/recurring", async (RecurringBillInput input, VaultRepository repo) =>
        {
            try
            {
                RecurringBillModel created = await repo.MutateAsync(state =>
                {
                    RecurringBillModel bill = FinanceEngine.ValidateAndBuildRecurringBill(
                        FinanceEngine.GenerateId("rec"), input, state.Categories);
                    state.RecurringBills.Add(bill);
                    return bill;
                });
                return Results.Ok(created);
            }
            catch (ArgumentException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });

        app.MapPut("/api/recurring/{id}", async (string id, RecurringBillInput input, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int idx = state.RecurringBills.FindIndex(b => b.Id == id);
                    if (idx < 0) throw new KeyNotFoundException("Recorrência não encontrada.");
                    state.RecurringBills[idx] = FinanceEngine.ValidateAndBuildRecurringBill(id, input, state.Categories);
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

        app.MapDelete("/api/recurring/{id}", async (string id, VaultRepository repo) =>
        {
            try
            {
                await repo.MutateAsync(state =>
                {
                    int removed = state.RecurringBills.RemoveAll(b => b.Id == id);
                    if (removed == 0) throw new KeyNotFoundException("Recorrência não encontrada.");
                    return true;
                });
                return Results.Ok(new { ok = true });
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/recurring/{id}/pay", async (string id, RecurringBillPayInput? input, VaultRepository repo) =>
        {
            try
            {
                TransactionModel tx = await repo.MutateAsync(state =>
                    FinanceEngine.PayRecurringBillInMonth(state, id, input?.Month));
                return Results.Ok(tx);
            }
            catch (KeyNotFoundException ex)
            {
                return Results.NotFound(new { error = ex.Message });
            }
        });

        app.MapPost("/api/recurring/pay-all", async (RecurringBillPayInput? input, VaultRepository repo) =>
        {
            string mKey = FinanceEngine.NormalizeMonthKey(input?.Month);
            int createdCount = await repo.MutateAsync(state =>
            {
                List<RecurringBillStatusDto> statuses = FinanceEngine.BuildRecurringBillsStatus(state, mKey);
                int count = 0;
                foreach (RecurringBillStatusDto st in statuses.Where(s => !s.PaidInMonth))
                {
                    FinanceEngine.PayRecurringBillInMonth(state, st.Bill.Id, mKey);
                    count++;
                }
                return count;
            });
            return Results.Ok(new { createdCount });
        });
    }
}
