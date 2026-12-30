<# 配布用の一式とインストーラーを作る。  powershell -File build.ps1 [-SkipInstaller]
   llama.cpp は版を固定して取得し、ハッシュを確かめる。 #>
param([string]$Dotnet = "dotnet", [switch]$SkipInstaller)
$ErrorActionPreference = "Stop"; $ProgressPreference = "SilentlyContinue"
Set-Location $PSScriptRoot
$out = "dist\KoeFude"; $cache = "dist\cache"
$llamaUrl = "https://github.com/ggml-org/llama.cpp/releases/download/b13815/llama-b13815-bin-win-vulkan-x64.zip"
$llamaSha = "C030A95651CA5DAF5D8A56636F00D94F67FC97779BD26741FB53B320A956A07B"

if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out, $cache | Out-Null
& $Dotnet publish src/KoeFude.App -c Release -r win-x64 --self-contained -p:PublishReadyToRun=true -p:DebugType=none -o $out
if ($LASTEXITCODE) { throw "publish に失敗しました" }
Remove-Item "$out\*.lib"

$zip = "$cache\llama-b13815.zip"
if (!(Test-Path $zip)) { Invoke-WebRequest $llamaUrl -OutFile $zip -UseBasicParsing }
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $llamaSha) { Remove-Item $zip; throw "llama.cpp のハッシュが違います" }
$tmp = "$cache\llama"; if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
Expand-Archive $zip $tmp
$bin = (Get-ChildItem $tmp -Recurse -Filter llama-server.exe)[0].DirectoryName
$dst = "$out\tools\llama-vulkan"; New-Item -ItemType Directory -Force $dst | Out-Null
"llama-server.exe", "llama-server-impl.dll", "llama-common.dll", "llama.dll", "mtmd.dll", "ggml.dll", "ggml-base.dll", "ggml-vulkan.dll", "ggml-cpu-*.dll", "libomp.dll", "LICENSE*" |
  ForEach-Object { Copy-Item "$bin\$_" $dst }

# Visual C++ の部品が入っていない PC でも動くように同梱する
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $vswhere -latest -products * -property installationPath
$crt = Get-ChildItem "$vs\VC\Redist\MSVC\*\x64\*.CRT" -Directory | Sort-Object FullName | Select-Object -Last 1
if (!$crt) { throw "Visual C++ 再頒布可能パッケージのフォルダが見つかりません" }
"msvcp140.dll", "msvcp140_1.dll", "vcruntime140.dll", "vcruntime140_1.dll" | ForEach-Object { Copy-Item "$($crt.FullName)\$_" $out; Copy-Item "$($crt.FullName)\$_" $dst }
Copy-Item LICENSE, THIRD-PARTY-NOTICES.md $out; Copy-Item licenses $out -Recurse

$size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
"一式: {0:0} MB" -f $size
if ($SkipInstaller) { return }
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (!$iscc) { throw "Inno Setup 6 が見つかりません" }
$version = ([xml](Get-Content src\KoeFude.App\KoeFude.App.csproj -Encoding UTF8)).Project.PropertyGroup.Version
& $iscc /Qp "/DAppVersion=$version" installer\KoeFude.iss
if ($LASTEXITCODE) { throw "インストーラーを作れませんでした" }
$setup = "dist\KoeFude-Setup-$version.exe"
"{0}  {1}" -f (Get-FileHash $setup -Algorithm SHA256).Hash.ToLower(), (Split-Path $setup -Leaf) | Set-Content "$setup.sha256" -Encoding ascii
Get-Item $setup | Select-Object Name, @{n = "MB"; e = { [math]::Round($_.Length / 1MB) } } | Format-Table | Out-String
