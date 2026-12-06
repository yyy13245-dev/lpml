namespace LPML.Core.Update;

/// <summary>
/// 本发行版在更新序列里的位置。
/// <para>
/// <see cref="Num"/> 是唯一决定「要不要更新」的数字：服务端 update.json 的 num 严格大于
/// 本地记录（launcher.json → Update.CurrentNum）才算有更新。发版时两边必须一起改：
/// 这里改 Num，同时把 API 的 update.json 写成同一个数字，否则会出现「下完还是旧版」或
/// 「同版本反复提示更新」。
/// </para>
/// <para>
/// 本地记录不只看这个常量：启动时还会读发布包根目录 lpml-package.json 里的 num，
/// 取两者较大值写回配置，保证换版本安装（覆盖安装 / 别人给的包）后不会错判。
/// </para>
/// </summary>
public static class ReleaseInfo
{
    /// <summary>当前发行版号，与程序集版本、发布包命名保持一致。</summary>
    public const string Version = "v0.1.04";

    /// <summary>当前发行版的更新序号；0.1.03 为 5。</summary>
    public const int Num = 6;
}
