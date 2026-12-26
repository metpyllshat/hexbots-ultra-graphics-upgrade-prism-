param([string]$Game='D:\SteamLibrary\steamapps\common\Hex Bots',[switch]$Install)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$managed=Join-Path $Game 'HexBots_Data\Managed'
$sdk=dotnet --version
$compiler=Join-Path (Split-Path (Get-Command dotnet).Source) "sdk\$sdk\Roslyn\bincore\csc.dll"
$refs=Get-ChildItem -Path "$managed\*.dll" | Where-Object { $_.Name -match '^(UnityEngine\.|Unity\.RenderPipelines\.|mscorlib\.|System\.|netstandard\.)' }
$argsList=@($refs | ForEach-Object { "/reference:$($_.FullName)" })
$argsList+="/reference:$Game\BepInEx\core\BepInEx.dll"
function Build-Library($file,$sources) {
    & dotnet $compiler /langversion:10 /nologo /target:library /nostdlib /optimize+ "/out:$file" @argsList $sources
    if ($LASTEXITCODE) {throw "Compilation failed"}
}
Build-Library '.lab\BepInEx\plugins\Probe.dll' '.lab\Probe.cs'
