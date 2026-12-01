# 编译桌宠。零安装：用系统自带的 csc 4.8，C# 5 语法。
#   用法：powershell -ExecutionPolicy Bypass -File build.ps1

$ErrorActionPreference = 'Stop'

$root  = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc   = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
$wpf   = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF'
$sxaml = 'C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Xaml\v4.0_4.0.0.0__b77a5c561934e089\System.Xaml.dll'

if (-not (Test-Path $csc)) { throw "找不到 csc：$csc" }

$out = Join-Path $root '鱼ProMax.exe'
Remove-Item $out -Force -ErrorAction SilentlyContinue

$sources = Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object { $_.FullName }

$cscArgs = @(
  '/nologo', '/target:winexe', '/platform:x86', '/optimize+', '/debug-'
  "/out:$out"
  "/r:$wpf\PresentationFramework.dll"
  "/r:$wpf\PresentationCore.dll"
  "/r:$wpf\WindowsBase.dll"
  "/r:$sxaml"
  "/win32icon:$root\鱼ProMax.ico"
) + $sources

Write-Host "compiling $($sources.Count) files -> $out"
$result = & $csc $cscArgs 2>&1
if ($LASTEXITCODE -ne 0) {
  $result | ForEach-Object { Write-Host $_ -ForegroundColor Red }
  throw "编译失败"
}
Write-Host ("OK  {0:N1} KB" -f ((Get-Item $out).Length / 1KB)) -ForegroundColor Green
