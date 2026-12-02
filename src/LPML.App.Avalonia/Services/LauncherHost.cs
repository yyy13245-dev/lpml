namespace LPML.App.Avalonia.Services;

/// <summary>
/// Core 上下文的宿主。Avalonia 与 WPF 共用同一个 LauncherContext，
/// 只是创建时机不同：这里是首次用到时初始化，失败也不让界面崩，
/// 各页面按「没有数据」渲染并提示原因。
/// </summary>
internal static class LauncherHost
{
    private static readonly object Sync = new();
    private static bool _tried;
    private static LPML.Core.LauncherContext? _context;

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
                    _context = context;
                }
                catch (Exception ex)
                {
                    Error = ex.Message;
                }
                return _context;
            }
        }
    }

    /// <summary>初始化失败原因；成功时为 null。</summary>
    public static string? Error { get; private set; }
}
