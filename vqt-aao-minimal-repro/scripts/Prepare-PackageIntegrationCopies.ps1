param(
    [Parameter(Mandatory = $true)]
    [string] $Destination
)

$ErrorActionPreference = 'Stop'
$sourceRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$destinationRoot = [System.IO.Path]::GetFullPath($Destination)
$baselineRoot = Join-Path $destinationRoot 'baseline'
$candidateRoot = Join-Path $destinationRoot 'candidate'

if (Test-Path -LiteralPath $destinationRoot) {
    if (@(Get-ChildItem -LiteralPath $destinationRoot -Force).Count -gt 0) {
        throw "Destination must be absent or empty: $destinationRoot"
    }
} else {
    New-Item -ItemType Directory -Path $destinationRoot | Out-Null
}

$packages = @(
    @{ Id = 'com.vrchat.base'; Version = '3.10.7'; Url = 'https://github.com/vrchat/packages/releases/download/3.10.7/com.vrchat.base-3.10.7.zip'; Sha256 = 'da629dd08857007ad8f1dcb26938a17a9d673a74b6a3f664f384f3e17f352171' },
    @{ Id = 'com.vrchat.avatars'; Version = '3.10.7'; Url = 'https://github.com/vrchat/packages/releases/download/3.10.7/com.vrchat.avatars-3.10.7.zip'; Sha256 = '9a3cfae73410d6002900bea148f4e7a219d40ba3d9cb963bbcf2ca1d645e849c' },
    @{ Id = 'com.github.kurotu.vrc-quest-tools'; Version = '3.0.6'; Url = 'https://github.com/kurotu/VRCQuestTools/releases/download/v3.0.6/com.github.kurotu.vrc-quest-tools-3.0.6.zip'; Sha256 = '1c354ef5d2897316ec69b2656f41629cd0331ede141f1748c085c6fc0e7e63be' },
    @{ Id = 'com.anatawa12.avatar-optimizer'; Version = '1.9.26'; Url = 'https://vpm.anatawa12.com/avatar-optimizer/package-1.9.26.zip?'; Sha256 = 'bb29e5d3bf337421f5a23f14a52e1e66bc2567fb69a18abf06b716775305ac01' },
    @{ Id = 'nadena.dev.ndmf'; Version = '1.15.4'; Url = 'https://packages.vpm.nadena.dev/repositories/nadena.dev/packages/nadena.dev.ndmf/1.15.4/fcb6c4c4a7ab9730e10906caebd7b91df81311e4da5939be9983a15aa41ee521.zip'; Sha256 = 'fcb6c4c4a7ab9730e10906caebd7b91df81311e4da5939be9983a15aa41ee521' }
)

function Replace-SourceAnchor([string] $Source, [string] $Old, [string] $New, [string] $FailureMessage) {
    $normalizedSource = $Source.Replace("`r`n", "`n")
    $normalizedOld = $Old.Replace("`r`n", "`n")
    $normalizedNew = $New.Replace("`r`n", "`n")
    if (-not $normalizedSource.Contains($normalizedOld)) { throw $FailureMessage }
    return $normalizedSource.Replace($normalizedOld, $normalizedNew)
}

function Install-PackageSet([string] $ProjectRoot, [object[]] $PackageSet, [bool] $PatchAnimatorEvacuation) {
    $packageRoot = Join-Path $ProjectRoot 'Packages'
    foreach ($package in $PackageSet) {
        $zipPath = Join-Path ([System.IO.Path]::GetTempPath()) ("vqt-repro-" + [guid]::NewGuid().ToString('N') + '.zip')
        $extractRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("vqt-repro-" + [guid]::NewGuid().ToString('N'))
        try {
            Invoke-WebRequest -Uri $package.Url -OutFile $zipPath
            $actualHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actualHash -ne $package.Sha256) {
                throw "SHA-256 mismatch for $($package.Id)@$($package.Version): $actualHash"
            }
            Expand-Archive -LiteralPath $zipPath -DestinationPath $extractRoot
            $packageJson = Join-Path $extractRoot 'package.json'
            if (-not (Test-Path -LiteralPath $packageJson)) {
                throw "Official archive has no root package.json: $($package.Id)"
            }
            $metadata = Get-Content -LiteralPath $packageJson -Raw | ConvertFrom-Json
            if ($metadata.name -ne $package.Id -or $metadata.version -ne $package.Version) {
                throw "Archive identity mismatch: expected $($package.Id)@$($package.Version), got $($metadata.name)@$($metadata.version)"
            }
            $target = Join-Path $packageRoot $package.Id
            if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
            Move-Item -LiteralPath $extractRoot -Destination $target
            Write-Host "verified embedded $($package.Id)@$($package.Version) $actualHash"
        } finally {
            if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
            if (Test-Path -LiteralPath $extractRoot) { Remove-Item -LiteralPath $extractRoot -Recurse -Force }
        }
    }

    $dependencies = [ordered]@{}
    foreach ($package in $PackageSet) { $dependencies[$package.Id] = "file:$($package.Id)" }
    # Unity's package manifest has one dependencies object; retain Unity modules beside embedded packages.
    $allDependencies = [ordered]@{}
    foreach ($key in $dependencies.Keys) { $allDependencies[$key] = $dependencies[$key] }
    $allDependencies['com.unity.burst'] = '1.8.7'
    $allDependencies['com.unity.collections'] = '2.1.4'
    $allDependencies['com.unity.mathematics'] = '1.2.6'
    $allDependencies['com.unity.modules.animation'] = '1.0.0'
    $allDependencies['com.unity.modules.particlesystem'] = '1.0.0'
    $allDependencies['com.unity.modules.physics'] = '1.0.0'
    $allDependencies['com.unity.modules.ui'] = '1.0.0'
    $allDependencies['com.unity.nuget.newtonsoft-json'] = '3.2.1'
    $allDependencies['com.unity.postprocessing'] = '3.2.2'
    $allDependencies['com.unity.timeline'] = '1.7.6'
    $allDependencies['com.unity.ugui'] = '1.0.0'
    $allDependencies['com.unity.xr.management'] = '4.3.3'
    $allDependencies['com.unity.xr.oculus'] = '4.0.0'
    @{ dependencies = $allDependencies } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $packageRoot 'manifest.json') -Encoding utf8

    $vpmDependencies = [ordered]@{}
    foreach ($package in $PackageSet) { $vpmDependencies[$package.Id] = $package.Version }
    @{ dependencies = $vpmDependencies } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $packageRoot 'vpm-manifest.json') -Encoding utf8

    if ($PatchAnimatorEvacuation) {
        $sourcePath = Join-Path $packageRoot 'com.anatawa12.avatar-optimizer/Internal/MeshInfo2/MeshInfo2Holder.cs'
        $source = Get-Content -LiteralPath $sourcePath -Raw
        $old = @'
            foreach (var animator in _controllers.Keys)
                animator.runtimeAnimatorController = null;
'@
        $new = @'
            foreach (var animator in _controllers.Keys)
            {
                Anatawa12.AvatarOptimizer.AnimatorRebindUtils.RebindWithoutWriteDefaultValues(animator);
                animator.runtimeAnimatorController = null;
            }
'@
        $source = Replace-SourceAnchor $source $old $new 'Candidate patch anchor changed; refusing to patch AAO source.'
        Set-Content -LiteralPath $sourcePath -Value $source -Encoding utf8

        $sharedHelperPath = Join-Path $packageRoot 'com.anatawa12.avatar-optimizer/Internal/Utils/AnimatorRebindUtils.cs'
        if (Test-Path -LiteralPath $sharedHelperPath) { throw 'Unexpected shared Rebind helper already exists in the official AAO archive.' }
        $sharedHelper = @'
using System;
using System.Reflection;
using UnityEngine;

namespace Anatawa12.AvatarOptimizer
{
    public static class AnimatorRebindUtils
    {
        private static readonly MethodInfo? RebindMethod = typeof(Animator).GetMethod("Rebind",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(bool) }, null);

        public static Transform RebindWithoutWriteDefaultValues(Animator animator)
        {
            if (RebindMethod == null) throw new Exception("AAO Bug: Rebind(bool) not found");

            using (Utils.TemporaryActivateInHierarchy(animator.gameObject))
            {
                RebindMethod.Invoke(animator, new object[] { false });
                var avatarRoot = animator.avatarRoot;
                return avatarRoot != null ? avatarRoot : animator.transform;
            }
        }
    }
}
'@
        Set-Content -LiteralPath $sharedHelperPath -Value $sharedHelper -Encoding utf8

        $path = Join-Path $packageRoot 'com.anatawa12.avatar-optimizer/Editor/Processors/AnimatorAvatarRoot.cs'
        $source = Get-Content -LiteralPath $path -Raw
        if ([regex]::Matches($source, '(?m)^using System\.Reflection;').Count -ne 1) { throw 'AnimatorAvatarRoot reflection using anchor changed; refusing to patch AAO source.' }
        $source = [regex]::Replace($source, '(?m)^using System\.Reflection;\r?\n', '')
        $old = @'
        private static readonly MethodInfo? RebindMethod = typeof(Animator).GetMethod("Rebind",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(bool) }, null);

'@
        $source = Replace-SourceAnchor $source $old '' 'AnimatorAvatarRoot reflection field anchor changed; refusing to patch AAO source.'
        $old = @'
        public static Transform ComputeAvatarRoot(Animator animator)
        {
            if (RebindMethod == null) throw new Exception("AAO Bug: Rebind(bool) not found");

            // Unity caches avatarRoot and recomputes it on Rebind and Rebind does nothing if the GameObject is not active in hierarchy.
            // So we activate the GameObject temporarily and Rebind.
            using (Utils.TemporaryActivateInHierarchy(animator.gameObject))
            {
                RebindMethod.Invoke(animator, new object[] { false });
                return CurrentAvatarRoot(animator);
            }
        }
'@
        $new = @'
        public static Transform ComputeAvatarRoot(Animator animator)
        {
            return Anatawa12.AvatarOptimizer.AnimatorRebindUtils.RebindWithoutWriteDefaultValues(animator);
        }
'@
        $source = Replace-SourceAnchor $source $old $new 'Rebind delegate patch anchor changed; refusing to patch AAO source.'
        Set-Content -LiteralPath $path -Value $source -Encoding utf8
    }

    $sourcePath = Join-Path $packageRoot 'com.anatawa12.avatar-optimizer/Internal/MeshInfo2/MeshInfo2Holder.cs'
    $source = Get-Content -LiteralPath $sourcePath -Raw
    $new = @'
            {
                UnityEngine.Debug.Log($"VQT_AAO_PROBE|before-clear|animator={animator.GetInstanceID()}|controller={_controllers[animator]?.GetInstanceID() ?? 0}");
                animator.runtimeAnimatorController = null;
                UnityEngine.Debug.Log($"VQT_AAO_PROBE|after-clear|animator={animator.GetInstanceID()}|controller={animator.runtimeAnimatorController?.GetInstanceID() ?? 0}");
            }
'@
    $old = 'animator.runtimeAnimatorController = null;'
    if ([regex]::Matches($source, [regex]::Escape($old)).Count -ne 1) { throw 'Expected one controller-null assignment for instrumentation.' }
    $source = $source.Replace($old, $new)
    $new = @'
            {
                UnityEngine.Debug.Log($"VQT_AAO_PROBE|before-restore|animator={animator.GetInstanceID()}|controller={animator.runtimeAnimatorController?.GetInstanceID() ?? 0}");
                animator.runtimeAnimatorController = runtimeAnimatorController;
                UnityEngine.Debug.Log($"VQT_AAO_PROBE|after-restore|animator={animator.GetInstanceID()}|controller={animator.runtimeAnimatorController?.GetInstanceID() ?? 0}");
            }
'@
    $old = 'animator.runtimeAnimatorController = runtimeAnimatorController;'
    if ([regex]::Matches($source, [regex]::Escape($old)).Count -ne 1) { throw 'Expected one controller-restore assignment for instrumentation.' }
    Set-Content -LiteralPath $sourcePath -Value $source.Replace($old, $new) -Encoding utf8
}

foreach ($projectRoot in @($baselineRoot, $candidateRoot)) {
    New-Item -ItemType Directory -Path $projectRoot | Out-Null
    foreach ($folder in @('Assets', 'ProjectSettings', 'Packages')) {
        Copy-Item -LiteralPath (Join-Path $sourceRoot $folder) -Destination $projectRoot -Recurse
    }
}

Install-PackageSet $baselineRoot $packages $false
Install-PackageSet $candidateRoot $packages $true
Write-Host "Prepared fresh baseline and candidate Unity copies at $destinationRoot"
