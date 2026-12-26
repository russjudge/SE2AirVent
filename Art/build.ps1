<# Rebuilds everything in ..\Content\AirVent: the models, the icon and the definitions (about a minute).
   Previews and other leftovers go to %TEMP%\se2-airvent. Needs Blender 5 and the .NET 9 SDK.
   .\build.ps1 -Blender "C:\...\blender.exe"   if Blender is somewhere else #>
param([string]$Blender = "$env:ProgramFiles\Blender Foundation\Blender 5.2\blender.exe")
$ErrorActionPreference = 'Stop'; Set-Location $PSScriptRoot
$game = ([xml](Get-Content ..\Game2Dir.local.props)).Project.PropertyGroup.Game2Dir
$work = Join-Path $env:TEMP 'se2-airvent'; $content = [IO.Path]::GetFullPath("$PSScriptRoot\..\Content\AirVent")
New-Item -ItemType Directory -Force $work, "$content\Models", "$content\Icons" | Out-Null
$python = (Get-ChildItem (Split-Path $Blender) -Filter python.exe -Recurse | Select-Object -First 1).FullName
& $Blender -b --factory-startup --python-exit-code 1 --python build_vent.py -- $PSScriptRoot $work | Select-String '^(TRIANGLES|BOUNDS|FILES|FAN)|Error|Traceback|^\s+File '; if ($LASTEXITCODE) { throw 'build_vent.py failed' }
dotnet build ModelBuilder -v q -nologo; if ($LASTEXITCODE) { throw 'ModelBuilder does not compile' }
$tool = "$env:TEMP\se2-airvent-modelbuilder\bin\net9.0\ModelBuilder.dll"
# the vent is the lower half of a 2.5 m cube; the fan needs a box only because every model has one
dotnet $tool $game "$PSScriptRoot\fbx\AirVent250" "$content\Models" AirVent250 '-1.125,-1.125,0.125' '1.375,1.375,1.375'; if ($LASTEXITCODE) { throw 'the block model failed' }
dotnet $tool $game "$PSScriptRoot\fbx\AirVentFan" "$content\Models" AirVentFan '-0.92,-0.92,-0.2' '0.92,0.92,0.2'; if ($LASTEXITCODE) { throw 'the fan model failed' }
& $python make_icon.py "$work\AirVent250.raw" "$content\Icons\AirVent250_Icon.png"; if ($LASTEXITCODE) { throw 'the icon failed' }
& $python make_definitions.py $content; if ($LASTEXITCODE) { throw 'the definitions failed' }
"Previews: $work\AirVent250_preview.png, $work\AirVent250_preview_back.png"
