# Host only. Pass a prepared SDK directory. Does not open actual devices.
param([Parameter(Mandatory=$true)][ValidateSet('bs21','bs21e')][string]$Chip,
      [Parameter(Mandatory=$true)][string]$Sdk, [string]$Zig='zig.exe')
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$Sdk=(Resolve-Path -LiteralPath $Sdk).Path
$cc=(Get-Command $Zig -CommandType Application).Source
if (!(Test-Path -LiteralPath "$Sdk/build.py")) {throw 'Use a prepared SDK root'}
$out=Join-Path $Sdk "output/host-$Chip"
& "$PSScriptRoot/build-panel.ps1" -Out $out -Tests
$oldGlobal=$env:ZIG_GLOBAL_CACHE_DIR
$oldLocal=$env:ZIG_LOCAL_CACHE_DIR
Push-Location -LiteralPath $out
try {
    $env:ZIG_GLOBAL_CACHE_DIR="$out/zig-cache"
    $env:ZIG_LOCAL_CACHE_DIR="$out/zig-local"
    $cases=@('test_hid','test_bridge')
    if ($Chip -eq 'bs21e') {$cases+='test_stream'}
    foreach ($case in $cases) {
        $extra=@();$params=@()
        if ($case -eq 'test_stream') {
            $alg="$Sdk/middleware/utils/algorithm"
            $extra=@("-I$root/tests/host_include","-I$alg","$alg/sha256/sha256.c")
            $params=@("$Sdk/output/bs21e/acore/standard-bs21e-1100e/fota.fwpkg")
            if (!(Test-Path -LiteralPath $params[0])) {throw 'Build BS21E firmware first'}
        }
        & $cc cc -O1 -std=c11 -UNDEBUG -Wall -Wextra -Werror "-I$root/firmware/$Chip" "-I$Sdk/include" "-I$Sdk/include/middleware/services/bts/sle" "$root/tests/$case.c" @extra -o "$out/$case.exe"
        if ($LASTEXITCODE) {throw "Failed to compile $case"}
        $lines=@(& "$out/$case.exe" @params)
        if ($LASTEXITCODE -or $lines[-1] -notlike '*passed*') {throw "Failed $case"}
        $lines[-1]
    }
    & "$out/PanelTests.exe"
    if ($LASTEXITCODE) {throw 'Panel integration failed'}
    if ($Chip -eq 'bs21e') {
        & "$out/V14Info.exe" --self-test
        if ($LASTEXITCODE) {throw 'V14Info self-test failed'}
    }
} finally {
    Pop-Location
    $env:ZIG_GLOBAL_CACHE_DIR=$oldGlobal
    $env:ZIG_LOCAL_CACHE_DIR=$oldLocal
}
