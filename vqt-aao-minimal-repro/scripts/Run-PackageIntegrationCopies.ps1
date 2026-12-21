param(
    [Parameter(Mandatory = $true)]
    [string] $UnityEditor,
    [Parameter(Mandatory = $true)]
    [string] $CopiesRoot
)

$ErrorActionPreference = 'Stop'
$unityPath = (Resolve-Path -LiteralPath $UnityEditor).Path
$root = (Resolve-Path -LiteralPath $CopiesRoot).Path
$summaries = @()
$runFailures = @()

foreach ($copyName in @('baseline', 'candidate')) {
    $project = Join-Path $root $copyName
    foreach ($target in @(@('PC', 'StandaloneWindows64'), @('Android', 'Android'))) {
        $label = $target[0]
        $buildTarget = $target[1]
        $log = Join-Path $project "Results/package-integration-$label.log"
        New-Item -ItemType Directory -Force -Path (Join-Path $project 'Results') | Out-Null
        & $unityPath -batchmode -nographics -projectPath $project -buildTarget $buildTarget -executeMethod PackageIntegrationProbe.Run -logFile $log
        $exitCode = $LASTEXITCODE
        $resultPath = Join-Path $project "Results/package-integration-results-$label.json"
        if (-not (Test-Path -LiteralPath $resultPath)) {
            $runFailures += "Unity did not write $resultPath (exit $exitCode). See $log"
            continue
        }
        $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
        $expectedVersions = if ($copyName -eq 'baseline') {
            @{ aao = '1.9.25'; ndmf = '1.15.1' }
        } else {
            @{ aao = '1.9.26'; ndmf = '1.15.4' }
        }
        if ($result.unityVersion -ne '2022.3.22f1' -or $result.sdkBaseVersion -ne '3.10.7' -or
            $result.sdkAvatarsVersion -ne '3.10.7' -or $result.aaoVersion -ne $expectedVersions.aao -or
            $result.ndmfVersion -ne $expectedVersions.ndmf -or $result.vqtVersion -ne '3.0.6') {
            $runFailures += "Version mismatch in ${resultPath}: Unity=$($result.unityVersion), SDK Base/Avatars=$($result.sdkBaseVersion)/$($result.sdkAvatarsVersion), AAO=$($result.aaoVersion), NDMF=$($result.ndmfVersion), VQT=$($result.vqtVersion)"
            continue
        }
        $summaries += [pscustomobject]@{
            copy = $copyName
            target = $label
            aao = $result.aaoVersion
            ndmf = $result.ndmfVersion
            vqt = $result.vqtVersion
            unity = $result.unityVersion
            sdkBase = $result.sdkBaseVersion
            sdkAvatars = $result.sdkAvatarsVersion
            cases = $result.caseCount
            observed = $result.observedCount
            inconclusive = $result.inconclusiveCount
            errors = $result.errorCount
            sdkBuildStatus = $result.sdkBuildStatus
            unityExitCode = $exitCode
            resultFile = $resultPath
            logFile = $log
        }
        if ($exitCode -ne 0 -or $result.caseCount -ne 3 -or $result.observedCount -ne 3 -or
            $result.errorCount -ne 0 -or $result.inconclusiveCount -ne 0) {
            $runFailures += "Package integration probe failed or case count differs from 3 for $copyName/$label. Review $resultPath and $log"
        }
    }
}

$summaries | Format-Table -AutoSize
if ($runFailures.Count -gt 0) {
    $runFailures | ForEach-Object { Write-Error $_ -ErrorAction Continue }
    throw 'One or more Unity package runs failed; red/green comparison was not evaluated.'
}
foreach ($targetName in @('PC', 'Android')) {
    $baseline = Get-Content -LiteralPath (Join-Path $root "baseline/Results/package-integration-results-$targetName.json") -Raw | ConvertFrom-Json
    $candidate = Get-Content -LiteralPath (Join-Path $root "candidate/Results/package-integration-results-$targetName.json") -Raw | ConvertFrom-Json
    $baselineLoss = @($baseline.cases | Where-Object { -not $_.replacementSurvivedAao }).Count
    $candidatePreserved = @($candidate.cases | Where-Object { $_.replacementSurvivedAao }).Count
    $candidateControls = @($candidate.cases | Where-Object { $_.floatWriteSurvivedAao -and $_.transformWriteSurvivedAao }).Count
    if ($baselineLoss -ne 3 -or $candidatePreserved -ne 3 -or $candidateControls -ne 3) {
        throw "$targetName red/green criteria failed: baseline replacement losses=$baselineLoss/3; candidate replacement preserved=$candidatePreserved/3; candidate float+transform preserved=$candidateControls/3"
    }
    Write-Host "${targetName}: baseline lost Replacement in $baselineLoss/3; candidate preserved Replacement in $candidatePreserved/3 and float/transform in $candidateControls/3"
}
