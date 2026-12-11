<#
.SYNOPSIS
  把 unity-bridge 安装到指定的 Unity / 团结引擎工程。

.DESCRIPTION
  复制 UnityPlugin/*.cs 到 <Project>\Assets\Editor\，并在控制台打印下一步。

.EXAMPLE
  .\install.ps1 -Project "E:\unitywork\003"

.EXAMPLE
  .\install.ps1 -Project "E:\unitywork\003" -Force   # 覆盖已存在的文件
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Project,

    [switch]$Force
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path (Join-Path $Project 'Assets'))) {
    throw "不是有效的 Unity 工程（找不到 Assets 目录）: $Project"
}

$src  = Join-Path $PSScriptRoot 'UnityPlugin'
$dest = Join-Path $Project 'Assets\Editor'

if (-not (Test-Path $dest)) {
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
}

$files = Get-ChildItem $src -Filter '*.cs' -File
if (-not $files) { throw "没找到 UnityPlugin/*.cs" }

foreach ($f in $files) {
    $target = Join-Path $dest $f.Name
    if ((Test-Path $target) -and -not $Force) {
        Write-Host "skip (exists): $($f.Name)  — 用 -Force 覆盖"
        continue
    }
    Copy-Item $f.FullName $target -Force
    Write-Host "installed: $($f.Name)"
}

Write-Host ''
Write-Host "下一步：" -ForegroundColor Cyan
Write-Host "  1. 打开工程，等它编译完"
Write-Host "  2. 检查 Library\DshUnityMcp\hello.txt 是否出现"
Write-Host "  3. node cli\bridge-client.mjs ping --project `"$Project`""
