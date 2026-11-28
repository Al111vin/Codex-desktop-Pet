# Run in Windows PowerShell 5.1+ with your own personal OneDrive already syncing.
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [string] $ThreadId,
    [ValidateLength(1,64)]
    [string] $DisplayName = 'Codex',
    [string] $OneDriveRoot,
    [switch] $EnableRelay,
    [switch] $DisableRelay
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ChannelId([string] $InputText) {
    $text = $InputText.Trim()
    $pattern = '[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}'
    if ($text -match "^thread://($pattern)/?(?:[?#].*)?$" -or
        $text -match "^codex://(?:threads?|chats?)/($pattern)/?(?:[?#].*)?$") {
        $text = $Matches[1]
    }
    $parsed = [Guid]::Empty
    if (-not [Guid]::TryParseExact($text, 'D', [ref] $parsed) -or $parsed -eq [Guid]::Empty) {
        throw 'Supply a channel UUID, thread://UUID link, or codex://threads/UUID link.'
    }
    return $parsed.ToString('D')
}

function Get-PrivateJson([string] $Path) {
    try {
        if ((Get-Item -LiteralPath $Path).Length -gt 4096) { throw 'Size' }
        return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)))
    } catch {
        throw "The configuration file $([IO.Path]::GetFileName($Path)) could not be read."
    }
}

function Write-JsonAtomic([string] $Path, $Object, [switch] $CreateOnly) {
    $folder = [IO.Path]::GetDirectoryName($Path)
    $temporary = Join-Path $folder ('.qibai-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        $json = ConvertTo-Json -InputObject $Object -Depth 3 -Compress
        [IO.File]::WriteAllText($temporary, $json, (New-Object System.Text.UTF8Encoding($false)))
        # Publish a complete file. On a concurrent first pairing, the first key wins.
        if (-not [IO.File]::Exists($Path)) {
            try { [IO.File]::Move($temporary, $Path); return }
            catch [IO.IOException] { if (-not [IO.File]::Exists($Path)) { throw } }
        }
        if (-not $CreateOnly) { [IO.File]::Replace($temporary, $Path, [NullString]::Value) }
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
}

if ($EnableRelay -and $DisableRelay) { throw 'Choose either -EnableRelay or -DisableRelay.' }
$id = Get-ChannelId $ThreadId
$DisplayName = $DisplayName.Trim()
if (-not $DisplayName -or $DisplayName -match '[\p{Cc}]') { throw 'Use a short, single-line display name.' }

if (-not $OneDriveRoot) { $OneDriveRoot = $env:OneDriveConsumer }
if (-not $OneDriveRoot) {
    $account = Get-ItemProperty -LiteralPath 'HKCU:\Software\Microsoft\OneDrive\Accounts\Personal' -Name 'UserFolder' -ErrorAction SilentlyContinue
    if ($account) { $OneDriveRoot = $account.UserFolder }
}
if (-not $OneDriveRoot -or $OneDriveRoot -notmatch '^[a-z]:[\\/]' -or
    -not [IO.Directory]::Exists($OneDriveRoot)) {
    throw 'Provide the existing local sync folder for your personal OneDrive with -OneDriveRoot.'
}
$driveRoot = (Get-Item -LiteralPath $OneDriveRoot).FullName
$shared = Join-Path $driveRoot "Qibai\channels\$id"
$profileFolder = Join-Path $env:LOCALAPPDATA 'QibaiPet'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..')).TrimEnd('\') + '\'
foreach ($destination in @($shared, $profileFolder)) {
    $normalized = [IO.Path]::GetFullPath($destination).TrimEnd('\') + '\'
    if ($normalized.StartsWith($repository, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'The pairing and settings directories must be outside this repository.'
    }
}

[void] [IO.Directory]::CreateDirectory($shared)
$pairPath = Join-Path $shared 'fast-pair.json'
if (-not [IO.File]::Exists($pairPath)) {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try {
        $rng.GetBytes($bytes)
        Write-JsonAtomic $pairPath ([ordered]@{schema=1; key=[Convert]::ToBase64String($bytes)}) -CreateOnly
    } finally {
        $rng.Dispose()
        [Array]::Clear($bytes, 0, $bytes.Length)
    }
}
# Avoid repairing a damaged key automatically; that would unpair an existing Mac.
try {
    $pair = Get-PrivateJson $pairPath
    if ($pair.schema -ne 1 -or [Convert]::FromBase64String($pair.key).Length -ne 32) { throw 'Key' }
} catch { throw 'The existing pairing is unreadable or invalid. Check your personal OneDrive before configuring it again.' }

$approvalPath = Join-Path $shared 'relay-approved-v1.json'
$approval = [ordered]@{schema=1; provider='ntfy.sh'; enabled=[bool]$EnableRelay}
if ($EnableRelay -or $DisableRelay) { Write-JsonAtomic $approvalPath $approval }
elseif (-not [IO.File]::Exists($approvalPath)) { Write-JsonAtomic $approvalPath $approval -CreateOnly }

[void] [IO.Directory]::CreateDirectory($profileFolder)
$configPath = Join-Path $profileFolder 'channel.json'
if (-not $PSBoundParameters.ContainsKey('DisplayName') -and [IO.File]::Exists($configPath)) {
    # Preserve a user's label when toggling the relay for their existing channel.
    try {
        $previous = Get-PrivateJson $configPath
        if ($previous.threadId -eq $id -and $previous.displayName -is [string] -and
            $previous.displayName.Length -in 1..64 -and $previous.displayName -notmatch '[\p{Cc}]') {
            $DisplayName = $previous.displayName
        }
    } catch { } # A new setup can replace an incomplete local selection.
}
$config = [ordered]@{schema=1; threadId=$id; displayName=$DisplayName; oneDriveRoot=$driveRoot}
Write-JsonAtomic $configPath $config
Write-Output "Configured '$DisplayName'. Quit Qibai from its tray menu and launch it again."
if ($EnableRelay) { Write-Output 'Encrypted completion delivery via ntfy.sh is enabled for this channel.' }
if ($DisableRelay) { Write-Output 'Relay disabled on Windows. Also run --disable-relay on the paired Mac.' }
