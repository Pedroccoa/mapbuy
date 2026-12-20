(function () {
  'use strict';

  function $(id) {
    return document.getElementById(id);
  }

  const ACCOUNT_TYPE_LABELS = {
    checking: 'Conta Corrente',
    savings: 'Poupança / Reserva',
    investment: 'Investimentos',
    cash: 'Dinheiro / Carteira'
  };

  function getBridge() {
    return window.__mapbuy || null;
  }

  // --- Recomendação Inteligente de Aportes nas Metas ---
  function computeGoalContributionRecommendation(ov, targetAmount, currentAmount, monthlyPlanned, deadline) {
    const target = Number(targetAmount || 0);
    const current = Number(currentAmount || 0);
    const remaining = Math.max(0, target - current);
    if (target <= 0 || remaining <= 0) {
      return { completed: target > 0 && remaining <= 0, remaining: 0, recommendedMonthly: 0, scenarios: [] };
    }

    const monthlyBalance = ov && ov.summary ? Number(ov.summary.balance || 0) : 0;
    const avgSurplus = ov && ov.savingsPlan ? Number(ov.savingsPlan.avg12MonthSurplus || 0) : 0;
    const monthlyIncome = ov && ov.summary ? Number(ov.summary.totalIncome || ov.summary.income || 0) : 0;
    const capacity = Math.max(monthlyBalance, avgSurplus, monthlyIncome * 0.15, 0);

    let hasDeadline = false;
    let isPastDeadline = false;
    let monthsUntilDeadline = null;
    let idealForDeadline = 0;

    if (deadline && /^\d{4}-\d{2}-\d{2}$/.test(deadline)) {
      const parts = deadline.split('-').map(Number);
      const now = new Date();
      const diff = (parts[0] - now.getFullYear()) * 12 + (parts[1] - (now.getMonth() + 1));
      hasDeadline = true;
      if (diff <= 0) {
        isPastDeadline = diff < 0 || (diff === 0 && parts[2] < now.getDate());
        monthsUntilDeadline = 1;
      } else {
        monthsUntilDeadline = diff;
      }
      idealForDeadline = Math.ceil((remaining / monthsUntilDeadline) * 100) / 100;
    }

    let recommendedMonthly = 0;
    let recommendedMonths = 12;
    if (hasDeadline && idealForDeadline > 0) {
      recommendedMonthly = idealForDeadline;
      recommendedMonths = monthsUntilDeadline;
    } else if (capacity > 0) {
      const comfortableMonthly = Math.max(capacity * 0.4, 50);
      recommendedMonths = Math.min(24, Math.max(3, Math.ceil(remaining / comfortableMonthly)));
      recommendedMonthly = Math.ceil((remaining / recommendedMonths) * 100) / 100;
    } else {
      recommendedMonths = 12;
      recommendedMonthly = Math.ceil((remaining / 12) * 100) / 100;
    }

    const scenarios = [];
    if (hasDeadline && idealForDeadline > 0) {
      scenarios.push({ label: 'Ideal p/ prazo (' + monthsUntilDeadline + 'm)', amount: idealForDeadline, months: monthsUntilDeadline });
    }
    [24, 12, 6].forEach(function (m) {
      const labels = { 24: 'Suave (24m)', 12: 'Equilibrado (12m)', 6: 'Acelerado (6m)' };
      const amt = Math.ceil((remaining / m) * 100) / 100;
      if (!scenarios.some(function (s) { return Math.abs(s.amount - amt) < 0.5; })) {
        scenarios.push({ label: labels[m], amount: amt, months: m });
      }
    });
    if (capacity > 0) {
      const capAmt = Math.min(remaining, Math.round(capacity * 0.4 * 100) / 100);
      if (capAmt >= 10 && !scenarios.some(function (s) { return Math.abs(s.amount - capAmt) < 0.5; })) {
        scenarios.unshift({ label: '40% da sobra (~' + Math.ceil(remaining / capAmt) + 'm)', amount: capAmt, months: Math.ceil(remaining / capAmt) });
      }
    }

    return {
      completed: false,
      remaining: remaining,
      capacity: capacity,
      hasDeadline: hasDeadline,
      isPastDeadline: isPastDeadline,
      monthsUntilDeadline: monthsUntilDeadline,
      idealForDeadline: idealForDeadline,
      recommendedMonthly: recommendedMonthly,
      recommendedMonths: recommendedMonths,
      overCapacity: capacity > 0 && recommendedMonthly > capacity,
      scenarios: scenarios.slice(0, 4)
    };
  }

  function renderGoalModalRecommendation() {
    const b = getBridge();
    const box = $('goal-recommendation-box');
    if (!b || !box) return;
    const ov = b.getOverview();

    const target = Number(($('goal-target') && $('goal-target').value) || 0);
    const current = Number(($('goal-current') && $('goal-current').value) || 0);
    const monthly = Number(($('goal-monthly') && $('goal-monthly').value) || 0);
    const deadline = ($('goal-deadline') && $('goal-deadline').value) || '';

    if (target <= 0) {
      box.hidden = true;
      box.innerHTML = '';
      return;
    }

    const rec = computeGoalContributionRecommendation(ov, target, current, monthly, deadline);
    if (rec.completed) {
      box.hidden = false;
      box.innerHTML = '<div class="goal-rec-header"><span>Valor acumulado já atingiu o objetivo!</span></div>';
      return;
    }

    const chipsHtml = rec.scenarios.map(function (sc) {
      const isActive = Math.abs(monthly - sc.amount) < 0.01;
      return '<button type="button" class="goal-rec-chip' + (isActive ? ' active' : '') + '" data-apply-goal-monthly="' + sc.amount.toFixed(2) + '">' +
        b.escapeHtml(sc.label) + ': ' + b.escapeHtml(b.formatCurrency(sc.amount)) + '/mês' +
      '</button>';
    }).join('');

    const titleText = rec.hasDeadline
      ? (rec.isPastDeadline
        ? 'Prazo vencido ou imediato — aporte necessário: ' + b.formatCurrency(rec.idealForDeadline)
        : 'Para atingir no prazo (' + rec.monthsUntilDeadline + 'm): ' + b.formatCurrency(rec.idealForDeadline) + '/mês')
      : 'Melhor aporte sugerido: ' + b.formatCurrency(rec.recommendedMonthly) + '/mês (~' + rec.recommendedMonths + ' meses)';

    const warnHtml = rec.overCapacity
      ? '<div class="goal-rec-warn">Atenção: este aporte supera sua sobra mensal estimada (' + b.escapeHtml(b.formatCurrency(rec.capacity)) + '). Considere um prazo maior.</div>'
      : '';

    box.hidden = false;
    box.innerHTML =
      '<div class="goal-rec-header">' +
        '<span>' + b.escapeHtml(titleText) + '</span>' +
        '<span class="mini-list-sub">Restam ' + b.escapeHtml(b.formatCurrency(rec.remaining)) + '</span>' +
      '</div>' +
      '<div class="goal-rec-chips">' + chipsHtml + '</div>' +
      warnHtml;
  }

  function enhanceGoalsSection() {
    const b = getBridge();
    if (!b) return;
    const ov = b.getOverview();
    if (!ov) return;

    const summaryBar = $('goals-summary-bar');
    if (summaryBar) {
      if (!ov.goals || ov.goals.length === 0) {
        summaryBar.hidden = true;
        summaryBar.innerHTML = '';
      } else {
        const totalCurrent = ov.goals.reduce(function (acc, item) { return acc + Number(item.currentAmount || 0); }, 0);
        const totalTarget = ov.goals.reduce(function (acc, item) { return acc + Number(item.targetAmount || 0); }, 0);
        const totalRemaining = ov.goals.reduce(function (acc, item) { return acc + Number(item.remaining || 0); }, 0);
        const totalMonthly = ov.goals.reduce(function (acc, item) { return acc + (item.completed ? 0 : Number(item.goal.monthlyPlanned || 0)); }, 0);
        const completedCount = ov.goals.filter(function (item) { return item.completed; }).length;
        const overallPct = totalTarget > 0 ? Math.min(100, Math.round((totalCurrent / totalTarget) * 100)) : 0;

        summaryBar.hidden = false;
        summaryBar.innerHTML =
          '<div class="goals-summary-item">' +
            '<span class="goals-summary-label">Acumulado nas Metas</span>' +
            '<span class="goals-summary-val num">' + b.escapeHtml(b.formatCurrency(totalCurrent)) + '</span>' +
            '<span class="goals-summary-sub">' + overallPct + '% de ' + b.escapeHtml(b.formatCurrency(totalTarget)) + '</span>' +
          '</div>' +
          '<div class="goals-summary-item">' +
            '<span class="goals-summary-label">Falta para Concluir</span>' +
            '<span class="goals-summary-val num">' + b.escapeHtml(b.formatCurrency(totalRemaining)) + '</span>' +
            '<span class="goals-summary-sub">' + completedCount + ' de ' + ov.goals.length + ' meta(s) concluída(s)</span>' +
          '</div>' +
          '<div class="goals-summary-item">' +
            '<span class="goals-summary-label">Aporte Mensal Planejado</span>' +
            '<span class="goals-summary-val num">' + b.escapeHtml(b.formatCurrency(totalMonthly)) + '/mês</span>' +
            '<span class="goals-summary-sub">Soma das metas em andamento</span>' +
          '</div>';
      }
    }

    const grid = $('goals-grid');
    if (grid && ov.goals && ov.goals.length > 0) {
      const cards = grid.querySelectorAll('.goal-card');
      cards.forEach(function (cardEl, idx) {
        const gs = ov.goals[idx];
        if (!gs || gs.completed || cardEl.querySelector('.goal-rec-card-hint')) return;
        const g = gs.goal;
        const rec = computeGoalContributionRecommendation(ov, gs.targetAmount, gs.currentAmount, g.monthlyPlanned, g.deadline);
        if (rec.completed || rec.recommendedMonthly <= 0) return;

        const hint = document.createElement('div');
        hint.className = 'goal-rec-card-hint';
        if (rec.hasDeadline && rec.idealForDeadline > 0) {
          const onTrack = Number(g.monthlyPlanned || 0) >= rec.idealForDeadline;
          hint.innerHTML =
            '<span>Ideal p/ prazo (' + rec.monthsUntilDeadline + 'm): <strong>' + b.escapeHtml(b.formatCurrency(rec.idealForDeadline)) + '/mês</strong></span>' +
            '<span>' + (onTrack ? 'No ritmo' : 'Falta +' + b.escapeHtml(b.formatCurrency(rec.idealForDeadline - Number(g.monthlyPlanned || 0))) + '/mês') + '</span>';
        } else {
          hint.innerHTML =
            '<span>Melhor aporte sugerido: <strong>' + b.escapeHtml(b.formatCurrency(rec.recommendedMonthly)) + '/mês</strong></span>' +
            '<span>~' + rec.recommendedMonths + ' mês(es)</span>';
        }
        const footer = cardEl.querySelector('.goal-footer');
        if (footer) cardEl.insertBefore(hint, footer);
      });
    }
  }

  function renderNetWorthWidget() {
    const b = getBridge();
    const el = $('net-worth-widget');
    if (!b || !el) return;
    const ov = b.getOverview();
    if (!ov || !ov.netWorth) return;

    const nw = ov.netWorth;
    const totalScale = Math.max(1, Number(nw.totalAssets || 0) + Number(nw.totalLiabilities || 0));
    const assetsPct = nw.totalAssets > 0 ? Math.max(4, Math.round((nw.totalAssets / totalScale) * 100)) : 0;
    const liabPct = nw.totalLiabilities > 0 ? Math.max(4, Math.round((nw.totalLiabilities / totalScale) * 100)) : 0;
    const nwClass = nw.netWorth >= 0 ? 'positive-text' : 'negative-text';

    el.innerHTML =
      '<div class="nw-hero">' +
        '<div>' +
          '<div class="nw-box-label">Patrimônio Líquido Consolidado</div>' +
          '<div class="nw-total-val num ' + nwClass + '">' + b.escapeHtml(b.formatCurrency(nw.netWorth)) + '</div>' +
        '</div>' +
        '<span class="badge ' + (nw.netWorth >= 0 ? 'badge-ok' : 'badge-over') + '">' +
          (nw.netWorth >= 0 ? 'Patrimônio Positivo' : 'Passivo Superior') +
        '</span>' +
      '</div>' +
      '<div class="nw-split-bar" aria-hidden="true">' +
        '<div class="nw-bar-assets" style="width:' + assetsPct + '%"></div>' +
        '<div class="nw-bar-liab" style="width:' + liabPct + '%"></div>' +
      '</div>' +
      '<div class="nw-grid">' +
        '<div class="nw-box">' +
          '<span class="nw-box-label">Ativos Totais</span>' +
          '<strong class="nw-box-val positive-text num">' + b.escapeHtml(b.formatCurrency(nw.totalAssets)) + '</strong>' +
          '<span class="nw-box-sub">Contas ' + b.escapeHtml(b.formatCurrency(nw.accountsBalance)) + ' • Reserva/Metas ' + b.escapeHtml(b.formatCurrency(nw.emergencyFundBalance + nw.goalsBalance)) + '</span>' +
        '</div>' +
        '<div class="nw-box">' +
          '<span class="nw-box-label">Passivos Totais</span>' +
          '<strong class="nw-box-val negative-text num">' + b.escapeHtml(b.formatCurrency(nw.totalLiabilities)) + '</strong>' +
          '<span class="nw-box-sub">Cartões ' + b.escapeHtml(b.formatCurrency(nw.futureCardsDebt)) + ' • Emprést. ' + b.escapeHtml(b.formatCurrency(nw.loansDebt)) + '</span>' +
        '</div>' +
      '</div>';
  }

  function renderAccountsWidget() {
    const b = getBridge();
    const el = $('accounts-widget');
    const transferBtn = $('btn-transfer-accounts');
    if (!b || !el) return;
    const ov = b.getOverview();
    const accounts = (ov && ov.accounts) || [];

    if (transferBtn) transferBtn.hidden = accounts.length < 2;

    if (accounts.length === 0) {
      el.innerHTML = '<div class="empty-state">Nenhuma conta ou carteira cadastrada. Clique em <strong>+ Conta</strong> para acompanhar seus saldos reais.</div>';
      return;
    }

    el.innerHTML = '<div class="account-list">' + accounts.map(function (acc) {
      const balCls = acc.balance >= 0 ? 'positive-text' : 'negative-text';
      return (
        '<div class="account-row">' +
          '<div class="account-left">' +
            '<span class="account-dot" style="background:' + b.escapeHtml(acc.color || '#0d9488') + '"></span>' +
            '<div>' +
              '<div class="mini-list-title">' + b.escapeHtml(acc.name) + '</div>' +
              '<div class="mini-list-sub">' + b.escapeHtml(ACCOUNT_TYPE_LABELS[acc.accountType] || acc.accountType) + '</div>' +
            '</div>' +
          '</div>' +
          '<div class="account-right">' +
            '<strong class="num ' + balCls + '">' + b.escapeHtml(b.formatCurrency(acc.balance)) + '</strong>' +
            '<button type="button" class="icon-btn" data-edit-account="' + b.escapeHtml(acc.id) + '" title="Editar saldo/conta">✎</button>' +
            '<button type="button" class="icon-btn delete" data-del-account="' + b.escapeHtml(acc.id) + '" title="Remover conta">×</button>' +
          '</div>' +
        '</div>'
      );
    }).join('') + '</div>';
  }

  function renderRecurringWidget() {
    const b = getBridge();
    const el = $('recurring-bills-widget');
    const payAllBtn = $('btn-pay-all-recurring');
    if (!b || !el) return;
    const ov = b.getOverview();
    const items = (ov && ov.recurringBills) || [];
    const pendingCount = items.filter(function (it) { return !it.paidInMonth; }).length;

    if (payAllBtn) {
      payAllBtn.hidden = pendingCount === 0;
      payAllBtn.textContent = 'Lançar Pendentes (' + pendingCount + ')';
    }

    if (items.length === 0) {
      el.innerHTML = '<div class="empty-state">Nenhuma conta ou assinatura recorrente cadastrada. Clique em <strong>+ Recorrência</strong> para automatizar suas contas fixas mensais.</div>';
      return;
    }

    el.innerHTML = '<div class="recurring-list">' + items.map(function (st) {
      const bill = st.bill;
      let badgeHtml;
      if (st.paidInMonth) {
        badgeHtml = '<span class="badge badge-paid">Pago / Lançado</span>';
      } else if (st.isOverdue) {
        badgeHtml = '<span class="badge badge-over">Vencido dia ' + bill.dueDay + '</span>';
      } else {
        badgeHtml = '<span class="badge badge-warning">Pendente • Dia ' + bill.dueDay + '</span>';
      }

      const amtCls = bill.type === 'income' ? 'positive-text' : 'negative-text';
      const actionBtn = st.paidInMonth
        ? ''
        : '<button type="button" class="btn btn-emerald btn-sm" data-pay-recurring="' + b.escapeHtml(bill.id) + '">✓ Baixar</button>';

      return (
        '<div class="recurring-row">' +
          '<div>' +
            '<div class="mini-list-title">' + b.escapeHtml(bill.description) + ' ' + badgeHtml + '</div>' +
            '<div class="mini-list-sub num ' + amtCls + '"><strong>' + b.escapeHtml(b.formatCurrency(bill.amount)) + '</strong>' +
              (bill.tags ? ' • #' + b.escapeHtml(bill.tags.replace(/,\s*/g, ' #')) : '') +
            '</div>' +
          '</div>' +
          '<div class="account-right">' +
            actionBtn +
            '<button type="button" class="icon-btn" data-edit-recurring="' + b.escapeHtml(bill.id) + '" title="Editar recorrência">✎</button>' +
            '<button type="button" class="icon-btn delete" data-del-recurring="' + b.escapeHtml(bill.id) + '" title="Excluir recorrência">×</button>' +
          '</div>' +
        '</div>'
      );
    }).join('') + '</div>';
  }

  function populateRecurringCategories(type, selectedId) {
    const b = getBridge();
    const sel = $('rec-category');
    if (!b || !sel) return;
    const ov = b.getOverview();
    if (!ov) return;
    const cats = ov.categories.filter(function (c) { return c.type === type; });
    sel.innerHTML = cats.map(function (c) {
      return '<option value="' + b.escapeHtml(c.id) + '">' + b.escapeHtml(c.name) + '</option>';
    }).join('');
    if (selectedId && cats.some(function (c) { return c.id === selectedId; })) {
      sel.value = selectedId;
    } else if (cats[0]) {
      sel.value = cats[0].id;
    }
  }

  function openAccountModal(accountId) {
    const b = getBridge();
    if (!b) return;
    const ov = b.getOverview();
    const existing = accountId && ov && ov.accounts
      ? ov.accounts.find(function (a) { return a.id === accountId; })
      : null;

    if (existing) {
      $('modal-account-title').textContent = 'Editar Conta ou Carteira';
      $('account-id').value = existing.id;
      $('account-name').value = existing.name;
      $('account-type').value = existing.accountType || 'checking';
      $('account-balance').value = existing.balance;
      $('account-color').value = existing.color || '#0d9488';
    } else {
      $('modal-account-title').textContent = 'Nova Conta ou Carteira';
      $('account-id').value = '';
      $('account-name').value = '';
      $('account-type').value = 'checking';
      $('account-balance').value = '0';
      $('account-color').value = '#0d9488';
    }
    b.openModal('modal-account', '#account-name');
  }

  function openTransferModal() {
    const b = getBridge();
    if (!b) return;
    const ov = b.getOverview();
    const accounts = (ov && ov.accounts) || [];
    if (accounts.length < 2) return;

    const opts = accounts.map(function (a) {
      return '<option value="' + b.escapeHtml(a.id) + '">' + b.escapeHtml(a.name) + ' (' + b.escapeHtml(b.formatCurrency(a.balance)) + ')</option>';
    }).join('');
    $('transfer-from').innerHTML = opts;
    $('transfer-to').innerHTML = opts;
    $('transfer-from').value = accounts[0].id;
    $('transfer-to').value = accounts[1].id;
    $('transfer-amount').value = '';
    b.openModal('modal-transfer', '#transfer-amount');
  }

  function openRecurringModal(recId) {
    const b = getBridge();
    if (!b) return;
    const ov = b.getOverview();
    const found = recId && ov && ov.recurringBills
      ? ov.recurringBills.find(function (s) { return s.bill.id === recId; })
      : null;

    if (found) {
      const bill = found.bill;
      $('modal-recurring-title').textContent = 'Editar Recorrência';
      $('rec-id').value = bill.id;
      $('rec-description').value = bill.description;
      $('rec-type').value = bill.type;
      populateRecurringCategories(bill.type, bill.categoryId);
      $('rec-amount').value = bill.amount;
      $('rec-due').value = bill.dueDay;
      $('rec-payment').value = bill.paymentMethod || 'pix';
      $('rec-tags').value = bill.tags || '';
    } else {
      $('modal-recurring-title').textContent = 'Nova Conta ou Receita Recorrente';
      $('rec-id').value = '';
      $('rec-description').value = '';
      $('rec-type').value = 'expense';
      populateRecurringCategories('expense', null);
      $('rec-amount').value = '';
      $('rec-due').value = '10';
      $('rec-payment').value = 'pix';
      $('rec-tags').value = '';
    }
    b.openModal('modal-recurring', '#rec-description');
  }

  document.addEventListener('mapbuy:rendered', function () {
    renderNetWorthWidget();
    renderAccountsWidget();
    renderRecurringWidget();
    enhanceGoalsSection();
  });

  document.addEventListener('DOMContentLoaded', function () {
    ['goal-target', 'goal-current', 'goal-monthly', 'goal-deadline'].forEach(function (fieldId) {
      const el = $(fieldId);
      if (el) {
        el.addEventListener('input', renderGoalModalRecommendation);
        el.addEventListener('change', renderGoalModalRecommendation);
      }
    });

    const addAccBtn = $('btn-add-account');
    if (addAccBtn) addAccBtn.addEventListener('click', function () { openAccountModal(null); });

    const transferBtn = $('btn-transfer-accounts');
    if (transferBtn) transferBtn.addEventListener('click', openTransferModal);

    const addRecBtn = $('btn-add-recurring');
    if (addRecBtn) addRecBtn.addEventListener('click', function () { openRecurringModal(null); });

    const recTypeSel = $('rec-type');
    if (recTypeSel) {
      recTypeSel.addEventListener('change', function () {
        populateRecurringCategories(recTypeSel.value, null);
      });
    }

    const payAllBtn = $('btn-pay-all-recurring');
    if (payAllBtn) {
      payAllBtn.addEventListener('click', async function () {
        const b = getBridge();
        if (!b) return;
        try {
          const res = await b.api('/api/recurring/pay-all', {
            method: 'POST',
            body: JSON.stringify({ month: b.getSelectedMonth() })
          });
          b.showToast(res.createdCount + ' recorrência(s) lançada(s) no mês!');
          await b.refreshOverview();
        } catch (err) {
          b.showToast(err.message, 'error');
        }
      });
    }

    const formAccount = $('form-account');
    if (formAccount) {
      formAccount.addEventListener('submit', async function (ev) {
        ev.preventDefault();
        const b = getBridge();
        if (!b) return;
        const id = $('account-id').value;
        const payload = {
          name: $('account-name').value.trim(),
          accountType: $('account-type').value,
          balance: Number($('account-balance').value || 0),
          color: $('account-color').value
        };
        try {
          if (id) {
            await b.api('/api/accounts/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(payload) });
            b.showToast('Conta atualizada!');
          } else {
            await b.api('/api/accounts', { method: 'POST', body: JSON.stringify(payload) });
            b.showToast('Conta adicionada!');
          }
          b.closeModal('modal-account');
          await b.refreshOverview();
        } catch (err) {
          b.showToast(err.message, 'error');
        }
      });
    }

    const formTransfer = $('form-transfer');
    if (formTransfer) {
      formTransfer.addEventListener('submit', async function (ev) {
        ev.preventDefault();
        const b = getBridge();
        if (!b) return;
        const payload = {
          fromAccountId: $('transfer-from').value,
          toAccountId: $('transfer-to').value,
          amount: Number($('transfer-amount').value || 0)
        };
        try {
          await b.api('/api/accounts/transfer', { method: 'POST', body: JSON.stringify(payload) });
          b.closeModal('modal-transfer');
          b.showToast('Transferência realizada!');
          await b.refreshOverview();
        } catch (err) {
          b.showToast(err.message, 'error');
        }
      });
    }

    const formRecurring = $('form-recurring');
    if (formRecurring) {
      formRecurring.addEventListener('submit', async function (ev) {
        ev.preventDefault();
        const b = getBridge();
        if (!b) return;
        const id = $('rec-id').value;
        const payload = {
          description: $('rec-description').value.trim(),
          amount: Number($('rec-amount').value || 0),
          type: $('rec-type').value,
          categoryId: $('rec-category').value,
          dueDay: Number($('rec-due').value || 10),
          paymentMethod: $('rec-payment').value,
          tags: $('rec-tags').value.trim(),
          active: true
        };
        try {
          if (id) {
            await b.api('/api/recurring/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(payload) });
            b.showToast('Recorrência atualizada!');
          } else {
            await b.api('/api/recurring', { method: 'POST', body: JSON.stringify(payload) });
            b.showToast('Recorrência cadastrada!');
          }
          b.closeModal('modal-recurring');
          await b.refreshOverview();
        } catch (err) {
          b.showToast(err.message, 'error');
        }
      });
    }

    document.addEventListener('click', async function (ev) {
      const b = getBridge();
      if (!b) return;

      const cfBar = ev.target.closest('.cf-bar[data-month-key]');
      if (cfBar) {
        const mk = cfBar.getAttribute('data-month-key');
        const tip = $('chart-tooltip');
        if (tip) tip.hidden = true;
        b.setSelectedMonth(mk);
        return;
      }

      if (ev.target.closest('#btn-new-goal') || ev.target.closest('[data-edit-goal]')) {
        setTimeout(renderGoalModalRecommendation, 20);
      }

      const goalChip = ev.target.closest('[data-apply-goal-monthly]');
      if (goalChip && $('goal-monthly')) {
        $('goal-monthly').value = goalChip.getAttribute('data-apply-goal-monthly');
        renderGoalModalRecommendation();
        return;
      }

      const aporteGoalBtn = ev.target.closest('[data-aporte-goal]');
      const efContribBtn = ev.target.closest('#btn-ef-contribute');
      if (aporteGoalBtn || efContribBtn) {
        setTimeout(function () {
          const sugBox = $('aporte-suggestion-box');
          const ov = b.getOverview();
          if (!sugBox || !ov) return;
          const chips = [];
          if (aporteGoalBtn) {
            const gid = aporteGoalBtn.getAttribute('data-aporte-goal');
            const gs = (ov.goals || []).find(function (item) { return item.goal.id === gid; });
            if (gs && !gs.completed) {
              const rec = computeGoalContributionRecommendation(ov, gs.targetAmount, gs.currentAmount, gs.goal.monthlyPlanned, gs.goal.deadline);
              if (gs.goal.monthlyPlanned > 0) chips.push({ label: 'Planejado', amount: Math.min(gs.remaining, gs.goal.monthlyPlanned) });
              if (rec.recommendedMonthly > 0 && Math.abs(rec.recommendedMonthly - gs.goal.monthlyPlanned) >= 0.5) {
                chips.push({ label: rec.hasDeadline ? 'Ideal p/ prazo' : 'Sugerido', amount: Math.min(gs.remaining, rec.recommendedMonthly) });
              }
              if (gs.remaining > 0) chips.push({ label: 'Quitar meta', amount: gs.remaining });
            }
          } else if (efContribBtn && ov.emergencyFund && ov.emergencyFund.remaining > 0) {
            const remEf = ov.emergencyFund.remaining;
            const bal = ov.summary ? Number(ov.summary.balance || 0) : 0;
            const cap = bal > 0 ? Math.min(remEf, Math.round(bal * 0.4 * 100) / 100) : 0;
            if (cap >= 10) chips.push({ label: '40% da sobra', amount: cap });
            chips.push({ label: 'Completar reserva', amount: remEf });
          }
          if (chips.length > 0) {
            sugBox.hidden = false;
            sugBox.innerHTML =
              '<div class="goal-rec-header"><span>Sugestões rápidas de aporte:</span></div>' +
              '<div class="goal-rec-chips">' +
                chips.map(function (c) {
                  return '<button type="button" class="goal-rec-chip" data-apply-aporte-amount="' + Number(c.amount).toFixed(2) + '">' +
                    b.escapeHtml(c.label) + ': ' + b.escapeHtml(b.formatCurrency(c.amount)) +
                  '</button>';
                }).join('') +
              '</div>';
          } else {
            sugBox.hidden = true;
            sugBox.innerHTML = '';
          }
        }, 20);
      }

      const aporteChip = ev.target.closest('[data-apply-aporte-amount]');
      if (aporteChip && $('aporte-amount')) {
        $('aporte-amount').value = aporteChip.getAttribute('data-apply-aporte-amount');
        $('aporte-amount').focus();
        return;
      }

      const tagBtn = ev.target.closest('[data-filter-tag]');
      if (tagBtn) {
        b.filterByTag(tagBtn.getAttribute('data-filter-tag'));
        return;
      }

      const quickRuleBtn = ev.target.closest('[data-imp-rule]');
      if (quickRuleBtn) {
        await b.createRuleFromImportPreview(Number(quickRuleBtn.getAttribute('data-imp-rule')));
        return;
      }

      const editAcc = ev.target.closest('[data-edit-account]');
      if (editAcc) {
        openAccountModal(editAcc.getAttribute('data-edit-account'));
        return;
      }

      const delAcc = ev.target.closest('[data-del-account]');
      if (delAcc) {
        const accId = delAcc.getAttribute('data-del-account');
        b.openConfirmModal('Remover conta', 'Deseja remover esta conta/carteira do cálculo de patrimônio?', [
          { label: 'Cancelar', className: 'btn btn-secondary' },
          {
            label: 'Remover',
            className: 'btn btn-danger',
            onClick: async function () {
              try {
                await b.api('/api/accounts/' + encodeURIComponent(accId), { method: 'DELETE' });
                b.showToast('Conta removida.');
                await b.refreshOverview();
              } catch (err) {
                b.showToast(err.message, 'error');
              }
            }
          }
        ]);
        return;
      }

      const payRec = ev.target.closest('[data-pay-recurring]');
      if (payRec) {
        const recId = payRec.getAttribute('data-pay-recurring');
        try {
          await b.api('/api/recurring/' + encodeURIComponent(recId) + '/pay', {
            method: 'POST',
            body: JSON.stringify({ month: b.getSelectedMonth() })
          });
          b.showToast('Conta recorrente lançada no mês!');
          await b.refreshOverview();
        } catch (err) {
          b.showToast(err.message, 'error');
        }
        return;
      }

      const editRec = ev.target.closest('[data-edit-recurring]');
      if (editRec) {
        openRecurringModal(editRec.getAttribute('data-edit-recurring'));
        return;
      }

      const delRec = ev.target.closest('[data-del-recurring]');
      if (delRec) {
        const recId = delRec.getAttribute('data-del-recurring');
        b.openConfirmModal('Excluir recorrência', 'Deseja remover esta conta recorrente? Os lançamentos já baixados serão mantidos.', [
          { label: 'Cancelar', className: 'btn btn-secondary' },
          {
            label: 'Excluir',
            className: 'btn btn-danger',
            onClick: async function () {
              try {
                await b.api('/api/recurring/' + encodeURIComponent(recId), { method: 'DELETE' });
                b.showToast('Recorrência excluída.');
                await b.refreshOverview();
              } catch (err) {
                b.showToast(err.message, 'error');
              }
            }
          }
        ]);
      }
    });
  });
})();
