[CmdletBinding()]
param(
    [string]$OutputDir,
    [switch]$SelfTest
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $OutputDir) { $OutputDir = Join-Path $repo 'build' }
$output = [IO.Directory]::CreateDirectory($OutputDir).FullName
$exe = Join-Path $output 'Qibai.exe'

$compiler = @('Framework64', 'Framework') | ForEach-Object {
    Join-Path $env:WINDIR "Microsoft.NET\$_\v4.0.30319\csc.exe"
} | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $compiler) { throw 'Install .NET Framework 4.8 and run this script on Windows.' }

$options = @(
    '/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/debug-', '/utf8output', '/codepage:65001',
    ('/out:"{0}"' -f $exe),
    ('/win32icon:"{0}"' -f (Join-Path $repo 'pack\qibai.ico')),
    ('/win32manifest:"{0}"' -f (Join-Path $repo 'pack\app.manifest'))
)
foreach ($assembly in 'System', 'System.Core', 'System.Drawing', 'System.Windows.Forms', 'System.Web.Extensions', 'Accessibility') {
    $options += "/reference:$assembly.dll"
}
# Embed only the named runtime artwork, even when a local checkout contains other files.
foreach ($name in (Get-Content -LiteralPath (Join-Path $repo 'pack\resources.txt'))) {
    if ($name -cnotmatch '^[a-z0-9-]+\.(png|bin|json)$') { throw "Invalid resource name: $name" }
    $resource = Join-Path (Join-Path $repo 'assets') $name
    if (-not (Test-Path -LiteralPath $resource -PathType Leaf)) { throw "Missing artwork: $name" }
    $options += '/resource:"{0}",Qibai.Art.{1}' -f $resource, $name
}
$sources = @(Get-ChildItem -LiteralPath (Join-Path $repo 'runtime') -File -Filter '*.cs' | Sort-Object Name)
if (-not $sources.Count) { throw 'No runtime C# sources found.' }
foreach ($source in $sources) { $options += '"{0}"' -f $source.FullName }

$responseFile = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllLines($responseFile, [string[]]$options, [Text.UTF8Encoding]::new($true))
    & $compiler "@$responseFile"
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed (exit $LASTEXITCODE)." }
} finally {
    Remove-Item -LiteralPath $responseFile
}

if ($SelfTest) {
    $report = Join-Path $output 'self-test.json'
    $process = Start-Process -FilePath $exe -ArgumentList @('--self-test', ('"{0}"' -f $report)) -PassThru -Wait -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "The embedded artwork self-test failed. See $report" }
    $result = Get-Content -LiteralPath $report -Encoding UTF8 -Raw | ConvertFrom-Json
    if (-not $result.ok) { throw "Invalid self-test result. See $report" }
    Write-Output "Self-test passed ($($result.artwork) illustrations)."
}
Write-Output "Built $exe"
