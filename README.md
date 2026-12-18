# Velo — Gestão Financeira Pessoal e Privada

Aplicação web local desenvolvida em **C# / .NET 10** com cofre criptografado em disco (**AES-256-GCM + PBKDF2-SHA256 210.000 iterações**), precisão decimal financeira no servidor e zero exposição em `localStorage` ou serviços externos.

## Principais Recursos

- **Cofre Criptografado Local (`vault.enc`)**: senha mestre, proteção anti-força bruta, sessão deslizante em memória, proteção CSRF + CSP estrita e backup rolante automático (`vault.enc.bak`).
- **Visão Geral & Diagnóstico**: KPIs de receita líquida, despesas e saldo, saúde financeira (0–100 pts), regra 50/30/20, fluxo de caixa de 6 meses, despesas por categoria e painel de próximos vencimentos.
- **Lançamentos & Edição em Lote**: extrato ordenável, filtros rápidos, clonagem de contas fixas do mês anterior e seleção múltipla para alterar categoria/natureza ou excluir em lote.
- **Cartões & Parcelas (12 Meses)**: fechamento e vencimento por cartão, limite usado/disponível com baixa por fatura paga, projeção de 12 meses e detecção automática de parcelas faltantes entre faturas.
- **Empréstimos & Consignado**: cadastro guiado com prévia ao vivo, alternância simples entre **Consignado (desconta direto no salário)** e **Comum**, estratégia Avalanche/Bola de Neve e simulador de quitação antecipada.
- **Bancos & Importação (OFX / CSV / PDF / Open Finance)**: leitura offline de extratos e faturas brasileiras (Nubank, Itaú etc.), importação de faturas em **PDF assistida por IA (Gemini)**, anti-duplicação, regras de categorização com aplicação retroativa e **sugestão local de categoria (Naive Bayes)** treinada no seu próprio histórico.
- **Velo Coach IA & Planejador Salarial**: projeção de 12 meses baseada no salário líquido, **painel automático de assinaturas e recorrências**, chat rápido flutuante (`Ctrl+K` ou botão *Coach IA*) e agente de IA configurável (**Google Gemini**, **OpenAI**, **Ollama 100% local** ou **Offline** com fallback automático). As chaves e o histórico opcional ficam criptografados no `vault.enc`, e todas as ações (lançar, editar, excluir, pagar fatura/empréstimo, criar/aportar metas, limites, regras e projetar parcelas) exigem confirmação explícita antes de salvar.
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

Para gerar o pacote independente (`Velo.exe`, sem necessidade de instalar `.NET` no PC do cliente) e o arquivo ZIP limpo sem dados pessoais:

```powershell
powershell -ExecutionPolicy Bypass -File .\empacotar-cliente.ps1
```

O pacote será gerado em `dist\Velo\` e `dist\Velo-Windows.zip`.

## Modelo Local Próprio (Ollama)

Para rodar uma IA 100% local sem API key e personalizada para o Velo, há um `Modelfile` pronto em `ai/Modelfile.velo-coach`:

```powershell
ollama create velo-coach -f ai/Modelfile.velo-coach
```

Depois, no Velo (**Previsão & Assistente → Configurar IA**), selecione **Ollama (100% local)** e informe o modelo `velo-coach` (ou clique em **Buscar modelos**).

## Bot Telegram (Entrada Rápida pelo Celular)

Você pode lançar gastos, consultar o resumo (`/resumo`) e conversar com o **Velo Coach IA** direto pelo Telegram — sem abrir portas no roteador nem hospedar servidor (usa long-polling oficial da Telegram Bot API):

1. No Telegram, abra `@BotFather`, envie `/newbot` e copie o **Bot Token**.
2. No Velo (**Previsão & Assistente → Telegram** ou `Ctrl+K`), cole o token, marque **Ativar** e clique em **Testar e Salvar** *(o token fica criptografado no `vault.enc`)*.
3. Envie `/id` para o seu bot, copie o número retornado, cole em **Seu Chat ID autorizado** e salve.
4. Envie mensagens como *"Gastei 45 no almoço no Pix"* e confirme/cancele nos botões inline.
