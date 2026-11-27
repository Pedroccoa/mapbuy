(function () {
  'use strict';

  const VIEW_TITLES = {
    dashboard: 'Visão Geral',
    transactions: 'Lançamentos',
    budget: 'Orçamento 50/30/20',
    cards: 'Cartões e Parcelas',
    goals: 'Metas e Reserva',
    banks: 'Bancos e Importação',
    loans: 'Empréstimos',
    advisor: 'Bot & Projeção'
  };

  const PAYMENT_LABELS = {
    pix: 'Pix',
    debito: 'Débito',
    dinheiro: 'Dinheiro',
    credito: 'Cartão'
  };

  const BUCKET_LABELS = {
    essenciais: 'Essenciais',
    estilo_vida: 'Estilo de Vida',
    metas_dividas: 'Metas & Futuro'
  };

  const ICONS = {
    sun: '<svg viewBox="0 0 24 24" class="icon-svg icon-sm" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><circle cx="12" cy="12" r="4"/><path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41"/></svg>',
    moon: '<svg viewBox="0 0 24 24" class="icon-svg icon-sm" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z"/></svg>',
    upRight: '<svg viewBox="0 0 24 24" class="icon-svg icon-sm" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><line x1="7" y1="17" x2="17" y2="7"/><polyline points="7 7 17 7 17 17"/></svg>',
    downRight: '<svg viewBox="0 0 24 24" class="icon-svg icon-sm" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"><line x1="7" y1="7" x2="17" y2="17"/><polyline points="17 7 17 17 7 17"/></svg>',
    scale: '<svg viewBox="0 0 24 24" class="icon-svg icon-sm" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><line x1="12" y1="3" x2="12" y2="21"/><path d="M5 7h14"/><path d="M3 14l2-7 2 7a2 2 0 0 1-4 0z"/><path d="M17 14l2-7 2 7a2 2 0 0 1-4 0z"/></svg>',
    shield: '<svg viewBox="0 0 24 24" class="icon-svg icon-sm" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg>',
    edit: '<svg viewBox="0 0 24 24" class="icon-svg icon-xs" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><path d="M12 20h9"/><path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z"/></svg>',
    trash: '<svg viewBox="0 0 24 24" class="icon-svg icon-xs" fill="none" stroke="currentColor" stroke-width="1.9" stroke-linecap="round" stroke-linejoin="round"><polyline points="3 6 5 6 21 6"/><path d="M19 6l-1 14a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2L5 6"/><path d="M10 11v6M14 11v6"/></svg>',
    plus: '<svg viewBox="0 0 24 24" class="icon-svg icon-xs" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg>',
    eye: '<svg viewBox="0 0 24 24" class="icon-svg" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/></svg>',
    eyeOff: '<svg viewBox="0 0 24 24" class="icon-svg" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round"><path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19m-6.72-1.07a3 3 0 1 1-4.24-4.24"/><line x1="1" y1="1" x2="23" y2="23"/></svg>'
  };

  const UI_NAV_STORAGE_KEY = 'mapbuy_ui_nav';

  function loadUiNavState() {
    try {
      const raw = sessionStorage.getItem(UI_NAV_STORAGE_KEY);
      if (!raw) return {};
      const parsed = JSON.parse(raw);
      return {
        month: typeof parsed.month === 'string' && /^\d{4}-\d{2}$/.test(parsed.month) ? parsed.month : null,
        view: typeof parsed.view === 'string' && VIEW_TITLES[parsed.view] ? parsed.view : null,
        cardId: typeof parsed.cardId === 'string' && parsed.cardId ? parsed.cardId : null,
        sidebarCollapsed: Boolean(parsed.sidebarCollapsed),
        privacyMode: Boolean(parsed.privacyMode)
      };
    } catch (_) {
      return {};
    }
  }

  const initialNav = loadUiNavState();
  let hasStoredMonth = Boolean(initialNav.month);
  let initialAutoMonthChecked = false;
  let csrfToken = null;
  let authMode = 'unlock';
  let overview = null;
  let selectedMonth = initialNav.month || getCurrentMonthKey();
  let activeView = initialNav.view || 'dashboard';
  let selectedCardId = initialNav.cardId || null;
  let privacyMode = Boolean(initialNav.privacyMode);
  let txFormType = 'expense';
  let pendingRequests = 0;
  let loadingShowTimer = null;
  const overviewCache = new Map();
  let overviewReqSeq = 0;
  let overviewAbortCtrl = null;
  let updatingFadeTimer = null;
  let prefetchTimer = null;

  let sortState = { field: 'date', dir: 'desc' };
  let activeChip = 'all';
  let selectedTxIds = new Set();
  let lastFilteredTx = [];
  let cmdActiveIdx = 0;
  let cmdFlatItems = [];
  let importPreviewData = null;
  let botHasLoadedCheckIn = false;
  let botUserAsked = false;

  function saveUiNavState() {
    try {
      const shell = $('app-shell');
      sessionStorage.setItem(UI_NAV_STORAGE_KEY, JSON.stringify({
        month: selectedMonth,
        view: activeView,
        cardId: selectedCardId,
        sidebarCollapsed: Boolean(shell && shell.classList.contains('sidebar-collapsed')),
        privacyMode: privacyMode
      }));
    } catch (_) {
      // Ignora se sessionStorage estiver indisponível
    }
  }

  const filters = {
    search: '',
    type: 'all',
    category: 'all',
    nature: 'all',
    payment: 'all'
  };

  function $(id) {
    return document.getElementById(id);
  }

  function escapeHtml(str) {
    return String(str == null ? '' : str)
      .replace(/&/g, '&amp;')
      .replace(/</g, '&lt;')
      .replace(/>/g, '&gt;')
      .replace(/"/g, '&quot;')
      .replace(/'/g, '&#39;');
  }

  function getCurrentMonthKey() {
    const now = new Date();
    return now.getFullYear() + '-' + String(now.getMonth() + 1).padStart(2, '0');
  }

  function shiftMonthKey(monthKey, offset) {
    const parts = monthKey.split('-').map(Number);
    const total = parts[0] * 12 + (parts[1] - 1) + offset;
    const y = Math.floor(total / 12);
    const m = ((total % 12) + 12) % 12 + 1;
    return String(y).padStart(4, '0') + '-' + String(m).padStart(2, '0');
  }

  function formatCurrency(val) {
    return Number(val || 0).toLocaleString('pt-BR', {
      style: 'currency',
      currency: 'BRL',
      minimumFractionDigits: 2,
      maximumFractionDigits: 2
    });
  }

  function formatCompactBRL(val) {
    const abs = Math.abs(Number(val || 0));
    if (abs >= 1000) {
      return 'R$ ' + (val / 1000).toFixed(1).replace('.', ',') + 'k';
    }
    return 'R$ ' + Math.round(val);
  }

  function formatDateBR(isoDate) {
    if (!isoDate || !/^\d{4}-\d{2}-\d{2}$/.test(isoDate)) return isoDate || '';
    const p = isoDate.split('-');
    return p[2] + '/' + p[1] + '/' + p[0];
  }

  function formatMonthShort(monthKey) {
    const months = ['Jan', 'Fev', 'Mar', 'Abr', 'Mai', 'Jun', 'Jul', 'Ago', 'Set', 'Out', 'Nov', 'Dez'];
    const p = monthKey.split('-').map(Number);
    return (months[p[1] - 1] || monthKey) + '/' + String(p[0]).slice(-2);
  }

  function showToast(message, variant) {
    const container = $('toast-container');
    if (!container) return;
    const toast = document.createElement('div');
    toast.className = 'toast' + (variant ? ' ' + variant : '');
    toast.textContent = message;
    container.appendChild(toast);
    setTimeout(function () { toast.remove(); }, 3400);
  }

  function setLoading(isLoading) {
    pendingRequests = Math.max(0, pendingRequests + (isLoading ? 1 : -1));
    const bar = $('top-loading-bar');
    if (!bar) return;
    if (pendingRequests > 0) {
      if (!loadingShowTimer) {
        loadingShowTimer = setTimeout(function () {
          loadingShowTimer = null;
          if (pendingRequests > 0 && $('top-loading-bar')) {
            $('top-loading-bar').classList.add('visible');
          }
        }, 180);
      }
    } else {
      if (loadingShowTimer) {
        clearTimeout(loadingShowTimer);
        loadingShowTimer = null;
      }
      bar.classList.remove('visible');
    }
  }

  async function api(url, options) {
    const opts = Object.assign({ credentials: 'same-origin' }, options || {});
    const isSilent = Boolean(opts.silent);
    delete opts.silent;
    const headers = Object.assign({}, opts.headers || {});
    const method = (opts.method || 'GET').toUpperCase();

    if (method !== 'GET' && method !== 'HEAD') {
      if (csrfToken) headers['X-CSRF-Token'] = csrfToken;
      if (opts.body && !(opts.body instanceof FormData) && !headers['Content-Type']) {
        headers['Content-Type'] = 'application/json';
      }
    }
    opts.headers = headers;

    if (!isSilent) setLoading(true);
    try {
      const resp = await fetch(url, opts);
      if (resp.status === 401 && !url.startsWith('/api/auth/')) {
        if (!isSilent) {
          showLockedScreen('unlock', 'Sessão expirada ou cofre bloqueado. Digite sua senha para continuar.');
        }
        throw new Error('Sessão expirada');
      }

      const contentType = resp.headers.get('content-type') || '';
      if (contentType.includes('application/json')) {
        const data = await resp.json();
        if (!resp.ok) throw new Error(data.error || 'Erro ao processar solicitação.');
        if (method !== 'GET' && method !== 'HEAD' &&
            !url.startsWith('/api/bot/ask') && !url.startsWith('/api/auth/status')) {
          overviewCache.clear();
        }
        return data;
      }

      if (!resp.ok) throw new Error('Erro na requisição (' + resp.status + ')');
      if (method !== 'GET' && method !== 'HEAD') {
        overviewCache.clear();
      }
      return resp;
    } finally {
      if (!isSilent) setLoading(false);
    }
  }

  function updatePasswordStrength() {
    if (authMode !== 'setup') return;
    const pwd = $('auth-password').value || '';
    let score = 0;
    if (pwd.length >= 6) score += 30;
    if (pwd.length >= 10) score += 20;
    if (/[A-Z]/.test(pwd) && /[a-z]/.test(pwd)) score += 20;
    if (/\d/.test(pwd)) score += 15;
    if (/[^A-Za-z0-9]/.test(pwd)) score += 15;

    const meter = $('auth-strength-meter');
    const lbl = $('auth-strength-label');
    meter.value = score;
    meter.className = 'meter strength-meter ' + (score >= 80 ? '' : score >= 50 ? 'warning' : 'danger');
    lbl.textContent = score >= 80 ? 'Forte' : score >= 50 ? 'Média' : 'Fraca';
  }

  function showLockedScreen(mode, customMessage) {
    authMode = mode;
    $('auth-screen').hidden = false;
    $('app-shell').hidden = true;
    $('auth-password').value = '';
    $('auth-password').type = 'password';
    $('btn-toggle-auth-pwd').innerHTML = ICONS.eye;
    $('auth-password-confirm').value = '';
    $('auth-error').hidden = true;

    if (mode === 'setup') {
      $('auth-title').textContent = 'Criar Cofre Financeiro';
      $('auth-subtitle').textContent = customMessage || 'Defina uma senha mestre para proteger seus dados com AES-256-GCM no servidor local C#.';
      $('auth-confirm-group').hidden = false;
      $('auth-strength-wrap').hidden = false;
      $('auth-password').setAttribute('autocomplete', 'new-password');
      $('auth-submit-btn').textContent = 'Criar e Desbloquear Cofre';
      updatePasswordStrength();
    } else {
      $('auth-title').textContent = 'Cofre Financeiro Bloqueado';
      $('auth-subtitle').textContent = customMessage || 'Informe sua senha mestre para descriptografar seus dados.';
      $('auth-confirm-group').hidden = true;
      $('auth-strength-wrap').hidden = true;
      $('auth-password').setAttribute('autocomplete', 'current-password');
      $('auth-submit-btn').textContent = 'Desbloquear Cofre';
    }

    setTimeout(function () {
      if ($('auth-password')) $('auth-password').focus();
    }, 40);
  }

  async function initAuth() {
    try {
      const status = await api('/api/auth/status');
      if (status.unlocked && status.csrfToken) {
        csrfToken = status.csrfToken;
        await enterApp();
      } else if (!status.vaultExists) {
        showLockedScreen('setup');
      } else {
        showLockedScreen('unlock');
      }
    } catch (err) {
      showLockedScreen('unlock', 'Não foi possível verificar o servidor: ' + err.message);
    }
  }

  const MONTH_NAMES_FULL = ['Janeiro', 'Fevereiro', 'Março', 'Abril', 'Maio', 'Junho', 'Julho', 'Agosto', 'Setembro', 'Outubro', 'Novembro', 'Dezembro'];
  let lastMonthSelectSig = '';

  function compareMonthKeys(a, b) {
    if (a === b) return 0;
    const pa = String(a || '').split('-');
    const pb = String(b || '').split('-');
    const ya = Number(pa[0]) || 0;
    const ma = Number(pa[1]) || 0;
    const yb = Number(pb[0]) || 0;
    const mb = Number(pb[1]) || 0;
    if (ya !== yb) return ya - yb;
    return ma - mb;
  }

  function monthKeyToIndex(mk) {
    const p = String(mk || '').split('-');
    return (Number(p[0]) || 0) * 12 + ((Number(p[1]) || 1) - 1);
  }

  function formatMonthLong(monthKey) {
    const p = monthKey.split('-').map(Number);
    return (MONTH_NAMES_FULL[p[1] - 1] || monthKey) + ' de ' + p[0];
  }

  function applyPrivacyMode() {
    const shell = $('app-shell');
    if (shell) shell.classList.toggle('privacy-mode', privacyMode);
    const btn = $('btn-privacy-toggle');
    if (btn) {
      btn.innerHTML = privacyMode ? ICONS.eyeOff : ICONS.eye;
      btn.title = privacyMode ? 'Mostrar valores (P)' : 'Ocultar valores / Modo Privacidade (P)';
      btn.classList.toggle('active-toggle', privacyMode);
    }
  }

  function renderMonthQuickSelect() {
    const sel = $('month-quick-select');
    if (!sel || !overview) return;
    const activeList = (overview.activeMonths || []).slice().sort(compareMonthKeys);
    const activeSet = {};
    activeList.forEach(function (m) { activeSet[m] = true; });

    const allSet = {};
    activeList.forEach(function (m) { allSet[m] = true; });
    allSet[selectedMonth] = true;
    allSet[getCurrentMonthKey()] = true;

    const endpoints = Object.keys(allSet).sort(compareMonthKeys);
    let orderedMonths = endpoints;
    if (endpoints.length >= 2) {
      const startIdx = monthKeyToIndex(endpoints[0]);
      const endIdx = monthKeyToIndex(endpoints[endpoints.length - 1]);
      if (endIdx - startIdx <= 36) {
        const spanSet = {};
        for (let i = startIdx; i <= endIdx; i++) {
          const y = Math.floor(i / 12);
          const m = (i % 12) + 1;
          spanSet[String(y).padStart(4, '0') + '-' + String(m).padStart(2, '0')] = true;
        }
        endpoints.forEach(function (k) { spanSet[k] = true; });
        orderedMonths = Object.keys(spanSet).sort(compareMonthKeys);
      }
    }

    const sig = orderedMonths.map(function (mk) { return mk + (activeSet[mk] ? '*' : ''); }).join('|');
    if (sig !== lastMonthSelectSig) {
      lastMonthSelectSig = sig;
      sel.innerHTML = orderedMonths.map(function (mk) {
        const activeAttr = activeSet[mk] ? ' data-active="1"' : '';
        return '<option value="' + escapeHtml(mk) + '"' + activeAttr + '>' + escapeHtml(formatMonthLong(mk)) + '</option>';
      }).join('');
    }
    sel.value = selectedMonth;
  }

  function computeOverviewFingerprint(ov) {
    if (!ov || !ov.summary) return '';
    return [
      ov.monthKey,
      ov.theme,
      ov.summary.transactionsCount,
      ov.summary.totalIncome,
      ov.summary.totalExpense,
      ov.summary.balance,
      (ov.cards || []).length,
      (ov.loans && ov.loans.activeCount) || 0,
      (ov.loans && ov.loans.payrollMonthlyBurden) || 0,
      (ov.missingInstallments || []).length,
      (ov.activeMonths || []).length,
      ov.profile && ov.profile.monthlySalary
    ].join('|');
  }

  function setContentUpdating(isUpdating) {
    const content = document.querySelector('.content-wrap');
    if (!content) return;
    if (isUpdating) {
      if (!updatingFadeTimer) {
        updatingFadeTimer = setTimeout(function () {
          updatingFadeTimer = null;
          const el = document.querySelector('.content-wrap');
          if (el) el.classList.add('is-updating');
        }, 80);
      }
    } else {
      if (updatingFadeTimer) {
        clearTimeout(updatingFadeTimer);
        updatingFadeTimer = null;
      }
      content.classList.remove('is-updating');
    }
  }

  function applyOverviewData(data) {
    overview = data;
    applyTheme();
    renderMonthQuickSelect();
    $('btn-today-month').hidden = selectedMonth === getCurrentMonthKey();

    if (overview.cards.length > 0 && !overview.cards.some(function (c) { return c.card.id === selectedCardId; })) {
      selectedCardId = overview.cards[0].card.id;
      saveUiNavState();
    } else if (overview.cards.length === 0) {
      selectedCardId = null;
    }

    renderCurrentView();
  }

  function scheduleAdjacentPrefetch(baseMonth) {
    if (prefetchTimer) clearTimeout(prefetchTimer);
    prefetchTimer = setTimeout(function () {
      prefetchTimer = null;
      if (!csrfToken || !overview) return;
      [shiftMonthKey(baseMonth, -1), shiftMonthKey(baseMonth, 1)].forEach(function (targetMonth) {
        if (overviewCache.has(targetMonth)) return;
        api('/api/overview?month=' + encodeURIComponent(targetMonth), { silent: true })
          .then(function (data) {
            if (csrfToken) overviewCache.set(targetMonth, data);
          })
          .catch(function () {
            // Prefetch em segundo plano ignora falhas silenciosamente
          });
      });
    }, 120);
  }

  async function enterApp() {
    $('auth-screen').hidden = true;
    $('app-shell').hidden = false;
    $('app-shell').classList.toggle('sidebar-collapsed', Boolean(initialNav.sidebarCollapsed));
    applyPrivacyMode();
    applyActiveViewChrome(activeView);
    initialAutoMonthChecked = false;
    overviewCache.clear();
    await refreshOverview({ forceFetch: true });
  }

  async function refreshOverview(options) {
    const forceFetch = Boolean(options && options.forceFetch);
    const targetMonth = selectedMonth;
    const reqId = ++overviewReqSeq;

    if (overviewAbortCtrl) {
      overviewAbortCtrl.abort();
    }
    overviewAbortCtrl = new AbortController();
    const signal = overviewAbortCtrl.signal;

    if (!forceFetch && initialAutoMonthChecked && overviewCache.has(targetMonth)) {
      applyOverviewData(overviewCache.get(targetMonth));
      scheduleAdjacentPrefetch(targetMonth);

      api('/api/overview?month=' + encodeURIComponent(targetMonth), { silent: true, signal: signal })
        .then(function (fresh) {
          if (reqId !== overviewReqSeq) return;
          overviewCache.set(targetMonth, fresh);
          if (computeOverviewFingerprint(fresh) !== computeOverviewFingerprint(overview)) {
            applyOverviewData(fresh);
          }
        })
        .catch(function () {
          // Revalidação silenciosa ignora AbortError/erros transitórios
        });
      return;
    }

    if (overview) setContentUpdating(true);
    try {
      let data = await api('/api/overview?month=' + encodeURIComponent(targetMonth), { signal: signal });
      if (reqId !== overviewReqSeq) return;

      if (!initialAutoMonthChecked) {
        initialAutoMonthChecked = true;
        if (!hasStoredMonth &&
            data.hasAnyTransactions &&
            data.monthTransactions.length === 0 &&
            data.suggestedActiveMonth &&
            data.suggestedActiveMonth !== targetMonth) {
          selectedMonth = data.suggestedActiveMonth;
          hasStoredMonth = true;
          saveUiNavState();
          data = await api('/api/overview?month=' + encodeURIComponent(selectedMonth), { signal: signal });
          if (reqId !== overviewReqSeq) return;
          showToast('Exibindo ' + data.monthLabel + ' (mês com movimentações).');
        }
      }

      overviewCache.set(selectedMonth, data);
      applyOverviewData(data);
      scheduleAdjacentPrefetch(selectedMonth);
    } catch (err) {
      if (err && err.name === 'AbortError') return;
      throw err;
    } finally {
      if (reqId === overviewReqSeq) {
        setContentUpdating(false);
      }
    }
  }

  function applyTheme() {
    const theme = overview && overview.theme === 'dark' ? 'dark' : 'light';
    document.documentElement.setAttribute('data-theme', theme);
    const btn = $('btn-theme-toggle');
    if (btn) {
      btn.innerHTML = theme === 'dark' ? ICONS.sun : ICONS.moon;
      btn.title = theme === 'dark' ? 'Mudar para tema claro' : 'Mudar para tema escuro';
    }
  }

  function openModal(id, focusSelector) {
    const el = $(id);
    if (!el) return;
    el.hidden = false;
    if (focusSelector) {
      const target = el.querySelector(focusSelector);
      if (target) setTimeout(function () { target.focus(); }, 30);
    }
  }

  function closeModal(id) {
    const el = $(id);
    if (el) el.hidden = true;
  }

  function closeAllModals() {
    document.querySelectorAll('.modal-backdrop').forEach(function (m) { m.hidden = true; });
  }

  function hasOpenModal() {
    return Array.from(document.querySelectorAll('.modal-backdrop')).some(function (m) { return !m.hidden; });
  }

  function openConfirmModal(title, message, buttons) {
    $('modal-confirm-title').textContent = title;
    $('modal-confirm-message').textContent = message;
    const actionsEl = $('modal-confirm-actions');
    actionsEl.innerHTML = '';

    buttons.forEach(function (cfg) {
      const btn = document.createElement('button');
      btn.type = 'button';
      btn.className = cfg.className || 'btn btn-secondary';
      btn.textContent = cfg.label;
      btn.addEventListener('click', function () {
        closeModal('modal-confirm');
        if (typeof cfg.onClick === 'function') cfg.onClick();
      });
      actionsEl.appendChild(btn);
    });

    openModal('modal-confirm');
  }

  function applyActiveViewChrome(viewName) {
    if (!VIEW_TITLES[viewName]) return;
    activeView = viewName;
    document.querySelectorAll('.nav-item').forEach(function (btn) {
      btn.classList.toggle('active', btn.getAttribute('data-view') === viewName);
    });
    document.querySelectorAll('.view-section').forEach(function (sec) {
      sec.hidden = sec.id !== 'view-' + viewName;
    });
    $('page-title').textContent = VIEW_TITLES[viewName];
  }

  function switchView(viewName) {
    if (!VIEW_TITLES[viewName]) return;
    applyActiveViewChrome(viewName);
    saveUiNavState();
    $('sidebar').classList.remove('open');
    $('sidebar-overlay').classList.remove('open');
    try {
      window.scrollTo({ top: 0, behavior: 'instant' });
    } catch (_) {
      window.scrollTo(0, 0);
    }
    renderCurrentView();
  }

  function renderGlobalKpiBar() {
    const bar = $('global-kpi-bar');
    if (!bar) return;
    if (!overview || !overview.summary || activeView === 'dashboard') {
      bar.hidden = true;
      return;
    }

    const s = overview.summary;
    const hasPayroll = Number(s.payrollLoanDeduction || 0) > 0;
    const incomeTitle = hasPayroll ? 'Receita Líquida' : 'Receitas';
    const incomeSub = hasPayroll
      ? 'Bruta ' + formatCurrency(s.grossIncome) + ' • Consig. -' + formatCurrency(s.payrollLoanDeduction)
      : 'Competência ' + formatMonthShort(overview.monthKey);
    const balClass = s.balance >= 0 ? 'positive-text' : 'negative-text';
    const balSub = s.totalIncome > 0
      ? 'Poupança: ' + Number(s.savingsRate).toFixed(1).replace('.', ',') + '%'
      : 'Ver Visão Geral →';

    bar.hidden = false;
    bar.innerHTML =
      '<button type="button" class="global-kpi-item income" data-goto="dashboard">' +
        '<div class="global-kpi-meta">' +
          '<span class="global-kpi-label">' + incomeTitle + '</span>' +
          '<strong class="global-kpi-val num positive-text">' + escapeHtml(formatCurrency(s.totalIncome)) + '</strong>' +
          '<span class="global-kpi-sub">' + escapeHtml(incomeSub) + '</span>' +
        '</div>' +
        '<span class="kpi-pill income">' + ICONS.upRight + '</span>' +
      '</button>' +
      '<button type="button" class="global-kpi-item expense" data-goto="dashboard">' +
        '<div class="global-kpi-meta">' +
          '<span class="global-kpi-label">Despesas</span>' +
          '<strong class="global-kpi-val num negative-text">' + escapeHtml(formatCurrency(s.totalExpense)) + '</strong>' +
          '<span class="global-kpi-sub">Cartão ' + escapeHtml(formatCurrency(s.creditCardExpense || 0)) + ' • Direto ' + escapeHtml(formatCurrency(s.directExpense || 0)) + '</span>' +
        '</div>' +
        '<span class="kpi-pill expense">' + ICONS.downRight + '</span>' +
      '</button>' +
      '<button type="button" class="global-kpi-item balance" data-goto="dashboard">' +
        '<div class="global-kpi-meta">' +
          '<span class="global-kpi-label">Saldo Líquido</span>' +
          '<strong class="global-kpi-val num ' + balClass + '">' + escapeHtml(formatCurrency(s.balance)) + '</strong>' +
          '<span class="global-kpi-sub">' + escapeHtml(balSub) + '</span>' +
        '</div>' +
        '<span class="kpi-pill balance">' + ICONS.scale + '</span>' +
      '</button>';
  }

  function renderCurrentView() {
    if (!overview) return;
    renderGlobalKpiBar();
    if (activeView === 'dashboard') renderDashboard();
    else if (activeView === 'transactions') renderTransactionsView();
    else if (activeView === 'budget') renderBudgetView();
    else if (activeView === 'cards') renderCardsView();
    else if (activeView === 'goals') renderGoalsView();
    else if (activeView === 'banks') renderBanksView();
    else if (activeView === 'loans') renderLoansView();
    else if (activeView === 'advisor') renderAdvisorView();
  }

  function renderDeltaPill(deltaPct, invertSemantic) {
    if (deltaPct === null || deltaPct === undefined) {
      return '<span class="delta-pill delta-neutral">Sem base ant.</span>';
    }
    const num = Number(deltaPct);
    const sign = num > 0 ? '+' : '';
    const text = sign + num.toFixed(1).replace('.', ',') + '% vs mês ant.';
    let cls = 'delta-neutral';
    if (num !== 0) {
      const isGood = invertSemantic ? num < 0 : num > 0;
      cls = isGood ? 'delta-good' : 'delta-bad';
    }
    return '<span class="delta-pill ' + cls + '">' + escapeHtml(text) + '</span>';
  }

  function renderBucketsHtml(summary) {
    const order = ['essenciais', 'estilo_vida', 'metas_dividas'];
    return '<div class="bucket-list">' + order.map(function (key) {
      const b = summary.buckets[key];
      const fillRatio = b.targetPct > 0 ? Math.min(100, (b.actualPctOfIncome / b.targetPct) * 100) : 0;
      let cls = 'indigo';
      if (key === 'metas_dividas') {
        cls = b.actualPctOfIncome >= b.targetPct ? '' : 'warning';
      } else if (b.isOver) {
        cls = 'danger';
      } else if (fillRatio >= 85) {
        cls = 'warning';
      }

      const targetInfo = summary.totalIncome > 0
        ? 'Meta: ' + b.targetPct + '% (' + formatCurrency(b.targetAmount) + ')'
        : 'Meta: ' + b.targetPct + '% da renda';

      return (
        '<div>' +
          '<div class="bucket-row-top">' +
            '<span class="bucket-name">' + escapeHtml(b.label) + '</span>' +
            '<span class="bucket-stats num"><strong>' + escapeHtml(formatCurrency(b.actual)) + '</strong> (' + Number(b.actualPctOfIncome).toFixed(1).replace('.', ',') + '%) • ' + escapeHtml(targetInfo) + '</span>' +
          '</div>' +
          '<progress class="meter ' + cls + '" value="' + fillRatio.toFixed(1) + '" max="100"></progress>' +
        '</div>'
      );
    }).join('') + '</div>';
  }

  function renderDashboard() {
    const s = overview.summary || { totalIncome: 0, totalExpense: 0, balance: 0, savingsRate: 0, fixedExpense: 0, variableExpense: 0, byCategory: [], buckets: {} };
    const comp = overview.comparison || {};
    const ef = overview.emergencyFund || { currentAmount: 0, monthsCovered: 0, targetMonths: 6, progressPct: 0 };
    const health = overview.health || { score: 0, classification: 'Sem dados', breakdown: { savingsPts: 0, budgetPts: 0, efPts: 0, cardPts: 0 }, insights: [] };

    $('welcome-banner').hidden = overview.hasAnyTransactions;

    const balClass = s.balance >= 0 ? 'positive-text' : 'negative-text';
    const savingsText = s.totalIncome > 0
      ? 'Taxa de poupança: ' + Number(s.savingsRate).toFixed(1).replace('.', ',') + '%'
      : 'Sem receitas lançadas no mês';

    const hasPayroll = Number(s.payrollLoanDeduction || 0) > 0;
    const incomeTitle = hasPayroll ? 'Receita Líquida' : 'Receitas';
    const incomeSub = hasPayroll
      ? 'Bruta: ' + formatCurrency(s.grossIncome) + ' • Consignado: -' + formatCurrency(s.payrollLoanDeduction)
      : 'Competência ' + formatMonthShort(overview.monthKey);

    $('dashboard-kpis').innerHTML =
      '<div class="kpi-card kpi-income">' +
        '<div class="kpi-header"><span>' + incomeTitle + '</span><span class="kpi-pill income">' + ICONS.upRight + '</span></div>' +
        '<div class="kpi-value-row">' +
          '<div class="kpi-value positive-text">' + escapeHtml(formatCurrency(s.totalIncome)) + '</div>' +
          renderDeltaPill(comp.incomeDeltaPct, false) +
        '</div>' +
        '<div class="kpi-sub">' + escapeHtml(incomeSub) + '</div>' +
      '</div>' +
      '<div class="kpi-card kpi-expense">' +
        '<div class="kpi-header"><span>Despesas</span><span class="kpi-pill expense">' + ICONS.downRight + '</span></div>' +
        '<div class="kpi-value-row">' +
          '<div class="kpi-value negative-text">' + escapeHtml(formatCurrency(s.totalExpense)) + '</div>' +
          renderDeltaPill(comp.expenseDeltaPct, true) +
        '</div>' +
        '<div class="kpi-sub">Fixas: ' + escapeHtml(formatCurrency(s.fixedExpense)) + ' • Var.: ' + escapeHtml(formatCurrency(s.variableExpense)) + '</div>' +
      '</div>' +
      '<div class="kpi-card kpi-balance">' +
        '<div class="kpi-header"><span>Saldo Líquido</span><span class="kpi-pill balance">' + ICONS.scale + '</span></div>' +
        '<div class="kpi-value-row">' +
          '<div class="kpi-value ' + balClass + '">' + escapeHtml(formatCurrency(s.balance)) + '</div>' +
        '</div>' +
        '<div class="kpi-sub">' + escapeHtml(savingsText) + '</div>' +
      '</div>' +
      '<div class="kpi-card kpi-reserve">' +
        '<div class="kpi-header"><span>Reserva de Emergência</span><span class="kpi-pill reserve">' + ICONS.shield + '</span></div>' +
        '<div class="kpi-value-row">' +
          '<div class="kpi-value">' + escapeHtml(formatCurrency(ef.currentAmount)) + '</div>' +
        '</div>' +
        '<div class="kpi-sub">Cobre ' + Number(ef.monthsCovered).toFixed(1).replace('.', ',') + ' de ' + ef.targetMonths + ' meses (' + Math.round(ef.progressPct) + '%)</div>' +
      '</div>';

    const plan = overview.savingsPlan || { effectiveMonthlyIncome: 0, recommendedMonthlySavings: 0, avg12MonthSurplus: 0 };
    const loansOv = overview.loans || { activeCount: 0, totalMonthlyBurden: 0, totalRemainingDebt: 0, payrollMonthlyBurden: 0 };
    const missingList = overview.missingInstallments || [];
    const totalMissingCnt = missingList.reduce(function (acc, m) { return acc + m.missingNumbers.length; }, 0);
    const nextCardMonth = (overview.futureProjection || [])[1];

    const planTitle = plan.effectiveMonthlyIncome > 0
      ? formatCurrency(plan.recommendedMonthlySavings) + '/mês'
      : 'Configurar salário';
    const planSub = plan.effectiveMonthlyIncome > 0
      ? 'Sobra média 12m: ' + formatCurrency(plan.avg12MonthSurplus)
      : 'Defina seu salário para projetar 12 meses';

    const loansTitle = loansOv.activeCount > 0
      ? formatCurrency(loansOv.totalMonthlyBurden) + '/mês'
      : 'Sem dívidas';
    const loansSub = loansOv.activeCount > 0
      ? (loansOv.payrollMonthlyBurden > 0
          ? 'Consignado: -' + formatCurrency(loansOv.payrollMonthlyBurden) + '/mês • Restante ' + formatCurrency(loansOv.totalRemainingDebt)
          : loansOv.activeCount + ' contrato(s) • Restante ' + formatCurrency(loansOv.totalRemainingDebt))
      : 'Nenhum financiamento ativo';

    const cardsTitle = totalMissingCnt > 0
      ? totalMissingCnt + ' parcela(s) faltante(s)'
      : (nextCardMonth ? formatCurrency(nextCardMonth.total) : formatCurrency(0));
    const cardsSub = totalMissingCnt > 0
      ? 'Clique para projetar nos próximos 12 meses'
      : (nextCardMonth ? 'Próx. fatura (' + nextCardMonth.label + ') • Ver 12 meses' : 'Ver projeção completa de 12 meses');

    $('dashboard-quick-strip').innerHTML =
      '<button type="button" class="quick-strip-card" data-goto="advisor">' +
        '<div class="quick-strip-left">' +
          '<span class="quick-strip-icon income">' + ICONS.upRight + '</span>' +
          '<div class="quick-strip-meta">' +
            '<span class="quick-strip-label">Meta Mensal (Salário)</span>' +
            '<strong class="quick-strip-val num">' + escapeHtml(planTitle) + '</strong>' +
            '<span class="quick-strip-sub">' + escapeHtml(planSub) + '</span>' +
          '</div>' +
        '</div>' +
        '<span class="quick-strip-arrow" aria-hidden="true">→</span>' +
      '</button>' +
      '<button type="button" class="quick-strip-card" data-goto="loans">' +
        '<div class="quick-strip-left">' +
          '<span class="quick-strip-icon expense">' + ICONS.downRight + '</span>' +
          '<div class="quick-strip-meta">' +
            '<span class="quick-strip-label">Empréstimos Ativos</span>' +
            '<strong class="quick-strip-val num">' + escapeHtml(loansTitle) + '</strong>' +
            '<span class="quick-strip-sub">' + escapeHtml(loansSub) + '</span>' +
          '</div>' +
        '</div>' +
        '<span class="quick-strip-arrow" aria-hidden="true">→</span>' +
      '</button>' +
      '<button type="button" class="quick-strip-card' + (totalMissingCnt > 0 ? ' highlight' : '') + '" data-goto="cards">' +
        '<div class="quick-strip-left">' +
          '<span class="quick-strip-icon ' + (totalMissingCnt > 0 ? 'amber' : 'balance') + '">' + ICONS.scale + '</span>' +
          '<div class="quick-strip-meta">' +
            '<span class="quick-strip-label">Faturas &amp; Parcelas</span>' +
            '<strong class="quick-strip-val num">' + escapeHtml(cardsTitle) + '</strong>' +
            '<span class="quick-strip-sub">' + escapeHtml(cardsSub) + '</span>' +
          '</div>' +
        '</div>' +
        '<span class="quick-strip-arrow" aria-hidden="true">→</span>' +
      '</button>';

    let tone = 'neutral';
    if (health.classification === 'Excelente') tone = 'excellent';
    else if (health.classification === 'Saudável') tone = 'healthy';
    else if (health.classification === 'Atenção') tone = 'warning';
    else if (health.classification === 'Crítico') tone = 'danger';

    const r = 44;
    const circ = 2 * Math.PI * r;
    const dashOffset = circ * (1 - Math.min(100, Math.max(0, health.score)) / 100);

    $('health-widget').innerHTML =
      '<div class="health-layout">' +
        '<div class="score-ring-box">' +
          '<svg viewBox="0 0 112 112" class="gauge-svg" role="img" aria-label="Pontuação de saúde financeira ' + health.score + ' de 100">' +
            '<circle cx="56" cy="56" r="' + r + '" class="gauge-track" />' +
            '<circle cx="56" cy="56" r="' + r + '" class="gauge-fill ' + tone + '" transform="rotate(-90 56 56)" stroke-dasharray="' + circ.toFixed(2) + '" stroke-dashoffset="' + dashOffset.toFixed(2) + '" />' +
            '<text x="56" y="56" text-anchor="middle" class="gauge-num">' + health.score + '</text>' +
            '<text x="56" y="72" text-anchor="middle" class="gauge-denom">de 100 pts</text>' +
          '</svg>' +
          '<span class="score-label ' + tone + '">' + escapeHtml(health.classification) + '</span>' +
          '<div class="score-caption">Poupança ' + health.breakdown.savingsPts + '/35 • Limites ' + health.breakdown.budgetPts + '/25<br>Reserva ' + health.breakdown.efPts + '/25 • Cartões ' + health.breakdown.cardPts + '/15</div>' +
        '</div>' +
        '<div class="insights-list">' +
          health.insights.slice(0, 4).map(function (ins) {
            return (
              '<div class="insight-item ' + escapeHtml(ins.severity) + '">' +
                '<div class="insight-title">' + escapeHtml(ins.title) + '</div>' +
                '<div class="insight-text">' + escapeHtml(ins.text) + '</div>' +
              '</div>'
            );
          }).join('') +
        '</div>' +
      '</div>';

    $('dashboard-buckets').innerHTML = renderBucketsHtml(s);

    // Média 6 meses no subtítulo do Fluxo de Caixa
    const hist = overview.cashflowHistory || [];
    const activeMonths = hist.filter(function (h) { return h.income > 0 || h.expense > 0; });
    if (activeMonths.length > 0) {
      const avgExp = activeMonths.reduce(function (a, b) { return a + b.expense; }, 0) / activeMonths.length;
      $('cashflow-subtitle').textContent = 'Despesa média (' + activeMonths.length + 'm): ' + formatCurrency(avgExp);
    } else {
      $('cashflow-subtitle').textContent = 'Evolução mensal de receitas, despesas e saldo';
    }

    renderCashflowChart($('chart-cashflow'), hist);
    renderDonutChart($('chart-donut'), s.byCategory, s.totalExpense);

    if (overview.cards.length === 0) {
      $('dashboard-cards-summary').innerHTML =
        '<div class="empty-state">Nenhum cartão cadastrado.<br><button type="button" class="btn btn-secondary btn-sm mt-14" id="dash-add-card-btn">+ Cadastrar Cartão</button></div>';
      const btn = $('dash-add-card-btn');
      if (btn) btn.addEventListener('click', function () { openCardModal(null); });
    } else {
      $('dashboard-cards-summary').innerHTML = overview.cards.map(function (cs) {
        const badge = cs.isPaid
          ? '<span class="badge badge-paid">Fatura Paga</span>'
          : '<span class="badge badge-open">Em Aberto</span>';
        return (
          '<div class="mini-list-row">' +
            '<div>' +
              '<div class="mini-list-title">' + escapeHtml(cs.card.name) + ' ' + badge + '</div>' +
              '<div class="mini-list-sub">Disponível: ' + escapeHtml(formatCurrency(cs.availableLimit)) + ' de ' + escapeHtml(formatCurrency(cs.card.limit)) + '</div>' +
            '</div>' +
            '<div class="num mini-list-title">' + escapeHtml(formatCurrency(cs.invoiceTotal)) + '</div>' +
          '</div>'
        );
      }).join('');
    }

    const catMap = {};
    overview.categories.forEach(function (c) { catMap[c.id] = c; });
    const recent = overview.monthTransactions.slice(0, 5);

    if (recent.length === 0) {
      $('dashboard-recent-tx').innerHTML = '<div class="empty-state">Sem lançamentos neste mês.</div>';
    } else {
      $('dashboard-recent-tx').innerHTML = recent.map(function (tx) {
        const cat = catMap[tx.categoryId];
        const sign = tx.type === 'income' ? '+' : '-';
        const cls = tx.type === 'income' ? 'positive-text' : 'negative-text';
        const parcel = tx.installmentTotal > 1 ? ' (' + tx.installmentNumber + '/' + tx.installmentTotal + ')' : '';
        return (
          '<div class="mini-list-row">' +
            '<div>' +
              '<div class="mini-list-title">' + escapeHtml(tx.description + parcel) + '</div>' +
              '<div class="mini-list-sub">' + escapeHtml(formatDateBR(tx.date)) + ' • ' + escapeHtml(cat ? cat.name : 'Outros') + '</div>' +
            '</div>' +
            '<div class="num mini-list-title ' + cls + '">' + sign + ' ' + escapeHtml(formatCurrency(tx.amount)) + '</div>' +
          '</div>'
        );
      }).join('');
    }

    renderDashboardUpcomingBills();
  }

  function renderDashboardUpcomingBills() {
    const el = $('dashboard-upcoming-bills');
    if (!el) return;

    const upcoming = [];
    (overview.cards || []).forEach(function (cs) {
      let badgeHtml = '<span class="badge badge-variavel">Zerada</span>';
      if (cs.isPaid) badgeHtml = '<span class="badge badge-paid">Paga</span>';
      else if (cs.invoiceTotal > 0) badgeHtml = '<span class="badge badge-open">Em aberto</span>';

      upcoming.push({
        dueDay: Number(cs.card.dueDay || 10),
        title: 'Fatura ' + cs.card.name,
        sub: 'Fecha dia ' + cs.card.closingDay + ' • Vence dia ' + cs.card.dueDay,
        amount: cs.invoiceTotal,
        badgeHtml: badgeHtml
      });
    });

    const loanItems = (overview.loans && overview.loans.items) ? overview.loans.items : [];
    loanItems.forEach(function (item) {
      if (item.completed) return;
      const l = item.loan;
      const dueDay = Number(l.dueDay || 10);
      const nextNum = Math.min(Number(l.paidInstallments || 0) + 1, Number(l.totalInstallments || 1));
      const badgeHtml = l.deductFromSalary
        ? '<span class="badge badge-payroll">Consignado</span>'
        : '<span class="badge badge-fixa">Empréstimo</span>';
      upcoming.push({
        dueDay: dueDay,
        title: l.name,
        sub: (l.lender ? l.lender + ' • ' : '') + 'Parcela ' + nextNum + '/' + l.totalInstallments,
        amount: l.monthlyInstallment,
        badgeHtml: badgeHtml
      });
    });

    upcoming.sort(function (a, b) {
      return a.dueDay - b.dueDay;
    });

    if (upcoming.length === 0) {
      el.innerHTML = '<div class="empty-state">Nenhum vencimento de cartão ou empréstimo cadastrado.</div>';
      return;
    }

    el.innerHTML = '<div class="upcoming-list">' + upcoming.map(function (u) {
      const dayLabel = 'Dia ' + String(u.dueDay).padStart(2, '0');
      return (
        '<div class="upcoming-row">' +
          '<div class="upcoming-left">' +
            '<span class="upcoming-day-pill">' + escapeHtml(dayLabel) + '</span>' +
            '<div class="upcoming-meta">' +
              '<div class="mini-list-title">' + escapeHtml(u.title) + ' ' + u.badgeHtml + '</div>' +
              '<div class="mini-list-sub">' + escapeHtml(u.sub) + '</div>' +
            '</div>' +
          '</div>' +
          '<div class="num upcoming-amt">' + escapeHtml(formatCurrency(u.amount)) + '</div>' +
        '</div>'
      );
    }).join('') + '</div>';
  }

  function bindChartDetail(container, selector, defaultText, getText) {
    const bar = container.querySelector('.chart-detail-bar');
    if (!bar) return;
    bar.textContent = defaultText;
    container.onmouseover = function (ev) {
      const target = ev.target && ev.target.closest ? ev.target.closest(selector) : null;
      if (target && container.contains(target)) {
        bar.textContent = getText(target);
      }
    };
    container.onmouseleave = function () {
      bar.textContent = defaultText;
    };
  }

  function renderDonutChart(container, items, totalValue) {
    const valid = (items || []).filter(function (it) { return it.spent > 0; })
      .sort(function (a, b) { return b.spent - a.spent; });

    if (valid.length === 0 || totalValue <= 0) {
      container.innerHTML = '<div class="chart-empty">Nenhuma despesa registrada neste mês para exibir a distribuição.</div>';
      return;
    }

    const size = 200;
    const cx = size / 2;
    const cy = size / 2;
    const radius = 72;
    const strokeWidth = 24;
    const circumference = 2 * Math.PI * radius;

    let offset = 0;
    const slices = valid.map(function (it) {
      const fraction = it.spent / totalValue;
      const dash = fraction * circumference;
      const gap = Math.max(0, circumference - dash);
      const s = {
        name: it.category.name,
        color: it.category.color || '#64748b',
        spent: it.spent,
        pct: (fraction * 100).toFixed(1).replace('.', ','),
        dash: dash,
        gap: gap,
        offset: -offset
      };
      offset += dash;
      return s;
    });

    const circlesSvg = slices.map(function (s) {
      return (
        '<circle class="donut-slice" cx="' + cx + '" cy="' + cy + '" r="' + radius + '"' +
        ' fill="none" stroke="' + escapeHtml(s.color) + '" stroke-width="' + strokeWidth + '"' +
        ' stroke-dasharray="' + s.dash.toFixed(2) + ' ' + s.gap.toFixed(2) + '"' +
        ' stroke-dashoffset="' + s.offset.toFixed(2) + '"' +
        ' data-detail="' + escapeHtml(s.name + ': ' + formatCurrency(s.spent) + ' (' + s.pct + '%)') + '" />'
      );
    }).join('');

    const legendHtml = slices.slice(0, 7).map(function (s) {
      return (
        '<div class="donut-legend-item">' +
          '<svg class="donut-dot-svg" viewBox="0 0 12 12" aria-hidden="true"><circle cx="6" cy="6" r="5" fill="' + escapeHtml(s.color) + '" /></svg>' +
          '<span class="donut-legend-name">' + escapeHtml(s.name) + '</span>' +
          '<span class="donut-legend-val">' + escapeHtml(formatCurrency(s.spent)) + ' <small>(' + s.pct + '%)</small></span>' +
        '</div>'
      );
    }).join('');

    container.innerHTML =
      '<div class="donut-wrap">' +
        '<div>' +
          '<svg viewBox="0 0 ' + size + ' ' + size + '" class="donut-svg" role="img" aria-label="Despesas por categoria">' +
            '<g transform="rotate(-90 ' + cx + ' ' + cy + ')">' + circlesSvg + '</g>' +
            '<text x="' + cx + '" y="' + (cy - 5) + '" text-anchor="middle" class="donut-center-label">Total gasto</text>' +
            '<text x="' + cx + '" y="' + (cy + 16) + '" text-anchor="middle" class="donut-center-value">' + escapeHtml(formatCurrency(totalValue)) + '</text>' +
          '</svg>' +
        '</div>' +
        '<div class="donut-legend">' + legendHtml + '</div>' +
      '</div>' +
      '<div class="chart-detail-bar"></div>';

    bindChartDetail(container, '.donut-slice', 'Passe o mouse sobre uma fatia para inspecionar.', function (el) {
      return el.getAttribute('data-detail') || '';
    });
  }

  function renderCashflowChart(container, history) {
    const data = history || [];
    if (!data.some(function (d) { return d.income > 0 || d.expense > 0; })) {
      container.innerHTML = '<div class="chart-empty">Adicione receitas e despesas para visualizar o fluxo dos últimos 6 meses.</div>';
      return;
    }

    const width = 560;
    const height = 220;
    const padL = 58;
    const padR = 16;
    const padT = 16;
    const padB = 32;
    const plotW = width - padL - padR;
    const plotH = height - padT - padB;

    let maxVal = 100;
    data.forEach(function (d) {
      if (d.income > maxVal) maxVal = d.income;
      if (d.expense > maxVal) maxVal = d.expense;
    });
    maxVal *= 1.15;

    const groupW = plotW / data.length;
    const barW = Math.min(22, Math.max(10, groupW * 0.28));
    const gap = 4;

    const gridLines = [];
    for (let i = 0; i <= 4; i++) {
      const y = padT + (plotH * i) / 4;
      const val = maxVal * (1 - i / 4);
      gridLines.push(
        '<line x1="' + padL + '" y1="' + y.toFixed(1) + '" x2="' + (width - padR) + '" y2="' + y.toFixed(1) + '" class="chart-grid" />' +
        '<text x="' + (padL - 8) + '" y="' + (y + 4).toFixed(1) + '" text-anchor="end" class="chart-axis-text">' + escapeHtml(formatCompactBRL(val)) + '</text>'
      );
    }

    const barsSvg = [];
    const balancePts = [];

    data.forEach(function (d, idx) {
      const centerX = padL + groupW * idx + groupW / 2;
      const incH = Math.max(2, (d.income / maxVal) * plotH);
      const expH = Math.max(2, (d.expense / maxVal) * plotH);
      const incX = centerX - barW - gap / 2;
      const incY = padT + plotH - incH;
      const expX = centerX + gap / 2;
      const expY = padT + plotH - expH;
      const detail = d.label + ' — Receitas: ' + formatCurrency(d.income) + ' | Despesas: ' + formatCurrency(d.expense) + ' | Saldo: ' + formatCurrency(d.balance);

      barsSvg.push(
        '<rect class="cf-bar cf-bar-income" x="' + incX.toFixed(1) + '" y="' + incY.toFixed(1) + '" width="' + barW.toFixed(1) + '" height="' + incH.toFixed(1) + '" rx="4" data-detail="' + escapeHtml(detail) + '" />' +
        '<rect class="cf-bar cf-bar-expense" x="' + expX.toFixed(1) + '" y="' + expY.toFixed(1) + '" width="' + barW.toFixed(1) + '" height="' + expH.toFixed(1) + '" rx="4" data-detail="' + escapeHtml(detail) + '" />' +
        '<text x="' + centerX.toFixed(1) + '" y="' + (height - 10) + '" text-anchor="middle" class="chart-axis-text">' + escapeHtml(d.label) + '</text>'
      );

      const clampedBal = Math.max(0, Math.min(maxVal, d.balance));
      const balY = padT + plotH - (clampedBal / maxVal) * plotH;
      balancePts.push(centerX.toFixed(1) + ',' + balY.toFixed(1));
    });

    const lineSvg = balancePts.length > 1
      ? '<polyline class="chart-balance-line" points="' + balancePts.join(' ') + '" />'
      : '';

    container.innerHTML =
      '<div class="chart-legend-inline">' +
        '<span><i class="legend-swatch swatch-income"></i>Receitas</span>' +
        '<span><i class="legend-swatch swatch-expense"></i>Despesas</span>' +
        '<span><i class="legend-swatch swatch-balance"></i>Saldo positivo</span>' +
      '</div>' +
      '<svg viewBox="0 0 ' + width + ' ' + height + '" class="bar-svg" role="img" aria-label="Fluxo de caixa dos últimos 6 meses">' +
        gridLines.join('') + barsSvg.join('') + lineSvg +
      '</svg>' +
      '<div class="chart-detail-bar"></div>';

    bindChartDetail(container, '.cf-bar', 'Passe o mouse sobre um mês para comparar receitas, despesas e saldo.', function (el) {
      return el.getAttribute('data-detail') || '';
    });
  }

  function formatTopBarAmount(val, compactMode) {
    if (!compactMode) return formatCompactBRL(val);
    const abs = Math.abs(Number(val || 0));
    if (abs >= 1000) return (val / 1000).toFixed(1).replace('.', ',') + 'k';
    return String(Math.round(val));
  }

  function renderFutureInvoicesChart(container, projection) {
    const data = (projection || []).slice().sort(function (a, b) {
      return compareMonthKeys(a.monthKey, b.monthKey);
    });
    if (!data.some(function (d) { return d.total > 0; })) {
      container.innerHTML = '<div class="chart-empty">Nenhuma compra parcelada ou fatura lançada para os próximos 12 meses.</div>';
      return;
    }

    const isTwelveView = data.length > 6;
    const width = isTwelveView ? 640 : 560;
    const height = isTwelveView ? 216 : 200;
    const padL = 56;
    const padR = 14;
    const padT = 28;
    const padB = 34;
    const plotW = width - padL - padR;
    const plotH = height - padT - padB;

    let maxVal = 100;
    data.forEach(function (d) { if (d.total > maxVal) maxVal = d.total; });
    maxVal *= 1.15;

    const groupW = plotW / data.length;
    const barW = Math.min(34, Math.max(12, groupW * 0.48));

    const gridLines = [];
    for (let i = 0; i <= 3; i++) {
      const y = padT + (plotH * i) / 3;
      const val = maxVal * (1 - i / 3);
      gridLines.push(
        '<line x1="' + padL + '" y1="' + y.toFixed(1) + '" x2="' + (width - padR) + '" y2="' + y.toFixed(1) + '" class="chart-grid" />' +
        '<text x="' + (padL - 8) + '" y="' + (y + 4).toFixed(1) + '" text-anchor="end" class="chart-axis-text">' + escapeHtml(formatCompactBRL(val)) + '</text>'
      );
    }

    const barsSvg = data.map(function (d, idx) {
      const centerX = padL + groupW * idx + groupW / 2;
      const h = d.total > 0 ? Math.max(4, (d.total / maxVal) * plotH) : 2;
      const x = centerX - barW / 2;
      const y = padT + plotH - h;
      const detail = 'Fatura ' + d.label + ': ' + formatCurrency(d.total) + ' (' + d.itemCount + ' lançamento(s))';
      const topValText = d.total > 0 ? formatTopBarAmount(d.total, isTwelveView) : '';
      const axisText = isTwelveView
        ? (idx === 0 || d.label.indexOf('Jan/') === 0 ? d.label : d.label.slice(0, 3))
        : d.label;
      return (
        '<rect class="cf-bar cf-bar-invoice" x="' + x.toFixed(1) + '" y="' + y.toFixed(1) + '" width="' + barW.toFixed(1) + '" height="' + h.toFixed(1) + '" rx="5" data-detail="' + escapeHtml(detail) + '" />' +
        '<text x="' + centerX.toFixed(1) + '" y="' + (y - 6).toFixed(1) + '" text-anchor="middle" class="chart-val-top">' + escapeHtml(topValText) + '</text>' +
        '<text x="' + centerX.toFixed(1) + '" y="' + (height - 10) + '" text-anchor="middle" class="chart-axis-text">' + escapeHtml(axisText) + '</text>'
      );
    }).join('');

    container.innerHTML =
      '<svg viewBox="0 0 ' + width + ' ' + height + '" class="bar-svg" role="img" aria-label="Projeção de faturas futuras">' +
        gridLines.join('') + barsSvg +
      '</svg>' +
      '<div class="chart-detail-bar"></div>';

    bindChartDetail(container, '.cf-bar-invoice', 'Passe o mouse sobre uma barra para ver o total da fatura.', function (el) {
      return el.getAttribute('data-detail') || '';
    });
  }

  function applyQuickChip(chip) {
    activeChip = chip;
    document.querySelectorAll('#tx-quick-chips .chip').forEach(function (el) {
      el.classList.toggle('active', el.getAttribute('data-chip') === chip);
    });

    filters.type = 'all';
    filters.nature = 'all';
    filters.payment = 'all';

    if (chip === 'income' || chip === 'expense') filters.type = chip;
    else if (chip === 'fixa' || chip === 'variavel') filters.nature = chip;
    else if (chip === 'credito') filters.payment = 'credito';

    $('filter-type').value = filters.type;
    $('filter-nature').value = filters.nature;
    $('filter-payment').value = filters.payment;
    renderTransactionsView();
  }

  function updateSortIndicators() {
    ['date', 'description', 'category', 'amount'].forEach(function (f) {
      const el = $('sort-ind-' + f);
      if (!el) return;
      el.textContent = sortState.field === f ? (sortState.dir === 'asc' ? '↑' : '↓') : '';
    });
  }

  function renderTransactionsView() {
    const catSelect = $('filter-category');
    catSelect.innerHTML = '<option value="all">Todas categorias</option>' +
      overview.categories.map(function (c) {
        return '<option value="' + escapeHtml(c.id) + '">' + escapeHtml(c.name) + '</option>';
      }).join('');
    catSelect.value = filters.category;

    const catMap = {};
    overview.categories.forEach(function (c) { catMap[c.id] = c; });
    const cardMap = {};
    overview.cards.forEach(function (cs) { cardMap[cs.card.id] = cs.card; });

    const q = filters.search.trim().toLowerCase();
    const filtered = overview.monthTransactions.filter(function (tx) {
      if (filters.type !== 'all' && tx.type !== filters.type) return false;
      if (filters.category !== 'all' && tx.categoryId !== filters.category) return false;
      if (filters.nature !== 'all' && tx.nature !== filters.nature) return false;
      if (filters.payment !== 'all' && tx.paymentMethod !== filters.payment) return false;
      if (q && !(tx.description + ' ' + (tx.notes || '')).toLowerCase().includes(q)) return false;
      return true;
    }).sort(function (a, b) {
      const mul = sortState.dir === 'asc' ? 1 : -1;
      if (sortState.field === 'amount') return (a.amount - b.amount) * mul;
      if (sortState.field === 'description') return a.description.localeCompare(b.description, 'pt-BR') * mul;
      if (sortState.field === 'category') {
        const ca = (catMap[a.categoryId]?.name || '');
        const cb = (catMap[b.categoryId]?.name || '');
        return ca.localeCompare(cb, 'pt-BR') * mul;
      }
      return a.date.localeCompare(b.date) * mul;
    });

    updateSortIndicators();

    let inc = 0;
    let exp = 0;
    filtered.forEach(function (tx) {
      if (tx.type === 'income') inc += tx.amount;
      else exp += tx.amount;
    });
    const net = inc - exp;

    $('tx-filter-summary').innerHTML =
      '<span><strong>' + filtered.length + '</strong> lançamento(s)</span>' +
      '<span>Receitas: <strong class="positive-text">' + escapeHtml(formatCurrency(inc)) + '</strong></span>' +
      '<span>Despesas: <strong class="negative-text">' + escapeHtml(formatCurrency(exp)) + '</strong></span>' +
      '<span>Saldo filtrado: <strong class="' + (net >= 0 ? 'positive-text' : 'negative-text') + '">' + escapeHtml(formatCurrency(net)) + '</strong></span>';

    const validIds = new Set(overview.monthTransactions.map(function (t) { return t.id; }));
    Array.from(selectedTxIds).forEach(function (id) {
      if (!validIds.has(id)) selectedTxIds.delete(id);
    });
    lastFilteredTx = filtered;

    const tbody = $('tx-table-body');
    if (filtered.length === 0) {
      tbody.innerHTML = '<tr><td colspan="7" class="empty-state">Nenhum lançamento encontrado para os filtros aplicados neste mês.</td></tr>';
      updateBatchBar(filtered);
      return;
    }

    tbody.innerHTML = filtered.map(function (tx) {
      const cat = catMap[tx.categoryId];
      const card = tx.cardId ? cardMap[tx.cardId] : null;
      const payText = tx.paymentMethod === 'credito' && card
        ? card.name
        : (PAYMENT_LABELS[tx.paymentMethod] || tx.paymentMethod);

      const parcel = tx.installmentTotal > 1
        ? ' <span class="badge badge-parcela">' + tx.installmentNumber + '/' + tx.installmentTotal + '</span>'
        : '';

      const projectedBadge = (tx.notes || '').toLowerCase().includes('projetada')
        ? ' <span class="badge badge-projected">Projetada</span>'
        : '';

      const natureBadge = tx.nature === 'fixa'
        ? '<span class="badge badge-fixa">Fixa</span>'
        : '<span class="badge badge-variavel">Var.</span>';

      const amtCls = tx.type === 'income' ? 'positive-text' : 'negative-text';
      const sign = tx.type === 'income' ? '+' : '-';
      const isChecked = selectedTxIds.has(tx.id);

      return (
        '<tr>' +
          '<td class="col-check"><input type="checkbox" class="tx-row-check" data-tx-check="' + escapeHtml(tx.id) + '"' + (isChecked ? ' checked' : '') + ' aria-label="Selecionar lançamento" /></td>' +
          '<td class="num">' + escapeHtml(formatDateBR(tx.date)) + '</td>' +
          '<td>' +
            '<div class="mini-list-title">' + escapeHtml(tx.description) + parcel + projectedBadge + '</div>' +
            (tx.notes ? '<div class="mini-list-sub">' + escapeHtml(tx.notes) + '</div>' : '') +
          '</td>' +
          '<td>' + escapeHtml(cat ? cat.name : 'Outros') + '</td>' +
          '<td>' + natureBadge + ' <span class="mini-list-sub">' + escapeHtml(payText) + '</span></td>' +
          '<td class="num ' + amtCls + '"><strong>' + sign + ' ' + escapeHtml(formatCurrency(tx.amount)) + '</strong></td>' +
          '<td class="num">' +
            '<div class="row-actions">' +
              '<button type="button" class="icon-btn" data-edit-tx="' + escapeHtml(tx.id) + '" title="Editar">' + ICONS.edit + '</button>' +
              '<button type="button" class="icon-btn delete" data-del-tx="' + escapeHtml(tx.id) + '" title="Excluir">' + ICONS.trash + '</button>' +
            '</div>' +
          '</td>' +
        '</tr>'
      );
    }).join('');

    updateBatchBar(filtered);
  }

  function updateBatchBar(filtered) {
    const selectAll = $('tx-select-all');
    const bar = $('tx-batch-bar');
    if (!bar || !overview) return;

    const visible = filtered || lastFilteredTx || [];
    if (selectAll) {
      if (visible.length === 0) {
        selectAll.checked = false;
        selectAll.indeterminate = false;
      } else {
        const checkedVis = visible.filter(function (tx) { return selectedTxIds.has(tx.id); }).length;
        selectAll.checked = checkedVis === visible.length;
        selectAll.indeterminate = checkedVis > 0 && checkedVis < visible.length;
      }
    }

    if (selectedTxIds.size === 0) {
      bar.hidden = true;
      return;
    }

    bar.hidden = false;
    let totalAmt = 0;
    overview.monthTransactions.forEach(function (tx) {
      if (selectedTxIds.has(tx.id)) {
        totalAmt += tx.type === 'income' ? Number(tx.amount || 0) : -Number(tx.amount || 0);
      }
    });

    $('tx-batch-info').textContent =
      selectedTxIds.size + ' selecionado(s) • Impacto líquido: ' + formatCurrency(totalAmt);

    const sel = $('batch-category-select');
    if (sel) {
      const prevVal = sel.value;
      sel.innerHTML = overview.categories.map(function (c) {
        return '<option value="' + escapeHtml(c.id) + '">' + escapeHtml(c.name) + ' (' + (c.type === 'income' ? 'Rec.' : 'Desp.') + ')</option>';
      }).join('');
      if (prevVal && overview.categories.some(function (c) { return c.id === prevVal; })) {
        sel.value = prevVal;
      }
    }
  }

  function updateRuleSumHint() {
    const sum = Number($('rule-essenciais').value || 0) +
      Number($('rule-estilo').value || 0) +
      Number($('rule-metas').value || 0);
    const hint = $('rule-sum-hint');
    hint.textContent = 'Soma atual: ' + sum + '%' + (sum === 100 ? ' — Válido' : ' — Precisa somar 100%');
    hint.className = 'rule-hint ' + (sum === 100 ? 'positive-text' : 'negative-text');
  }

  function renderBudgetView() {
    const rule = overview.budgetRule;
    $('rule-essenciais').value = rule.essenciais;
    $('rule-estilo').value = rule.estiloVida;
    $('rule-metas').value = rule.metasDividas;
    updateRuleSumHint();

    $('budget-buckets-detail').innerHTML = renderBucketsHtml(overview.summary);

    $('budget-categories-body').innerHTML = overview.summary.byCategory.map(function (row) {
      const c = row.category;
      const pctDisplay = row.limit > 0 ? Math.round(row.pct) + '%' : 'Livre';
      const fillVal = row.limit > 0 ? Math.min(100, row.pct) : 0;
      let fillCls = '';
      let badge = '<span class="badge badge-variavel">Livre</span>';
      if (row.limit > 0) {
        if (row.status === 'over') {
          fillCls = 'danger';
          badge = '<span class="badge badge-over">Estourou</span>';
        } else if (row.status === 'warning') {
          fillCls = 'warning';
          badge = '<span class="badge badge-warning">Alerta</span>';
        } else {
          badge = '<span class="badge badge-ok">No limite</span>';
        }
      }

      return (
        '<tr>' +
          '<td>' +
            '<div class="mini-list-title">' + escapeHtml(c.name) + '</div>' +
            '<div class="mini-list-sub">' + escapeHtml(BUCKET_LABELS[c.bucket] || 'Estilo de Vida') + '</div>' +
          '</td>' +
          '<td class="num">' + escapeHtml(formatCurrency(row.spent)) + '</td>' +
          '<td class="num">' +
            '<input type="number" class="inline-limit-input" min="0" step="0.01" value="' + row.limit + '" data-cat-limit="' + escapeHtml(c.id) + '" aria-label="Limite de ' + escapeHtml(c.name) + '" />' +
          '</td>' +
          '<td>' +
            '<div class="progress-inline-cell">' +
              '<progress class="meter ' + fillCls + '" value="' + fillVal.toFixed(1) + '" max="100"></progress>' +
              '<span class="num progress-pct-text">' + escapeHtml(pctDisplay) + '</span>' +
            '</div>' +
          '</td>' +
          '<td>' + badge + '</td>' +
          '<td class="num">' +
            '<div class="row-actions">' +
              '<button type="button" class="icon-btn" data-edit-cat="' + escapeHtml(c.id) + '" title="Editar categoria">' + ICONS.edit + '</button>' +
              '<button type="button" class="icon-btn delete" data-del-cat="' + escapeHtml(c.id) + '" title="Excluir categoria">' + ICONS.trash + '</button>' +
            '</div>' +
          '</td>' +
        '</tr>'
      );
    }).join('');
    enhanceNumberInputs($('budget-categories-body'));
  }

  function renderCardsView() {
    const missing = overview.missingInstallments || [];
    const missingBanner = $('missing-installments-banner');
    if (missing.length === 0) {
      missingBanner.hidden = true;
      missingBanner.innerHTML = '';
    } else {
      const totalMissing = missing.reduce(function (acc, m) { return acc + m.missingNumbers.length; }, 0);
      missingBanner.hidden = false;
      missingBanner.innerHTML =
        '<div>' +
          '<h2>' + totalMissing + ' parcela(s) futura(s) intermediária(s) detectada(s)</h2>' +
          '<p>Alguns meses entre parcelas importadas estão faltando. Projete-as agora para a previsão de 12 meses e o limite do cartão ficarem completos (conciliáveis ao importar o OFX futuro).</p>' +
          '<ul class="missing-list">' +
            missing.map(function (m) {
              const monthsText = m.missingBillingMonths.map(formatMonthShort).join(', ');
              return '<li><strong>' + escapeHtml(m.description) + '</strong> (' + escapeHtml(m.cardName) + '): ' + m.missingNumbers.length + 'x de ' + escapeHtml(formatCurrency(m.installmentAmount)) + ' em ' + escapeHtml(monthsText) + '</li>';
            }).join('') +
          '</ul>' +
        '</div>' +
        '<div class="welcome-actions">' +
          '<button type="button" id="btn-project-missing" class="btn btn-primary">Projetar Parcelas Faltantes</button>' +
        '</div>';

      const projBtn = $('btn-project-missing');
      if (projBtn) {
        projBtn.addEventListener('click', async function () {
          try {
            const res = await api('/api/cards/project-installments', { method: 'POST', body: JSON.stringify({}) });
            showToast(res.createdCount + ' parcela(s) projetada(s) no orçamento!');
            await refreshOverview();
          } catch (err) {
            showToast(err.message, 'error');
          }
        });
      }
    }

    const cards = overview.cards;
    const grid = $('cards-grid');

    if (cards.length === 0) {
      grid.innerHTML = '<div class="empty-state empty-span">Nenhum cartão cadastrado. Clique em <strong>+ Novo Cartão</strong> para gerenciar faturas e parcelamentos.</div>';
    } else {
      grid.innerHTML = cards.map(function (cs) {
        const c = cs.card;
        const isSelected = c.id === selectedCardId;
        const pct = Math.min(100, cs.utilizationPct);
        const statusText = cs.isPaid ? 'Paga' : 'Em aberto';
        const themeClass = c.themeClass || 'card-purple';

        return (
          '<div class="credit-card-tile ' + escapeHtml(themeClass) + (isSelected ? ' selected' : '') + '" data-select-card="' + escapeHtml(c.id) + '">' +
            '<div class="cc-top">' +
              '<div>' +
                '<div class="cc-brand-row"><span class="cc-chip" aria-hidden="true"></span><span class="cc-name">' + escapeHtml(c.name) + '</span></div>' +
                '<div class="cc-dates">Fecha dia ' + c.closingDay + ' • Vence dia ' + c.dueDay + ' • ' + statusText + '</div>' +
              '</div>' +
              '<div class="cc-actions">' +
                '<button type="button" class="cc-mini-btn" data-quick-card-tx="' + escapeHtml(c.id) + '" title="Lançar compra neste cartão">' + ICONS.plus + ' Lançar</button>' +
                '<button type="button" class="cc-mini-btn" data-edit-card="' + escapeHtml(c.id) + '" title="Editar cartão">' + ICONS.edit + '</button>' +
                '<button type="button" class="cc-mini-btn" data-del-card="' + escapeHtml(c.id) + '" title="Excluir cartão">' + ICONS.trash + '</button>' +
              '</div>' +
            '</div>' +
            '<div class="cc-invoice-row">' +
              '<div>' +
                '<div class="cc-invoice-label">Fatura de ' + escapeHtml(formatMonthShort(overview.monthKey)) + '</div>' +
                '<div class="cc-invoice-val num">' + escapeHtml(formatCurrency(cs.invoiceTotal)) + '</div>' +
              '</div>' +
            '</div>' +
            '<progress class="cc-meter" value="' + pct.toFixed(1) + '" max="100"></progress>' +
            '<div class="cc-limit-meta num">' +
              '<span>Usado: ' + escapeHtml(formatCurrency(cs.usedLimit)) + ' (' + Math.round(cs.utilizationPct) + '%)</span>' +
              '<span>Disp.: ' + escapeHtml(formatCurrency(cs.availableLimit)) + '</span>' +
            '</div>' +
          '</div>'
        );
      }).join('');
    }

    const sel = cards.find(function (cs) { return cs.card.id === selectedCardId; });
    const catMap = {};
    overview.categories.forEach(function (c) { catMap[c.id] = c; });

    if (!sel) {
      $('selected-card-invoice-title').textContent = 'Fatura do Mês';
      $('selected-card-invoice-sub').textContent = 'Cadastre um cartão para visualizar os lançamentos';
      $('selected-card-invoice-actions').innerHTML = '';
      $('selected-card-invoice-body').innerHTML = '<div class="empty-state">Nenhum cartão selecionado.</div>';
    } else {
      $('selected-card-invoice-title').textContent = 'Fatura: ' + sel.card.name + ' (' + formatMonthShort(overview.monthKey) + ')';
      $('selected-card-invoice-sub').textContent =
        'Total: ' + formatCurrency(sel.invoiceTotal) + ' • ' +
        (sel.isPaid ? 'Fatura marcada como paga' : 'Fatura em aberto (vence dia ' + sel.card.dueDay + ')');

      $('selected-card-invoice-actions').innerHTML =
        '<button type="button" id="btn-toggle-invoice-paid" class="btn btn-sm ' + (sel.isPaid ? 'btn-secondary' : 'btn-emerald') + '">' +
          (sel.isPaid ? 'Reabrir Fatura' : 'Marcar como Paga') +
        '</button>';

      const toggleBtn = $('btn-toggle-invoice-paid');
      if (toggleBtn) {
        toggleBtn.addEventListener('click', async function () {
          try {
            await api('/api/cards/' + encodeURIComponent(sel.card.id) + '/invoice-paid', {
              method: 'POST',
              body: JSON.stringify({ month: selectedMonth, paid: !sel.isPaid })
            });
            showToast(sel.isPaid ? 'Fatura reaberta.' : 'Fatura marcada como paga! Limite liberado.');
            await refreshOverview();
          } catch (err) {
            showToast(err.message, 'error');
          }
        });
      }

      if (sel.invoiceTransactions.length === 0) {
        $('selected-card-invoice-body').innerHTML = '<div class="empty-state">Nenhum lançamento nesta fatura.</div>';
      } else {
        $('selected-card-invoice-body').innerHTML =
          '<div class="table-wrap"><table class="compact-table"><thead><tr><th>Compra</th><th>Descrição</th><th>Categoria</th><th class="num">Valor</th></tr></thead><tbody>' +
          sel.invoiceTransactions.map(function (tx) {
            const cat = catMap[tx.categoryId];
            const parcel = tx.installmentTotal > 1
              ? ' <span class="badge badge-parcela">' + tx.installmentNumber + '/' + tx.installmentTotal + '</span>'
              : '';
            const projectedBadge = (tx.notes || '').toLowerCase().includes('projetada')
              ? ' <span class="badge badge-projected">Projetada</span>'
              : '';
            return (
              '<tr>' +
                '<td class="num">' + escapeHtml(formatDateBR(tx.date)) + '</td>' +
                '<td><strong>' + escapeHtml(tx.description) + '</strong>' + parcel + projectedBadge + '</td>' +
                '<td>' + escapeHtml(cat ? cat.name : 'Outros') + '</td>' +
                '<td class="num"><strong>' + escapeHtml(formatCurrency(tx.amount)) + '</strong></td>' +
              '</tr>'
            );
          }).join('') +
          '</tbody></table></div>';
      }
    }

    renderFutureInvoicesChart($('chart-future-invoices'), overview.futureProjection);
    $('future-invoices-table').innerHTML =
      '<div class="table-wrap"><table class="compact-table"><thead><tr><th>Mês</th><th class="num">Itens</th><th class="num">Total Previsto</th></tr></thead><tbody>' +
      overview.futureProjection.map(function (p) {
        return (
          '<tr>' +
            '<td><strong>' + escapeHtml(p.label) + '</strong></td>' +
            '<td class="num">' + p.itemCount + '</td>' +
            '<td class="num"><strong>' + escapeHtml(formatCurrency(p.total)) + '</strong></td>' +
          '</tr>'
        );
      }).join('') +
      '</tbody></table></div>';
  }

  function renderGoalsView() {
    const ef = overview.emergencyFund;
    const baseLabel = ef.baseSource === 'manual'
      ? 'Base manual configurada'
      : (ef.baseSource === 'limits' ? 'Estimada pelos limites essenciais' : 'Média real de gastos essenciais');

    $('emergency-fund-widget').innerHTML =
      '<div class="ef-layout">' +
        '<div>' +
          '<div class="ef-top-numbers">' +
            '<span class="ef-big-val num">' + escapeHtml(formatCurrency(ef.currentAmount)) + '</span>' +
            '<span class="num">Meta: <strong>' + escapeHtml(formatCurrency(ef.targetAmount)) + '</strong> (' + Math.round(ef.progressPct) + '%)</span>' +
          '</div>' +
          '<progress class="meter meter-lg" value="' + ef.progressPct.toFixed(1) + '" max="100"></progress>' +
          '<div class="ef-sub-text">' +
            'Cobertura atual: <strong>' + Number(ef.monthsCovered).toFixed(1).replace('.', ',') + ' meses</strong> de gastos essenciais (' + escapeHtml(formatCurrency(ef.monthlyEssentialBase)) + '/mês — ' + escapeHtml(baseLabel) + ').' +
            (ef.remaining > 0 ? ' Faltam <strong>' + escapeHtml(formatCurrency(ef.remaining)) + '</strong>.' : ' Meta da reserva atingida!') +
          '</div>' +
        '</div>' +
        '<form id="form-ef-config" class="form-grid ef-config-box">' +
          '<div class="form-group">' +
            '<label for="ef-target-months">Meses desejados</label>' +
            '<select id="ef-target-months" class="select">' +
              [3, 6, 9, 12].map(function (m) {
                return '<option value="' + m + '"' + (ef.targetMonths === m ? ' selected' : '') + '>' + m + ' meses</option>';
              }).join('') +
            '</select>' +
          '</div>' +
          '<div class="form-group">' +
            '<label for="ef-custom-essential">Custo essencial/mês (opcional)</label>' +
            '<input type="number" id="ef-custom-essential" class="input" min="0" step="0.01" placeholder="Automático" value="' + (ef.customMonthlyEssential || '') + '" />' +
          '</div>' +
          '<div class="form-group full ef-config-actions">' +
            '<button type="submit" class="btn btn-secondary btn-sm">Atualizar Parâmetros</button>' +
          '</div>' +
        '</form>' +
      '</div>';

    enhanceNumberInputs($('emergency-fund-widget'));

    const efForm = $('form-ef-config');
    if (efForm) {
      efForm.addEventListener('submit', async function (ev) {
        ev.preventDefault();
        const months = Number($('ef-target-months').value || 6);
        const rawCustom = $('ef-custom-essential').value.trim();
        const customMonthlyEssential = rawCustom && Number(rawCustom) > 0 ? Number(rawCustom) : null;
        try {
          await api('/api/emergency-fund/config', {
            method: 'PUT',
            body: JSON.stringify({ targetMonths: months, customMonthlyEssential: customMonthlyEssential })
          });
          showToast('Parâmetros da reserva atualizados!');
          await refreshOverview();
        } catch (err) {
          showToast(err.message, 'error');
        }
      });
    }

    const grid = $('goals-grid');
    if (overview.goals.length === 0) {
      grid.innerHTML = '<div class="empty-state empty-span">Nenhuma meta financeira criada ainda. Clique em <strong>+ Nova Meta</strong> para começar!</div>';
      return;
    }

    grid.innerHTML = overview.goals.map(function (gs) {
      const g = gs.goal;
      const eta = gs.completed
        ? 'Meta concluída!'
        : (gs.monthsToFinish !== null
          ? 'Previsão: ~' + gs.monthsToFinish + ' mês(es) com ' + formatCurrency(g.monthlyPlanned) + '/mês'
          : 'Defina um aporte mensal para estimar o prazo');

      return (
        '<div class="goal-card">' +
          '<div class="goal-header">' +
            '<div>' +
              '<h3 class="goal-title">' + escapeHtml(g.name) + '</h3>' +
              (g.deadline ? '<div class="mini-list-sub">Prazo: ' + escapeHtml(formatDateBR(g.deadline)) + '</div>' : '') +
            '</div>' +
            '<div class="row-actions">' +
              '<button type="button" class="icon-btn" data-edit-goal="' + escapeHtml(g.id) + '" title="Editar meta">' + ICONS.edit + '</button>' +
              '<button type="button" class="icon-btn delete" data-del-goal="' + escapeHtml(g.id) + '" title="Excluir meta">' + ICONS.trash + '</button>' +
            '</div>' +
          '</div>' +
          '<div class="goal-amounts num">' +
            '<span>Acumulado: <strong>' + escapeHtml(formatCurrency(gs.currentAmount)) + '</strong></span>' +
            '<span>Alvo: <strong>' + escapeHtml(formatCurrency(gs.targetAmount)) + '</strong></span>' +
          '</div>' +
          '<progress class="meter" value="' + gs.progressPct.toFixed(1) + '" max="100"></progress>' +
          '<div class="goal-footer">' +
            '<span class="goal-eta">' + Math.round(gs.progressPct) + '% • ' + escapeHtml(eta) + '</span>' +
            '<button type="button" class="btn btn-emerald btn-sm" data-aporte-goal="' + escapeHtml(g.id) + '">+ Aportar</button>' +
          '</div>' +
        '</div>'
      );
    }).join('');
  }

  function renderBanksView() {
    // Cartões disponíveis para importação / Open Finance
    const cardOpts = '<option value="">Nenhum / Débito direto</option>' +
      overview.cards.map(function (cs) {
        return '<option value="' + escapeHtml(cs.card.id) + '">' + escapeHtml(cs.card.name) + '</option>';
      }).join('');
    $('import-target-card').innerHTML = cardOpts;
    $('of-conn-card').innerHTML = '<option value="">Nenhum</option>' +
      overview.cards.map(function (cs) {
        return '<option value="' + escapeHtml(cs.card.id) + '">' + escapeHtml(cs.card.name) + '</option>';
      }).join('');

    // Regras de categorização
    $('rule-category').innerHTML = overview.categories.map(function (c) {
      return '<option value="' + escapeHtml(c.id) + '">' + escapeHtml(c.name) + ' (' + (c.type === 'income' ? 'Rec.' : 'Desp.') + ')</option>';
    }).join('');

    const catMap = {};
    overview.categories.forEach(function (c) { catMap[c.id] = c; });
    const rules = overview.categorizationRules || [];
    const rulesBody = $('rules-table-body');
    if (rules.length === 0) {
      rulesBody.innerHTML = '<tr><td colspan="4" class="empty-state">Nenhuma regra cadastrada.</td></tr>';
    } else {
      rulesBody.innerHTML = rules.map(function (r) {
        const cat = catMap[r.categoryId];
        return (
          '<tr>' +
            '<td><strong>' + escapeHtml(r.Keyword || r.keyword) + '</strong></td>' +
            '<td>' + escapeHtml(cat ? cat.name : 'Outros') + '</td>' +
            '<td>' + ((r.nature || r.Nature) === 'fixa' ? '<span class="badge badge-fixa">Fixa</span>' : '<span class="badge badge-variavel">Var.</span>') + '</td>' +
            '<td class="num"><button type="button" class="icon-btn delete" data-del-rule="' + escapeHtml(r.id) + '" title="Excluir regra">' + ICONS.trash + '</button></td>' +
          '</tr>'
        );
      }).join('');
    }

    // Open Finance status & conexões
    const of = overview.openFinance || { hasCredentials: false, clientIdMasked: '', connections: [] };
    const badge = $('of-status-badge');
    if (of.hasCredentials) {
      badge.className = 'badge badge-paid';
      badge.textContent = 'Configurado (' + of.clientIdMasked + ')';
      $('btn-of-remove-creds').hidden = false;
      $('btn-of-connect-link').hidden = false;
    } else {
      badge.className = 'badge badge-variavel';
      badge.textContent = 'Não configurado';
      $('btn-of-remove-creds').hidden = true;
      $('btn-of-connect-link').hidden = true;
    }

    const connList = $('of-connections-list');
    if (!of.connections || of.connections.length === 0) {
      connList.innerHTML = '<div class="empty-state">Nenhum banco vinculado via Open Finance ainda.</div>';
    } else {
      connList.innerHTML = of.connections.map(function (c) {
        const lastSync = c.lastSyncUtc
          ? 'Última sincronização: ' + formatDateBR(c.lastSyncUtc.slice(0, 10)) + ' (' + c.lastSyncCount + ' novo(s))'
          : 'Ainda não sincronizado';
        const statusBadge = c.status === 'error'
          ? '<span class="badge badge-open">Erro</span>'
          : '<span class="badge badge-ok">Ativo</span>';
        return (
          '<div class="of-conn-row">' +
            '<div>' +
              '<div class="mini-list-title">' + escapeHtml(c.institutionName) + ' ' + statusBadge + '</div>' +
              '<div class="mini-list-sub">Item: ' + escapeHtml(c.itemId) + ' • ' + escapeHtml(lastSync) + '</div>' +
            '</div>' +
            '<div class="inline-actions">' +
              '<button type="button" class="btn btn-primary btn-sm" data-sync-conn="' + escapeHtml(c.id) + '">Sincronizar (30d)</button>' +
              '<button type="button" class="icon-btn delete" data-del-conn="' + escapeHtml(c.id) + '" title="Remover conexão">' + ICONS.trash + '</button>' +
            '</div>' +
          '</div>'
        );
      }).join('');
    }

    renderImportPreviewTable();
  }

  function renderImportPreviewTable() {
    const panel = $('import-preview-panel');
    if (!importPreviewData) {
      panel.hidden = true;
      return;
    }

    panel.hidden = false;
    $('import-preview-summary').innerHTML =
      '<span>Formato: <strong>' + escapeHtml(importPreviewData.detectedFormat) + '</strong></span>' +
      '<span>Banco: <strong>' + escapeHtml(importPreviewData.detectedBank) + '</strong></span>' +
      '<span>Total: <strong>' + importPreviewData.totalRows + '</strong></span>' +
      '<span>Novos: <strong class="positive-text">' + importPreviewData.newCount + '</strong></span>' +
      '<span>Duplicados: <strong class="negative-text">' + importPreviewData.duplicateCount + '</strong></span>';

    const expCats = overview.categories.filter(function (c) { return c.type === 'expense'; });
    const incCats = overview.categories.filter(function (c) { return c.type === 'income'; });

    $('import-preview-body').innerHTML = importPreviewData.items.map(function (it, idx) {
      const cats = it.type === 'income' ? incCats : expCats;
      const catOptions = cats.map(function (c) {
        return '<option value="' + escapeHtml(c.id) + '"' + (c.id === it.categoryId ? ' selected' : '') + '>' + escapeHtml(c.name) + '</option>';
      }).join('');

      let statusHtml;
      if (it.isDuplicate) {
        statusHtml = '<span class="badge badge-open">Duplicado</span>';
      } else if (it.isBillPayment) {
        statusHtml = '<span class="badge badge-variavel">Pgto Fatura (ignorado)</span>';
      } else if (it.matchedRule) {
        statusHtml = '<span class="badge badge-paid">Regra: ' + escapeHtml(it.matchedRule) + '</span>';
      } else {
        statusHtml = '<span class="badge badge-ok">Novo</span>';
      }

      const parcelBadge = it.installmentTotal > 1
        ? ' <span class="badge badge-parcela">' + it.installmentNumber + '/' + it.installmentTotal + '</span>'
        : '';

      const amtCls = it.type === 'income' ? 'positive-text' : 'negative-text';
      const sign = it.type === 'income' ? '+' : '-';

      return (
        '<tr>' +
          '<td><input type="checkbox" class="imp-check" data-imp-idx="' + idx + '"' + (it.selected ? ' checked' : '') + ' /></td>' +
          '<td class="num"><div>' + escapeHtml(formatDateBR(it.date)) + '</div><div class="mini-list-sub">Fat. ' + escapeHtml(formatMonthShort(it.billingMonth)) + '</div></td>' +
          '<td><strong>' + escapeHtml(it.description) + '</strong>' + parcelBadge + '</td>' +
          '<td><select class="select preview-cat-select" data-imp-cat="' + idx + '">' + catOptions + '</select></td>' +
          '<td>' + statusHtml + '</td>' +
          '<td class="num ' + amtCls + '"><strong>' + sign + ' ' + escapeHtml(formatCurrency(it.amount)) + '</strong></td>' +
        '</tr>'
      );
    }).join('');
  }

  function renderLoansView() {
    const loans = overview.loans || { activeCount: 0, totalMonthlyBurden: 0, totalRemainingDebt: 0, items: [], recommendedStrategy: '', payrollMonthlyBurden: 0, otherMonthlyBurden: 0 };
    $('loans-kpis').innerHTML =
      '<div class="kpi-card kpi-balance">' +
        '<div class="kpi-header"><span>Empréstimos Ativos</span><span class="kpi-pill balance">' + ICONS.scale + '</span></div>' +
        '<div class="kpi-value">' + loans.activeCount + '</div>' +
        '<div class="kpi-sub">Contratos em andamento</div>' +
      '</div>' +
      '<div class="kpi-card kpi-reserve">' +
        '<div class="kpi-header"><span>Consignado em Folha</span><span class="kpi-pill reserve">' + ICONS.shield + '</span></div>' +
        '<div class="kpi-value negative-text">' + escapeHtml(formatCurrency(loans.payrollMonthlyBurden || 0)) + '</div>' +
        '<div class="kpi-sub">Descontado direto da receita</div>' +
      '</div>' +
      '<div class="kpi-card kpi-expense">' +
        '<div class="kpi-header"><span>Outras Parcelas / Mês</span><span class="kpi-pill expense">' + ICONS.downRight + '</span></div>' +
        '<div class="kpi-value negative-text">' + escapeHtml(formatCurrency(loans.otherMonthlyBurden || 0)) + '</div>' +
        '<div class="kpi-sub">Total mensal: ' + escapeHtml(formatCurrency(loans.totalMonthlyBurden)) + '</div>' +
      '</div>' +
      '<div class="kpi-card kpi-income">' +
        '<div class="kpi-header"><span>Saldo Devedor Restante</span><span class="kpi-pill income">' + ICONS.upRight + '</span></div>' +
        '<div class="kpi-value">' + escapeHtml(formatCurrency(loans.totalRemainingDebt)) + '</div>' +
        '<div class="kpi-sub">Total a pagar até quitação</div>' +
      '</div>';

    $('loans-strategy-box').innerHTML =
      '<div class="insight-title">Orientação Estratégica</div>' +
      '<div class="insight-text">' + escapeHtml(loans.recommendedStrategy) + '</div>';

    const grid = $('loans-grid');
    if (!loans.items || loans.items.length === 0) {
      grid.innerHTML = '<div class="empty-state empty-span">Nenhum empréstimo cadastrado. Clique em <strong>+ Novo Empréstimo</strong> para acompanhar parcelas, juros e impacto no salário.</div>';
      renderLoanExtraSimulator();
      return;
    }

    grid.innerHTML = loans.items.map(function (ls) {
      const l = ls.loan;
      const isPayroll = Boolean(l.deductFromSalary);
      const payrollBadge = isPayroll
        ? '<span class="badge badge-payroll">Consignado • Folha</span>'
        : '';
      const rateBadge = l.monthlyInterestRatePct > 0
        ? '<span class="badge badge-warning">' + Number(l.monthlyInterestRatePct).toFixed(2).replace('.', ',') + '% a.m.</span>'
        : '<span class="badge badge-variavel">0% / Fixo</span>';

      return (
        '<div class="goal-card loan-card' + (isPayroll ? ' is-payroll' : '') + '">' +
          '<div class="goal-header">' +
            '<div>' +
              '<h3 class="goal-title">' + escapeHtml(l.name) + '</h3>' +
              '<div class="loan-badges-row">' + payrollBadge + ' ' + rateBadge + '</div>' +
              '<div class="mini-list-sub">' + escapeHtml(l.lender || 'Instituição') + ' • ' + (isPayroll ? 'Desconto em folha' : ('Vence dia ' + l.dueDay)) + '</div>' +
            '</div>' +
            '<div class="row-actions">' +
              '<button type="button" class="icon-btn" data-edit-loan="' + escapeHtml(l.id) + '" title="Editar empréstimo">' + ICONS.edit + '</button>' +
              '<button type="button" class="icon-btn delete" data-del-loan="' + escapeHtml(l.id) + '" title="Excluir empréstimo">' + ICONS.trash + '</button>' +
            '</div>' +
          '</div>' +
          '<div class="loan-metrics-box num">' +
            '<div class="loan-metric-item"><span class="loan-metric-label">Parcela</span><strong class="loan-metric-val">' + escapeHtml(formatCurrency(l.monthlyInstallment)) + '</strong></div>' +
            '<div class="loan-metric-item"><span class="loan-metric-label">Pagas</span><strong class="loan-metric-val">' + l.paidInstallments + '/' + l.totalInstallments + '</strong></div>' +
            '<div class="loan-metric-item"><span class="loan-metric-label">Restante</span><strong class="loan-metric-val">' + escapeHtml(formatCurrency(ls.remainingTotal)) + '</strong></div>' +
          '</div>' +
          '<progress class="meter ' + (ls.completed ? '' : 'indigo') + '" value="' + ls.progressPct.toFixed(1) + '" max="100"></progress>' +
          '<div class="goal-footer">' +
            '<span class="goal-eta">' + (ls.completed ? 'Quitado!' : ('Faltam ' + ls.remainingInstallments + 'x • Fim em ' + escapeHtml(ls.estimatedPayoffMonth))) + '</span>' +
            '<div class="inline-actions">' +
              '<button type="button" class="btn btn-sm btn-payroll-toggle' + (isPayroll ? ' active' : '') + '" data-toggle-payroll="' + escapeHtml(l.id) + '">' + (isPayroll ? 'Consignado na Folha ✓' : 'Vincular ao Salário') + '</button>' +
              (ls.completed ? '' : '<button type="button" class="btn btn-emerald btn-sm" data-pay-loan="' + escapeHtml(l.id) + '">+ Pagar Parcela</button>') +
            '</div>' +
          '</div>' +
        '</div>'
      );
    }).join('');

    renderLoanExtraSimulator();
  }

  function simulateAvalanchePayoff(activeItems, extraMonthly) {
    const accounts = activeItems.map(function (ls) {
      const pmt = Number(ls.loan.monthlyInstallment || 0);
      const n = Math.max(1, Number(ls.remainingInstallments || 1));
      const r = Math.max(0, Number(ls.loan.monthlyInterestRatePct || 0)) / 100;
      const pv = r > 0.00001
        ? pmt * (1 - Math.pow(1 + r, -n)) / r
        : pmt * n;
      return {
        balance: pv,
        pmt: pmt,
        rate: r
      };
    }).sort(function (a, b) {
      if (b.rate !== a.rate) return b.rate - a.rate;
      return a.balance - b.balance;
    });

    const baseBudget = accounts.reduce(function (s, a) { return s + a.pmt; }, 0);
    const totalMonthlyBudget = baseBudget + extraMonthly;
    let months = 0;
    let totalInterest = 0;

    while (months < 360) {
      const anyOpen = accounts.some(function (a) { return a.balance > 0.01; });
      if (!anyOpen) break;
      months++;

      let available = totalMonthlyBudget;
      accounts.forEach(function (a) {
        if (a.balance <= 0.01) return;
        const interest = a.balance * a.rate;
        totalInterest += interest;
        a.balance += interest;
        const pay = Math.min(a.balance, Math.min(a.pmt, available));
        a.balance -= pay;
        available -= pay;
      });

      // Direciona todo excedente (extra + parcelas liberadas) pelo método Avalanche
      for (let i = 0; i < accounts.length && available > 0.01; i++) {
        if (accounts[i].balance <= 0.01) continue;
        const extraPay = Math.min(accounts[i].balance, available);
        accounts[i].balance -= extraPay;
        available -= extraPay;
      }
    }

    return { months: months, totalInterest: totalInterest };
  }

  function renderLoanExtraSimulator() {
    const resEl = $('loan-sim-result');
    const inpEl = $('loan-sim-extra');
    if (!resEl || !inpEl || !overview) return;

    const active = ((overview.loans && overview.loans.items) || []).filter(function (ls) {
      return !ls.completed && Number(ls.remainingInstallments || 0) > 0 && Number(ls.loan.monthlyInstallment || 0) > 0;
    });

    if (active.length === 0) {
      resEl.innerHTML = '<div class="empty-state">Cadastre um empréstimo ativo para simular amortização antecipada.</div>';
      return;
    }

    const extra = Math.max(0, Number(inpEl.value || 0));
    const baseline = simulateAvalanchePayoff(active, 0);
    const accelerated = extra > 0 ? simulateAvalanchePayoff(active, extra) : baseline;
    const monthsSaved = Math.max(0, baseline.months - accelerated.months);
    const interestSaved = Math.max(0, baseline.totalInterest - accelerated.totalInterest);

    resEl.innerHTML =
      '<div class="loan-sim-grid">' +
        '<div class="loan-sim-metric">' +
          '<span class="loan-sim-metric-label">Novo prazo (Avalanche)</span>' +
          '<strong class="loan-sim-metric-val num">' + accelerated.months + ' mes(es)</strong>' +
          '<span class="loan-sim-metric-sub">Sem extra: ' + baseline.months + ' mes(es)</span>' +
        '</div>' +
        '<div class="loan-sim-metric">' +
          '<span class="loan-sim-metric-label">Tempo economizado</span>' +
          '<strong class="loan-sim-metric-val positive-text num">' + monthsSaved + ' mes(es)</strong>' +
          '<span class="loan-sim-metric-sub">' + (extra > 0 ? ('Com +' + escapeHtml(formatCurrency(extra)) + '/mês') : 'Informe um extra > 0') + '</span>' +
        '</div>' +
        '<div class="loan-sim-metric">' +
          '<span class="loan-sim-metric-label">Economia est. em juros</span>' +
          '<strong class="loan-sim-metric-val positive-text num">' + escapeHtml(formatCurrency(interestSaved)) + '</strong>' +
          '<span class="loan-sim-metric-sub">Priorizando maior taxa a.m.</span>' +
        '</div>' +
      '</div>';
  }

  function openLoanModal(loanId) {
    const ls = loanId ? (overview.loans.items || []).find(function (item) { return item.loan.id === loanId; }) : null;
    if (ls) {
      const l = ls.loan;
      $('modal-loan-title').textContent = 'Editar Empréstimo';
      $('loan-id').value = l.id;
      $('loan-name').value = l.name;
      $('loan-lender').value = l.lender || '';
      $('loan-principal').value = l.principalAmount || 0;
      $('loan-installment').value = l.monthlyInstallment;
      $('loan-total').value = l.totalInstallments;
      $('loan-paid').value = l.paidInstallments;
      $('loan-rate').value = l.monthlyInterestRatePct || 0;
      $('loan-due').value = l.dueDay || 10;
      $('loan-start').value = l.startMonth || selectedMonth;
      $('loan-deduct-salary').checked = Boolean(l.deductFromSalary);
      $('loan-notes').value = l.notes || '';
    } else {
      $('modal-loan-title').textContent = 'Novo Empréstimo / Dívida';
      $('loan-id').value = '';
      $('loan-name').value = '';
      $('loan-lender').value = '';
      $('loan-principal').value = '';
      $('loan-installment').value = '';
      $('loan-total').value = '12';
      $('loan-paid').value = '0';
      $('loan-rate').value = '0';
      $('loan-due').value = '10';
      $('loan-start').value = selectedMonth;
      $('loan-deduct-salary').checked = true;
      $('loan-notes').value = '';
    }
    openModal('modal-loan', '#loan-name');
  }

  function renderProjection12mChart(container, points) {
    const data = (points || []).slice().sort(function (a, b) {
      return compareMonthKeys(a.monthKey, b.monthKey);
    });
    if (data.length === 0 || !data.some(function (p) { return p.projectedIncome > 0 || p.projectedCardBill > 0 || p.projectedLoans > 0; })) {
      container.innerHTML = '<div class="chart-empty">Informe seu salário mensal ou importe suas contas para visualizar a projeção de 12 meses.</div>';
      return;
    }

    const width = 620;
    const height = 225;
    const padL = 58;
    const padR = 16;
    const padT = 18;
    const padB = 34;
    const plotW = width - padL - padR;
    const plotH = height - padT - padB;

    let maxVal = 100;
    data.forEach(function (d) {
      const committed = d.projectedCardBill + d.projectedLoans + d.projectedFixedOther;
      if (d.projectedIncome > maxVal) maxVal = d.projectedIncome;
      if (committed > maxVal) maxVal = committed;
    });
    maxVal *= 1.12;

    const groupW = plotW / data.length;
    const barW = Math.min(18, Math.max(8, groupW * 0.34));
    const gap = 3;

    const gridLines = [];
    for (let i = 0; i <= 4; i++) {
      const y = padT + (plotH * i) / 4;
      const val = maxVal * (1 - i / 4);
      gridLines.push(
        '<line x1="' + padL + '" y1="' + y.toFixed(1) + '" x2="' + (width - padR) + '" y2="' + y.toFixed(1) + '" class="chart-grid" />' +
        '<text x="' + (padL - 8) + '" y="' + (y + 4).toFixed(1) + '" text-anchor="end" class="chart-axis-text">' + escapeHtml(formatCompactBRL(val)) + '</text>'
      );
    }

    const barsSvg = [];
    const surplusPts = [];

    data.forEach(function (d, idx) {
      const cx = padL + groupW * idx + groupW / 2;
      const committed = d.projectedCardBill + d.projectedLoans + d.projectedFixedOther;
      const incH = Math.max(2, (d.projectedIncome / maxVal) * plotH);
      const comH = Math.max(2, (committed / maxVal) * plotH);

      const incX = cx - barW - gap / 2;
      const incY = padT + plotH - incH;
      const comX = cx + gap / 2;
      const comY = padT + plotH - comH;

      const detail = d.label + ' — Salário: ' + formatCurrency(d.projectedIncome) +
        ' | Comprometido: ' + formatCurrency(committed) +
        ' | Sobra: ' + formatCurrency(d.projectedSurplus);
      const axisLabel = (idx === 0 || d.label.indexOf('Jan/') === 0) ? d.label : d.label.slice(0, 3);

      barsSvg.push(
        '<rect class="cf-bar cf-bar-income" x="' + incX.toFixed(1) + '" y="' + incY.toFixed(1) + '" width="' + barW.toFixed(1) + '" height="' + incH.toFixed(1) + '" rx="3" data-detail="' + escapeHtml(detail) + '" />' +
        '<rect class="cf-bar cf-bar-expense" x="' + comX.toFixed(1) + '" y="' + comY.toFixed(1) + '" width="' + barW.toFixed(1) + '" height="' + comH.toFixed(1) + '" rx="3" data-detail="' + escapeHtml(detail) + '" />' +
        '<text x="' + cx.toFixed(1) + '" y="' + (height - 10) + '" text-anchor="middle" class="chart-axis-text">' + escapeHtml(axisLabel) + '</text>'
      );

      const clampedSurplus = Math.max(0, Math.min(maxVal, d.projectedSurplus));
      const surY = padT + plotH - (clampedSurplus / maxVal) * plotH;
      surplusPts.push(cx.toFixed(1) + ',' + surY.toFixed(1));
    });

    const lineSvg = surplusPts.length > 1
      ? '<polyline class="chart-balance-line" points="' + surplusPts.join(' ') + '" />'
      : '';

    container.innerHTML =
      '<div class="chart-legend-inline">' +
        '<span><i class="legend-swatch swatch-income"></i>Salário / Renda</span>' +
        '<span><i class="legend-swatch swatch-expense"></i>Cartão + Empréstimos + Fixas</span>' +
        '<span><i class="legend-swatch swatch-balance"></i>Sobra mensal</span>' +
      '</div>' +
      '<svg viewBox="0 0 ' + width + ' ' + height + '" class="bar-svg" role="img" aria-label="Projeção financeira de 12 meses">' +
        gridLines.join('') + barsSvg.join('') + lineSvg +
      '</svg>' +
      '<div class="chart-detail-bar"></div>';

    bindChartDetail(container, '.cf-bar', 'Passe o mouse sobre um mês para ver salário, compromissos e sobra.', function (el) {
      return el.getAttribute('data-detail') || '';
    });
  }

  function renderBotReply(reply, replaceAll) {
    const box = $('bot-messages');
    if (replaceAll) box.innerHTML = '';

    const msgEl = document.createElement('div');
    msgEl.className = 'bot-msg bot';

    const metaEl = document.createElement('div');
    metaEl.className = 'bot-msg-meta';
    const avatarEl = document.createElement('span');
    avatarEl.className = 'bot-avatar-pill';
    avatarEl.textContent = 'MB';
    const nameEl = document.createElement('span');
    nameEl.textContent = 'MapBuy Coach';
    metaEl.appendChild(avatarEl);
    metaEl.appendChild(nameEl);
    msgEl.appendChild(metaEl);

    const bodyEl = document.createElement('div');
    bodyEl.className = 'bot-msg-body';
    bodyEl.textContent = reply.answer;
    msgEl.appendChild(bodyEl);

    if (reply.highlights && reply.highlights.length > 0) {
      const hWrap = document.createElement('div');
      hWrap.className = 'bot-highlights';
      reply.highlights.forEach(function (h) {
        const badge = document.createElement('span');
        badge.className = 'badge badge-fixa';
        badge.textContent = h;
        hWrap.appendChild(badge);
      });
      msgEl.appendChild(hWrap);
    }

    box.appendChild(msgEl);
    box.scrollTop = box.scrollHeight;

    const promptsEl = $('bot-quick-prompts');
    promptsEl.innerHTML = (reply.suggestedFollowUps || []).map(function (q) {
      return '<button type="button" class="chip" data-bot-prompt="' + escapeHtml(q) + '">' + escapeHtml(q) + '</button>';
    }).join('');
  }

  function appendUserBotMessage(text) {
    const box = $('bot-messages');
    const msgEl = document.createElement('div');
    msgEl.className = 'bot-msg user';
    msgEl.textContent = text;
    box.appendChild(msgEl);
    box.scrollTop = box.scrollHeight;
  }

  async function loadBotCheckIn() {
    try {
      const reply = await api('/api/bot/checkin?month=' + encodeURIComponent(selectedMonth));
      botHasLoadedCheckIn = true;
      renderBotReply(reply, true);
    } catch (err) {
      showToast(err.message, 'error');
    }
  }

  function renderAdvisorView() {
    const prof = overview.profile || { monthlySalary: 0, targetSavingsRatePct: 20, monthlyFixedOutsideCard: 0 };
    const plan = overview.savingsPlan;

    if (document.activeElement !== $('prof-salary')) {
      $('prof-salary').value = prof.monthlySalary > 0 ? prof.monthlySalary : '';
    }
    if (document.activeElement !== $('prof-savings-pct')) {
      $('prof-savings-pct').value = prof.targetSavingsRatePct || 20;
    }
    if (document.activeElement !== $('prof-fixed-other')) {
      $('prof-fixed-other').value = prof.monthlyFixedOutsideCard > 0 ? prof.monthlyFixedOutsideCard : '';
    }

    const efMonthsText = plan.monthsToEmergencyGoal === null
      ? 'Sem sobra'
      : (plan.monthsToEmergencyGoal === 0 ? 'Atingida' : ('~' + plan.monthsToEmergencyGoal + ' meses'));

    $('advisor-kpis').innerHTML =
      '<div class="kpi-card kpi-income">' +
        '<div class="kpi-header"><span>Guardar / Mês (' + plan.targetSavingsRatePct + '%)</span></div>' +
        '<div class="kpi-value positive-text">' + escapeHtml(formatCurrency(plan.recommendedMonthlySavings)) + '</div>' +
        '<div class="kpi-sub">Sobre líquido de ' + escapeHtml(formatCurrency(plan.effectiveMonthlyIncome)) + '</div>' +
      '</div>' +
      '<div class="kpi-card kpi-expense">' +
        '<div class="kpi-header"><span>Comprometido Mês</span></div>' +
        '<div class="kpi-value negative-text">' + escapeHtml(formatCurrency(plan.currentMonthCommitted)) + '</div>' +
        '<div class="kpi-sub">Cartão + Outros Empr. + Fixas</div>' +
      '</div>' +
      '<div class="kpi-card kpi-balance">' +
        '<div class="kpi-header"><span>Sobra Média (12m)</span></div>' +
        '<div class="kpi-value ' + (plan.avg12MonthSurplus >= 0 ? 'positive-text' : 'negative-text') + '">' + escapeHtml(formatCurrency(plan.avg12MonthSurplus)) + '</div>' +
        '<div class="kpi-sub">Média nos próximos 12 meses</div>' +
      '</div>' +
      '<div class="kpi-card kpi-reserve">' +
        '<div class="kpi-header"><span>Prazo Reserva</span></div>' +
        '<div class="kpi-value">' + escapeHtml(efMonthsText) + '</div>' +
        '<div class="kpi-sub">Com a sobra média projetada</div>' +
      '</div>';

    renderProjection12mChart($('chart-projection-12m'), plan.projection12Months);

    $('advisor-action-plan').innerHTML = (plan.actionPlan || []).map(function (ins) {
      return (
        '<div class="insight-item ' + escapeHtml(ins.severity) + '">' +
          '<div class="insight-title">' + escapeHtml(ins.title) + '</div>' +
          '<div class="insight-text">' + escapeHtml(ins.text) + '</div>' +
        '</div>'
      );
    }).join('');

    $('projection-12m-table').innerHTML =
      '<div class="table-wrap"><table class="compact-table"><thead><tr>' +
        '<th>Mês</th><th class="num">Salário Líq.</th><th class="num">Cartão</th><th class="num">Outros Empr.</th><th class="num">Fixas</th><th class="num">Sobra</th><th class="num">Acumulado (12m)</th>' +
      '</tr></thead><tbody>' +
      plan.projection12Months.map(function (p) {
        const cls = p.projectedSurplus >= p.targetSavings ? 'positive-text' : (p.projectedSurplus >= 0 ? '' : 'negative-text');
        const consigSub = Number(p.projectedPayrollDeduction || 0) > 0
          ? '<div class="mini-list-sub">Consig. -' + escapeHtml(formatCurrency(p.projectedPayrollDeduction)) + '</div>'
          : '';
        return (
          '<tr>' +
            '<td><strong>' + escapeHtml(p.label) + '</strong></td>' +
            '<td class="num"><div>' + escapeHtml(formatCurrency(p.projectedIncome)) + '</div>' + consigSub + '</td>' +
            '<td class="num">' + escapeHtml(formatCurrency(p.projectedCardBill)) + '</td>' +
            '<td class="num">' + escapeHtml(formatCurrency(p.projectedLoans)) + '</td>' +
            '<td class="num">' + escapeHtml(formatCurrency(p.projectedFixedOther)) + '</td>' +
            '<td class="num ' + cls + '"><strong>' + escapeHtml(formatCurrency(p.projectedSurplus)) + '</strong></td>' +
            '<td class="num positive-text">' + escapeHtml(formatCurrency(p.cumulativeSavings)) + '</td>' +
          '</tr>'
        );
      }).join('') +
      '</tbody></table></div>';

    if (!botHasLoadedCheckIn) {
      loadBotCheckIn();
    }
  }

  // Paleta de Comandos (Ctrl+K)
  function buildCommandItems(query) {
    const q = (query || '').trim().toLowerCase();
    const baseActions = [
      { id: 'act-new-tx', label: 'Novo Lançamento', sub: 'Atalho: N', run: function () { openTransactionModal(null); } },
      { id: 'nav-dashboard', label: 'Ir para Visão Geral', sub: 'Atalho: 1', run: function () { switchView('dashboard'); } },
      { id: 'nav-transactions', label: 'Ir para Lançamentos', sub: 'Atalho: 2', run: function () { switchView('transactions'); } },
      { id: 'nav-budget', label: 'Ir para Orçamento 50/30/20', sub: 'Atalho: 3', run: function () { switchView('budget'); } },
      { id: 'nav-cards', label: 'Ir para Cartões e Parcelas', sub: 'Atalho: 4', run: function () { switchView('cards'); } },
      { id: 'nav-goals', label: 'Ir para Metas e Reserva', sub: 'Atalho: 5', run: function () { switchView('goals'); } },
      { id: 'nav-banks', label: 'Ir para Bancos & Importação (OFX/CSV/Open Finance)', sub: 'Atalho: 6', run: function () { switchView('banks'); } },
      { id: 'nav-loans', label: 'Ir para Empréstimos', sub: 'Atalho: 7', run: function () { switchView('loans'); } },
      { id: 'nav-advisor', label: 'Ir para Bot & Projeção Salarial (12m)', sub: 'Atalho: 8', run: function () { switchView('advisor'); } },
      { id: 'act-loan', label: 'Novo Empréstimo / Dívida', sub: 'Empréstimos', run: function () { switchView('loans'); openLoanModal(null); } },
      { id: 'act-card', label: 'Novo Cartão de Crédito', sub: 'Cartões', run: function () { openCardModal(null); } },
      { id: 'act-goal', label: 'Nova Meta Financeira', sub: 'Metas', run: function () { openGoalModal(null); } },
      { id: 'act-clone', label: 'Clonar contas fixas do mês anterior', sub: 'Produtividade', run: function () { $('btn-clone-fixed').click(); } },
      { id: 'act-theme', label: 'Alternar tema Claro / Escuro', sub: 'Aparência', run: function () { $('btn-theme-toggle').click(); } },
      { id: 'act-privacy', label: 'Alternar Modo Privacidade (ocultar valores)', sub: 'Atalho: P', run: function () { $('btn-privacy-toggle').click(); } },
      { id: 'act-print', label: 'Imprimir / Salvar Relatório em PDF', sub: 'Relatório A4', run: function () { window.print(); } },
      { id: 'act-csv', label: 'Exportar CSV do mês atual', sub: 'Relatório', run: function () { $('btn-export-csv').click(); } },
      { id: 'act-enc', label: 'Baixar Backup Criptografado (.enc)', sub: 'Segurança', run: function () { $('btn-export-enc').click(); } },
      { id: 'act-lock', label: 'Bloquear Cofre agora', sub: 'Segurança AES-256', run: function () { $('btn-lock-vault').click(); } }
    ];

    const matchedActions = q
      ? baseActions.filter(function (a) { return (a.label + ' ' + a.sub).toLowerCase().includes(q); })
      : baseActions;

    const matchedTxs = (q && overview)
      ? overview.monthTransactions.filter(function (t) {
          return (t.description + ' ' + (t.notes || '')).toLowerCase().includes(q);
        }).slice(0, 5).map(function (tx) {
          return {
            id: 'tx-' + tx.id,
            label: tx.description + ' — ' + formatCurrency(tx.amount),
            sub: 'Editar lançamento (' + formatDateBR(tx.date) + ')',
            run: function () { switchView('transactions'); openTransactionModal(tx.id); }
          };
        })
      : [];

    return matchedActions.concat(matchedTxs);
  }

  function renderCommandPalette() {
    cmdFlatItems = buildCommandItems($('cmd-input').value);
    if (cmdActiveIdx >= cmdFlatItems.length) cmdActiveIdx = 0;

    const listEl = $('cmd-results');
    if (cmdFlatItems.length === 0) {
      listEl.innerHTML = '<div class="empty-state">Nenhum comando ou lançamento encontrado.</div>';
      return;
    }

    listEl.innerHTML = cmdFlatItems.map(function (it, idx) {
      return (
        '<button type="button" class="cmd-item' + (idx === cmdActiveIdx ? ' active' : '') + '" data-cmd-idx="' + idx + '">' +
          '<span>' + escapeHtml(it.label) + '</span>' +
          '<span class="cmd-item-sub">' + escapeHtml(it.sub) + '</span>' +
        '</button>'
      );
    }).join('');
  }

  function openCommandPalette() {
    if (!overview) return;
    $('cmd-input').value = '';
    cmdActiveIdx = 0;
    renderCommandPalette();
    openModal('modal-command', '#cmd-input');
  }

  // Modais helpers
  function populateTxCategories(selectedId) {
    const list = overview.categories.filter(function (c) { return c.type === txFormType; });
    const sel = $('tx-category');
    sel.innerHTML = list.map(function (c) {
      return '<option value="' + escapeHtml(c.id) + '">' + escapeHtml(c.name) + '</option>';
    }).join('');

    if (selectedId && list.some(function (c) { return c.id === selectedId; })) {
      sel.value = selectedId;
    } else if (list[0]) {
      sel.value = list[0].id;
      $('tx-nature').value = list[0].defaultNature || 'variavel';
    }
  }

  function populateTxCardsAndInstallments() {
    const cardSel = $('tx-card');
    if (overview.cards.length === 0) {
      cardSel.innerHTML = '<option value="">Nenhum cartão cadastrado</option>';
    } else {
      cardSel.innerHTML = overview.cards.map(function (cs) {
        return '<option value="' + escapeHtml(cs.card.id) + '">' + escapeHtml(cs.card.name) + ' (fecha dia ' + cs.card.closingDay + ')</option>';
      }).join('');
    }

    const instSel = $('tx-installments');
    if (instSel.options.length === 0) {
      for (let i = 1; i <= 24; i++) {
        const opt = document.createElement('option');
        opt.value = String(i);
        opt.textContent = i === 1 ? '1x (À vista na fatura)' : i + 'x sem juros';
        instSel.appendChild(opt);
      }
    }
  }

  function updateTxCreditPreview() {
    const isExpense = txFormType === 'expense';
    const isCredit = isExpense && $('tx-payment').value === 'credito';
    const isEditing = Boolean($('tx-id').value);

    const creditOpt = $('tx-payment').querySelector('option[value="credito"]');
    if (creditOpt) creditOpt.disabled = !isExpense;
    if (!isExpense && $('tx-payment').value === 'credito') $('tx-payment').value = 'pix';

    $('tx-credit-fields').hidden = !isCredit;
    $('tx-installments-wrap').hidden = isEditing;

    const preview = $('tx-installment-preview');
    if (!isCredit) {
      preview.hidden = true;
      return;
    }

    const cardId = $('tx-card').value;
    const cs = overview.cards.find(function (item) { return item.card.id === cardId; });
    const dateVal = $('tx-date').value;
    const amountVal = Number($('tx-amount').value || 0);
    const count = isEditing ? 1 : Number($('tx-installments').value || 1);

    if (!cs) {
      preview.hidden = false;
      preview.innerHTML = 'Cadastre um cartão na aba <strong>Cartões e Parcelas</strong> para lançar no crédito.';
      return;
    }

    let firstMonth = selectedMonth;
    if (/^\d{4}-\d{2}-\d{2}$/.test(dateVal)) {
      const p = dateVal.split('-').map(Number);
      const baseM = dateVal.slice(0, 7);
      firstMonth = p[2] > cs.card.closingDay ? shiftMonthKey(baseM, 1) : baseM;
    }

    preview.hidden = false;
    if (amountVal > 0 && count > 1) {
      const totalCents = Math.round(amountVal * 100);
      const baseCents = Math.floor(totalCents / count);
      const firstParcel = (baseCents + (totalCents - baseCents * count)) / 100;
      preview.innerHTML =
        'Serão criadas <strong>' + count + ' parcelas</strong> a partir da fatura de <strong>' +
        escapeHtml(formatMonthShort(firstMonth)) + '</strong> (1ª parcela: ' +
        escapeHtml(formatCurrency(firstParcel)) + ').';
    } else {
      preview.innerHTML =
        'Entrará na fatura de <strong>' + escapeHtml(formatMonthShort(firstMonth)) +
        '</strong> (fechamento dia ' + cs.card.closingDay + ').';
    }
  }

  function openTransactionModal(txId, preselectedCardId) {
    if (!overview) return;
    populateTxCardsAndInstallments();
    const editing = txId ? overview.monthTransactions.find(function (t) { return t.id === txId; }) : null;

    if (editing) {
      $('modal-tx-title').textContent = 'Editar Lançamento';
      $('tx-id').value = editing.id;
      txFormType = editing.type;
      document.querySelectorAll('[data-tx-type]').forEach(function (b) {
        b.classList.toggle('active', b.getAttribute('data-tx-type') === txFormType);
      });
      populateTxCategories(editing.categoryId);
      $('tx-description').value = editing.description;
      $('tx-amount').value = editing.amount;
      $('tx-date').value = editing.date;
      $('tx-nature').value = editing.nature;
      $('tx-payment').value = editing.paymentMethod;
      if (editing.cardId) $('tx-card').value = editing.cardId;
      $('tx-notes').value = editing.notes || '';
    } else {
      $('modal-tx-title').textContent = 'Novo Lançamento';
      $('tx-id').value = '';
      txFormType = 'expense';
      document.querySelectorAll('[data-tx-type]').forEach(function (b) {
        b.classList.toggle('active', b.getAttribute('data-tx-type') === 'expense');
      });
      populateTxCategories();
      $('tx-description').value = '';
      $('tx-amount').value = '';
      const y = Number(selectedMonth.slice(0, 4));
      const m = Number(selectedMonth.slice(5, 7));
      const maxD = new Date(y, m, 0).getDate();
      const d = selectedMonth === getCurrentMonthKey() ? Math.min(new Date().getDate(), maxD) : 10;
      $('tx-date').value = selectedMonth + '-' + String(d).padStart(2, '0');
      $('tx-payment').value = preselectedCardId ? 'credito' : 'pix';
      $('tx-installments').value = '1';
      $('tx-notes').value = '';
      if (preselectedCardId) $('tx-card').value = preselectedCardId;
      else if (overview.cards[0]) $('tx-card').value = overview.cards[0].card.id;
    }

    updateTxCreditPreview();
    openModal('modal-transaction', '#tx-description');
  }

  function openCardModal(cardId) {
    const cs = cardId ? overview.cards.find(function (item) { return item.card.id === cardId; }) : null;
    if (cs) {
      $('modal-card-title').textContent = 'Editar Cartão';
      $('card-id').value = cs.card.id;
      $('card-name').value = cs.card.name;
      $('card-limit').value = cs.card.limit;
      $('card-closing').value = cs.card.closingDay;
      $('card-due').value = cs.card.dueDay;
      $('card-theme').value = cs.card.themeClass || 'card-purple';
    } else {
      $('modal-card-title').textContent = 'Novo Cartão de Crédito';
      $('card-id').value = '';
      $('card-name').value = '';
      $('card-limit').value = '';
      $('card-closing').value = '8';
      $('card-due').value = '15';
      $('card-theme').value = 'card-purple';
    }
    openModal('modal-card', '#card-name');
  }

  function openCategoryModal(catId) {
    const c = catId ? overview.categories.find(function (item) { return item.id === catId; }) : null;
    if (c) {
      $('modal-cat-title').textContent = 'Editar Categoria';
      $('cat-id').value = c.id;
      $('cat-name').value = c.name;
      $('cat-icon').value = c.icon;
      $('cat-type').value = c.type;
      $('cat-bucket').value = c.bucket || 'estilo_vida';
      $('cat-nature').value = c.defaultNature || 'variavel';
      $('cat-limit').value = c.monthlyLimit || 0;
      $('cat-color').value = c.color || '#4f46e5';
    } else {
      $('modal-cat-title').textContent = 'Nova Categoria';
      $('cat-id').value = '';
      $('cat-name').value = '';
      $('cat-icon').value = '📌';
      $('cat-type').value = 'expense';
      $('cat-bucket').value = 'estilo_vida';
      $('cat-nature').value = 'variavel';
      $('cat-limit').value = '0';
      $('cat-color').value = '#4f46e5';
    }
    toggleCatExpenseFields();
    openModal('modal-category', '#cat-name');
  }

  function toggleCatExpenseFields() {
    const isExp = $('cat-type').value === 'expense';
    $('cat-bucket-group').hidden = !isExp;
    $('cat-limit-group').hidden = !isExp;
  }

  function openGoalModal(goalId) {
    const gs = goalId ? overview.goals.find(function (item) { return item.goal.id === goalId; }) : null;
    if (gs) {
      $('modal-goal-title').textContent = 'Editar Meta';
      $('goal-id').value = gs.goal.id;
      $('goal-name').value = gs.goal.name;
      $('goal-target').value = gs.goal.targetAmount;
      $('goal-current').value = gs.goal.currentAmount;
      $('goal-monthly').value = gs.goal.monthlyPlanned || 0;
      $('goal-deadline').value = gs.goal.deadline || '';
    } else {
      $('modal-goal-title').textContent = 'Nova Meta Financeira';
      $('goal-id').value = '';
      $('goal-name').value = '';
      $('goal-target').value = '';
      $('goal-current').value = '0';
      $('goal-monthly').value = '300';
      $('goal-deadline').value = '';
    }
    openModal('modal-goal', '#goal-name');
  }

  function openAporteModal(kind, id, label) {
    $('modal-aporte-title').textContent = 'Aporte: ' + label;
    $('aporte-target-kind').value = kind;
    $('aporte-target-id').value = id || '';
    $('aporte-amount').value = '';
    $('aporte-create-tx').checked = true;
    openModal('modal-aporte', '#aporte-amount');
  }

  function handleDeleteTransaction(txId) {
    const tx = overview.monthTransactions.find(function (t) { return t.id === txId; });
    if (!tx) return;

    async function doDelete(scope) {
      try {
        await api('/api/transactions/' + encodeURIComponent(txId) + '?scope=' + scope, { method: 'DELETE' });
        showToast(scope === 'group' ? 'Todas as parcelas removidas.' : 'Lançamento excluído.');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    }

    if (tx.installmentGroupId && tx.installmentTotal > 1) {
      openConfirmModal(
        'Excluir compra parcelada',
        'Esta é a parcela ' + tx.installmentNumber + ' de ' + tx.installmentTotal + ' de "' + tx.description + '". Como deseja excluir?',
        [
          { label: 'Cancelar', className: 'btn btn-secondary' },
          { label: 'Apenas esta parcela', className: 'btn btn-secondary', onClick: function () { doDelete('single'); } },
          { label: 'Todas as ' + tx.installmentTotal + ' parcelas', className: 'btn btn-danger', onClick: function () { doDelete('group'); } }
        ]
      );
    } else {
      openConfirmModal(
        'Excluir lançamento',
        'Deseja excluir "' + tx.description + '" (' + formatCurrency(tx.amount) + ')?',
        [
          { label: 'Cancelar', className: 'btn btn-secondary' },
          { label: 'Excluir', className: 'btn btn-danger', onClick: function () { doDelete('single'); } }
        ]
      );
    }
  }

  function bindEvents() {
    // Auth events
    $('btn-toggle-auth-pwd').addEventListener('click', function () {
      const inp = $('auth-password');
      const showing = inp.type === 'text';
      inp.type = showing ? 'password' : 'text';
      $('btn-toggle-auth-pwd').innerHTML = showing ? ICONS.eye : ICONS.eyeOff;
    });

    $('auth-password').addEventListener('input', updatePasswordStrength);

    $('auth-form').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const errBox = $('auth-error');
      errBox.hidden = true;
      const password = $('auth-password').value;

      if (authMode === 'setup') {
        const confirmPwd = $('auth-password-confirm').value;
        if (password !== confirmPwd) {
          errBox.textContent = 'As senhas digitadas não conferem.';
          errBox.hidden = false;
          return;
        }
      }

      try {
        const endpoint = authMode === 'setup' ? '/api/auth/setup' : '/api/auth/unlock';
        const res = await api(endpoint, { method: 'POST', body: JSON.stringify({ password: password }) });
        csrfToken = res.csrfToken;
        $('auth-password').value = '';
        $('auth-password-confirm').value = '';
        await enterApp();
      } catch (err) {
        errBox.textContent = err.message;
        errBox.hidden = false;
      }
    });

    // Sidebar collapse & navigation
    $('btn-sidebar-collapse').addEventListener('click', function () {
      $('app-shell').classList.toggle('sidebar-collapsed');
      saveUiNavState();
    });

    document.querySelectorAll('.nav-item').forEach(function (btn) {
      btn.addEventListener('click', function () { switchView(btn.getAttribute('data-view')); });
    });

    document.addEventListener('click', function (ev) {
      const gotoBtn = ev.target.closest('[data-goto]');
      if (gotoBtn) { switchView(gotoBtn.getAttribute('data-goto')); return; }

      const closeTarget = ev.target.getAttribute('data-close-modal');
      if (closeTarget) { closeModal(closeTarget); return; }

      if (ev.target.classList.contains('modal-backdrop')) { ev.target.hidden = true; }
    });

    // Atalhos de teclado executivos
    document.addEventListener('keydown', function (ev) {
      if (ev.key === 'Escape') {
        if (closeOpenCustomSelect()) return;
        closeAllModals();
        return;
      }

      if (!overview || !$('auth-screen').hidden) return;

      if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === 'k') {
        ev.preventDefault();
        openCommandPalette();
        return;
      }

      if (hasOpenModal()) return;

      const tag = document.activeElement ? document.activeElement.tagName : '';
      if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;

      if (ev.altKey && ev.key === 'ArrowLeft') {
        ev.preventDefault();
        $('btn-prev-month').click();
      } else if (ev.altKey && ev.key === 'ArrowRight') {
        ev.preventDefault();
        $('btn-next-month').click();
      } else if (!ev.ctrlKey && !ev.metaKey && !ev.altKey) {
        const k = ev.key.toLowerCase();
        if (k === 'n') { ev.preventDefault(); openTransactionModal(null); }
        else if (k === 'p') { ev.preventDefault(); $('btn-privacy-toggle').click(); }
        else if (k === '1') switchView('dashboard');
        else if (k === '2') switchView('transactions');
        else if (k === '3') switchView('budget');
        else if (k === '4') switchView('cards');
        else if (k === '5') switchView('goals');
        else if (k === '6') switchView('banks');
        else if (k === '7') switchView('loans');
        else if (k === '8') switchView('advisor');
      }
    });

    // Command Palette eventos
    $('btn-command-palette').addEventListener('click', openCommandPalette);
    $('cmd-input').addEventListener('input', function () {
      cmdActiveIdx = 0;
      renderCommandPalette();
    });
    $('cmd-input').addEventListener('keydown', function (ev) {
      if (ev.key === 'ArrowDown') {
        ev.preventDefault();
        if (cmdFlatItems.length > 0) {
          cmdActiveIdx = (cmdActiveIdx + 1) % cmdFlatItems.length;
          renderCommandPalette();
        }
      } else if (ev.key === 'ArrowUp') {
        ev.preventDefault();
        if (cmdFlatItems.length > 0) {
          cmdActiveIdx = (cmdActiveIdx - 1 + cmdFlatItems.length) % cmdFlatItems.length;
          renderCommandPalette();
        }
      } else if (ev.key === 'Enter') {
        ev.preventDefault();
        const chosen = cmdFlatItems[cmdActiveIdx];
        if (chosen) {
          closeModal('modal-command');
          chosen.run();
        }
      }
    });
    $('cmd-results').addEventListener('click', function (ev) {
      const btn = ev.target.closest('[data-cmd-idx]');
      if (!btn) return;
      const chosen = cmdFlatItems[Number(btn.getAttribute('data-cmd-idx'))];
      if (chosen) {
        closeModal('modal-command');
        chosen.run();
      }
    });

    // Mobile menu
    $('btn-menu-toggle').addEventListener('click', function () {
      $('sidebar').classList.toggle('open');
      $('sidebar-overlay').classList.toggle('open');
    });
    $('sidebar-overlay').addEventListener('click', function () {
      $('sidebar').classList.remove('open');
      $('sidebar-overlay').classList.remove('open');
    });

    // Mês e Tema
    async function changeSelectedMonth(nextMonth) {
      selectedMonth = nextMonth;
      selectedTxIds.clear();
      hasStoredMonth = true;
      saveUiNavState();
      await refreshOverview();
      if (activeView === 'advisor' && !botUserAsked) {
        await loadBotCheckIn();
      }
    }

    $('btn-prev-month').addEventListener('click', async function () {
      await changeSelectedMonth(shiftMonthKey(selectedMonth, -1));
    });
    $('btn-next-month').addEventListener('click', async function () {
      await changeSelectedMonth(shiftMonthKey(selectedMonth, 1));
    });
    $('month-quick-select').addEventListener('change', async function (ev) {
      if (ev.target.value) {
        await changeSelectedMonth(ev.target.value);
      }
    });
    $('btn-today-month').addEventListener('click', async function () {
      await changeSelectedMonth(getCurrentMonthKey());
    });
    $('btn-privacy-toggle').addEventListener('click', function () {
      privacyMode = !privacyMode;
      applyPrivacyMode();
      saveUiNavState();
      showToast(privacyMode ? 'Modo privacidade ativado (passe o mouse para espiar).' : 'Valores visíveis.');
    });
    $('btn-theme-toggle').addEventListener('click', async function () {
      const nextTheme = overview && overview.theme === 'dark' ? 'light' : 'dark';
      await api('/api/theme', { method: 'PUT', body: JSON.stringify({ theme: nextTheme }) });
      await refreshOverview();
    });

    // Segurança & Dados Sidebar
    $('btn-lock-vault').addEventListener('click', async function () {
      await api('/api/auth/lock', { method: 'POST' });
      if (overviewAbortCtrl) {
        overviewAbortCtrl.abort();
        overviewAbortCtrl = null;
      }
      if (prefetchTimer) {
        clearTimeout(prefetchTimer);
        prefetchTimer = null;
      }
      overviewCache.clear();
      selectedTxIds.clear();
      setContentUpdating(false);
      csrfToken = null;
      overview = null;
      botHasLoadedCheckIn = false;
      botUserAsked = false;
      showLockedScreen('unlock', 'Cofre bloqueado com segurança.');
    });

    $('btn-change-password').addEventListener('click', function () {
      $('pwd-current').value = '';
      $('pwd-new').value = '';
      $('pwd-confirm').value = '';
      openModal('modal-password', '#pwd-current');
    });

    $('form-change-password').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const cur = $('pwd-current').value;
      const nextP = $('pwd-new').value;
      const conf = $('pwd-confirm').value;
      if (nextP !== conf) { showToast('A nova senha e a confirmação não conferem.', 'error'); return; }
      try {
        const res = await api('/api/auth/change-password', {
          method: 'POST',
          body: JSON.stringify({ currentPassword: cur, newPassword: nextP })
        });
        csrfToken = res.csrfToken;
        closeModal('modal-password');
        showToast('Senha mestre alterada e cofre re-criptografado!');
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    async function loadDemo() {
      await api('/api/demo?month=' + encodeURIComponent(selectedMonth), { method: 'POST' });
      showToast('Dados de exemplo carregados no cofre!');
      await refreshOverview();
    }

    $('btn-welcome-demo').addEventListener('click', loadDemo);
    $('btn-demo-data').addEventListener('click', function () {
      if (!overview.hasAnyTransactions) {
        loadDemo();
      } else {
        openConfirmModal(
          'Carregar dados de exemplo',
          'Isso substituirá os lançamentos atuais por 3 meses de dados demonstrativos. Deseja continuar?',
          [
            { label: 'Cancelar', className: 'btn btn-secondary' },
            { label: 'Substituir por exemplo', className: 'btn btn-primary', onClick: loadDemo }
          ]
        );
      }
    });

    $('btn-reset-data').addEventListener('click', function () {
      openConfirmModal(
        'Limpar todos os dados',
        'Todos os lançamentos, cartões, metas e reserva serão removidos do cofre.',
        [
          { label: 'Cancelar', className: 'btn btn-secondary' },
          {
            label: 'Limpar tudo',
            className: 'btn btn-danger',
            onClick: async function () {
              await api('/api/reset', { method: 'POST' });
              showToast('Cofre zerado com sucesso.');
              await refreshOverview();
            }
          }
        ]
      );
    });

    $('btn-export-enc').addEventListener('click', function () { window.location.href = '/api/backup/encrypted'; });
    $('btn-export-csv').addEventListener('click', function () { window.location.href = '/api/export/csv?month=' + encodeURIComponent(selectedMonth); });
    $('btn-print-report').addEventListener('click', function () { window.print(); });
    $('btn-restore-enc').addEventListener('click', function () {
      $('restore-file').value = '';
      $('restore-password').value = '';
      openModal('modal-restore', '#restore-password');
    });

    $('form-restore').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const file = $('restore-file').files && $('restore-file').files[0];
      const pwd = $('restore-password').value;
      if (!file) return;
      const form = new FormData();
      form.append('file', file);
      form.append('backupPassword', pwd);
      try {
        await api('/api/backup/restore', { method: 'POST', body: form });
        closeModal('modal-restore');
        showToast('Backup criptografado restaurado com sucesso!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    // Lançamentos
    $('btn-new-transaction').addEventListener('click', function () { openTransactionModal(null); });
    $('btn-tx-add').addEventListener('click', function () { openTransactionModal(null); });
    $('btn-welcome-add').addEventListener('click', function () { openTransactionModal(null); });

    document.querySelectorAll('[data-tx-type]').forEach(function (btn) {
      btn.addEventListener('click', function () {
        txFormType = btn.getAttribute('data-tx-type') === 'income' ? 'income' : 'expense';
        document.querySelectorAll('[data-tx-type]').forEach(function (b) {
          b.classList.toggle('active', b.getAttribute('data-tx-type') === txFormType);
        });
        populateTxCategories();
        updateTxCreditPreview();
      });
    });

    $('tx-category').addEventListener('change', function () {
      const c = overview.categories.find(function (item) { return item.id === $('tx-category').value; });
      if (c && !$('tx-id').value) $('tx-nature').value = c.defaultNature || 'variavel';
    });

    ['tx-payment', 'tx-card', 'tx-date', 'tx-amount', 'tx-installments'].forEach(function (id) {
      $(id).addEventListener('input', updateTxCreditPreview);
      $(id).addEventListener('change', updateTxCreditPreview);
    });

    $('form-transaction').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const editId = $('tx-id').value;
      const payload = {
        type: txFormType,
        description: $('tx-description').value.trim(),
        amount: Number($('tx-amount').value),
        date: $('tx-date').value,
        categoryId: $('tx-category').value,
        nature: $('tx-nature').value,
        paymentMethod: $('tx-payment').value,
        cardId: $('tx-payment').value === 'credito' ? ($('tx-card').value || null) : null,
        installments: Number($('tx-installments').value || 1),
        notes: $('tx-notes').value.trim()
      };

      try {
        if (editId) {
          await api('/api/transactions/' + encodeURIComponent(editId), { method: 'PUT', body: JSON.stringify(payload) });
          showToast('Lançamento atualizado!');
        } else {
          const res = await api('/api/transactions', { method: 'POST', body: JSON.stringify(payload) });
          showToast(res.createdCount > 1 ? res.createdCount + ' parcelas criadas!' : 'Lançamento salvo!');
        }
        closeModal('modal-transaction');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    // Chips, Filtros & Ordenação
    $('tx-quick-chips').addEventListener('click', function (ev) {
      const chip = ev.target.closest('[data-chip]');
      if (chip) applyQuickChip(chip.getAttribute('data-chip'));
    });

    document.querySelectorAll('.sort-btn').forEach(function (btn) {
      btn.addEventListener('click', function () {
        const field = btn.getAttribute('data-sort');
        if (sortState.field === field) sortState.dir = sortState.dir === 'asc' ? 'desc' : 'asc';
        else sortState = { field: field, dir: field === 'description' || field === 'category' ? 'asc' : 'desc' };
        renderTransactionsView();
      });
    });

    $('filter-search').addEventListener('input', function (ev) { filters.search = ev.target.value; renderTransactionsView(); });
    $('filter-type').addEventListener('change', function (ev) { filters.type = ev.target.value; renderTransactionsView(); });
    $('filter-category').addEventListener('change', function (ev) { filters.category = ev.target.value; renderTransactionsView(); });
    $('filter-nature').addEventListener('change', function (ev) { filters.nature = ev.target.value; renderTransactionsView(); });
    $('filter-payment').addEventListener('change', function (ev) { filters.payment = ev.target.value; renderTransactionsView(); });
    $('btn-clear-filters').addEventListener('click', function () {
      filters.search = ''; filters.category = 'all';
      $('filter-search').value = ''; $('filter-category').value = 'all';
      applyQuickChip('all');
    });

    $('btn-clone-fixed').addEventListener('click', async function () {
      try {
        const res = await api('/api/transactions/clone-fixed?month=' + encodeURIComponent(selectedMonth), { method: 'POST' });
        if (res.clonedCount === 0) {
          showToast('Nenhuma conta fixa nova encontrada no mês anterior.', 'warning');
        } else {
          showToast(res.clonedCount + ' conta(s) fixa(s) clonada(s)!');
          await refreshOverview();
        }
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('tx-table-body').addEventListener('click', function (ev) {
      const editBtn = ev.target.closest('[data-edit-tx]');
      if (editBtn) { openTransactionModal(editBtn.getAttribute('data-edit-tx')); return; }
      const delBtn = ev.target.closest('[data-del-tx]');
      if (delBtn) handleDeleteTransaction(delBtn.getAttribute('data-del-tx'));
    });

    $('tx-table-body').addEventListener('change', function (ev) {
      const chk = ev.target.closest('[data-tx-check]');
      if (!chk) return;
      const txId = chk.getAttribute('data-tx-check');
      if (chk.checked) selectedTxIds.add(txId);
      else selectedTxIds.delete(txId);
      updateBatchBar(lastFilteredTx);
    });

    $('tx-select-all').addEventListener('change', function (ev) {
      const checkAll = ev.target.checked;
      (lastFilteredTx || []).forEach(function (tx) {
        if (checkAll) selectedTxIds.add(tx.id);
        else selectedTxIds.delete(tx.id);
      });
      document.querySelectorAll('#tx-table-body .tx-row-check').forEach(function (el) {
        el.checked = checkAll;
      });
      updateBatchBar(lastFilteredTx);
    });

    $('btn-batch-clear').addEventListener('click', function () {
      selectedTxIds.clear();
      document.querySelectorAll('#tx-table-body .tx-row-check').forEach(function (el) {
        el.checked = false;
      });
      updateBatchBar(lastFilteredTx);
    });

    async function runBatchUpdate(payload, successPrefix) {
      if (selectedTxIds.size === 0) return;
      try {
        const res = await api('/api/transactions/batch-update', {
          method: 'POST',
          body: JSON.stringify(Object.assign({ ids: Array.from(selectedTxIds) }, payload))
        });
        selectedTxIds.clear();
        const extra = res.skippedTypeMismatch > 0
          ? ' (' + res.skippedTypeMismatch + ' de outro tipo não recebeu categoria)'
          : '';
        showToast(successPrefix + ': ' + res.updatedCount + ' atualizado(s)' + extra + '.');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    }

    $('btn-batch-apply-cat').addEventListener('click', function () {
      const catId = $('batch-category-select').value;
      if (!catId) return;
      runBatchUpdate({ categoryId: catId, nature: null }, 'Categoria em lote');
    });

    $('btn-batch-set-fixa').addEventListener('click', function () {
      runBatchUpdate({ categoryId: null, nature: 'fixa' }, 'Natureza Fixa');
    });

    $('btn-batch-set-var').addEventListener('click', function () {
      runBatchUpdate({ categoryId: null, nature: 'variavel' }, 'Natureza Variável');
    });

    $('btn-batch-delete').addEventListener('click', function () {
      if (selectedTxIds.size === 0) return;
      const count = selectedTxIds.size;
      const ids = Array.from(selectedTxIds);
      openConfirmModal(
        'Excluir ' + count + ' lançamento(s)',
        'Deseja excluir permanentemente os ' + count + ' lançamento(s) selecionado(s)? Esta ação atualiza o saldo e as faturas do cofre.',
        [
          { label: 'Cancelar', className: 'btn btn-secondary' },
          {
            label: 'Excluir selecionados',
            className: 'btn btn-danger',
            onClick: async function () {
              const res = await api('/api/transactions/batch-delete', {
                method: 'POST',
                body: JSON.stringify({ ids: ids })
              });
              selectedTxIds.clear();
              showToast(res.removed + ' lançamento(s) excluído(s)!');
              await refreshOverview();
            }
          }
        ]
      );
    });

    // Orçamento Presets & Categorias
    $('budget-presets').addEventListener('click', async function (ev) {
      const btn = ev.target.closest('[data-preset]');
      if (!btn) return;
      const parts = btn.getAttribute('data-preset').split(',').map(Number);
      try {
        await api('/api/budget/rule', {
          method: 'PUT',
          body: JSON.stringify({ essenciais: parts[0], estiloVida: parts[1], metasDividas: parts[2] })
        });
        showToast('Regra ' + parts.join('/') + ' aplicada!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    ['rule-essenciais', 'rule-estilo', 'rule-metas'].forEach(function (id) {
      $(id).addEventListener('input', updateRuleSumHint);
    });

    $('budget-rule-form').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      try {
        await api('/api/budget/rule', {
          method: 'PUT',
          body: JSON.stringify({
            essenciais: Number($('rule-essenciais').value),
            estiloVida: Number($('rule-estilo').value),
            metasDividas: Number($('rule-metas').value)
          })
        });
        showToast('Regra de orçamento atualizada!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('budget-categories-body').addEventListener('change', async function (ev) {
      const input = ev.target.closest('[data-cat-limit]');
      if (!input) return;
      const catId = input.getAttribute('data-cat-limit');
      try {
        await api('/api/categories/' + encodeURIComponent(catId) + '/limit', {
          method: 'PATCH',
          body: JSON.stringify({ monthlyLimit: Number(input.value || 0) })
        });
        showToast('Limite atualizado!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('budget-categories-body').addEventListener('click', async function (ev) {
      const editBtn = ev.target.closest('[data-edit-cat]');
      if (editBtn) { openCategoryModal(editBtn.getAttribute('data-edit-cat')); return; }
      const delBtn = ev.target.closest('[data-del-cat]');
      if (delBtn) {
        try {
          await api('/api/categories/' + encodeURIComponent(delBtn.getAttribute('data-del-cat')), { method: 'DELETE' });
          showToast('Categoria removida.');
          await refreshOverview();
        } catch (err) {
          showToast(err.message, 'warning');
        }
      }
    });

    $('btn-new-category').addEventListener('click', function () { openCategoryModal(null); });
    $('cat-type').addEventListener('change', toggleCatExpenseFields);

    $('form-category').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const id = $('cat-id').value;
      const payload = {
        name: $('cat-name').value.trim(),
        icon: $('cat-icon').value.trim() || '📌',
        type: $('cat-type').value,
        bucket: $('cat-type').value === 'expense' ? $('cat-bucket').value : null,
        defaultNature: $('cat-nature').value,
        monthlyLimit: $('cat-type').value === 'expense' ? Number($('cat-limit').value || 0) : 0,
        color: $('cat-color').value
      };
      try {
        if (id) {
          await api('/api/categories/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(payload) });
          showToast('Categoria atualizada.');
        } else {
          await api('/api/categories', { method: 'POST', body: JSON.stringify(payload) });
          showToast('Categoria criada!');
        }
        closeModal('modal-category');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    // Cartões
    $('btn-new-card').addEventListener('click', function () { openCardModal(null); });

    $('cards-grid').addEventListener('click', function (ev) {
      const quickTxBtn = ev.target.closest('[data-quick-card-tx]');
      if (quickTxBtn) {
        ev.stopPropagation();
        openTransactionModal(null, quickTxBtn.getAttribute('data-quick-card-tx'));
        return;
      }

      const editBtn = ev.target.closest('[data-edit-card]');
      if (editBtn) { ev.stopPropagation(); openCardModal(editBtn.getAttribute('data-edit-card')); return; }

      const delBtn = ev.target.closest('[data-del-card]');
      if (delBtn) {
        ev.stopPropagation();
        const cid = delBtn.getAttribute('data-del-card');
        const cs = overview.cards.find(function (item) { return item.card.id === cid; });
        openConfirmModal(
          'Excluir cartão',
          'Deseja excluir o cartão "' + (cs ? cs.card.name : '') + '"?',
          [
            { label: 'Cancelar', className: 'btn btn-secondary' },
            {
              label: 'Excluir cartão',
              className: 'btn btn-danger',
              onClick: async function () {
                await api('/api/cards/' + encodeURIComponent(cid), { method: 'DELETE' });
                showToast('Cartão excluído.');
                await refreshOverview();
              }
            }
          ]
        );
        return;
      }

      const tile = ev.target.closest('[data-select-card]');
      if (tile) {
        selectedCardId = tile.getAttribute('data-select-card');
        saveUiNavState();
        renderCardsView();
      }
    });

    $('form-card').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const id = $('card-id').value;
      const payload = {
        name: $('card-name').value.trim(),
        limit: Number($('card-limit').value),
        closingDay: Number($('card-closing').value),
        dueDay: Number($('card-due').value),
        themeClass: $('card-theme').value
      };
      try {
        if (id) {
          await api('/api/cards/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(payload) });
          showToast('Cartão atualizado.');
        } else {
          const created = await api('/api/cards', { method: 'POST', body: JSON.stringify(payload) });
          selectedCardId = created.id;
          saveUiNavState();
          showToast('Cartão cadastrado!');
        }
        closeModal('modal-card');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    // Metas e Reserva
    $('btn-ef-contribute').addEventListener('click', function () {
      openAporteModal('ef', '', 'Reserva de Emergência');
    });
    $('btn-new-goal').addEventListener('click', function () { openGoalModal(null); });

    $('goals-grid').addEventListener('click', function (ev) {
      const apBtn = ev.target.closest('[data-aporte-goal]');
      if (apBtn) {
        const gid = apBtn.getAttribute('data-aporte-goal');
        const gs = overview.goals.find(function (item) { return item.goal.id === gid; });
        if (gs) openAporteModal('goal', gid, gs.goal.name);
        return;
      }
      const editBtn = ev.target.closest('[data-edit-goal]');
      if (editBtn) { openGoalModal(editBtn.getAttribute('data-edit-goal')); return; }
      const delBtn = ev.target.closest('[data-del-goal]');
      if (delBtn) {
        const gid = delBtn.getAttribute('data-del-goal');
        api('/api/goals/' + encodeURIComponent(gid), { method: 'DELETE' }).then(function () {
          showToast('Meta removida.');
          return refreshOverview();
        });
      }
    });

    $('form-goal').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const id = $('goal-id').value;
      const payload = {
        name: $('goal-name').value.trim(),
        targetAmount: Number($('goal-target').value),
        currentAmount: Number($('goal-current').value || 0),
        monthlyPlanned: Number($('goal-monthly').value || 0),
        deadline: $('goal-deadline').value || null
      };
      try {
        if (id) {
          await api('/api/goals/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(payload) });
          showToast('Meta atualizada.');
        } else {
          await api('/api/goals', { method: 'POST', body: JSON.stringify(payload) });
          showToast('Meta criada!');
        }
        closeModal('modal-goal');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('form-aporte').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const kind = $('aporte-target-kind').value;
      const id = $('aporte-target-id').value;
      const payload = {
        amount: Number($('aporte-amount').value || 0),
        createTransaction: $('aporte-create-tx').checked,
        month: selectedMonth
      };
      try {
        const url = kind === 'ef'
          ? '/api/emergency-fund/contribute'
          : '/api/goals/' + encodeURIComponent(id) + '/contribute';
        await api(url, { method: 'POST', body: JSON.stringify(payload) });
        closeModal('modal-aporte');
        showToast(payload.amount > 0 ? 'Aporte registrado!' : 'Resgate registrado!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    // --- Bancos & Importação (OFX / CSV + Open Finance + Regras) ---

    $('form-import-preview').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const files = $('import-file').files;
      if (!files || files.length === 0) return;

      const form = new FormData();
      for (let i = 0; i < files.length; i++) {
        form.append('file', files[i]);
      }
      form.append('sourceMode', $('import-source-mode').value);

      try {
        const res = await api('/api/import/preview', { method: 'POST', body: form });
        res.items = res.items.map(function (it) {
          return Object.assign({}, it, { selected: !it.isDuplicate && !it.isBillPayment });
        });
        importPreviewData = res;
        if (res.suggestedCreditCardMode && $('import-source-mode').value === 'auto') {
          $('import-source-mode').value = 'card';
        }
        renderImportPreviewTable();
        showToast(res.newCount + ' novo(s) lançamento(s) identificado(s) em ' + res.detectedBank + '.');
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('import-preview-body').addEventListener('change', function (ev) {
      if (!importPreviewData) return;
      const chk = ev.target.closest('[data-imp-idx]');
      if (chk) {
        const idx = Number(chk.getAttribute('data-imp-idx'));
        if (importPreviewData.items[idx]) importPreviewData.items[idx].selected = chk.checked;
        return;
      }
      const catSel = ev.target.closest('[data-imp-cat]');
      if (catSel) {
        const idx = Number(catSel.getAttribute('data-imp-cat'));
        if (importPreviewData.items[idx]) importPreviewData.items[idx].categoryId = catSel.value;
      }
    });

    $('btn-import-select-new').addEventListener('click', function () {
      if (!importPreviewData) return;
      importPreviewData.items.forEach(function (it) { it.selected = !it.isDuplicate && !it.isBillPayment; });
      renderImportPreviewTable();
    });

    $('btn-import-clear').addEventListener('click', function () {
      if (!importPreviewData) return;
      importPreviewData.items.forEach(function (it) { it.selected = false; });
      renderImportPreviewTable();
    });

    $('btn-import-confirm').addEventListener('click', async function () {
      if (!importPreviewData) return;
      const targetCardId = $('import-target-card').value || null;
      const selectedItems = importPreviewData.items.filter(function (it) { return it.selected; }).map(function (it) {
        const pay = (it.type === 'expense' && targetCardId) ? 'credito' : it.paymentMethod;
        return {
          externalId: it.externalId,
          date: it.date,
          description: it.description,
          amount: it.amount,
          type: it.type,
          categoryId: it.categoryId,
          nature: it.nature,
          paymentMethod: pay,
          cardId: pay === 'credito' ? targetCardId : null,
          billingMonth: it.billingMonth,
          installmentNumber: it.installmentNumber || 1,
          installmentTotal: it.installmentTotal || 1,
          installmentGroupId: it.installmentGroupId || null
        };
      });

      if (selectedItems.length === 0) {
        showToast('Selecione ao menos um lançamento para importar.', 'warning');
        return;
      }

      try {
        const res = await api('/api/import/confirm', {
          method: 'POST',
          body: JSON.stringify({ items: selectedItems })
        });
        importPreviewData = null;
        $('import-file').value = '';
        showToast(res.importedCount + ' lançamento(s) importado(s)!' + (res.skippedCount > 0 ? ' (' + res.skippedCount + ' ignorado(s))' : ''));
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('form-new-rule').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      try {
        const res = await api('/api/rules', {
          method: 'POST',
          body: JSON.stringify({
            keyword: $('rule-keyword').value.trim(),
            categoryId: $('rule-category').value,
            nature: $('rule-nature').value,
            applyToExisting: Boolean($('rule-apply-existing') && $('rule-apply-existing').checked)
          })
        });
        $('rule-keyword').value = '';
        const cnt = Number(res.updatedTransactionsCount || 0);
        showToast(cnt > 0
          ? 'Regra adicionada e aplicada a ' + cnt + ' lançamento(s) existente(s)!'
          : 'Regra de categorização adicionada!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('rules-table-body').addEventListener('click', async function (ev) {
      const delBtn = ev.target.closest('[data-del-rule]');
      if (!delBtn) return;
      try {
        await api('/api/rules/' + encodeURIComponent(delBtn.getAttribute('data-del-rule')), { method: 'DELETE' });
        showToast('Regra removida.');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('form-of-credentials').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      try {
        await api('/api/open-finance/credentials', {
          method: 'PUT',
          body: JSON.stringify({
            clientId: $('of-client-id').value.trim(),
            clientSecret: $('of-client-secret').value.trim(),
            testConnection: $('of-test-auth').checked
          })
        });
        $('of-client-secret').value = '';
        showToast('Credenciais Pluggy criptografadas e salvas no cofre!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('btn-of-remove-creds').addEventListener('click', async function () {
      try {
        await api('/api/open-finance/credentials', { method: 'DELETE' });
        $('of-connect-box').hidden = true;
        showToast('Credenciais Pluggy removidas.');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('btn-of-connect-link').addEventListener('click', async function () {
      try {
        const res = await api('/api/open-finance/connect-token', { method: 'POST', body: JSON.stringify({}) });
        $('of-connect-url-link').href = res.connectUrl;
        $('of-connect-box').hidden = false;
        showToast('Link oficial Open Finance gerado!');
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('form-of-connection').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      try {
        await api('/api/open-finance/connections', {
          method: 'POST',
          body: JSON.stringify({
            institutionName: $('of-conn-name').value.trim(),
            itemId: $('of-conn-item').value.trim(),
            defaultPaymentMethod: $('of-conn-pay').value,
            mappedCardId: $('of-conn-card').value || null
          })
        });
        $('of-conn-name').value = '';
        $('of-conn-item').value = '';
        showToast('Conexão bancária vinculada!');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('of-connections-list').addEventListener('click', async function (ev) {
      const syncBtn = ev.target.closest('[data-sync-conn]');
      if (syncBtn) {
        try {
          const res = await api('/api/open-finance/connections/' + encodeURIComponent(syncBtn.getAttribute('data-sync-conn')) + '/sync', {
            method: 'POST',
            body: JSON.stringify({})
          });
          showToast('Sincronização concluída: ' + res.importedCount + ' novo(s), ' + res.skippedCount + ' já existente(s).');
          await refreshOverview();
        } catch (err) {
          showToast(err.message, 'error');
        }
        return;
      }

      const delBtn = ev.target.closest('[data-del-conn]');
      if (delBtn) {
        try {
          await api('/api/open-finance/connections/' + encodeURIComponent(delBtn.getAttribute('data-del-conn')), { method: 'DELETE' });
          showToast('Conexão removida.');
          await refreshOverview();
        } catch (err) {
          showToast(err.message, 'error');
        }
      }
    });

    // --- Empréstimos ---
    $('btn-new-loan').addEventListener('click', function () { openLoanModal(null); });
    if ($('loan-sim-extra')) {
      $('loan-sim-extra').addEventListener('input', renderLoanExtraSimulator);
      $('loan-sim-extra').addEventListener('change', renderLoanExtraSimulator);
    }

    $('loans-grid').addEventListener('click', async function (ev) {
      const toggleBtn = ev.target.closest('[data-toggle-payroll]');
      if (toggleBtn) {
        const lid = toggleBtn.getAttribute('data-toggle-payroll');
        const ls = (overview.loans.items || []).find(function (item) { return item.loan.id === lid; });
        if (!ls) return;
        const nextVal = !Boolean(ls.loan.deductFromSalary);
        try {
          await api('/api/loans/' + encodeURIComponent(lid) + '/payroll', {
            method: 'PATCH',
            body: JSON.stringify({ deductFromSalary: nextVal })
          });
          showToast(nextVal ? 'Vinculado: parcela será descontada direto da receita/salário!' : 'Vínculo de consignado removido.');
          await refreshOverview();
        } catch (err) {
          showToast(err.message, 'error');
        }
        return;
      }

      const payBtn = ev.target.closest('[data-pay-loan]');
      if (payBtn) {
        const lid = payBtn.getAttribute('data-pay-loan');
        const ls = (overview.loans.items || []).find(function (item) { return item.loan.id === lid; });
        if (!ls) return;
        const isPayroll = Boolean(ls.loan.deductFromSalary);
        const promptText = isPayroll
          ? 'Como "' + ls.loan.name + '" já desconta direto do salário (consignado), recomendamos apenas baixar a parcela ' + (ls.loan.paidInstallments + 1) + '/' + ls.loan.totalInstallments + ' (' + formatCurrency(ls.loan.monthlyInstallment) + ') para não duplicar a saída.'
          : 'Confirmar pagamento da parcela ' + (ls.loan.paidInstallments + 1) + '/' + ls.loan.totalInstallments + ' de "' + ls.loan.name + '" (' + formatCurrency(ls.loan.monthlyInstallment) + ')?';
        openConfirmModal(
          'Registrar parcela paga',
          promptText,
          [
            { label: 'Cancelar', className: 'btn btn-secondary' },
            {
              label: isPayroll ? 'Apenas baixar parcela (Recomendado)' : 'Apenas baixar parcela',
              className: isPayroll ? 'btn btn-emerald' : 'btn btn-secondary',
              onClick: async function () {
                await api('/api/loans/' + encodeURIComponent(lid) + '/pay', {
                  method: 'POST',
                  body: JSON.stringify({ createTransaction: false, month: selectedMonth })
                });
                showToast('Parcela baixada!');
                await refreshOverview();
              }
            },
            {
              label: 'Baixar e lançar no mês',
              className: isPayroll ? 'btn btn-secondary' : 'btn btn-emerald',
              onClick: async function () {
                await api('/api/loans/' + encodeURIComponent(lid) + '/pay', {
                  method: 'POST',
                  body: JSON.stringify({ createTransaction: true, month: selectedMonth })
                });
                showToast('Parcela paga e lançada no mês!');
                await refreshOverview();
              }
            }
          ]
        );
        return;
      }

      const editBtn = ev.target.closest('[data-edit-loan]');
      if (editBtn) { openLoanModal(editBtn.getAttribute('data-edit-loan')); return; }

      const delBtn = ev.target.closest('[data-del-loan]');
      if (delBtn) {
        const lid = delBtn.getAttribute('data-del-loan');
        api('/api/loans/' + encodeURIComponent(lid), { method: 'DELETE' }).then(function () {
          showToast('Empréstimo removido.');
          return refreshOverview();
        }).catch(function (err) {
          showToast(err.message, 'error');
        });
      }
    });

    $('form-loan').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const id = $('loan-id').value;
      const payload = {
        name: $('loan-name').value.trim(),
        lender: $('loan-lender').value.trim(),
        principalAmount: Number($('loan-principal').value || 0),
        monthlyInstallment: Number($('loan-installment').value),
        totalInstallments: Number($('loan-total').value),
        paidInstallments: Number($('loan-paid').value || 0),
        monthlyInterestRatePct: Number($('loan-rate').value || 0),
        dueDay: Number($('loan-due').value || 10),
        startMonth: $('loan-start').value || selectedMonth,
        deductFromSalary: $('loan-deduct-salary').checked,
        notes: $('loan-notes').value.trim()
      };
      try {
        if (id) {
          await api('/api/loans/' + encodeURIComponent(id), { method: 'PUT', body: JSON.stringify(payload) });
          showToast('Empréstimo atualizado!');
        } else {
          await api('/api/loans', { method: 'POST', body: JSON.stringify(payload) });
          showToast('Empréstimo cadastrado!');
        }
        closeModal('modal-loan');
        await refreshOverview();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    // --- Perfil Salarial & Bot Coach ---
    $('form-profile').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      try {
        await api('/api/profile', {
          method: 'PUT',
          body: JSON.stringify({
            monthlySalary: Number($('prof-salary').value || 0),
            targetSavingsRatePct: Number($('prof-savings-pct').value || 20),
            monthlyFixedOutsideCard: Number($('prof-fixed-other').value || 0)
          })
        });
        showToast('Perfil salarial salvo e projeção de 12 meses atualizada!');
        await refreshOverview();
        await loadBotCheckIn();
      } catch (err) {
        showToast(err.message, 'error');
      }
    });

    $('btn-bot-checkin').addEventListener('click', function () {
      botUserAsked = false;
      loadBotCheckIn();
    });

    async function askBot(questionText) {
      const q = (questionText || '').trim();
      if (!q) return;
      botUserAsked = true;
      appendUserBotMessage(q);
      try {
        const reply = await api('/api/bot/ask', {
          method: 'POST',
          body: JSON.stringify({ question: q, month: selectedMonth })
        });
        renderBotReply(reply, false);
      } catch (err) {
        showToast(err.message, 'error');
      }
    }

    $('form-bot-ask').addEventListener('submit', async function (ev) {
      ev.preventDefault();
      const inp = $('bot-question');
      const q = inp.value;
      inp.value = '';
      await askBot(q);
    });

    $('bot-quick-prompts').addEventListener('click', async function (ev) {
      const btn = ev.target.closest('[data-bot-prompt]');
      if (!btn) return;
      await askBot(btn.getAttribute('data-bot-prompt'));
    });

    document.addEventListener('mousedown', function (ev) {
      if (ev.target.closest('.num-step-btn')) {
        ev.preventDefault();
      }
    });

    document.addEventListener('click', function (ev) {
      const stepBtn = ev.target.closest('.num-step-btn');
      if (!stepBtn) return;
      const wrap = stepBtn.closest('.num-stepper');
      const input = wrap ? wrap.querySelector('input[type="number"]') : null;
      if (!input) return;
      stepNumberInput(input, stepBtn.getAttribute('data-step') === 'down' ? -1 : 1);
      input.focus();
    });
  }

  function stepNumberInput(input, dir) {
    if (!input || input.disabled || input.readOnly) return;
    const rawStep = input.getAttribute('step');
    let delta = 1;
    if (rawStep === '0.01') {
      delta = input.id === 'loan-rate' ? 0.1 : 1;
    } else if (rawStep && rawStep !== 'any') {
      const parsed = Number(rawStep);
      if (parsed > 0) delta = parsed;
    }

    const current = input.value === '' ? 0 : Number(input.value);
    const safeCurrent = Number.isFinite(current) ? current : 0;
    let next = safeCurrent + dir * delta;

    if (input.min !== '') {
      const minVal = Number(input.min);
      if (Number.isFinite(minVal) && next < minVal) next = minVal;
    }
    if (input.max !== '') {
      const maxVal = Number(input.max);
      if (Number.isFinite(maxVal) && next > maxVal) next = maxVal;
    }

    next = Math.round(next * 100) / 100;
    input.value = String(next);
    input.dispatchEvent(new Event('input', { bubbles: true }));
    input.dispatchEvent(new Event('change', { bubbles: true }));
  }

  function enhanceNumberInputs(root) {
    const scope = root || document;
    const inputs = scope.querySelectorAll('input[type="number"]');
    const upSvg = '<svg viewBox="0 0 12 8" class="num-step-svg" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="2 6 6 2 10 6" /></svg>';
    const downSvg = '<svg viewBox="0 0 12 8" class="num-step-svg" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="2 2 6 6 10 2" /></svg>';

    inputs.forEach(function (inp) {
      if (!inp.parentElement || inp.parentElement.classList.contains('num-stepper')) return;
      const wrap = document.createElement('div');
      wrap.className = 'num-stepper' + (inp.classList.contains('inline-limit-input') ? ' num-stepper-inline' : '');
      inp.parentNode.insertBefore(wrap, inp);
      wrap.appendChild(inp);

      const btns = document.createElement('div');
      btns.className = 'num-step-btns';

      const upBtn = document.createElement('button');
      upBtn.type = 'button';
      upBtn.className = 'num-step-btn';
      upBtn.tabIndex = -1;
      upBtn.setAttribute('data-step', 'up');
      upBtn.setAttribute('aria-label', 'Aumentar valor');
      upBtn.innerHTML = upSvg;

      const downBtn = document.createElement('button');
      downBtn.type = 'button';
      downBtn.className = 'num-step-btn';
      downBtn.tabIndex = -1;
      downBtn.setAttribute('data-step', 'down');
      downBtn.setAttribute('aria-label', 'Diminuir valor');
      downBtn.innerHTML = downSvg;

      btns.appendChild(upBtn);
      btns.appendChild(downBtn);
      wrap.appendChild(btns);
    });
  }

  let activeCustomSelect = null;

  function closeOpenCustomSelect(returnFocus) {
    if (!activeCustomSelect) return false;
    const entry = activeCustomSelect;
    activeCustomSelect = null;
    entry.wrap.classList.remove('is-open', 'open-up');
    entry.trigger.setAttribute('aria-expanded', 'false');
    if (returnFocus) entry.trigger.focus();
    return true;
  }

  function enhanceCustomSelects(root) {
    const scope = root || document;
    const selects = scope.querySelectorAll('select');
    const chevronSvg = '<svg viewBox="0 0 16 16" class="csel-chevron" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="4 6 8 10 12 6" /></svg>';
    const checkSvg = '<svg viewBox="0 0 16 16" class="csel-opt-check" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><polyline points="3.5 8.5 6.5 11.5 12.5 4.5" /></svg>';

    if (!document._cselGlobalBound) {
      document._cselGlobalBound = true;
      document.addEventListener('click', function (ev) {
        if (!activeCustomSelect) return;
        if (!activeCustomSelect.wrap.contains(ev.target)) {
          closeOpenCustomSelect(false);
        }
      });
    }

    selects.forEach(function (sel) {
      if (sel.hasAttribute('data-native-select') || sel.classList.contains('preview-cat-select')) return;
      if (sel.closest('.csel-wrap') || sel.multiple) return;

      const wrap = document.createElement('div');
      wrap.className = 'csel-wrap' +
        (sel.id === 'month-quick-select' ? ' csel-month' : '') +
        (sel.classList.contains('select-sm') ? ' csel-sm' : '');

      sel.parentNode.insertBefore(wrap, sel);
      wrap.appendChild(sel);
      sel.classList.add('csel-native');
      sel.tabIndex = -1;
      sel.setAttribute('aria-hidden', 'true');

      const trigger = document.createElement('button');
      trigger.type = 'button';
      trigger.className = 'csel-trigger';
      trigger.setAttribute('aria-haspopup', 'listbox');
      trigger.setAttribute('aria-expanded', 'false');
      if (sel.getAttribute('aria-label')) {
        trigger.setAttribute('aria-label', sel.getAttribute('aria-label'));
      }

      const trigMain = document.createElement('span');
      trigMain.className = 'csel-trigger-main';
      const trigDot = document.createElement('span');
      trigDot.className = 'csel-trigger-dot';
      trigDot.hidden = true;
      const trigText = document.createElement('span');
      trigText.className = 'csel-trigger-text';
      trigMain.appendChild(trigDot);
      trigMain.appendChild(trigText);

      trigger.appendChild(trigMain);
      trigger.insertAdjacentHTML('beforeend', chevronSvg);

      const menu = document.createElement('div');
      menu.className = 'csel-menu';
      menu.setAttribute('role', 'listbox');

      wrap.appendChild(trigger);
      wrap.appendChild(menu);

      let focusedIdx = -1;

      function syncTrigger() {
        const opts = Array.from(sel.options);
        const cur = opts.find(function (o) { return o.selected; }) || opts[0];
        trigText.textContent = cur ? cur.textContent : '';
        trigDot.hidden = !(cur && cur.getAttribute('data-active') === '1');
        trigger.disabled = Boolean(sel.disabled);
      }

      function highlightOption(idx) {
        const items = Array.from(menu.querySelectorAll('.csel-option:not(:disabled)'));
        if (items.length === 0) return;
        const nextIdx = Math.max(0, Math.min(items.length - 1, idx));
        items.forEach(function (el, i) { el.classList.toggle('is-focused', i === nextIdx); });
        focusedIdx = nextIdx;
        items[nextIdx].scrollIntoView({ block: 'nearest' });
      }

      function buildMenu() {
        menu.innerHTML = '';
        const opts = Array.from(sel.options);
        opts.forEach(function (o) {
          const btn = document.createElement('button');
          btn.type = 'button';
          btn.className = 'csel-option' + (o.selected ? ' is-selected' : '');
          btn.setAttribute('role', 'option');
          btn.setAttribute('aria-selected', o.selected ? 'true' : 'false');
          btn.setAttribute('data-val', o.value);
          if (o.disabled) btn.disabled = true;

          const lbl = document.createElement('span');
          lbl.className = 'csel-opt-label';
          lbl.textContent = o.textContent;
          btn.appendChild(lbl);

          const meta = document.createElement('span');
          meta.className = 'csel-opt-meta';
          if (o.getAttribute('data-active') === '1') {
            const dot = document.createElement('span');
            dot.className = 'csel-opt-dot';
            meta.appendChild(dot);
          }
          if (o.selected) {
            meta.insertAdjacentHTML('beforeend', checkSvg);
          }
          btn.appendChild(meta);

          btn.addEventListener('click', function (ev) {
            ev.stopPropagation();
            if (o.disabled) return;
            const changed = sel.value !== o.value;
            sel.value = o.value;
            syncTrigger();
            closeOpenCustomSelect(true);
            if (changed) {
              sel.dispatchEvent(new Event('change', { bubbles: true }));
            }
          });

          menu.appendChild(btn);
        });
      }

      function openMenu() {
        if (sel.disabled) return;
        if (activeCustomSelect && activeCustomSelect.wrap === wrap) {
          closeOpenCustomSelect(false);
          return;
        }
        closeOpenCustomSelect(false);
        buildMenu();

        const rect = trigger.getBoundingClientRect();
        const spaceBelow = window.innerHeight - rect.bottom;
        const spaceAbove = rect.top;
        wrap.classList.toggle('open-up', spaceBelow < 240 && spaceAbove > spaceBelow);

        wrap.classList.add('is-open');
        trigger.setAttribute('aria-expanded', 'true');
        activeCustomSelect = { wrap: wrap, trigger: trigger };

        const selectedBtn = menu.querySelector('.csel-option.is-selected');
        if (selectedBtn) {
          selectedBtn.scrollIntoView({ block: 'nearest' });
          const enabled = Array.from(menu.querySelectorAll('.csel-option:not(:disabled)'));
          focusedIdx = enabled.indexOf(selectedBtn);
        } else {
          focusedIdx = 0;
        }
      }

      trigger.addEventListener('click', function (ev) {
        ev.stopPropagation();
        openMenu();
      });

      trigger.addEventListener('keydown', function (ev) {
        const isOpen = wrap.classList.contains('is-open');
        if (ev.key === 'ArrowDown' || ev.key === 'ArrowUp') {
          ev.preventDefault();
          if (!isOpen) {
            openMenu();
          } else {
            highlightOption(focusedIdx + (ev.key === 'ArrowDown' ? 1 : -1));
          }
        } else if (ev.key === 'Home' && isOpen) {
          ev.preventDefault();
          highlightOption(0);
        } else if (ev.key === 'End' && isOpen) {
          ev.preventDefault();
          highlightOption(9999);
        } else if ((ev.key === 'Enter' || ev.key === ' ') && isOpen) {
          ev.preventDefault();
          const items = Array.from(menu.querySelectorAll('.csel-option:not(:disabled)'));
          if (items[focusedIdx]) items[focusedIdx].click();
        } else if (ev.key === 'Enter' || ev.key === ' ') {
          ev.preventDefault();
          openMenu();
        } else if (ev.key === 'Escape' && isOpen) {
          ev.preventDefault();
          closeOpenCustomSelect(true);
        }
      });

      sel.addEventListener('change', syncTrigger);

      // Mantém gatilho sincronizado quando o JS altera .value ou options programaticamente
      const valDesc = Object.getOwnPropertyDescriptor(HTMLSelectElement.prototype, 'value');
      if (valDesc && valDesc.get && valDesc.set) {
        Object.defineProperty(sel, 'value', {
          configurable: true,
          get: function () { return valDesc.get.call(sel); },
          set: function (v) {
            valDesc.set.call(sel, v);
            syncTrigger();
          }
        });
      }

      const obs = new MutationObserver(function () {
        syncTrigger();
      });
      obs.observe(sel, { childList: true, subtree: true, attributes: true });

      syncTrigger();
    });
  }

  document.addEventListener('DOMContentLoaded', function () {
    enhanceNumberInputs(document);
    enhanceCustomSelects(document);
    bindEvents();
    initAuth();
  });
})();
