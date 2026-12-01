# 删除之前装进去的自签名证书。
#
# 会清掉三处：
#   LocalMachine\My               （带私钥的那张）
#   LocalMachine\Root             （受信任的根）
#   LocalMachine\TrustedPublisher （受信任的发布者）
# 以及 CurrentUser 下同名的残留。
#
# 需要管理员权限。双击同目录的「删证书.bat」会自动申请提权。

$ErrorActionPreference = 'Continue'

$subjectNeedle = 'AhJing Desktop Pet'
$stores = @(
    'Cert:\LocalMachine\My',
    'Cert:\LocalMachine\Root',
    'Cert:\LocalMachine\TrustedPublisher',
    'Cert:\CurrentUser\My',
    'Cert:\CurrentUser\Root',
    'Cert:\CurrentUser\TrustedPublisher'
)

$isAdmin = ([Security.Principal.WindowsPrincipal] `
    [Security.Principal.WindowsIdentity]::GetCurrent()
).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    Write-Host ''
    Write-Host '需要管理员权限，请双击「删证书.bat」。' -ForegroundColor Red
    Write-Host ''
    Read-Host '按回车关闭'
    exit 1
}

Write-Host '=== 查找并删除自签名证书 ===' -ForegroundColor Cyan
$removed = 0

foreach ($store in $stores) {
    if (-not (Test-Path $store)) { continue }
    $hits = Get-ChildItem $store -ErrorAction SilentlyContinue |
            Where-Object { $_.Subject -like "*$subjectNeedle*" }
    foreach ($c in $hits) {
        try {
            Remove-Item -Path $c.PSPath -Force -ErrorAction Stop
            Write-Host "  已删除 $store  $($c.Thumbprint)" -ForegroundColor Green
            $removed++
        } catch {
            Write-Host "  删除失败 $store  $($c.Thumbprint)：$($_.Exception.Message)" -ForegroundColor Yellow
        }
    }
}

Write-Host ''
if ($removed -eq 0) {
    Write-Host '没找到这张证书，可能已经删过了。' -ForegroundColor Yellow
} else {
    Write-Host "共删除 $removed 条。" -ForegroundColor Green
    Write-Host 'Pet.exe 上的签名会变成"不受信任"，但不影响运行。'
}

Write-Host ''
Read-Host '按回车关闭'
