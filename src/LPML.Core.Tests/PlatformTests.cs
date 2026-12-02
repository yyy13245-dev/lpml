using System.IO;
using LPML.Core;
using LPML.Core.Game;
using LPML.Core.Game.Models;
using Xunit;

namespace LPML.Core.Tests;

/// <summary>
/// 平台相关判断的基线用例。这些断言本身要能在 Windows 和 Linux 上都通过，
/// 所以在需要平台差异的地方一律用「当前平台」当期望值，而不是写死 windows。
/// </summary>
public sealed class PlatformTests
{
    [Fact]
    public void ExecutableFileName_MatchesCurrentPlatform()
    {
        var expected = OperatingSystem.IsWindows() ? "LPML.exe" : "LPML";
        Assert.Equal(expected, PlatformInfo.ExecutableFileName);
    }

    [Fact]
    public void IsProgramFile_OwnExecutable_IsTrue()
    {
        // 不能用 PlatformInfo.ExecutableFileName 拼路径：测试宿主不是 LPML 本体
        var path = Environment.ProcessPath;
        Assert.False(string.IsNullOrEmpty(path));
        Assert.True(PlatformInfo.IsProgramFile(path!));
    }

    [Fact]
    public void IsProgramFile_DataFile_IsFalse()
        => Assert.False(PlatformInfo.IsProgramFile(Path.Combine(AppContext.BaseDirectory, "LPML.Core.dll")));

    [Fact]
    public void SystemMemory_ReportsPlausibleTotal()
    {
        var total = SystemMemory.TotalPhysicalBytes;
        Assert.True(total > 256L * 1024 * 1024, $"物理内存总量应当大于 256MB，实际 {total}");
    }

    [Fact]
    public void RuleEvaluator_AcceptsCurrentOsName()
    {
        var rules = new[]
        {
            new Rule { Action = "allow", Os = new OsCondition { Name = MavenHelper.CurrentOsName() } }
        };
        Assert.True(RuleEvaluator.IsAllowed(rules));
    }

    [Fact]
    public void RuleEvaluator_RejectsOtherOsName()
    {
        // 取一个当前平台之外的 os 名：Windows 上用 linux，其它平台用 windows
        var other = OperatingSystem.IsWindows() ? "linux" : "windows";
        var rules = new[]
        {
            new Rule { Action = "allow", Os = new OsCondition { Name = other } }
        };
        Assert.False(RuleEvaluator.IsAllowed(rules));
    }

    [Fact]
    public void RuleEvaluator_NoRules_IsAllowed()
        => Assert.True(RuleEvaluator.IsAllowed(null));
}
