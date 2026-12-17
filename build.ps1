# 编译 UWF 教师控制台（不依赖 Visual Studio，使用系统自带的 .NET Framework 编译器）
# 用法：
#   powershell -ExecutionPolicy Bypass -File .\build.ps1              编译 + 签名，版本号自动 +1
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -Package     同上，并打包 dist\UWFtool-v<版本>（含 zip）
#   powershell -ExecutionPolicy Bypass -File .\build.ps1 -Version 4.2.0   显式指定版本号（不自动 +1）
param(
    [switch]$Package,
    [switch]$Installer,
    [string]$Version
)

$ErrorActionPreference = 'Stop'

$root = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Path }
$src  = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
if (-not (Test-Path $csc)) { throw '找不到 .NET Framework 4.x 的 csc.exe' }

New-Item -ItemType Directory -Force -Path $dist | Out-Null

# ---------------------------------------------------------------- 版本号
# 不指定 -Version 时自动把第三段 +1（4.1.1 -> 4.1.2 -> 4.1.3 …），
# 每次打包都有新版本号，不用手工改 AssemblyInfo.cs；界面里的 v4.1.2 也跟着变。
$asmPath = Join-Path $src 'AssemblyInfo.cs'
$asm = [System.IO.File]::ReadAllText($asmPath, [System.Text.Encoding]::UTF8)
$m = [regex]::Match($asm, 'AssemblyVersion\("(\d+)\.(\d+)\.(\d+)\.(\d+)"\)')
if (-not $m.Success) { throw "AssemblyInfo.cs 里找不到 AssemblyVersion（$asmPath）" }
$oldVer = '{0}.{1}.{2}' -f $m.Groups[1].Value, $m.Groups[2].Value, $m.Groups[3].Value
if ($Version -and $Version.Trim().Length -gt 0) {
    $newVer = $Version.Trim().TrimStart('v')
} else {
    $newVer = '{0}.{1}.{2}' -f $m.Groups[1].Value, $m.Groups[2].Value, ([int]$m.Groups[3].Value + 1)
}
$asm = $asm -replace 'AssemblyVersion\("[\d\.]+"\)', ('AssemblyVersion("' + $newVer + '.0")')
$asm = $asm -replace 'AssemblyFileVersion\("[\d\.]+"\)', ('AssemblyFileVersion("' + $newVer + '.0")')
[System.IO.File]::WriteAllText($asmPath, $asm, (New-Object System.Text.UTF8Encoding($true)))
Write-Host ('version : ' + $oldVer + ' -> ' + $newVer)

$out = Join-Path $dist 'UWFtool.exe'
$files = Get-ChildItem -Path $src -Filter *.cs | ForEach-Object { $_.FullName }

# WPF 程序集在 GAC，csc 用简单名解析不到，这里按 GAC 目录解析完整路径
function Resolve-GacDll([string]$name) {
    foreach ($gac in @("$env:WINDIR\Microsoft.NET\assembly\GAC_64", "$env:WINDIR\Microsoft.NET\assembly\GAC_32", "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL")) {
        $hit = Get-ChildItem -Path $gac -Recurse -Filter "$name.dll" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($hit) { return $hit.FullName }
    }
    throw "GAC 里找不到 $name.dll（需要 .NET Framework 4.x）"
}

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/platform:anycpu',
    '/optimize+',
    '/codepage:65001',
    "/win32manifest:$src\app.manifest",
    "/out:$out",
    '/r:System.dll',
    '/r:System.Core.dll',
    '/r:System.Management.dll',
    '/r:System.ServiceProcess.dll',
    ('/r:' + (Resolve-GacDll 'WindowsBase')),
    ('/r:' + (Resolve-GacDll 'PresentationCore')),
    ('/r:' + (Resolve-GacDll 'PresentationFramework')),
    ('/r:' + (Resolve-GacDll 'System.Xaml')),
    # 应用内更新：Updater 用 ZipFile 解压更新包
    ('/r:' + (Resolve-GacDll 'System.IO.Compression')),
    ('/r:' + (Resolve-GacDll 'System.IO.Compression.FileSystem'))
) + $files

$icon = Join-Path $root 'assets\app.ico'
if (Test-Path $icon) { $cscArgs = @("/win32icon:$icon") + $cscArgs }

# 界面内嵌 logo（LogoView 显示用）：优先 256px 压缩版，缺了就退回原图
$logoRes = "$root\assets\logo-256.png"
if (-not (Test-Path -LiteralPath $logoRes)) { $logoRes = "$root\assets\logo.png" }
if (Test-Path -LiteralPath $logoRes) { $cscArgs = @("/resource:$logoRes,logo.png") + $cscArgs }

# 「关于」页的赞赏码（图片内嵌进 exe，单文件分发）
$donateRes = "$root\assets\donate.jpg"
if (Test-Path -LiteralPath $donateRes) { $cscArgs = @("/resource:$donateRes,donate.jpg") + $cscArgs }

& $csc $cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码 $LASTEXITCODE" }

# 渲染层已迁移 WPF：不再引用 CSkin / WinForms / System.Drawing，单 exe 零外部依赖

# ---------------------------------------------------------------- 签名
# 目标：UAC 上显示发布者「小可」，而不是“未知发布者”。
# 三个条件缺一不可：
#   1. exe 带 Authenticode 签名；
#   2. 那张证书在「受信任的根证书颁发机构」里（否则证书链不成立 -> 未知发布者）；
#   3. 那张证书在「受信任的发布者」里。
# 另外每次编译都必须复用同一张证书：重新生成会让之前的信任全部作废，UAC 又变回“未知”。
# 注意：脚本里不写中文，避免 ps1 编码把证书名弄乱；「小可」用字符码拼出。
$cn = 'CN=' + [string][char]0x5C0F + [string][char]0x53EF

$cert = Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert -ErrorAction SilentlyContinue |
        Where-Object { $_.Subject -eq $cn -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } |
        Sort-Object NotAfter -Descending |
        Select-Object -First 1

if (-not $cert) {
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $cn -FriendlyName 'UWFtoolSigner' `
             -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(10) `
             -KeyExportPolicy Exportable
    Write-Host ('signer created: ' + $cert.Subject + '  ' + $cert.Thumbprint)
} else {
    Write-Host ('signer reused : ' + $cert.Subject + '  ' + $cert.Thumbprint)
}

# 1) 签名（优先带时间戳：证书过期后签名仍然有效；无网络时退化为不带时间戳）
$sig = $null
try {
    $sig = Set-AuthenticodeSignature -FilePath $out -Certificate $cert -HashAlgorithm SHA256 `
           -TimestampServer 'http://timestamp.digicert.com'
} catch {
    Write-Host ('timestamp failed, signing without it: ' + $_.Exception.Message)
}
if (-not $sig -or -not $sig.SignerCertificate) {
    $sig = Set-AuthenticodeSignature -FilePath $out -Certificate $cert -HashAlgorithm SHA256
}

# 2) 导出公钥证书，方便拷到别的电脑上手动信任
$cerPath = Join-Path $dist 'UWFtool.cer'
Export-Certificate -Cert $cert -FilePath $cerPath -Force | Out-Null

# 3) 装进受信任存储（幂等：重复执行只是刷新同一条记录）
#    certutil -addstore 比 X509Store.Add 可靠：不会因为弹窗被点“否”而静默失败
foreach ($store in @('Root', 'TrustedPublisher')) {
    $log = certutil -user -addstore -f $store $cerPath 2>&1
    if ($LASTEXITCODE -ne 0) { Write-Host ('trust (user ' + $store + ') failed: ' + ($log -join ' ')) }
}

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if ($isAdmin) {
    # 本机存储：换 Windows 账号 / 别的管理员登录也照样识别发布者
    foreach ($store in @('Root', 'TrustedPublisher')) {
        $log = certutil -addstore -f $store $cerPath 2>&1
        if ($LASTEXITCODE -ne 0) { Write-Host ('trust (machine ' + $store + ') failed: ' + ($log -join ' ')) }
    }
}

# 4) 校验：状态必须是 Valid，UAC 才会显示发布者
$check = Get-AuthenticodeSignature -FilePath $out
Write-Host ('sign status   : ' + $check.Status + '    signer: ' + ($check.SignerCertificate.Subject))
if ($check.Status -ne 'Valid') {
    Write-Host 'WARNING: signature is still not trusted. Run tools\trust-publisher.cmd as administrator once, then check again.'
    Write-Host ('         detail: ' + $check.StatusMessage)
}

Write-Host "已生成：$out"
Get-Item $out, $cerPath | Select-Object Name, Length, LastWriteTime | Format-List

# ---------------------------------------------------------------- 打包（可选）
if ($Package) {
    # 4.1.1.0 -> 4.1.1：装配版本最后一位固定是 0，不必出现在目录名里
    $ver = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($out).FileVersion -replace '\.0$', ''
    $pkg = Join-Path $dist ('UWFtool-v' + $ver)
    if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $pkg | Out-Null
    Copy-Item $out (Join-Path $pkg 'UWFtool.exe') -Force
    Copy-Item $cerPath (Join-Path $pkg 'UWFtool.cer') -Force
    foreach ($doc in @('README.md', '快速上手.txt')) {
        $p = Join-Path $root $doc
        if (Test-Path $p) { Copy-Item $p (Join-Path $pkg $doc) -Force }
    }
    # 信任发布者：cmd 只是外壳，真正干活的是同目录的 trust-publisher.ps1，两个都要带上
    $trust = Join-Path $root 'tools\trust-publisher.cmd'
    if (Test-Path $trust) { Copy-Item $trust (Join-Path $pkg '信任发布者.cmd') -Force }
    $trustPs1 = Join-Path $root 'tools\trust-publisher.ps1'
    if (Test-Path $trustPs1) { Copy-Item $trustPs1 (Join-Path $pkg 'trust-publisher.ps1') -Force }
    $zip = Join-Path $dist ('UWFtool-v' + $ver + '.zip')
    if (Test-Path $zip) { Remove-Item $zip -Force }
    Compress-Archive -Path (Join-Path $pkg '*') -DestinationPath $zip -Force
    Write-Host ('package: ' + $pkg)
    Write-Host ('zip    : ' + $zip)
}

# ---------------------------------------------------------------- 安装包（Inno Setup）
if ($Installer) {
    $ver = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($out).FileVersion -replace '\.0$', ''

    # 找 Inno Setup 编译器：优先用 D:\ibuild 里已经备好的，其次本机安装版
    $iscc = @(
        'D:\ibuild\inno-setup\InnoSetup6\ISCC.exe',
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) {
        Write-Host 'Inno Setup not found, installing via winget...'
        & winget install --id JRSoftware.InnoSetup -e --silent --accept-source-agreements --accept-package-agreements 2>&1 | Out-Host
        $iscc = @(
            "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
        ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    }
    if (-not $iscc) { throw 'Inno Setup 6 没有装好：请手动安装后重跑（或检查 winget 是否可用）。' }

    # 生成 .iss（固定 AppId：升级安装共享同一卸载记录；安装时静默信任发布者证书）
    $iss = @"
#define MyAppName "UWF 教师控制台"
#define MyAppVersion "$ver"

[Setup]
AppId={{7C1A2E9D-4F6B-4E52-9A18-3F5D2B8C9A01}
AppName={#MyAppName}
AppVerName={#MyAppName} v{#MyAppVersion}
DefaultDirName={autopf}\UWFTool
; Inno 6.3+ 对 {autopf} 开头的默认目录会隐藏“选择安装位置”页，这里显式关掉，让老师能自选盘符
DisableDirPage=no
DefaultGroupName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher=XiaoKe
OutputDir=dist
OutputBaseFilename=UWFtool-Setup-v{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
SetupIconFile=assets\app.ico
UninstallDisplayIcon={app}\UWFtool.exe
Uninstallable=yes
; 安装向导展示许可协议页
LicenseFile=LICENSE.txt
; 覆盖安装时用 Restart Manager 关掉还在运行的旧版，避免文件被占用导致替换失败
CloseApplications=force
RestartApplications=no

[Languages]
; 安装向导整体简中化（语言文件来自 D:\ibuild 备好的 InnoSetup6\Languages）
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
; 桌面快捷方式做成可选任务，向导里让用户自己勾选（默认勾上，不想用桌面图标的可以取消）
Name: "desktopicon"; Description: "创建桌面快捷方式(&D)"; GroupDescription: "附加图标："

[Files]
Source: "dist\UWFtool.exe"; DestDir: "{app}"
Source: "dist\UWFtool.cer"; DestDir: "{app}"
Source: "LICENSE.txt"; DestDir: "{app}"
Source: "README.md"; DestDir: "{app}"; Flags: skipifsourcedoesntexist
Source: "快速上手.txt"; DestDir: "{app}"; Flags: skipifsourcedoesntexist
Source: "tools\trust-publisher.cmd"; DestDir: "{app}"; DestName: "信任发布者.cmd"
Source: "tools\trust-publisher.ps1"; DestDir: "{app}"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\UWFtool.exe"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\UWFtool.exe"; Tasks: desktopicon

[Run]
; 静默信任发布者证书：让 UAC 显示发布者「小可」
Filename: "certutil"; Parameters: "-user -addstore TrustedPublisher ""{app}\UWFtool.cer"""; Flags: runhidden
Filename: "certutil"; Parameters: "-user -addstore Root ""{app}\UWFtool.cer"""; Flags: runhidden
; 不能加 skipifsilent：自动更新走 /SILENT 静默安装，加了就装完不启动，用户以为更新失败。
; 必须加 runascurrentuser（以安装器的提权身份启动）：postinstall 默认按原用户启动，
; 程序 manifest 要求管理员，直接 CreateProcess 会报 740“请求的操作需要提升”。
Filename: "{app}\UWFtool.exe"; Description: "启动 {#MyAppName}"; Flags: nowait postinstall runascurrentuser

[UninstallDelete]
Type: files; Name: "{app}\UWFtool.cer"
"@
    $issPath = Join-Path $root 'installer.iss'
    [System.IO.File]::WriteAllText($issPath, $iss, (New-Object System.Text.UTF8Encoding($true)))
    & $iscc $issPath
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup 编译失败，退出码 $LASTEXITCODE" }
    # Setup.exe 也要签名：否则安装它的 UAC 弹窗显示“未知发布者”
    $setupExe = Join-Path $dist ('UWFtool-Setup-v' + $ver + '.exe')
    if (Test-Path $setupExe) {
        $sigSetup = Set-AuthenticodeSignature -FilePath $setupExe -Certificate $cert -HashAlgorithm SHA256
        Write-Host ('setup sign  : ' + $sigSetup.Status)
    }
    Write-Host ('installer: ' + $setupExe)
}
