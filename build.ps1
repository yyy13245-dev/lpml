# LPML 构建脚本：WPF 与 Avalonia 两套界面并行，用 -Ui 选择
$ErrorActionPreference = "Stop"

param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    # 目标机没装 .NET 10 运行时时改为 $true
    [bool]$SelfContained = $false,

    # 选哪套界面：wpf（默认）/ avalonia / both
    [ValidateSet("wpf", "avalonia", "both")]
    [string]$Ui = "wpf",

    # 目标平台；在 Linux 上编 Avalonia 时改成 linux-x64
    [string]$Runtime = "win-x64"
)

$all = @(
    @{
        Name    = "WPF"
        Project = "src\LPML.App\LPML.App.csproj"
        Output  = "publish\$($Configuration.ToLower())"
    },
    @{
        Name    = "Avalonia"
        Project = "src\LPML.App.Avalonia\LPML.App.Avalonia.csproj"
        Output  = "publish\$($Configuration.ToLower())-avalonia"
    }
)

$targets = switch ($Ui) {
    "wpf" { $all[0] }
    "avalonia" { $all[1] }
    default { $all }
}

foreach ($target in $targets) {
    Write-Host ""
    Write-Host "发布 $($target.Name)（$Configuration / $Runtime / self-contained=$SelfContained）…" -ForegroundColor Cyan

    if (Test-Path $target.Output) { Remove-Item $target.Output -Recurse -Force }

    dotnet publish $target.Project `
        -c $Configuration `
        -r $Runtime `
        --self-contained $SelfContained `
        -o $target.Output

    if ($LASTEXITCODE -ne 0) { throw "发布失败：$($target.Name)" }

    Write-Host "完成：$($target.Output)" -ForegroundColor Green
}

Write-Host ""
Write-Host "首次运行后会在根目录生成：.minecraft\（游戏数据）与 LPML\（配置 / 缓存 / 日志 / 实例）。" -ForegroundColor Green
Write-Host "Avalonia 版第一次编译需要还原 Avalonia 包（约 40MB），会写 C:\Users\<你>\.nuget 缓存。" -ForegroundColor DarkGray
