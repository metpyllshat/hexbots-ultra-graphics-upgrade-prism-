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
if (Test-Path 'src') {
    foreach ($map in (Get-ChildItem 'assets\*.bc1')) { $argsList+="/resource:$($map.FullName),$($map.Name)" }
    New-Item -ItemType Directory -Force 'dist\BepInEx\plugins' | Out-Null
    $file = 'dist\BepInEx\plugins\HexPrism.dll'
    Build-Library $file (Get-ChildItem 'src\*.cs').FullName

}



$zig=Join-Path $PSScriptRoot '.lab\compiler\ziglang\zig.exe'
if(!(Test-Path -LiteralPath $zig)){$zig=(Get-Command zig).Source}
New-Item -ItemType Directory -Force 'dist\BepInEx\HexPrism' | Out-Null
python tools\compile_shader.py
if($LASTEXITCODE){throw 'HLSL compilation failed'}
& $zig cc -target x86_64-windows-gnu -O2 -shared native\prism.c -lole32 -o dist\BepInEx\HexPrism\PrismSky.dll
if($LASTEXITCODE){throw 'Native build failed'}
if($Install){
    New-Item -ItemType Directory -Force "$Game\BepInEx\HexPrism" | Out-Null
    Copy-Item 'dist\BepInEx\HexPrism\PrismSky.dll' "$Game\BepInEx\HexPrism"
    Copy-Item $file "$Game\BepInEx\plugins"
}
