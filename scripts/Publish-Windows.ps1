param(
    [string]$Version,
    [string]$Python = 'python',
    [string]$OutputRoot = (Join-Path $PSScriptRoot '../artifacts'),
    [string]$OriginalPayloadRoot,
    [string]$IndependentMousePackage
)
$ErrorActionPreference = 'Stop'
$driverHash = 'AD038963D6413055765128B0B931F6E765147C9916DBA79E65D872B261F9AF10'
$repoRoot = Split-Path -Parent $PSScriptRoot
$project = Join-Path $repoRoot 'src/MouseStudio/MouseStudio.csproj'
$projectVersion = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+$') {
    throw 'A public release tag must specify a stable version.'
}
if (!$Version) { $Version = $projectVersion }
if ($Version -notmatch '^\d+\.\d+\.\d+(-preview\.\d+)?$' -or $Version -ne $projectVersion) {
    throw "Release version must match the project version ($projectVersion)."
}
$output = [IO.Path]::GetFullPath($OutputRoot)
$build = Join-Path $output "build-v$Version"
$exe = Join-Path $output 'MouseStudio.exe'
if ((Test-Path -LiteralPath $build) -or (Test-Path -LiteralPath $exe)) {
    throw "Output already exists. Choose a new OutputRoot: $output"
}
$null = New-Item -ItemType Directory -Force -Path $build
if ($IndependentMousePackage) {
    $driverPackage = (Resolve-Path -LiteralPath $IndependentMousePackage).Path
} else {
    $driverPackage = Join-Path $build 'Interception.zip'
    Invoke-WebRequest -Uri 'https://github.com/oblitum/Interception/releases/download/v1.0.1/Interception.zip' -OutFile $driverPackage
}
if ((Get-FileHash -LiteralPath $driverPackage -Algorithm SHA256).Hash -ne $driverHash) {
    throw 'Independent mouse driver package checksum mismatch.'
}
$publish = Join-Path $build 'publish'
if ($OriginalPayloadRoot) {
    $originals = (Resolve-Path -LiteralPath $OriginalPayloadRoot).Path
    foreach ($item in @('AutoMacro/AutoMacro.exe', 'ImageMacro/ImageMacro.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $originals $item) -PathType Leaf)) {
            throw "Missing original payload: $item"
        }
    }
} else {
    $originals = Join-Path $build 'Original'
    & (Join-Path $PSScriptRoot 'Build-OriginalApps.ps1') -Output $originals -Work (Join-Path $build 'original-build') -Python $Python
}
dotnet restore $project -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true --configfile (Join-Path $repoRoot 'NuGet.Config')
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
dotnet publish $project -c Release -r win-x64 --self-contained true --no-restore -o $publish `
    "-p:Version=$Version" "-p:OriginalPayloadRoot=$originals" "-p:IndependentMousePackage=$driverPackage" `
    -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$single = @(Get-ChildItem -LiteralPath $publish -Force)
if ($single.Count -ne 1 -or $single[0].Name -ne '멀티 마우스 매크로.exe') { throw 'Publish must produce one executable.' }
Move-Item -LiteralPath $single[0].FullName -Destination $exe
$guide = Join-Path $repoRoot 'docs/Mouse-Studio-User-Guide-ko.pdf'
Copy-Item -LiteralPath $guide -Destination $output
$report = Join-Path $output 'verification.json'
$process = Start-Process -FilePath $exe -ArgumentList @('--verify',('"' + $report + '"')) -WindowStyle Hidden -PassThru
if (-not $process.WaitForExit(45000)) { $process.Kill(); throw 'Verification timed out.' }
if (-not (Test-Path -LiteralPath $report)) { throw 'Verification produced no report.' }
$result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
if (-not $result.passed) { throw 'Verification failed. See verification.json.' }
$files = @($exe,(Join-Path $output 'Mouse-Studio-User-Guide-ko.pdf'))
$checksums = foreach ($file in $files) { '{0}  {1}' -f (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash.ToLowerInvariant(),[IO.Path]::GetFileName($file) }
$checksums | Set-Content -LiteralPath (Join-Path $output 'SHA256SUMS.txt') -Encoding ascii
Write-Output "Verified release: $exe"
