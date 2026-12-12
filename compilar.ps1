param(
    [string]$Salida = (Join-Path $PSScriptRoot 'artifacts\portable'),
    [string]$Dotnet = 'dotnet'
)

$ErrorActionPreference = 'Stop'
$proyecto = Join-Path $PSScriptRoot 'src\Re4VitaDub.csproj'
& $Dotnet publish $proyecto -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=None -o $Salida
if ($LASTEXITCODE -ne 0) {
    throw 'La compilación del instalador portable falló.'
}
