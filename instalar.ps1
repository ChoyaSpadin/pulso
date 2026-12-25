# Instala o Pulso em Arquivos de Programas, o driver de sensores (PawnIO) e cria o atalho.
# Rode como administrador, depois de baixar.ps1 e compilar.ps1.
#
# -SemPedirPermissao  cria a tarefa "Pulso", que abre o programa como administrador sem a janela
#                     do Windows. Atencao: um programa malicioso na sua conta pode aproveitar essa
#                     tarefa para virar administrador. Sem a opcao, o Windows pergunta a cada abertura.
#
# Desfazer: Unregister-ScheduledTask Pulso (se criou), desinstalar "PawnIO" em Aplicativos,
# apagar C:\Program Files\Pulso e o atalho. Se ligou "Iniciar com o Windows": desligue no app antes.
param([switch]$SemPedirPermissao)
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
New-Item -ItemType Directory -Force "$raiz\teste" | Out-Null
$log = "$raiz\teste\instalacao.txt"
"inicio $(Get-Date -Format s)" | Set-Content $log -Encoding UTF8
try {
    if (-not (Test-Path "$raiz\app\Pulso.exe")) { throw "Rode compilar.ps1 antes." }
    if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO') { "driver: ja instalado" | Add-Content $log }
    else {
        $setup = "$raiz\driver\PawnIO_setup.exe"
        if (-not (Test-Path $setup)) { throw "Rode baixar.ps1 antes." }
        $hash = (Get-FileHash $setup -Algorithm SHA256).Hash
        if ($hash -ne '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032') { throw "Instalador do driver diferente do conferido: $hash" }
        $p = Start-Process $setup -ArgumentList '-install', '-silent' -Wait -PassThru
        "driver: codigo $($p.ExitCode)" | Add-Content $log
    }

    $destino = "$env:ProgramFiles\Pulso"
    # fecha o que estiver aberto e espera sair de verdade, senao os arquivos ficam presos
    $abertos = @(Get-Process Pulso -ErrorAction SilentlyContinue)
    if ($abertos) { $abertos | Stop-Process -Force; $abertos | Wait-Process -Timeout 20 }
    New-Item -ItemType Directory -Force $destino | Out-Null
    Copy-Item "$raiz\app\*" $destino -Force
    "copiado para $destino" | Add-Content $log

    if ($SemPedirPermissao -or (Get-ScheduledTask -TaskName 'Pulso' -ErrorAction SilentlyContinue)) {
        # tarefa sem gatilho: so roda quando o atalho pede, ja como administrador
        $acao = New-ScheduledTaskAction -Execute "$destino\Pulso.exe" -Argument '--elevado' -WorkingDirectory $destino
        $quem = New-ScheduledTaskPrincipal -UserId ([Security.Principal.WindowsIdentity]::GetCurrent().Name) -LogonType Interactive -RunLevel Highest
        $opcoes = New-ScheduledTaskSettingsSet -MultipleInstances Parallel -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -Priority 5
        Register-ScheduledTask -TaskName 'Pulso' -Action $acao -Principal $quem -Settings $opcoes -Force | Out-Null
        "tarefa criada" | Add-Content $log
    }

    $atalho = (New-Object -ComObject WScript.Shell).CreateShortcut("$([Environment]::GetFolderPath('Desktop'))\Pulso.lnk")
    $atalho.TargetPath = "$destino\Pulso.exe"
    $atalho.Arguments = '--completo'
    $atalho.WorkingDirectory = $destino
    $atalho.Description = 'Saude do computador'
    $atalho.Save()
    "fim ok" | Add-Content $log
    "Pulso instalado."
}
catch { "ERRO: $_" | Add-Content $log; Write-Error $_ }
