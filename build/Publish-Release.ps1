[CmdletBinding()]
param(
    [ValidateSet('', 'major', 'minor', 'patch')]
    [string]$BumpOverride = '',
    [string]$OverrideVersion = '',
    [string]$ReportFile = '',
    [string]$Remote = 'origin',
    [switch]$AllowNoCommits,
    [switch]$SkipFetch,
    [switch]$SkipPush,
    [switch]$DryRun
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path $PSScriptRoot -Parent
$projectPath = Join-Path $repoRoot 'TvFileExplorer.csproj'
$changelogPath = Join-Path $repoRoot 'CHANGELOG.md'
$planScript = Join-Path $PSScriptRoot 'New-ReleasePlan.ps1'

try
{
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
}
catch { }

function Invoke-Git
{
    param(
        [string[]]$Arguments,
        [switch]$AllowFailure
    )

    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = 'git'
    $psi.WorkingDirectory = $repoRoot
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $psi.StandardErrorEncoding = [System.Text.Encoding]::UTF8

    $allArgs = @('-c', 'core.quotepath=false') + $Arguments
    if ($PSVersionTable.PSVersion.Major -ge 6)
    {
        foreach ($arg in $allArgs)
        {
            $null = $psi.ArgumentList.Add($arg)
        }
    }
    else
    {
        $quotedArgs = foreach ($arg in $allArgs)
        {
            if ([string]::IsNullOrEmpty($arg))
            {
                '""'
            }
            elseif ($arg -match '[\s"]')
            {
                '"' + ($arg -replace '(\\*)"', '$1$1\"' -replace '(\\+)$', '$1$1') + '"'
            }
            else
            {
                $arg
            }
        }
        $psi.Arguments = $quotedArgs -join ' '
    }

    $proc = [System.Diagnostics.Process]::Start($psi)
    $stderrTask = $proc.StandardError.ReadToEndAsync()
    $stdout = $proc.StandardOutput.ReadToEnd()
    $stderr = $stderrTask.GetAwaiter().GetResult()
    $proc.WaitForExit()

    if (-not $AllowFailure -and $proc.ExitCode -ne 0)
    {
        throw "git $($Arguments -join ' ') failed (exit $($proc.ExitCode)): $stderr"
    }

    return [pscustomobject]@{
        ExitCode = $proc.ExitCode
        StdOut   = $stdout.TrimEnd()
        StdErr   = $stderr.TrimEnd()
    }
}

# 1. Verify branch and clean working tree
$branch = (Invoke-Git -Arguments @('branch', '--show-current')).StdOut.Trim()
if ([string]::IsNullOrWhiteSpace($branch))
{
    throw 'Detached HEAD detected. Checkout a branch before publishing a release.'
}

$status = (Invoke-Git -Arguments @('status', '--porcelain')).StdOut
if (-not [string]::IsNullOrWhiteSpace($status) -and -not $DryRun)
{
    throw "Working tree has uncommitted changes. Commit or stash all changes before running Publish-Release.ps1.`n$status"
}

if (-not $SkipFetch -and -not $DryRun)
{
    Write-Output "Fetching tags from $Remote..."
    $null = Invoke-Git -Arguments @('fetch', $Remote, '--tags')
}

# 2. Compute version and report
$planParams = @{ RepositoryRoot = $repoRoot }
if (-not [string]::IsNullOrWhiteSpace($BumpOverride)) { $planParams['BumpOverride'] = $BumpOverride }
if (-not [string]::IsNullOrWhiteSpace($OverrideVersion)) { $planParams['OverrideVersion'] = $OverrideVersion }

$plan = & $planScript @planParams
if ($plan.CommitCount -eq 0 -and -not $AllowNoCommits)
{
    throw "No new commits found since '$($plan.PreviousTag)'. Commit changes first or pass -AllowNoCommits."
}

$nextTag = $plan.NextTag
$nextVersion = $plan.NextVersion

# Ensure tag does not already exist locally
$existingLocalTag = (Invoke-Git -Arguments @('tag', '-l', $nextTag)).StdOut.Trim()
if ($existingLocalTag -eq $nextTag)
{
    throw "Tag '$nextTag' already exists locally. Existing release tags must not be overwritten."
}

# Ensure tag does not already exist on remote (when pushing)
if (-not $SkipPush -and -not $DryRun)
{
    $remoteTagCheck = Invoke-Git -Arguments @('ls-remote', '--tags', $Remote, "refs/tags/$nextTag") -AllowFailure
    if ($remoteTagCheck.ExitCode -eq 0 -and -not [string]::IsNullOrWhiteSpace($remoteTagCheck.StdOut))
    {
        throw "Tag '$nextTag' already exists on remote '$Remote'. Existing release tags must not be overwritten."
    }
}

# Resolve report body
$reportMarkdown = $plan.ReportMarkdown
if (-not [string]::IsNullOrWhiteSpace($ReportFile))
{
    $resolvedReport = if ([System.IO.Path]::IsPathRooted($ReportFile)) { $ReportFile } else { Join-Path $repoRoot $ReportFile }
    if (-not (Test-Path -LiteralPath $resolvedReport))
    {
        throw "ReportFile not found: $resolvedReport"
    }
    $reportMarkdown = [System.IO.File]::ReadAllText($resolvedReport, [System.Text.Encoding]::UTF8).Trim() + "`n"
}

Write-Output "Release Plan:"
Write-Output "  Branch      : $branch -> $Remote"
Write-Output "  Version     : $($plan.PreviousTag) -> $nextTag ($($plan.BumpLevel))"
Write-Output "  Commits     : $($plan.CommitCount)"
Write-Output "  Reason      : $($plan.BumpReason)"
Write-Output ""
Write-Output $reportMarkdown

if ($DryRun)
{
    Write-Output "[DryRun] No files were modified, no tag was created, and nothing was pushed."
    return
}

# 3. Sync ApplicationDisplayVersion in TvFileExplorer.csproj
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
$csprojText = [System.IO.File]::ReadAllText($projectPath, [System.Text.Encoding]::UTF8)
if ($csprojText -notmatch '<ApplicationDisplayVersion>[^<]*</ApplicationDisplayVersion>')
{
    throw "Could not find <ApplicationDisplayVersion> element in $projectPath."
}
$updatedCsproj = [regex]::Replace(
    $csprojText,
    '<ApplicationDisplayVersion>[^<]*</ApplicationDisplayVersion>',
    "<ApplicationDisplayVersion>$nextVersion</ApplicationDisplayVersion>",
    1)
[System.IO.File]::WriteAllText($projectPath, $updatedCsproj, $utf8NoBom)

# Verify via MSBuild
$verifiedVersion = (& dotnet msbuild $projectPath -getProperty:ApplicationDisplayVersion | Out-String).Trim()
if ($verifiedVersion -ne $nextVersion)
{
    throw "MSBuild reported ApplicationDisplayVersion='$verifiedVersion', expected '$nextVersion'."
}

# 4. Prepend release report to CHANGELOG.md
$entry = $reportMarkdown.Trim()
if (Test-Path -LiteralPath $changelogPath)
{
    $existingChangelog = [System.IO.File]::ReadAllText($changelogPath, [System.Text.Encoding]::UTF8).TrimStart()
    if ($existingChangelog -match '^#\s+Changelog\r?\n+')
    {
        $rest = [regex]::Replace($existingChangelog, '^#\s+Changelog\r?\n+', '', 1).TrimStart()
        $newChangelog = "# Changelog`n`n$entry`n`n$rest".TrimEnd() + "`n"
    }
    else
    {
        $newChangelog = "# Changelog`n`n$entry`n`n$existingChangelog".TrimEnd() + "`n"
    }
}
else
{
    $newChangelog = "# Changelog`n`n$entry`n"
}
[System.IO.File]::WriteAllText($changelogPath, $newChangelog, $utf8NoBom)

# 5. Commit version bump + changelog and create annotated tag
$null = Invoke-Git -Arguments @('add', 'TvFileExplorer.csproj', 'CHANGELOG.md')
$null = Invoke-Git -Arguments @('commit', '-m', "chore(release): publish $nextTag")

$tempReportPath = Join-Path ([System.IO.Path]::GetTempPath()) "tvfileexplorer-release-$nextTag.md"
try
{
    [System.IO.File]::WriteAllText($tempReportPath, $reportMarkdown, $utf8NoBom)
    # 使用 --cleanup=verbatim 保留 Markdown 的 # / ## / ### 标题，防止 Git 将其当作注释删除
    $null = Invoke-Git -Arguments @('tag', '-a', '--cleanup=verbatim', $nextTag, '-F', $tempReportPath)
}
finally
{
    Remove-Item -LiteralPath $tempReportPath -Force -ErrorAction SilentlyContinue
}

$headSha = (Invoke-Git -Arguments @('rev-parse', '--short', 'HEAD')).StdOut.Trim()
Write-Output "Created commit $headSha and annotated tag $nextTag."

# 6. Push branch and tag to trigger GitHub Actions release workflow
if (-not $SkipPush)
{
    Write-Output "Pushing branch '$branch' to '$Remote'..."
    $null = Invoke-Git -Arguments @('push', $Remote, 'HEAD')

    Write-Output "Pushing tag '$nextTag' to '$Remote'..."
    $null = Invoke-Git -Arguments @('push', $Remote, $nextTag)

    Write-Output "Done! Pushed $branch ($headSha) and tag $nextTag. GitHub Actions Android Release workflow has been triggered."
}
else
{
    Write-Output "[SkipPush] Local commit and tag $nextTag are ready. Run: git push $Remote HEAD; git push $Remote $nextTag"
}
