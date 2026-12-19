#Requires -Version 7.2
param([Parameter(Mandatory)][string]$LuaCs,[Parameter(Mandatory)][string]$Scripts)
$ErrorActionPreference='Stop'
$Scripts=(Resolve-Path -LiteralPath $Scripts).Path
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
