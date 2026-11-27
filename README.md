# MapBuy — Gestão Financeira Pessoal e Corporativa

Aplicação web local desenvolvida em **C# / .NET 10** com cofre criptografado em disco (**AES-256-GCM + PBKDF2-SHA256 210.000 iterações**), precisão decimal financeira no servidor e zero exposição em `localStorage` ou serviços externos.

## Principais Recursos

- **Cofre Criptografado Local (`vault.enc`)**: senha mestre, proteção anti-força bruta, sessão deslizante em memória, proteção CSRF + CSP estrita e backup rolante automático (`vault.enc.bak`).
- **Visão Geral & Diagnóstico**: KPIs de receita líquida, despesas e saldo, saúde financeira (0–100 pts), regra 50/30/20, fluxo de caixa de 6 meses, despesas por categoria e painel de próximos vencimentos.
- **Lançamentos & Edição em Lote**: extrato ordenável, filtros rápidos, clonagem de contas fixas do mês anterior e seleção múltipla para alterar categoria/natureza ou excluir em lote.
- **Cartões & Parcelas (12 Meses)**: fechamento e vencimento por cartão, limite usado/disponível com baixa por fatura paga, projeção de 12 meses e detecção automática de parcelas faltantes entre faturas.
- **Empréstimos & Consignado**: acompanhamento de contratos e parcelas, vínculo de **Empréstimo Consignado** descontado diretamente da receita mensal, estratégia Avalanche/Bola de Neve e simulador de quitação antecipada.
- **Bancos & Importação (OFX / CSV / Open Finance)**: leitura offline de extratos e faturas brasileiras (Nubank, Itaú etc.), anti-duplicação e regras de categorização com aplicação retroativa.
- **MapBuy Coach (Bot Local) & Planejador Salarial**: projeção de 12 meses baseada no salário líquido e assistente offline integrado.
- **Relatórios**: exportação para CSV (`UTF-8 BOM`), backup criptografado (`.enc`) e relatório mensal imprimível / PDF (`@media print`).

## Como Executar (Desenvolvimento)

Pré-requisito: **.NET 10 SDK**.

```powershell
# Iniciar servidor local (abre http://127.0.0.1:5080 automaticamente)
dotnet run --project ControleGastos.Web\ControleGastos.Web.csproj

# Executar suíte de testes automatizados
dotnet run --project ControleGastos.Tests\ControleGastos.Tests.csproj
```

Ou clique duas vezes em `iniciar.bat`.

## Gerar Pacote para Clientes (Windows x64)

Para gerar o pacote independente (`MapBuy.exe`, sem necessidade de instalar `.NET` no PC do cliente) e o arquivo ZIP limpo sem dados pessoais:

```powershell
powershell -ExecutionPolicy Bypass -File .\empacotar-cliente.ps1
```

O pacote será gerado em `dist\MapBuy\` e `dist\MapBuy-Windows.zip`.
