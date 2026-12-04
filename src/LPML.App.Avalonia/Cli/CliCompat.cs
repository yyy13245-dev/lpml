using LPML.Core;
using LPML.Core.Auth;
using LPML.Core.Instances;
using LPML.Core.Launch;

// WPF 版的命令行实现（CliRunner / CliAgreement / ReplConsole …）在 Avalonia 工程里
// 是直接链接编译的，为的是同一份代码在两个 UI 上行为完全一致。
// 它引用到 WPF 侧的三个很小的东西：App.Services.Lang、App.Windows.AgreementWindow、
// App.App.CliLogHook。下面各给一个薄适配层，命令行代码本身一个字都不用改。
namespace LPML.App.Services
{
    /// <summary>命令行代码里的 Lang.T / Lang.F：转发到 Avalonia 的词条表。</summary>
    internal static class Lang
    {
        public static string Current => LPML.App.Avalonia.Localization.Lang.Current;

        public static string T(string key) => LPML.App.Avalonia.Localization.Lang.T(key);

        public static string F(string key, params object[] args)
            => LPML.App.Avalonia.Localization.Lang.F(key, args);
    }

    /// <summary>
    /// 命令行里的 new GameLaunchService(ctx)：WPF 版构造只接上下文，
    /// 这里补上 Avalonia 实现需要的会话对象，其余属性 / 事件原样转发。
    /// </summary>
    internal sealed class GameLaunchService
    {
        private readonly LPML.App.Avalonia.Services.GameLaunchService _inner;

        public GameLaunchService(LauncherContext context)
            => _inner = new LPML.App.Avalonia.Services.GameLaunchService(
                context, new LPML.App.Avalonia.Services.GameSessionService(context));

        /// <summary>无界面模式：不建日志窗口、不弹提示、不往 Dispatcher 排队。</summary>
        public bool Headless
        {
            get => _inner.Headless;
            set => _inner.Headless = value;
        }

        /// <summary>本次启动使用的账户；为空则用设置里选中的那个。</summary>
        public Account? AccountOverride
        {
            get => _inner.AccountOverride;
            set => _inner.AccountOverride = value;
        }

        public event EventHandler<string>? StatusChanged
        {
            add => _inner.StatusChanged += value;
            remove => _inner.StatusChanged -= value;
        }

        public Task<LaunchResult> LaunchAsync(GameInstance instance, bool debugMode,
            CancellationToken token)
            => _inner.LaunchAsync(instance, debugMode, token);
    }
}

namespace LPML.App.Windows
{
    /// <summary>
    /// CliAgreement 只用到这个编译期常量（决定是否需要重新同意协议），
    /// 直接指向 Avalonia 的窗口类，避免两处版本号各写一遍后漂移。
    /// </summary>
    internal static class AgreementWindow
    {
        public const int CurrentVersion = LPML.App.Avalonia.Views.AgreementWindow.CurrentVersion;
    }
}

namespace LPML.App
{
    /// <summary>
    /// 命令行 REPL 接管日志输出的钩子。WPF 版由 App.Initialize 在挂
    /// Log.Service.AttachConsole 时转发到这里；Avalonia 版在 CliEntry 里做同一件事。
    /// </summary>
    internal static class App
    {
        public static Action<LogEntry>? CliLogHook { get; set; }
    }
}
