# Builds dist\CargoManagerPlus.dll against your own copy of the game.
# Needs Nuclear Option with BepInEx 5. No .NET SDK required.
param([string]$Game = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Nuclear Option")
$ErrorActionPreference = "Stop"
$managed = "$Game\NuclearOption_Data\Managed"

# The compiler cannot check what the mod reaches by name, so check it here.
Add-Type -Path "$Game\BepInEx\core\Mono.Cecil.dll"
$module = [Mono.Cecil.ModuleDefinition]::ReadModule("$managed\Assembly-CSharp.dll")
function Test-Member($type, $member, $params) {
    $t = $module.Types | Where-Object { $_.Name -eq $type }
    $found = @($t.Fields) + @($t.Methods) | Where-Object { $_.Name -eq $member }
    if ($params) { $found = $found | Where-Object { (($_.Parameters | ForEach-Object { $_.Name }) -join ',') -eq $params } }
    if (@($found).Count -ne 1) { throw "game member missing or changed: $type.$member $params" }
    "ok $type.$member"
}
foreach ($f in 'unitCargo', 'airbase', 'requestedVehicles', 'addText') {
    Test-Member CargoManagerUI $f
}
Test-Member CargoManagerUI Initialize "unitCargo,airbase"
Test-Member CargoManagerUI DisplayNumAvailable
Test-Member CargoManagerUI GetUnitsThatFit "cargo,currentMass,airbase,requestedVehicles,outList"
Test-Member CargoManagerUI DisplayCargo
Test-Member WeaponSelector ManageCargo
Test-Member WeaponSelector hardpointSet
Test-Member WeaponSelector cargoManagerUI
Test-Member UnitCargo rectPacker
Test-Member RectPacker Insert "width,height"
Test-Member InputFieldChecker InsideInputField
Test-Member GameplayUI set_AllowPauseKeybind
Test-Member GameManager playerInput
$module.Dispose()

$refs = @('mscorlib', 'netstandard', 'System', 'System.Core', 'UnityEngine', 'UnityEngine.CoreModule', 'UnityEngine.UI',
    'UnityEngine.UIModule', 'UnityEngine.InputLegacyModule', 'UnityEngine.TextRenderingModule', 'Unity.TextMeshPro', 'Assembly-CSharp', 'Mirage', 'Rewired_Core' |
    ForEach-Object { "$managed\$_.dll" }) + "$Game\BepInEx\core\BepInEx.dll", "$Game\BepInEx\core\0Harmony.dll"
New-Item -ItemType Directory -Force "$PSScriptRoot\dist" | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /noconfig /nostdlib+ /target:library `
    "/out:$PSScriptRoot\dist\CargoManagerPlus.dll" ($refs | ForEach-Object { "/reference:$_" }) "$PSScriptRoot\src\*.cs"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
"built dist\CargoManagerPlus.dll"
