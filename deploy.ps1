#Requires -Version 7.0
<#
.SYNOPSIS
    一键更新本机部署目录：编译 → 停止旧进程 → 覆盖目标目录 → 通过启动器重启。

.DESCRIPTION
    发布先落到临时目录，成功后才停止程序并覆盖目标目录，
    避免"编译到一半失败、旧版本又已被删掉"的尴尬。
    启动走 SysPulseLauncher.exe（计划任务提权），所以不会弹 UAC。

.PARAMETER Target
    部署目录，默认 E:\software\SysPulse

.PARAMETER NoRestart
    只更新文件，不重启程序

.EXAMPLE
    .\deploy.ps1

.EXAMPLE
    .\deploy.ps1 -Target 'D:\apps\SysPulse' -NoRestart
#>
param(
    [string]$Target = 'E:\software\SysPulse',
    [switch]$NoRestart
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$stage = Join-Path $env:TEMP ('syspulse-deploy-' + [guid]::NewGuid().ToString('N').Substring(0, 8))

function Write-Step([string]$text) {
    Write-Host "==> $text" -ForegroundColor Cyan
}

try {
    Write-Step '编译主程序与启动器（输出到临时目录）'
    dotnet publish (Join-Path $repo 'SysPulse.csproj') -c Release -r win-x64 `
        --self-contained false -p:UseAdminManifest=true -o $stage | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '主程序发布失败' }

    dotnet publish (Join-Path $repo 'SysPulse.Launcher\SysPulseLauncher.csproj') -c Release -r win-x64 `
        --self-contained false -o $stage | Out-Host
    if ($LASTEXITCODE -ne 0) { throw '启动器发布失败' }

    Write-Step '停止正在运行的 SysPulse'
    $running = Get-Process SysPulse -ErrorAction SilentlyContinue
    if ($running) {
        try {
            $running | Stop-Process -Force
            Start-Sleep -Milliseconds 900
        }
        catch {
            throw '停止进程失败：请用“以管理员身份运行”打开 PowerShell，或先从托盘菜单退出程序后重试'
        }
    }
    else {
        Write-Host '    （当前没有在运行）'
    }

    Write-Step "覆盖部署目录 $Target"
    if (-not (Test-Path $Target)) {
        New-Item -ItemType Directory -Path $Target -Force | Out-Null
    }
    Copy-Item -Path (Join-Path $stage '*') -Destination $Target -Recurse -Force

    if (-not $NoRestart) {
        Write-Step '通过启动器重启（免 UAC）'
        Start-Process (Join-Path $Target 'SysPulseLauncher.exe') -Wait
        Start-Sleep -Seconds 2
        $started = Get-Process SysPulse -ErrorAction SilentlyContinue
        if ($started) {
            Write-Host ("==> 已启动，PID={0}" -f $started.Id) -ForegroundColor Green
        }
        else {
            Write-Warning '没有检测到 SysPulse 进程，请手动启动'
        }
    }

    Write-Host '==> 部署完成' -ForegroundColor Green
}
catch {
    Write-Host ("==> 失败：{0}" -f $_.Exception.Message) -ForegroundColor Red
    exit 1
}
finally {
    if (Test-Path $stage) {
        Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
    }
}
