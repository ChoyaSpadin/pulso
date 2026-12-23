# Baixa das fontes oficiais o que nao vai dentro do repositorio: as bibliotecas (nuget.org)
# e o instalador do driver PawnIO (GitHub do autor). Cada arquivo e conferido pela soma SHA-256.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$raiz = $PSScriptRoot
$tmp = Join-Path ([IO.Path]::GetTempPath()) "pulso-$(Get-Random)"
New-Item -ItemType Directory -Force $tmp, "$raiz\lib", "$raiz\driver" | Out-Null

function Save-Checked($url, $destino, $soma) {
    Invoke-WebRequest $url -OutFile $destino -UseBasicParsing
    if ((Get-FileHash $destino -Algorithm SHA256).Hash -ne $soma) { Remove-Item $destino; throw "Arquivo diferente do esperado: $url" }
}

$pacotes = @(
    @('blacksharp.core', '1.0.7', 'lib/net472', '4F713FE18EE7C85A7C49F28309ADAA815714333326AA81FD4D4A81619ECAA0AB'),
    @('diskinfotoolkit', '1.1.2', 'lib/net472', 'A997F0B3701E20B2AB9296E07EE4F74F877E75015277FB6BD314ADE1E2C4DB13'),
    @('hidsharp', '2.6.4', 'lib/netstandard2.0', 'CF55D4B4D7B42DC1D8496B7B592BA00D1ECD48A70BC07BD8DABD3E9976D108E7'),
    @('librehardwaremonitorlib', '0.9.6', 'runtimes/win-x64/lib/net472', '60DB5E0D9135F4658B385CAE139D3B9EAEAC0A8E867D322D20B5DBE4C4039197'),
    @('ramspdtoolkit-ndd', '1.4.2', 'lib/net472', '57C893824A68C71538055F242586616D4205A671C300897C21B2A6F88270CE64'),
    @('system.buffers', '4.6.1', 'lib/net462', 'B00451E91D016FBEC091AD1E361F3A7015E1D91D4047F7E48A74455B2A673D79'),
    @('system.codedom', '10.0.2', 'lib/net462', '30028B346C7B99CCDC484EA7EDBDC7BD038B3C2F007E4E4CBFA3D45768651C2D'),
    @('system.management', '10.0.2', 'lib/netstandard2.0', 'BB40E7E33254BD2A5FB66B6F476E1E9EA28F0F1C403172696AFDBFB1F8B06221'),
    @('system.memory', '4.6.3', 'lib/net462', '26078AEB758C9AE985E8BF851F973026061DA6A5EB4837204D0C2D2204C72955'),
    @('system.numerics.vectors', '4.6.1', 'lib/net462', '2BC500A86DCB02F2032D6D877F9E2D6E9E4A79080E57239B4198679D4031F2C7'),
    @('system.runtime.compilerservices.unsafe', '6.1.2', 'lib/net462', '5F6A7F53AF3465F92BEB6DA873EBE0E496206C313313B98BADEE4355A6B25937'),
    @('system.security.accesscontrol', '6.0.0', 'lib/net461', 'A8EC961016CDAF7123C92F9EB451BCFF331BB8F8C0F8EF9D8BBD7B24FF42C728'),
    @('system.security.principal.windows', '5.0.0', 'lib/net461', '081390C25F6F78592B28ADA853C24514488A221FE9F9A24EFAAF5373643FF3D6'),
    @('system.threading.accesscontrol', '10.0.3', 'lib/net462', '9F4F28238E13C6CC47B789A4A1D5647997747594DFCFD45C1526F9B671CDE073')
)
foreach ($p in $pacotes) {
    $id, $versao, $pasta, $soma = $p
    $zip = "$tmp\$id.zip"
    Save-Checked "https://api.nuget.org/v3-flatcontainer/$id/$versao/$id.$versao.nupkg" $zip $soma
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    foreach ($e in $z.Entries | Where-Object { $_.FullName -like "$pasta/*.dll" }) {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($e, "$raiz\lib\$($e.Name)", $true)
    }
    $z.Dispose()
    "ok $id $versao"
}
Save-Checked 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe' "$raiz\driver\PawnIO_setup.exe" '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032'
"ok PawnIO 2.2.0"
Remove-Item $tmp -Recurse -Force
"Pronto. Agora rode compilar.ps1"
