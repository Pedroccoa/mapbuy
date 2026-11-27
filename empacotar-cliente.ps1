$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$projPath = Join-Path $root 'ControleGastos.Web\ControleGastos.Web.csproj'
$distDir = Join-Path $root 'dist\MapBuy'
$zipPath = Join-Path $root 'dist\MapBuy-Windows.zip'

Write-Host '=== Empacotando MapBuy para Clientes (Windows x64 Self-Contained) ==='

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
    throw "Falha ao publicar MapBuy (dotnet publish exit code $LASTEXITCODE)."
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
  MapBuy - Gestao Financeira Pessoal e Corporativa
============================================================

1. COMO ABRIR O MAPBUY
   - Extraia todo o conteudo deste arquivo ZIP para uma pasta
     no seu computador (ex: Documentos\MapBuy).
   - De dois cliques em MapBuy.exe.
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
   - A cada alteracao, o MapBuy mantem automaticamente um backup
     criptografado anterior em data\vault.enc.bak.
   - Voce tambem pode exportar backups (.enc), planilhas (CSV) e
     relatorios em PDF (Imprimir / PDF) pela barra lateral.

4. COMO FECHAR
   - Quando terminar de usar, feche a aba do navegador e feche a
     janela do terminal do MapBuy.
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
Write-Host "Pacote MapBuy gerado com sucesso!"
Write-Host "Pasta pronta: $distDir"
Write-Host "Arquivo ZIP : $zipPath ($sizeMb MB)"
Write-Host "Arquivos em dist\MapBuy\data: $((Get-ChildItem -Path $distDataDir -Force).Count)"
