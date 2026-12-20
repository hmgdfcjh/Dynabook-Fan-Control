# Build the portable x64 desktop executable on Windows. No package restore.
[CmdletBinding()]
param(
    [switch] $Test,
    [switch] $Sdk
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$prefix = @()
if ($Sdk) {
    # Optional Roslyn frontend. The target remains the installed .NET Framework.
    if ($env:DOTNET_ROOT -and (Test-Path -LiteralPath (Join-Path $env:DOTNET_ROOT 'dotnet.exe'))) {
        $compiler = Join-Path $env:DOTNET_ROOT 'dotnet.exe'
    } else {
        $compiler = (Get-Command 'dotnet.exe' -CommandType Application -ErrorAction Stop).Source
    }
    $sdks = @(& $compiler --list-sdks)
    if ($LASTEXITCODE -ne 0) { throw 'Cannot enumerate installed .NET SDKs.' }
    foreach ($line in $sdks) {
        if ($line -match '^(\S+)\s+\[(.+)\]$') {
            $path = Join-Path $Matches[2] ($Matches[1] + '\Roslyn\bincore\csc.dll')
            if (Test-Path -LiteralPath $path -PathType Leaf) { $prefix = @($path) }
        }
    }
    if ($prefix.Count -eq 0) { throw 'No Roslyn compiler found. Omit -Sdk to use Framework csc.' }
}
if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows x64 .NET Framework compiler is unavailable.'
}

$references = @(
    'mscorlib', 'System', 'System.Core', 'System.Configuration', 'System.Drawing',
    'System.Management', 'System.Security', 'System.Windows.Forms', 'System.Xaml',
    'System.Xml', 'System.Xml.Linq', 'System.Runtime.Serialization', 'System.Web.Extensions',
    'WPF\WindowsBase', 'WPF\PresentationCore', 'WPF\PresentationFramework'
)
$options = @(
    '/nologo', '/noconfig', '/nostdlib+', '/langversion:5', '/codepage:65001',
    '/platform:x64', '/optimize+', '/warn:4', '/resource:src\Main.xaml,Main.xaml', '/win32icon:src\fan.ico'
)
foreach ($assembly in $references) {
    $path = Join-Path $framework ($assembly + '.dll')
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing assembly $path" }
    $options += "/reference:$path"
}

function Invoke-FanCompiler {
    param([string] $Target, [string] $Entry, [string] $Output, [string[]] $Files)
    & $compiler @prefix @options "/target:$Target" "/main:$Entry" "/out:$Output" @Files
    if ($LASTEXITCODE -ne 0) { throw "Compilation of $Output failed (exit $LASTEXITCODE)." }
    Write-Host "Built $Output"
}

Push-Location -LiteralPath $PSScriptRoot
try {
    [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'bin'))
    $app = @(Get-ChildItem -LiteralPath 'src' -File -Filter '*.cs' | Sort-Object Name |
        ForEach-Object { Join-Path 'src' $_.Name })
    Invoke-FanCompiler -Target winexe -Entry DynabookFan.Program -Output 'bin\DynabookFan.exe' -Files $app
    if ($Test) {
        $checks = @(Get-ChildItem -LiteralPath 'tests' -File -Filter '*.cs' | Sort-Object Name |
            ForEach-Object { Join-Path 'tests' $_.Name })
        Invoke-FanCompiler -Target exe -Entry DynabookFan.Tests -Output 'bin\DynabookFan.Tests.exe' -Files ($app + $checks)
        & '.\bin\DynabookFan.Tests.exe'
        if ($LASTEXITCODE -ne 0) { throw "Hardware-free tests failed (exit $LASTEXITCODE)." }
    }
} finally {
    Pop-Location
}
