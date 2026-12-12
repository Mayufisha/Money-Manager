[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$SupabaseUrl,
    [Parameter(Mandatory)] [string]$SupabasePublishableKey,
    [Parameter(Mandatory)] [string]$ApplicationId,
    [string]$ApplicationDisplayVersion = '1.0.0',
    [long]$ApplicationVersion = 1,
    [switch]$SupabaseProjectConfigured,
    [switch]$TwoAccountIsolationVerified,
    [switch]$MfaConfiguredAndTested,
    [switch]$MonitoringAndBackupsConfigured,
    [switch]$TrustedSigningConfigured,
    [switch]$SecurityReviewCompleted
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
& (Join-Path $PSScriptRoot 'Test-HostedRelease.ps1') `
    -SupabaseUrl $SupabaseUrl `
    -SupabasePublishableKey $SupabasePublishableKey `
    -ApplicationId $ApplicationId `
    -ApplicationDisplayVersion $ApplicationDisplayVersion `
    -ApplicationVersion $ApplicationVersion

$requiredMigrations = @(
    '202608040001_initial_schema.sql',
    '202608290001_payment_platform.sql',
    '202608300001_security_hardening.sql',
    '202608310001_mfa_enforcement.sql'
)
foreach ($migration in $requiredMigrations) {
    $path = Join-Path $root "supabase/migrations/$migration"
    if (-not (Test-Path -LiteralPath $path)) {
        throw "Required migration is missing: $migration"
    }
}

$migrationText = (Get-ChildItem -LiteralPath (Join-Path $root 'supabase/migrations') -Filter '*.sql' -File |
    Get-Content -Raw) -join "`n"
foreach ($requiredText in @('enable row level security', 'force row level security', 'owner_id', 'auth.uid()', 'aal2')) {
    if ($migrationText -notmatch [regex]::Escape($requiredText)) {
        throw "The Supabase migration set is missing the expected security control: $requiredText"
    }
}

$supabaseConfig = Get-Content -Raw -LiteralPath (Join-Path $root 'supabase/config.toml')
foreach ($requiredSetting in @(
    'enable_anonymous_sign_ins = false',
    'enable_confirmations = true',
    'password_min_length = 12',
    'secure_password_change = true')) {
    if ($supabaseConfig -notmatch [regex]::Escape($requiredSetting)) {
        throw "supabase/config.toml is missing the secure default: $requiredSetting"
    }
}

$acknowledgements = [ordered]@{
    SupabaseProjectConfigured = $SupabaseProjectConfigured
    TwoAccountIsolationVerified = $TwoAccountIsolationVerified
    MfaConfiguredAndTested = $MfaConfiguredAndTested
    MonitoringAndBackupsConfigured = $MonitoringAndBackupsConfigured
    TrustedSigningConfigured = $TrustedSigningConfigured
    SecurityReviewCompleted = $SecurityReviewCompleted
}
$missing = @($acknowledgements.GetEnumerator() |
    Where-Object { -not $_.Value } |
    ForEach-Object Key)
if ($missing.Count -gt 0) {
    throw "Production readiness is blocked. Complete and acknowledge: $($missing -join ', ')"
}

Write-Output 'Repository checks passed and all external production-readiness acknowledgements were supplied.'
