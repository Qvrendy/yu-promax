# 把当前仓库导出成"公开版"并强推到 GitHub。
#
# 公开版 = 完整版去掉两套有版权顾虑的素材（DeepSeek logo 衍生、拉普兰德同人立绘），
# 并换上 README.public.md（三个形象的说明）。
#
# 用法：双击运行，或者
#   powershell -ExecutionPolicy Bypass -File .\工具\发布公开版.ps1
#
# 需要：VPN/代理开着（git 要连 github.com）。

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$repo = 'Qvrendy/yu-promax'
$gh = 'D:\gh\bin\gh.exe'
$ca = 'D:\Git\ucrt64\etc\ssl\certs\ca-bundle.crt'

function Fail($msg) {
    Write-Host ''
    Write-Host "× $msg" -ForegroundColor Red
    Write-Host ''
    Read-Host '按回车关闭'
    exit 1
}

Write-Host '=== 1/4 复制工作区 ===' -ForegroundColor Cyan
$tmp = Join-Path $env:TEMP ('yupromax-pub-' + [guid]::NewGuid().ToString('N'))
Copy-Item $root $tmp -Recurse -Force
Remove-Item (Join-Path $tmp '.git') -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "  $tmp"

Write-Host '=== 2/4 剔除受限素材 ===' -ForegroundColor Cyan
foreach ($p in @('art\ds', 'art\lp', 'shots\ds-skin.png', 'shots\lappland.png')) {
    $full = Join-Path $tmp $p
    if (Test-Path $full) {
        Remove-Item $full -Recurse -Force
        Write-Host "  删除 $p"
    }
}

$pubReadme = Join-Path $tmp 'README.public.md'
if (-not (Test-Path $pubReadme)) { Fail '找不到 README.public.md' }
Copy-Item $pubReadme (Join-Path $tmp 'README.md') -Force
Remove-Item $pubReadme -Force
Write-Host '  README 换成公开版'

Write-Host '=== 3/4 生成干净的提交 ===' -ForegroundColor Cyan
Push-Location $tmp
try {
    & git init -q -b main
    & git add -A
    $msg = @'
鱼ProMax 桌宠：透明置顶的 Windows 桌面宠物

一个常驻桌面的小东西。透明、置顶、不进任务栏、可调大小、可锁定。

- 三个形象（Q版 / 等身 / 冬装），位图素材，形象按 art/ 下的素材自动出现
- 动作：坐、看书、喝饮料、抱玩偶、欢呼、睡觉、转身、沿任务栏走动
- 交互：点击跳 + 表情气泡 / 对话，拖拽掉落，滚轮调大小，脚下控制条
- 眨眼靠独立眼睛层（仅冬装素材具备）
- 零依赖编译：系统自带 csc 4.8，不需要 .NET SDK
- 未包含任何第三方 logo 衍生或同人立绘素材
'@
    & git -c user.name='Qiuru' -c user.email='qvrendy@outlook.com' commit -q -m $msg
    if ($LASTEXITCODE -ne 0) { Fail '提交失败' }

    $count = (& git ls-files | Measure-Object).Count
    $bad = & git ls-files | Where-Object { $_ -match 'art/ds|art/lp|ds-skin|lappland\.png' }
    if ($bad) { Fail ("文件清单里还有受限素材：`n" + ($bad -join "`n")) }
    Write-Host "  提交完成，$count 个文件，无受限素材"

    Write-Host '=== 4/4 强推 ===' -ForegroundColor Cyan
    $tok = (& $gh auth token 2>$null)
    $tok = "$tok".Trim()
    if ([string]::IsNullOrWhiteSpace($tok)) { Fail '拿不到 gh token，先 gh auth login' }

    $url = "https://x-access-token:$tok@github.com/$repo.git"
    & git -c "http.sslBackend=openssl" -c "http.sslCAInfo=$ca" -c "credential.helper=" `
        push --force $url main:main
    if ($LASTEXITCODE -ne 0) {
        Fail '推送失败。多半是代理没开：先把 VPN 打开再跑一次。'
    }
    Write-Host ''
    Write-Host "完成：https://github.com/$repo" -ForegroundColor Green
}
finally {
    Pop-Location
    Remove-Item $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
Read-Host '按回车关闭'
