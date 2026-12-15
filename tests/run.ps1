param([string]$Project=(Split-Path -Parent $PSScriptRoot), [string]$OutDir=(Join-Path $PSScriptRoot 'artifacts'))
$ErrorActionPreference='Stop'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
New-Item -ItemType Directory -Path $OutDir -Force | Out-Null
foreach ($test in @('qq-reader','qq-native-check')) {
    $inputFile=Join-Path $OutDir "$test.cs"
    $binary=Join-Path $OutDir "$test.exe"
    & node (Join-Path $PSScriptRoot "$test.cjs") $Project $inputFile
    if($LASTEXITCODE){throw "Generation failed for $test"}
    & $compiler /nologo /target:exe /platform:x64 /codepage:65001 /nowarn:0067,0649,0414 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$binary" $inputFile
    if($LASTEXITCODE){throw "Compilation failed for $test"}
    & $binary
    if($LASTEXITCODE){throw "Failed: $test"}
}
if ($env:MAYUAN_PLAYWRIGHT) {
    & node (Join-Path $PSScriptRoot 'qq-bridge-spec.cjs') $Project
    if($LASTEXITCODE){throw 'WebView bridge tests failed'}
}
