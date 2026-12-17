$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$projPath = Join-Path $root 'ControleGastos.Web\ControleGastos.Web.csproj'
$distDir = Join-Path $root 'dist\Velo'
$zipPath = Join-Path $root 'dist\Velo-Windows.zip'

Write-Host '=== Empacotando Velo para Clientes (Windows x64 Self-Contained) ==='

if (Test-Path $distDir) {
    Remove-Item -Path $distDir -Recurse -Force
}
if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}

dotnet publish $projPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $distDir

if ($LASTEXITCODE -ne 0) {
    throw "Falha ao publicar Velo (dotnet publish exit code $LASTEXITCODE)."
}

# Remove quaisquer arquivos de desenvolvimento/dados pessoais que nao devem ir ao cliente
$distDataDir = Join-Path $distDir 'data'
if (Test-Path $distDataDir) {
    Remove-Item -Path $distDataDir -Recurse -Force
}

$blockedPatterns = @('*.pdb', '*.enc', '*.bak', '*.ofx', '*.csv', 'appsettings.Development.json')
foreach ($pat in $blockedPatterns) {
    Get-ChildItem -Path $distDir -Filter $pat -Recurse -File -ErrorAction SilentlyContinue | Remove-Item -Force
}

New-Item -Path $distDataDir -ItemType Directory -Force | Out-Null

$readmeText = @"
============================================================
  Velo - Gestao Financeira Pessoal e Privada
============================================================

1. COMO ABRIR O VELO
   - Extraia todo o conteudo deste arquivo ZIP para uma pasta
     no seu computador (ex: Documentos\Velo).
   - De dois cliques em Velo.exe.
   - Nao e necessario instalar .NET nem qualquer outro programa.
   - Aguarde alguns segundos: seu navegador abrira automaticamente.

2. PRIMEIRO ACESSO
   - Na primeira execucao, crie sua propria senha mestre (minimo 6
     caracteres).
   - Se quiser explorar o sistema antes de lancar seus dados, clique
     no botao "Dados de Exemplo" dentro do aplicativo.

3. PRIVACIDADE E BACKUPS
   - Todos os seus dados ficam salvos localmente e criptografados
     em AES-256-GCM dentro da pasta data\vault.enc.
   - A cada alteracao, o Velo mantem automaticamente um backup
     criptografado anterior em data\vault.enc.bak.
   - Voce tambem pode exportar backups (.enc), planilhas (CSV) e
     relatorios em PDF (Imprimir / PDF) pela barra lateral.

4. VELO COACH IA (OPCIONAL)
   - Na aba Previsao & Assistente, clique em "Configurar IA" para
     conectar Google Gemini, OpenAI ou Ollama (100% local).
   - Sem configurar, o assistente continua funcionando 100% offline.
   - Sua chave de API fica criptografada dentro do data\vault.enc.

5. COMO FECHAR
   - Quando terminar de usar, feche a aba do navegador e feche a
     janela do terminal do Velo.
============================================================
"@

$readmePath = Join-Path $distDir 'LEIA-ME.txt'
[System.IO.File]::WriteAllText($readmePath, $readmeText, [System.Text.UTF8Encoding]::new($false))

Compress-Archive -Path $distDir -DestinationPath $zipPath -Force

# Verificacao final de higiene do pacote
$leakedFiles = Get-ChildItem -Path $distDir -Recurse -File | Where-Object {
    $_.Extension -in @('.enc', '.bak', '.ofx', '.csv', '.pdb')
}
if ($leakedFiles) {
    throw "Arquivos sensiveis ou de debug detectados no pacote: $($leakedFiles.FullName -join ', ')"
}

$zipInfo = Get-Item $zipPath
$sizeMb = [Math]::Round($zipInfo.Length / 1MB, 2)
Write-Host "Pacote Velo gerado com sucesso!"
Write-Host "Pasta pronta: $distDir"
Write-Host "Arquivo ZIP : $zipPath ($sizeMb MB)"
Write-Host "Arquivos em dist\Velo\data: $((Get-ChildItem -Path $distDataDir -Force).Count)"
