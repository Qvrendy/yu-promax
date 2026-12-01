# 给 Pet.exe 自签名，让 SmartScreen 不再拦。
#
# 做的事：
#   1. 造一张"代码签名"证书（只用于签这个程序）
#   2. 把证书装进"受信任的根"和"受信任的发布者"
#   3. 用这张证书签 Pet.exe
#
# 需要管理员权限（装证书到本机存储）。双击同目录的「签名.bat」会自动申请提权。
#
# 注意：以后每次重新编译 Pet.exe，都要再跑一次（文件变了，旧签名就失效了）。

$ErrorActionPreference = 'Stop'

$exe = Join-Path $PSScriptRoot 'Pet.exe'
$subject = 'CN=AhJing Desktop Pet (self-signed)'

function Fail($msg) {
    Write-Host ''
    Write-Host "× $msg" -ForegroundColor Red
    Write-Host ''
    Read-Host '按回车关闭'
    exit 1
}

# --- 权限检查 ---
$isAdmin = ([Security.Principal.WindowsPrincipal] `
    [Security.Principal.WindowsIdentity]::GetCurrent()
).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    Fail '需要管理员权限。请双击「签名.bat」，而不是直接运行这个脚本。'
}

if (-not (Test-Path $exe)) {
    Fail "找不到 Pet.exe：$exe"
}

Write-Host '=== 1/3 准备证书 ===' -ForegroundColor Cyan

# 已经有同名的就直接复用，避免每跑一次多一张证书
$cert = Get-ChildItem Cert:\LocalMachine\My |
        Where-Object { $_.Subject -eq $subject -and $_.HasPrivateKey } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

if ($cert) {
    Write-Host "  复用已有证书：$($cert.Thumbprint)"
} else {
    $cert = New-SelfSignedCertificate `
        -Type CodeSigningCert `
        -Subject $subject `
        -CertStoreLocation 'Cert:\LocalMachine\My' `
        -NotAfter (Get-Date).AddYears(10) `
        -HashAlgorithm SHA256
    Write-Host "  新建证书：$($cert.Thumbprint)"
}

Write-Host '=== 2/3 把证书加入受信任存储 ===' -ForegroundColor Cyan

$tmp = Join-Path $env:TEMP ('ahjing-' + [guid]::NewGuid().ToString('N') + '.cer')
Export-Certificate -Cert $cert -FilePath $tmp -Force | Out-Null

foreach ($store in @('Root', 'TrustedPublisher')) {
    $path = "Cert:\LocalMachine\$store"
    $already = Get-ChildItem $path | Where-Object { $_.Thumbprint -eq $cert.Thumbprint }
    if ($already) {
        Write-Host "  $store 已存在，跳过"
    } else {
        Import-Certificate -FilePath $tmp -CertStoreLocation $path | Out-Null
        Write-Host "  已加入 $store"
    }
}
Remove-Item $tmp -Force -ErrorAction SilentlyContinue

Write-Host '=== 3/3 签名 Pet.exe ===' -ForegroundColor Cyan

$sig = $null
try {
    $sig = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert `
        -TimestampServer 'http://timestamp.digicert.com' -ErrorAction Stop
} catch {
    Write-Host '  时间戳服务器失败，改为不带时间戳签名' -ForegroundColor Yellow
    $sig = Set-AuthenticodeSignature -FilePath $exe -Certificate $cert
}

Start-Sleep -Milliseconds 300
$check = Get-AuthenticodeSignature -FilePath $exe

Write-Host ''
Write-Host "签名状态：$($check.Status)" -ForegroundColor $(if ($check.Status -eq 'Valid') { 'Green' } else { 'Yellow' })
if ($check.SignerCertificate) {
    Write-Host "签名者：$($check.SignerCertificate.Subject)"
}

Write-Host ''
if ($check.Status -eq 'Valid') {
    Write-Host '完成。现在双击 Pet.exe 应该不会再被 SmartScreen 拦了。' -ForegroundColor Green
    Write-Host '（如果第一次还问，点一次「仍要运行」，之后就安静了。）'
} else {
    Write-Host '签名没通过校验，可能被别的东西改过文件。' -ForegroundColor Yellow
}

Write-Host ''
Read-Host '按回车关闭'
