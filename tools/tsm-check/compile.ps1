#Requires -Version 7.2
param([Parameter(Mandatory)][string]$Game,[Parameter(Mandatory)][string]$LuaCs,[Parameter(Mandatory)][string]$Mod,[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$game=(Resolve-Path -LiteralPath $Game).Path
$luaCs=(Resolve-Path -LiteralPath $LuaCs).Path
$mod=(Resolve-Path -LiteralPath $Mod).Path
$sdk=dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^([\d.]+) \[(.+)\]$') { throw 'Install .NET SDK 8 or later' }
$roslyn=Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore"
$dir=New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))
try {
    $exe=Join-Path $dir.FullName 'check.dll'
    $refs=@('System.Private.CoreLib','System.Runtime','System.Collections','System.Collections.Immutable','System.Console','System.Linq','System.Runtime.Loader','System.Memory','netstandard') |
        ForEach-Object { "/r:$game/$_.dll" }
    $refs+=@("/r:$luaCs/Windows/Client/Microsoft.CodeAnalysis.CSharp.dll","/r:$luaCs/Windows/Client/Microsoft.CodeAnalysis.dll")
    dotnet "$roslyn/csc.dll" /nologo /nostdlib+ /target:exe /optimize+ "/out:$exe" @refs "$PSScriptRoot/Compile.cs"
    if ($LASTEXITCODE) { throw 'Failed to compile check tool' }
    $failed=@()
    foreach ($side in 'Client','Server') {
        $extra = @()
        if ($OutputDirectory) { $extra += (Resolve-Path -LiteralPath $OutputDirectory).Path }
        dotnet exec --runtimeconfig "$roslyn/csc.runtimeconfig.json" $exe $game $luaCs $mod $side @extra
        if ($LASTEXITCODE) { $failed+=$side }
    }
    if ($failed.Count) { throw "Failed to compile or load $failed" }
} finally {
    Remove-Item -LiteralPath (Join-Path $dir.FullName 'check.dll') -ErrorAction SilentlyContinue
    Remove-Item -LiteralPath $dir.FullName
}
