$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
New-Item -ItemType Directory -Force "$root\bin" | Out-Null

$opts = @('/nologo', '/platform:x64', '/codepage:65001', "/out:$root\bin\Tests.exe", '/main:Limpeza.Tests',
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Management.dll', '/r:System.Web.Extensions.dll')
foreach ($f in Get-ChildItem "$root\ui" -File -ErrorAction SilentlyContinue) { $opts += "/resource:$($f.FullName),$($f.Name)" }
$sources = @(Get-ChildItem "$root\src\*.cs", "$root\tests\*.cs" | ForEach-Object FullName)

& "$fw\csc.exe" $opts $sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
& "$root\bin\Tests.exe"
exit $LASTEXITCODE
