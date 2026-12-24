#Requires -Version 7.2
param([Parameter(Mandatory)][string]$LuaCs,[Parameter(Mandatory)][string]$Scripts)
$ErrorActionPreference='Stop'
$Scripts=(Resolve-Path -LiteralPath $Scripts).Path
# The 1.1.340 global feed patch caused single-click double-fire and must not return in merged packages.
$legacyFeed = Get-ChildItem -LiteralPath "$Scripts/CSharp" -Recurse -File -Filter '*.cs' | Where-Object { $_.Name -ieq 'MagazineFeedCompatibility.cs' -or (Select-String -LiteralPath $_.FullName -Pattern 'MagazineFeedCompatibility|RegisterLegacyFeed|tsm\.magazine\.feed' -Quiet) }
if ($legacyFeed) { throw "Retired magazine feed compatibility found: $($legacyFeed.FullName -join ', ')" }
Write-Output 'PASS retired magazine feed compatibility absent'
Add-Type -Path "$Scripts/CSharp/Shared/ModuleHost.cs","$PSScriptRoot/ModuleHostChecks.cs"
[ModuleHostChecks]::Run()
Write-Output 'PASS C# startup, isolation, reverse teardown'
$null=[Reflection.Assembly]::LoadFrom("$LuaCs/Windows/Server/MoonSharp.Interpreter.dll")
$l=[MoonSharp.Interpreter.Script]::new()
$null=$l.DoString('sources={}')
$sources=$l.Globals.Get('sources').Table
$files=Get-ChildItem "$Scripts/Lua" -Recurse -Filter '*.lua'
foreach ($file in $files) {
    $id=$file.FullName.Substring($Scripts.Length).Replace('\','/')
    try { $sources.Set($id,$l.LoadString([IO.File]::ReadAllText($file.FullName),$null,$id)) }
    catch { throw "$id $($_.Exception.Message)" }
}
Write-Output "PASS MoonSharp parsed $($files.Count) Lua scripts"
try {
    $null=$l.DoString([IO.File]::ReadAllText("$PSScriptRoot/runtime.lua"),$null,'runtime tests')
} catch {
    Write-Output $_.Exception.InnerException.DecoratedMessage
    throw
}
