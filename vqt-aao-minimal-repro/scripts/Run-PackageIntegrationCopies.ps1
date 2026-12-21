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

function Assert-NoUnityEditorProcess {
    try {
        $runningUnity = @(Get-Process -ErrorAction Stop | Where-Object { $_.ProcessName -ieq 'Unity' })
    } catch {
        throw "Could not verify whether Unity.exe is already running; refusing to launch Unity. $($_.Exception.Message)"
    }
    if ($runningUnity.Count -gt 0) {
        $processIds = ($runningUnity | ForEach-Object { $_.Id }) -join ', '
        throw "Unity.exe is already running (PID(s): $processIds); refusing to start another Unity editor. Close it and retry."
    }
}

foreach ($copyName in @('baseline', 'candidate')) {
    $project = Join-Path $root $copyName
    foreach ($target in @(@('PC', 'StandaloneWindows64'), @('Android', 'Android'))) {
        $label = $target[0]
        $buildTarget = $target[1]
        $log = Join-Path $project "Results/package-integration-$label.log"
        $resultPath = Join-Path $project "Results/package-integration-results-$label.json"
        Assert-NoUnityEditorProcess
        New-Item -ItemType Directory -Force -Path (Join-Path $project 'Results') | Out-Null
        foreach ($staleOutput in @($resultPath, $log)) {
            if (Test-Path -LiteralPath $staleOutput) { Remove-Item -LiteralPath $staleOutput -Force }
            if (Test-Path -LiteralPath $staleOutput) { throw "Could not remove stale Unity output: $staleOutput" }
        }
        Assert-NoUnityEditorProcess
        $launchTimeUtc = [DateTime]::UtcNow
        & $unityPath -batchmode -nographics -projectPath $project -buildTarget $buildTarget -executeMethod PackageIntegrationProbe.Run -logFile $log
        $exitCode = $LASTEXITCODE
        if (-not (Test-Path -LiteralPath $resultPath)) {
            $runFailures += "Unity did not write $resultPath (exit $exitCode). See $log"
            continue
        }
        if ((Get-Item -LiteralPath $resultPath).LastWriteTimeUtc -lt $launchTimeUtc) {
            $runFailures += "Unity result file was not freshly written after launch: $resultPath"
            continue
        }
        if (-not (Test-Path -LiteralPath $log) -or (Get-Item -LiteralPath $log).LastWriteTimeUtc -lt $launchTimeUtc) {
            $runFailures += "Unity log file was not freshly written after launch: $log"
            continue
        }
        $result = Get-Content -LiteralPath $resultPath -Raw | ConvertFrom-Json
        if ($result.unityVersion -ne '2022.3.22f1' -or $result.sdkBaseVersion -ne '3.10.7' -or
            $result.sdkAvatarsVersion -ne '3.10.7' -or $result.aaoVersion -ne '1.9.26' -or
            $result.ndmfVersion -ne '1.15.4' -or $result.vqtVersion -ne '3.0.6' -or $result.sdkBuildStatus -ne 'inconclusive') {
            $runFailures += "Version or SDK-build-status mismatch in ${resultPath}: Unity=$($result.unityVersion), SDK Base/Avatars=$($result.sdkBaseVersion)/$($result.sdkAvatarsVersion), AAO=$($result.aaoVersion), NDMF=$($result.ndmfVersion), VQT=$($result.vqtVersion), SDK build=$($result.sdkBuildStatus)"
            continue
        }
        $materialPreconditionCount = if ($label -eq 'Android') {
            @($result.cases | Where-Object { $_.convertedAnimatedMaterialObserved -and $_.materialPlatformPreconditionObserved }).Count
        } else {
            @($result.cases | Where-Object { $_.originalAnimatedMaterialObserved -and $_.materialPlatformPreconditionObserved }).Count
        }
        $validCaseCount = @($result.cases | Where-Object {
            $_.target -eq $label -and $_.status -eq 'observed' -and $_.animatedPreconditionObserved -and
            $_.replacementWriteObserved -and $_.controllerClearObserved -and $_.controllerRestoreObserved -and
            $_.controllerIdentityRestored -and $_.blendshapeInputPreconditionObserved -and
            $_.probeShapeRetainedAfterAao -and $_.frozenShapeRemovedAfterAao
        }).Count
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
            platformMaterialPreconditions = $materialPreconditionCount
            fullyValidatedCases = $validCaseCount
            inconclusive = $result.inconclusiveCount
            errors = $result.errorCount
            sdkBuildStatus = $result.sdkBuildStatus
            unityExitCode = $exitCode
            resultFile = $resultPath
            logFile = $log
        }
        if ($exitCode -ne 0 -or $result.caseCount -ne 3 -or $result.observedCount -ne 3 -or
            $result.errorCount -ne 0 -or $result.inconclusiveCount -ne 0 -or $materialPreconditionCount -ne 3 -or $validCaseCount -ne 3) {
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
