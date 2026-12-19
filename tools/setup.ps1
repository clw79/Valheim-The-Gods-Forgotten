# Renames the template to your mod's name. Run once, from the repo folder, in PowerShell:
#   powershell -ExecutionPolicy Bypass -File tools\setup.ps1 -Name MyNewMod -DisplayName "My New Mod"
# -Name        : code name, letters and digits only, no spaces (namespace, DLL, GUID, Thunderstore name)
# -DisplayName : the name players see
param(
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Za-z][A-Za-z0-9]*$')][string]$Name,
    [Parameter(Mandatory = $true)][string]$DisplayName
)
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$exts = '.cs', '.csproj', '.json', '.md', '.yml', '.sh', '.ps1'
Get-ChildItem -Recurse -File | Where-Object { $exts -contains $_.Extension -and $_.FullName -notmatch '\\(\.git|bin|obj)\\' } | ForEach-Object {
    $text = [IO.File]::ReadAllText($_.FullName)
    $new = $text.Replace('The Gods Forgotten', $DisplayName).Replace('TheGodsForgotten', $Name)
    if ($new -ne $text) { [IO.File]::WriteAllText($_.FullName, $new) }
}
if (Test-Path 'TheGodsForgotten.csproj') { Rename-Item 'TheGodsForgotten.csproj' "$Name.csproj" }
Write-Host "Done. The mod is now $Name ($DisplayName). Build with: dotnet build $Name.csproj -c Release"
