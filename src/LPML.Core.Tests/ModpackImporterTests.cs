using System.IO;
using LPML.Core.Integration;
using Xunit;

namespace LPML.Core.Tests;

/// <summary>
/// 整合包解压路径校验。这里的用例锁住一次真实漏洞：
/// 只比较 `full.StartsWith(root)` 时，目标是 "...\pack" 而条目写 "...\pack-evil\x"，
/// 前缀能通过，等于把文件写到了实例目录之外。
/// </summary>
public sealed class ModpackImporterTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "lpml-test", "pack");

    [Fact]
    public void IsSafePath_ChildFile_IsAllowed()
        => Assert.True(ModpackImporter.IsSafePath(Root, Path.Combine(Root, "mods", "example.jar")));

    [Fact]
    public void IsSafePath_DeepChildDirectory_IsAllowed()
        => Assert.True(ModpackImporter.IsSafePath(Root, Path.Combine(Root, "config", "a", "b", "c.toml")));

    [Fact]
    public void IsSafePath_SiblingDirectorySharingPrefix_IsRejected()
        => Assert.False(ModpackImporter.IsSafePath(Root, Path.Combine(Root + "-evil", "example.jar")));

    [Theory]
    [InlineData("..")]
    [InlineData("../evil.jar")]
    [InlineData("../../evil.jar")]
    public void IsSafePath_ParentTraversal_IsRejected(string relative)
        => Assert.False(ModpackImporter.IsSafePath(Root, Path.GetFullPath(Path.Combine(Root, relative))));

    [Fact]
    public void IsSafePath_RootItself_IsRejected()
        => Assert.False(ModpackImporter.IsSafePath(Root, Root));

    [Fact]
    public void IsSafePath_TrailingSeparatorOnRoot_StillAllowsChild()
        => Assert.True(ModpackImporter.IsSafePath(
            Root + Path.DirectorySeparatorChar,
            Path.Combine(Root, "mods", "example.jar")));
}
