param([switch]$SemAtalho)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"

& "$root\logo.ps1"

$opts = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
    "/out:$root\Limpeza.exe", "/win32icon:$root\limpeza.ico",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Management.dll', '/r:System.Web.Extensions.dll')
foreach ($f in Get-ChildItem "$root\ui" -File) { $opts += "/resource:$($f.FullName),$($f.Name)" }
$sources = @(Get-ChildItem "$root\src\*.cs" | ForEach-Object FullName)
& "$fw\csc.exe" $opts $sources
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Compilado: $root\Limpeza.exe"

if (-not $SemAtalho) {
    $desktop = [Environment]::GetFolderPath('Desktop')
    $link = (New-Object -ComObject WScript.Shell).CreateShortcut("$desktop\Limpeza.lnk")
    $link.TargetPath = "$root\Limpeza.exe"
    $link.WorkingDirectory = $root
    $link.Description = 'Ver o que ocupa o disco e liberar espaço'
    $link.IconLocation = "$root\Limpeza.exe,0"
    $link.Save()
    Add-Type -Path "$root\src\Taskbar.cs"
    [Limpeza.Taskbar]::MarkShortcut("$desktop\Limpeza.lnk")
    Write-Host "Atalho criado: $desktop\Limpeza.lnk"
}
