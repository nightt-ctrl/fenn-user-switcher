[CmdletBinding()]
param([switch]$Test)

$ErrorActionPreference = 'Stop'
$compiler = Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
}
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework 4.x C# compiler is required.'
}

$bin = Join-Path $PSScriptRoot 'bin'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' |
    Sort-Object Name | ForEach-Object FullName)
$references = @('/reference:System.Web.Extensions.dll', '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll')
$flags = @('/nologo', '/warn:4', '/warnaserror+', '/optimize+', '/codepage:65001', '/platform:anycpu')

$exe = Join-Path $bin 'UserSwitcher.exe'
& $compiler @flags @references /target:winexe "/out:$exe" @sources
if ($LASTEXITCODE -ne 0) { throw 'Plugin compilation failed.' }

if ($Test) {
    $testBinary = Join-Path ([IO.Path]::GetTempPath()) ('UserSwitcher.Tests.' + [Guid]::NewGuid() + '.exe')
    try {
        $testSource = Join-Path $PSScriptRoot 'tests/Tests.cs'
        & $compiler @flags @references /target:exe /main:FennUserSwitcher.Tests "/out:$testBinary" @sources $testSource
        if ($LASTEXITCODE -ne 0) { throw 'Test compilation failed.' }
        & $testBinary
        if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
    }
    finally {
        if (Test-Path -LiteralPath $testBinary) { Remove-Item -LiteralPath $testBinary }
    }
}
