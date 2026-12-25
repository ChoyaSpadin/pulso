# Gera Pulso.exe com o compilador C# que ja vem no Windows (nada para instalar).
$ErrorActionPreference = 'Stop'
$raiz = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$ico = "$raiz\src\pulso.ico"

if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap 64, 64
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(20, 35, 56))), 2, 2, 60, 60)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(110, 215, 190)), 5
    $pen.LineJoin = 'Round'
    $pontos = [System.Drawing.Point[]]@((New-Object System.Drawing.Point 8, 34), (New-Object System.Drawing.Point 20, 34), (New-Object System.Drawing.Point 27, 16), (New-Object System.Drawing.Point 37, 50), (New-Object System.Drawing.Point 44, 34), (New-Object System.Drawing.Point 56, 34))
    $g.DrawLines($pen, $pontos)
    $g.Dispose()
    $png = New-Object System.IO.MemoryStream
    $bmp.Save($png, [System.Drawing.Imaging.ImageFormat]::Png)
    $dados = $png.ToArray()
    $saida = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $saida
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]1)
    $w.Write([byte]64); $w.Write([byte]64); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$dados.Length); $w.Write([uint32]22)
    $w.Write($dados)
    [System.IO.File]::WriteAllBytes($ico, $saida.ToArray())
}

$refs = @("$fw\WPF\PresentationCore.dll", "$fw\WPF\PresentationFramework.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll", "$fw\System.Core.dll", "$fw\System.Management.dll", "$fw\System.Windows.Forms.dll", "$fw\System.Drawing.dll", "$fw\Microsoft.CSharp.dll") | ForEach-Object { "/reference:$_" }
$app = "$raiz\app"
New-Item -ItemType Directory -Force $app | Out-Null
Copy-Item "$raiz\lib\*.dll" $app -Force
$refs += "/reference:$raiz\lib\LibreHardwareMonitorLib.dll"

# versoes das bibliotecas que vieram juntas
$redir = Get-ChildItem "$raiz\lib\*.dll" | ForEach-Object {
    $n = [Reflection.AssemblyName]::GetAssemblyName($_.FullName)
    $t = ($n.GetPublicKeyToken() | ForEach-Object { $_.ToString("x2") }) -join ''
    if ($t) { "      <dependentAssembly><assemblyIdentity name=`"$($n.Name)`" publicKeyToken=`"$t`" culture=`"neutral`"/><bindingRedirect oldVersion=`"0.0.0.0-$($n.Version)`" newVersion=`"$($n.Version)`"/></dependentAssembly>" }
}
@"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <startup><supportedRuntime version="v4.0" sku=".NETFramework,Version=v4.7.2"/></startup>
  <runtime>
    <assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">
$($redir -join "`r`n")
    </assemblyBinding>
  </runtime>
</configuration>
"@ | Set-Content "$app\Pulso.exe.config" -Encoding UTF8

$fontes = Get-ChildItem "$raiz\src\*.cs" | ForEach-Object { $_.FullName }
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 "/out:$app\Pulso.exe" "/win32icon:$ico" "/win32manifest:$raiz\src\app.manifest" "/resource:$ico,pulso.ico" $refs $fontes
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar." }
"Pronto: $app\Pulso.exe"
