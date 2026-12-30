param([Parameter(Mandatory=$true)][string]$Out, [switch]$Tests)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dest=[IO.Path]::GetFullPath($ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Out))
if ($dest.TrimEnd('\') -eq $root -or $dest.StartsWith($root+'\',[StringComparison]::OrdinalIgnoreCase)) {throw 'Use an output directory outside this source tree'}
[IO.Directory]::CreateDirectory($dest) | Out-Null
$cc=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$flags=@('/nologo','/optimize+','/warnaserror+','/debug-','/codepage:65001','/platform:anycpu','/r:System.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Core.dll')
$src=@('Program.cs','Panel.cs','Transport.cs','EventJournal.cs','Diagnostics.cs') | ForEach-Object {Join-Path $root "panel/$_"}
& $cc @flags /target:winexe "/out:$dest/BS21Panel.exe" @src
if ($LASTEXITCODE) {throw 'Panel build failed'}
if ($Tests) {
    & $cc @flags /target:exe /define:TESTS "/out:$dest/PanelTests.exe" @src
    if ($LASTEXITCODE) {throw 'Panel tests build failed'}
    & $cc @flags /target:exe "/out:$dest/V14Info.exe" (Join-Path $PSScriptRoot V14Info.cs)
    if ($LASTEXITCODE) {throw 'V14Info build failed'}
}
Write-Output "Built $dest/BS21Panel.exe"
