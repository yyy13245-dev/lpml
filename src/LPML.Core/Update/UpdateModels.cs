using System.Text.Json.Serialization;

namespace LPML.Core.Update;

/// <summary>
/// lpml.pages.dev/api/v1/lpml/update.json 的字段。
/// 键名是 snake_case，必须显式标注，PropertyNamingPolicy 不会把下划线去掉。
/// </summary>
public sealed class UpdateManifest
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("id")] public string Id { get; set; } = "";

    /// <summary>更新总顺序；启动器只认 num 严格更大的清单。</summary>
    [JsonPropertyName("num")] public int Num { get; set; }

    /// <summary>带 .NET 运行时的整包下载地址（两条线路）。</summary>
    [JsonPropertyName("have_runtime_down")] public List<string> HaveRuntimeDown { get; set; } = new();
    [JsonPropertyName("have_runtime_sha256")] public string HaveRuntimeSha256 { get; set; } = "";

    /// <summary>不带运行时的整包下载地址（两条线路）。自动模式下当前安装不带运行时时用它。</summary>
    [JsonPropertyName("no_runtime_down")] public List<string> NoRuntimeDown { get; set; } = new();
    [JsonPropertyName("no_runtime_sha256")] public string NoRuntimeSha256 { get; set; } = "";

    /// <summary>
    /// 全维度包清单：渲染器 / 系统 / 架构 / 运行时 / 单文件。
    /// 由发布流程生成，随 update.json 一起下发；旧版清单没有这个字段时回退到上面两组 URL。
    /// </summary>
    [JsonPropertyName("packages")] public List<UpdatePackage> Packages { get; set; } = new();

    [JsonPropertyName("update_name_zh")] public string UpdateNameZh { get; set; } = "";
    [JsonPropertyName("update_name_en")] public string UpdateNameEn { get; set; } = "";
    [JsonPropertyName("update_introduce_zh")] public string UpdateIntroduceZh { get; set; } = "";
    [JsonPropertyName("update_introduce_en")] public string UpdateIntroduceEn { get; set; } = "";

    /// <summary>完整更新详情（Markdown）地址，中文 / 英文各一份，供「查看更新详情」展示。</summary>
    [JsonPropertyName("readme_zh")] public string ReadmeZh { get; set; } = "";
    [JsonPropertyName("readme_en")] public string ReadmeEn { get; set; } = "";

    [JsonPropertyName("github")] public string Github { get; set; } = "";

    /// <summary>false 表示服务端暂停推送。</summary>
    [JsonPropertyName("have")] public bool Have { get; set; } = true;

    /// <summary>1 = 必须更新（弹窗不能关），2 = 重要更新，3 = 可选更新。</summary>
    [JsonPropertyName("important")] public int Important { get; set; } = 3;
}

/// <summary>
/// update.json packages 数组里的一项：一个具体发布包的维度与下载地址。
/// 字段名与发布包内 lpml-package.json、webpage 的 packages.json 完全一致。
/// </summary>
public sealed class UpdatePackage
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("renderer")] public string Renderer { get; set; } = "";
    [JsonPropertyName("os")] public string Os { get; set; } = "";
    [JsonPropertyName("arch")] public string Arch { get; set; } = "";
    [JsonPropertyName("runtime")] public bool Runtime { get; set; }
    [JsonPropertyName("singlefile")] public bool SingleFile { get; set; }
    [JsonPropertyName("package")] public string Package { get; set; } = "";
    [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
    [JsonPropertyName("sha1")] public string Sha1 { get; set; } = "";
    [JsonPropertyName("md5")] public string Md5 { get; set; } = "";
    [JsonPropertyName("urls")] public List<string> Urls { get; set; } = new();
}

/// <summary>
/// 发布包根目录 lpml-package.json 的内容：当前安装的身份。
/// 自更新时读它确定自己是什么渲染器/平台/架构/运行时/单文件，再从清单里挑同类新包。
/// </summary>
public sealed class PackageIdentity
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";

    /// <summary>
    /// 本包对应的更新序号。启动时用它校正本地记录的 num，
    /// 避免「装了新版本但配置还是旧 num」导致同版本反复提示更新。
    /// 旧包没有这个字段时为 0，按「无需校正」处理。
    /// </summary>
    [JsonPropertyName("num")] public int Num { get; set; }

    [JsonPropertyName("renderer")] public string Renderer { get; set; } = "";
    [JsonPropertyName("os")] public string Os { get; set; } = "";
    [JsonPropertyName("arch")] public string Arch { get; set; } = "";
    [JsonPropertyName("runtime")] public bool Runtime { get; set; }
    [JsonPropertyName("singlefile")] public bool SingleFile { get; set; }
    [JsonPropertyName("package")] public string Package { get; set; } = "";
}

/// <summary>一次检查的结果：原始清单字节、验签通过的签名文件名、本地化的更新说明正文。</summary>
public sealed class UpdateCheckResult
{
    public UpdateManifest Manifest { get; set; } = new();
    public byte[] Raw { get; set; } = Array.Empty<byte>();
    public string SignatureName { get; set; } = "";

    /// <summary>更新窗口正文（跟随界面语言）。</summary>
    public string Introduce { get; set; } = "";

    /// <summary>「查看更新详情」用的中文全文 Markdown；为空时回退到 <see cref="Introduce"/>。</summary>
    public string ReadmeZh { get; set; } = "";

    /// <summary>「查看更新详情」用的英文全文 Markdown；为空时回退到 <see cref="Introduce"/>。</summary>
    public string ReadmeEn { get; set; } = "";

    public string DisplayName(bool chinese)
        => chinese
            ? (string.IsNullOrWhiteSpace(Manifest.UpdateNameZh) ? Manifest.Id : Manifest.UpdateNameZh)
            : (string.IsNullOrWhiteSpace(Manifest.UpdateNameEn) ? Manifest.Id : Manifest.UpdateNameEn);

    /// <summary>按语言取详情正文，中英文都缺时返回空串。</summary>
    public string Detail(bool chinese)
    {
        var primary = chinese ? ReadmeZh : ReadmeEn;
        if (!string.IsNullOrWhiteSpace(primary)) return primary;
        var other = chinese ? ReadmeEn : ReadmeZh;
        if (!string.IsNullOrWhiteSpace(other)) return other;
        return Introduce ?? "";
    }
}

/// <summary>
/// 写在 cache\update-*\lpml-update-stage.json 里的接力信息。
/// 命令行参数优先；这个文件是「按位置检测到自己是更新过程程序」的兜底。
/// </summary>
public sealed class UpdateStageInfo
{
    public string Target { get; set; } = "";
    public string Source { get; set; } = "";
    public string Cleanup { get; set; } = "";
    public int Pid { get; set; }
    public int Num { get; set; }
    public string Id { get; set; } = "";
    public string Exe { get; set; } = PlatformInfo.ExecutableFileName;
}

/// <summary>一次成功的下载 + 解压：暂存目录、新程序目录、可执行文件名。</summary>
public sealed class UpdateStagePackage
{
    public string StageDirectory { get; set; } = "";
    public string SourceDirectory { get; set; } = "";
    public string ExecutableName { get; set; } = PlatformInfo.ExecutableFileName;
}

public sealed class UpdateException : Exception
{
    public UpdateException(string message) : base(message) { }
    public UpdateException(string message, Exception inner) : base(message, inner) { }
}
