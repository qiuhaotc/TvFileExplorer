[CmdletBinding()]
param(
    [string]$RepositoryRoot = '',
    [string]$BaseTag = '',
    [string[]]$Commits = $null,
    [ValidateSet('', 'major', 'minor', 'patch')]
    [string]$BumpOverride = '',
    [string]$OverrideVersion = '',
    [string]$OutputReportPath = '',
    [switch]$AsJson
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($RepositoryRoot))
{
    $RepositoryRoot = Split-Path $PSScriptRoot -Parent
}

try
{
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
}
catch
{
    # 某些非交互宿主下忽略控制台编码设置异常
}

function Parse-SemVerTag
{
    param([string]$Tag)

    if ([string]::IsNullOrWhiteSpace($Tag))
    {
        return $null
    }

    $trimmed = $Tag.Trim()
    $match = [regex]::Match($trimmed, '^v(?<Major>\d+)\.(?<Minor>\d+)(?:\.(?<Patch>\d+))?$')
    if (-not $match.Success)
    {
        return $null
    }

    $patch = if ($match.Groups['Patch'].Success) { [int]$match.Groups['Patch'].Value } else { 0 }
    return [pscustomobject]@{
        Tag     = $trimmed
        Major   = [int]$match.Groups['Major'].Value
        Minor   = [int]$match.Groups['Minor'].Value
        Patch   = $patch
        Version = [version]::new([int]$match.Groups['Major'].Value, [int]$match.Groups['Minor'].Value, $patch)
    }
}

function Invoke-GitUtf8
{
    param([string[]]$Arguments)

    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = 'git'
    $psi.WorkingDirectory = $RepositoryRoot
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

    if ($proc.ExitCode -ne 0)
    {
        throw "git $($Arguments -join ' ') failed (exit $($proc.ExitCode)): $stderr"
    }

    return $stdout
}

function Get-HighestSemVerTag
{
    $raw = Invoke-GitUtf8 -Arguments @('tag', '-l')
    $tags = @($raw -split "`r?`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

    $best = $null
    foreach ($tag in $tags)
    {
        $parsed = Parse-SemVerTag -Tag $tag
        if ($null -eq $parsed) { continue }

        if ($null -eq $best -or $parsed.Version -gt $best.Version)
        {
            $best = $parsed
        }
    }

    return $best
}

function Get-CommitEntriesFromGit
{
    param([string]$SinceTag)

    $range = if ([string]::IsNullOrWhiteSpace($SinceTag)) { 'HEAD' } else { "$SinceTag..HEAD" }
    $recordSep = [char]30
    $fieldSep = [char]31
    $format = "%h$fieldSep%s$fieldSep%b$recordSep"

    $raw = Invoke-GitUtf8 -Arguments @('log', $range, '--no-merges', "--pretty=format:$format")
    if ([string]::IsNullOrWhiteSpace($raw))
    {
        return @()
    }

    $entries = [System.Collections.Generic.List[object]]::new()
    foreach ($record in ($raw -split [regex]::Escape([string]$recordSep)))
    {
        if ([string]::IsNullOrWhiteSpace($record)) { continue }
        $parts = $record -split [regex]::Escape([string]$fieldSep), 3
        $hash = if ($parts.Length -ge 1) { $parts[0].Trim() } else { '' }
        $subject = if ($parts.Length -ge 2) { $parts[1].Trim() } else { '' }
        $body = if ($parts.Length -ge 3) { $parts[2].Trim() } else { '' }

        if ([string]::IsNullOrWhiteSpace($subject)) { continue }
        # 仅跳过脚本自动生成的发版提交，不误伤普通的 chore(release) 流水线改动提交
        if ($subject -match '^chore\(release\):\s*(publish|prepare)\s+v\d+\.\d+\.\d+\b') { continue }

        $entries.Add([pscustomobject]@{
            Hash    = $hash
            Subject = $subject
            Body    = $body
        })
    }

    return @($entries)
}

function Classify-Commit
{
    param([object]$Entry)

    $subject = "$($Entry.Subject)".Trim()
    $body = "$($Entry.Body)".Trim()
    $full = "$subject`n$body"

    # 1. 优先识别显式 BREAKING CHANGE 或 Conventional Commits 前缀，防止正文中包含中文关键词导致误判
    if ($full -match '(?i)BREAKING[\s-]CHANGE\s*:' -or
        $subject -match '^[a-zA-Z]+(\([^)]+\))?!:' -or
        $subject -match '(?i)^major(\([^)]+\))?:')
    {
        return 'major'
    }

    if ($subject -match '(?i)^(?<Type>[a-zA-Z]+)(\([^)]+\))?:')
    {
        switch ($Matches['Type'].ToLowerInvariant())
        {
            'feat'    { return 'minor' }
            'fix'     { return 'fix' }
            'bugfix'  { return 'fix' }
            'hotfix'  { return 'fix' }
            default   { return 'other' }
        }
    }

    # 2. 无标准前缀时，回退至中文关键词启发式分类
    if ($subject -match '(大更新|重大更新|不兼容变更|架构重构)')
    {
        return 'major'
    }

    if ($subject -match '(新增|添加|支持|实现|功能|引入)')
    {
        return 'minor'
    }

    if ($subject -match '(修复|解决|修正|bug|崩溃|闪退)')
    {
        return 'fix'
    }

    return 'other'
}

# 1. 解析基准版本
$baseParsed = $null
if (-not [string]::IsNullOrWhiteSpace($BaseTag))
{
    $baseParsed = Parse-SemVerTag -Tag $BaseTag
    if ($null -eq $baseParsed)
    {
        throw "Invalid BaseTag '$BaseTag'. Expected format like v1.0.0 or v0.1."
    }
}
elseif ($null -eq $Commits)
{
    $baseParsed = Get-HighestSemVerTag
}

# 2. 收集提交列表
$commitEntries = @()
if ($null -ne $Commits)
{
    $list = [System.Collections.Generic.List[object]]::new()
    $index = 1
    foreach ($msg in $Commits)
    {
        if ([string]::IsNullOrWhiteSpace($msg)) { continue }
        $lines = $msg -split "`r?`n", 2
        $list.Add([pscustomobject]@{
            Hash    = ("local{0:D2}" -f $index)
            Subject = $lines[0].Trim()
            Body    = if ($lines.Length -gt 1) { $lines[1].Trim() } else { '' }
        })
        $index++
    }
    $commitEntries = @($list)
}
else
{
    $sinceTag = if ($null -ne $baseParsed) { $baseParsed.Tag } else { '' }
    $commitEntries = @(Get-CommitEntriesFromGit -SinceTag $sinceTag)
}

# 3. 分类提交并判定版本递增级别
$breakingList = [System.Collections.Generic.List[object]]::new()
$featList = [System.Collections.Generic.List[object]]::new()
$fixList = [System.Collections.Generic.List[object]]::new()
$otherList = [System.Collections.Generic.List[object]]::new()

foreach ($entry in $commitEntries)
{
    switch (Classify-Commit -Entry $entry)
    {
        'major' { $breakingList.Add($entry) }
        'minor' { $featList.Add($entry) }
        'fix'   { $fixList.Add($entry) }
        default { $otherList.Add($entry) }
    }
}

$bumpLevel = if (-not [string]::IsNullOrWhiteSpace($BumpOverride))
{
    $BumpOverride
}
elseif ($breakingList.Count -gt 0)
{
    'major'
}
elseif ($featList.Count -gt 0)
{
    'minor'
}
else
{
    'patch'
}

# 4. 计算新版本号 (vMAJOR.MINOR.PATCH)
if (-not [string]::IsNullOrWhiteSpace($OverrideVersion))
{
    $overrideParsed = Parse-SemVerTag -Tag $OverrideVersion
    if ($null -eq $overrideParsed -or $OverrideVersion.Trim() -notmatch '^v\d+\.\d+\.\d+$')
    {
        throw "OverrideVersion '$OverrideVersion' must match vMAJOR.MINOR.PATCH (e.g. v1.0.0)."
    }
    $nextMajor = $overrideParsed.Major
    $nextMinor = $overrideParsed.Minor
    $nextPatch = $overrideParsed.Patch
}
else
{
    $curMajor = if ($null -ne $baseParsed) { $baseParsed.Major } else { 0 }
    $curMinor = if ($null -ne $baseParsed) { $baseParsed.Minor } else { 0 }
    $curPatch = if ($null -ne $baseParsed) { $baseParsed.Patch } else { 0 }

    switch ($bumpLevel)
    {
        'major'
        {
            $nextMajor = $curMajor + 1
            $nextMinor = 0
            $nextPatch = 0
        }
        'minor'
        {
            $nextMajor = $curMajor
            $nextMinor = $curMinor + 1
            $nextPatch = 0
        }
        default
        {
            $nextMajor = $curMajor
            $nextMinor = $curMinor
            $nextPatch = $curPatch + 1
        }
    }
}

$nextVersion = "$nextMajor.$nextMinor.$nextPatch"
$nextTag = "v$nextVersion"
$previousTagText = if ($null -ne $baseParsed) { $baseParsed.Tag } else { '(initial)' }
$releaseDate = (Get-Date).ToString('yyyy-MM-dd')

$bumpReason = switch ($bumpLevel)
{
    'major' { '包含重大/不兼容更新，递增主版本号' }
    'minor' { '包含新功能更新，递增次版本号' }
    default { '仅包含问题修复或日常优化，递增修订号' }
}

# 5. 生成发布报告 Markdown
$md = [System.Collections.Generic.List[string]]::new()
$md.Add("## $nextTag ($releaseDate)")
$md.Add('')
$md.Add("- 变更范围: ``$previousTagText`` -> ``$nextTag`` (共 $($commitEntries.Count) 条提交)")
$md.Add("- 版本策略: $bumpLevel ($bumpReason)")

function Append-Section
{
    param(
        [string]$Title,
        [System.Collections.Generic.List[object]]$Items
    )

    if ($Items.Count -eq 0) { return }
    $md.Add('')
    $md.Add("### $Title")
    $md.Add('')
    foreach ($item in $Items)
    {
        $suffix = if ([string]::IsNullOrWhiteSpace($item.Hash)) { '' } else { " (``$($item.Hash)``)" }
        $md.Add("- $($item.Subject)$suffix")
    }
}

Append-Section -Title '重大变更 (Breaking Changes)' -Items $breakingList
Append-Section -Title '新增功能 (Features)' -Items $featList
Append-Section -Title '问题修复 (Fixes)' -Items $fixList
Append-Section -Title '优化与维护 (Other Changes)' -Items $otherList

if ($commitEntries.Count -eq 0)
{
    $md.Add('')
    $md.Add('- 维护性版本发布（无新增代码提交）。')
}

$reportMarkdown = ($md -join "`n").TrimEnd() + "`n"

if (-not [string]::IsNullOrWhiteSpace($OutputReportPath))
{
    $parentDir = Split-Path -Path $OutputReportPath -Parent
    if (-not [string]::IsNullOrWhiteSpace($parentDir) -and -not (Test-Path -LiteralPath $parentDir))
    {
        New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
    }
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($OutputReportPath, $reportMarkdown, $utf8NoBom)
}

$result = [pscustomobject]@{
    PreviousTag    = if ($null -ne $baseParsed) { $baseParsed.Tag } else { '' }
    NextTag        = $nextTag
    NextVersion    = $nextVersion
    BumpLevel      = $bumpLevel
    BumpReason     = $bumpReason
    CommitCount    = $commitEntries.Count
    BreakingCount  = $breakingList.Count
    FeatureCount   = $featList.Count
    FixCount       = $fixList.Count
    OtherCount     = $otherList.Count
    ReportMarkdown = $reportMarkdown
}

if ($AsJson)
{
    $result | ConvertTo-Json -Depth 5
}
else
{
    $result
}
