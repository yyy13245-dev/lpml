namespace LPML.App.Avalonia.Services;

/// <summary>
/// Core 上下文的宿主。Avalonia 与 WPF 共用同一个 LauncherContext，
/// 只是创建时机不同：这里是首次用到时初始化，失败也不让界面崩，
/// 各页面按「没有数据」渲染并提示原因。
/// 顺带持有跨页共用的服务（游戏启动编排、会话登记），与 WPF 的 App.GameLauncher / App.GameSession 对应。
/// </summary>
internal static class LauncherHost
{
    private static readonly object Sync = new();
    private static bool _tried;
    private static LPML.Core.LauncherContext? _context;
    private static GameSessionService? _session;
    private static GameLaunchService? _launcher;

    public static LPML.Core.LauncherContext? Context
    {
        get
        {
            lock (Sync)
            {
                if (_tried) return _context;
                _tried = true;
                try
                {
                    var context = new LPML.Core.LauncherContext();
                    context.Initialize();
                    ApplyPendingUpdate(context);
                    _context = context;
                    _session = new GameSessionService(context);
                    _launcher = new GameLaunchService(context, _session);
                    _session.Restore();
                }
                catch (Exception ex)
                {
                    Error = ex.Message;
                }
                return _context;
            }
        }
    }

    /// <summary>游戏会话登记（结束游戏、多开状态都用它）。</summary>
    public static GameSessionService? Session => _session;

    /// <summary>游戏启动编排（补全文件 → 登录 → 启动 → 日志与崩溃提示）。</summary>
    public static GameLaunchService? Launcher => _launcher;

    /// <summary>初始化失败原因；成功时为 null。</summary>
    public static string? Error { get; private set; }

    /// <summary>
    /// 更新后的第一次启动：把已经生效的 num / id 写回配置，
    /// 否则同一个更新会被反复提示。与 WPF 版 App.xaml.cs 的处理完全一致。
    /// </summary>
    internal static void ApplyPendingUpdate(LPML.Core.LauncherContext context)
    {
        if (StartupInfo.PendingUpdateNum is not { } appliedNum) return;
        try
        {
            context.Settings.Update.CurrentNum = Math.Max(context.Settings.Update.CurrentNum, appliedNum);
            if (!string.IsNullOrWhiteSpace(StartupInfo.PendingUpdateId))
                context.Settings.Update.CurrentId = StartupInfo.PendingUpdateId!;
            context.Save();
            LPML.Core.Log.Info("Update", $"更新已应用：num={appliedNum} id={StartupInfo.PendingUpdateId ?? "-"}");
        }
        catch (Exception ex)
        {
            // 写配置失败不该拦住启动，留一条日志即可。
            LPML.Core.Log.Warn("Update", $"写回更新标记失败：{ex.Message}");
        }
    }
}
